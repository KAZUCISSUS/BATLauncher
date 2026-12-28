using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading;
using System.Reflection;

internal static class AudioNormalizer {
    internal const string Extensions=".mp3,.wav,.ogg,.flac,.m4a,.aac,.opus";
    internal static bool IsAudio(string p){return Extensions.Split(',').Contains(Path.GetExtension(p),StringComparer.OrdinalIgnoreCase);}
    internal static string FindTool(string name){
        foreach(string dir in new[]{AppDomain.CurrentDomain.BaseDirectory,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg"),Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg","bin")}.Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator))){
            if(String.IsNullOrWhiteSpace(dir))continue;
            try{string p=Path.Combine(dir.Trim().Trim('"'),name+".exe");if(File.Exists(p))return p;}catch{}
        }
        throw new FileNotFoundException(name+".exe が見つかりません。FFmpeg（ffmpeg.exe と ffprobe.exe）をPATHまたはBATLauncherと同じフォルダに配置してください。");
    }
    internal static string Quote(string s){
        // Windows CreateProcess argument quoting (trailing slashes included).
        return "\""+Regex.Replace(s,@"(\\*)""|("+@"\\+"+@")$",m=>m.Groups[1].Success?new string('\\',m.Groups[1].Length*2+1)+"\"":m.Value+m.Value)+"\"";
    }
    internal static string RunTool(string tool,IEnumerable<string> args,CancellationToken token){
        token.ThrowIfCancellationRequested();
        using(var proc=new Process{StartInfo=new ProcessStartInfo{FileName=tool,Arguments=String.Join(" ",args.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}}){
            proc.Start();proc.StandardInput.Close();
            using(token.Register(delegate{try{if(!proc.HasExited)proc.Kill();}catch{}})){
                var stdout=proc.StandardOutput.ReadToEndAsync();string stderr=proc.StandardError.ReadToEnd();
                proc.WaitForExit();string output=stdout.GetAwaiter().GetResult();token.ThrowIfCancellationRequested();
                if(proc.ExitCode!=0)throw new IOException(Path.GetFileName(tool)+" エラー: "+(stderr.Length>1500?stderr.Substring(stderr.Length-1500):stderr));
                return output+"\n"+stderr;
            }
        }
    }
    internal static IEnumerable<string> Collect(string path){
        if(File.Exists(path)){if(IsAudio(path)){ExplorerFiles.RejectLink(path);yield return Path.GetFullPath(path);}yield break;}
        if(!Directory.Exists(path))throw new IOException("対象が存在しません: "+path);
        // Allow a deliberately selected junction root; never follow nested links.
        foreach(var f in Directory.EnumerateFiles(path))if(IsAudio(f)&&(File.GetAttributes(f)&FileAttributes.ReparsePoint)==0)yield return Path.GetFullPath(f);
        foreach(var d in Directory.EnumerateDirectories(path))if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)
            foreach(var f in Collect(d))yield return f;
    }
    internal static string Field(string report,string key){
        var match=Regex.Match(report,"\""+Regex.Escape(key)+"\"\\s*:\\s*\"([+-]?(?:[0-9]+(?:\\.[0-9]+)?|inf))\"",RegexOptions.IgnoreCase);
        if(!match.Success)throw new IOException("音量測定値を取得できません: "+key);
        return match.Groups[1].Value;
    }
    internal static string[] Codec(string ext){
        switch(ext.ToLowerInvariant()){
            case ".mp3":return new[]{"-c:a","libmp3lame","-q:a","0"};
            case ".ogg":return new[]{"-c:a","libvorbis","-q:a","8"};
            case ".opus":return new[]{"-c:a","libopus","-b:a","192k"};
            case ".m4a":case ".aac":return new[]{"-c:a","aac","-b:a","256k"};
            case ".flac":return new[]{"-c:a","flac"};
            case ".wav":return new[]{"-c:a","pcm_s24le"};
            default:throw new IOException("非対応形式: "+ext);
        }
    }
    internal static void NormalizeOne(string path,string ffmpeg,string ffprobe,Action<string> log){
        ExplorerFiles.RejectLink(path);
        var fi=new FileInfo(path);long originalSize=fi.Length;DateTime originalTime=fi.LastWriteTimeUtc;
        string ext=Path.GetExtension(path);
        string number=String.Equals(ext,".mp3",StringComparison.OrdinalIgnoreCase)?M4aConverter.ReadNumber(ffprobe,path):null;
        string probe=RunTool(ffprobe,new[]{"-v","error","-select_streams","a","-show_entries","stream=sample_rate","-of","csv=p=0",path},CancellationToken.None);
        var rates=probe.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        int sampleRate;
        if(rates.Length!=1||!Int32.TryParse(rates[0].Trim(),out sampleRate)||sampleRate<8000||sampleRate>384000)
            throw new IOException("音声ストリームを一意に特定できません: "+path);
        const string filter="loudnorm=I=-13:TP=-1:LRA=50";
        string stats=RunTool(ffmpeg,new[]{"-hide_banner","-nostdin","-i",path,"-map","0:a:0","-af",filter+":print_format=json","-f","null","-"},CancellationToken.None);
        string measured=Field(stats,"input_i");
        if(measured.EndsWith("inf",StringComparison.OrdinalIgnoreCase)){log("無音のためスキップ: "+Path.GetFileName(path));return;}
        double integrated=Double.Parse(measured,CultureInfo.InvariantCulture);
        if(Math.Abs(integrated+13)<=.1){log("既に -13 LUFS: "+Path.GetFileName(path));return;}
        string second=filter+":measured_I="+measured+":measured_TP="+Field(stats,"input_tp")+":measured_LRA="+Field(stats,"input_lra")+":measured_thresh="+Field(stats,"input_thresh")+":offset="+Field(stats,"target_offset")+":linear=true:print_format=json";
        string tmp=Path.Combine(Path.GetDirectoryName(path),".BATLauncher-audio-"+Guid.NewGuid().ToString("N")+ext);
        try{
            var args=new List<string>{"-hide_banner","-nostdin","-n","-i",path,"-map","0:a:0","-map_metadata","0","-map_chapters","0","-af",second,"-ar",sampleRate.ToString(CultureInfo.InvariantCulture)};
            if(new[]{".mp3",".m4a",".flac"}.Contains(ext,StringComparer.OrdinalIgnoreCase))args.AddRange(new[]{"-map","0:v?","-c:v","copy"});
            args.AddRange(Codec(ext));args.Add(tmp);
            string result=RunTool(ffmpeg,args,CancellationToken.None);
            if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("音声の出力が空です。");
            // Verify the encoded result before replacing the original.
            string verified=RunTool(ffmpeg,new[]{"-hide_banner","-nostdin","-i",tmp,"-map","0:a:0","-af",filter+":print_format=json","-f","null","-"},CancellationToken.None);
            double actual=Double.Parse(Field(verified,"input_i"),CultureInfo.InvariantCulture);
            if(Double.IsNaN(actual)||Math.Abs(actual+13)>1.0)throw new IOException("目標音量から1 LU以上外れたため元ファイルを保持します: "+actual.ToString("F2",CultureInfo.InvariantCulture)+" LUFS");
            if(!String.IsNullOrEmpty(number)&&!String.Equals(M4aConverter.ReadNumber(ffprobe,tmp),number,StringComparison.Ordinal))
                throw new IOException("NUMBERタグの引き継ぎを確認できないため元ファイルを保持します。");
            fi.Refresh();ExplorerFiles.RejectLink(path);
            if(!fi.Exists||fi.Length!=originalSize||fi.LastWriteTimeUtc!=originalTime)throw new IOException("処理中に音源が変更されたため上書きしません。");
            File.Replace(tmp,path,null,true);
            log(Path.GetFileName(path)+" : "+measured+" → "+actual.ToString("F2",CultureInfo.InvariantCulture)+" LUFS");
        }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
    }
    internal static int Run(IEnumerable<string> paths,Action<string> log,Func<bool> stopped,Action<int,int> progress=null){
        string ffmpeg=FindTool("ffmpeg"),ffprobe=FindTool("ffprobe");
        var files=paths.SelectMany(Collect).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(files.Length==0){log("対象音楽ファイルがありません。");return 1;}
        int failed=0,done=0;
        if(progress!=null)progress(0,files.Length);
        foreach(string path in files){
            if(stopped())break;
            try{NormalizeOne(path,ffmpeg,ffprobe,log);}catch(Exception e){failed++;log("失敗（元ファイル保持）: "+path+" / "+e.Message);}
            if(progress!=null)progress(++done,files.Length);
        }
        return failed==0?0:1;
    }
    internal static string InstallBat(){
        string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"AudioMaximize.bat");
        const string script="@echo off\r\nsetlocal DisableDelayedExpansion\r\nif \"%~1\"==\"\" exit /b 0\r\nstart \"\" /wait \"%~dp0BATLauncher.exe\" --normalize-audio %*\r\nexit /b %errorlevel%\r\n";
        if(!File.Exists(file))File.WriteAllText(file,script,Encoding.ASCII);
        else if(File.ReadAllText(file)!=script)throw new IOException("既存の AudioMaximize.bat と競合しています。上書きしません。");
        return file;
    }
}


// M4A to CBR MP3. A new file is published only after verification; source is never deleted.
internal static class M4aConverter {
    static readonly string[] ImportantTags={"title","artist","album","album_artist","composer","genre","track","disc","date","comment","lyrics","copyright","number"};
    static System.Collections.Generic.Dictionary<string,object> Dict(object v){return v as System.Collections.Generic.Dictionary<string,object>??new System.Collections.Generic.Dictionary<string,object>();}
    static object Get(System.Collections.Generic.Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v:null;}
    static string Val(System.Collections.Generic.Dictionary<string,object> d,string k){return Convert.ToString(Get(d,k),CultureInfo.InvariantCulture);}
    static System.Collections.Generic.Dictionary<string,object> Probe(string tool,string path){
        string json=AudioNormalizer.RunTool(tool,new[]{"-v","error","-show_streams","-show_format","-of","json",path},CancellationToken.None);
        return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(json.Trim());
    }
    static System.Collections.Generic.Dictionary<string,object>[] Streams(System.Collections.Generic.Dictionary<string,object> p){
        var values=Get(p,"streams") as System.Collections.IEnumerable;
        return values==null?new System.Collections.Generic.Dictionary<string,object>[0]:values.Cast<object>().Select(Dict).ToArray();
    }
    static bool Attached(System.Collections.Generic.Dictionary<string,object> s){return Val(Dict(Get(s,"disposition")),"attached_pic")=="1";}
    static System.Collections.Generic.Dictionary<string,string> Tags(System.Collections.Generic.Dictionary<string,object> p){
        var result=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var kv in Dict(Get(Dict(Get(p,"format")),"tags")))result[kv.Key]=Convert.ToString(kv.Value,CultureInfo.InvariantCulture);
        return result;
    }
    internal static string ReadNumber(string ffprobe,string path){
        string number;return Tags(Probe(ffprobe,path)).TryGetValue("number",out number)?number:null;
    }
    internal static bool IsM4a(string path){return String.Equals(Path.GetExtension(path),".m4a",StringComparison.OrdinalIgnoreCase)&&!Directory.Exists(path);}
    internal static string ConvertOne(string path,string ffmpeg,string ffprobe,Action<string> log){
        if(!IsM4a(path)||!File.Exists(path))throw new IOException("M4Aファイルを指定してください。");
        ExplorerFiles.RejectLink(path);
        string target=Path.ChangeExtension(path,".mp3");
        if(File.Exists(target)||Directory.Exists(target))throw new IOException("同名MP3が存在するため上書きしません: "+target);
        var original=new FileInfo(path);long size=original.Length;DateTime modified=original.LastWriteTimeUtc;
        var before=Probe(ffprobe,path);var streams=Streams(before);
        var audio=streams.Where(x=>Val(x,"codec_type")=="audio").ToArray();
        if(audio.Length!=1)throw new IOException("音声ストリームを一意に特定できません。");
        var covers=streams.Where(x=>Val(x,"codec_type")=="video"&&Attached(x)).ToArray();
        if(streams.Any(x=>Val(x,"codec_type")=="video"&&!Attached(x)))throw new IOException("動画ストリームを含むため変換しません。");
        string tmp=Path.Combine(Path.GetDirectoryName(path),".BATLauncher-m4a-"+Guid.NewGuid().ToString("N")+".mp3");
        try{
            var args=new List<string>{"-hide_banner","-nostdin","-n","-i",path,"-map","0:"+Val(audio[0],"index"),"-map_metadata","0","-c:a","libmp3lame","-b:a","320k","-id3v2_version","4","-write_id3v1","0"};
            int rate;Int32.TryParse(Val(audio[0],"sample_rate"),out rate);
            if(!new[]{32000,44100,48000}.Contains(rate))args.AddRange(new[]{"-ar","44100"});
            int channels;Int32.TryParse(Val(audio[0],"channels"),out channels);if(channels>2)args.AddRange(new[]{"-ac","2"});
            for(int i=0;i<covers.Length;i++){
                string n=i.ToString(CultureInfo.InvariantCulture),codec=Val(covers[i],"codec_name");
                args.AddRange(new[]{"-map","0:"+Val(covers[i],"index"),"-c:v:"+n,codec=="mjpeg"||codec=="png"?"copy":"png","-disposition:v:"+n,"attached_pic"});
            }
            args.Add(tmp);AudioNormalizer.RunTool(ffmpeg,args,CancellationToken.None);
            if(!File.Exists(tmp)||new FileInfo(tmp).Length==0)throw new IOException("変換結果が空です。");
            var after=Probe(ffprobe,tmp);var output=Streams(after);var mp3=output.Where(x=>Val(x,"codec_type")=="audio").ToArray();
            if(mp3.Length!=1||Val(mp3[0],"codec_name")!="mp3"||Val(mp3[0],"bit_rate")!="320000"||output.Count(Attached)!=covers.Length)throw new IOException("320kbpsまたはアルバムアートの検証に失敗しました。");
            var oldTags=Tags(before);var newTags=Tags(after);
            foreach(string key in ImportantTags){
                string oldValue,newValue;
                if(oldTags.TryGetValue(key,out oldValue)&&!String.IsNullOrEmpty(oldValue)&&(!newTags.TryGetValue(key,out newValue)||oldValue!=newValue))throw new IOException("タグの引き継ぎを確認できません: "+key);
            }
            // Full decode validates the newly encoded audio without touching the source.
            AudioNormalizer.RunTool(ffmpeg,new[]{"-v","error","-xerror","-nostdin","-i",tmp,"-map","0:a:0","-f","null","-"},CancellationToken.None);
            original.Refresh();ExplorerFiles.RejectLink(path);
            if(!original.Exists||original.Length!=size||original.LastWriteTimeUtc!=modified)throw new IOException("処理中に元ファイルが変更されました。");
            File.Move(tmp,target); // Refuses an existing destination, even if created during conversion.
            log(Path.GetFileName(path)+" → "+Path.GetFileName(target)+" / 320 kbps / アート "+covers.Length+"枚");return target;
        }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
    }
    internal static int Run(IEnumerable<string> inputs,Action<string> log,Func<bool> stopped,Action<int,int> progress){
        string ffmpeg=AudioNormalizer.FindTool("ffmpeg"),ffprobe=AudioNormalizer.FindTool("ffprobe");
        var files=inputs.Select(x=>Path.GetFullPath(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        int done=0,failed=0;if(progress!=null)progress(0,files.Length);
        foreach(string path in files){
            if(stopped())break;
            try{ConvertOne(path,ffmpeg,ffprobe,log);}catch(Exception e){failed++;log("変換失敗（元ファイル保持）: "+path+" / "+e.Message);}
            if(progress!=null)progress(++done,files.Length);
        }
        return failed==0?0:1;
    }
}

internal static class WavMp3Converter {
    internal static bool IsPreset(Preset p){
        if(p==null)return false;
        if(p.ConvertWav)return true;
        if(p.Cinema||p.ArtworkKind!=0||p.Bmax||p.NormalizeAudio||p.ConvertM4a||p.NativeInitial||p.NativeExpert)return false;
        string name=(p.Name??"").Normalize(NormalizationForm.FormKC);
        name=Regex.Replace(name,@"\s+","").ToUpperInvariant();
        name=Regex.Replace(name,@"(?:\[(?:BAT保存|内蔵|共通BAT内蔵|未設定)\]|[（(]内蔵[）)])+$","");
        if(Regex.IsMatch(name,@"^(?:WAV(?:[\p{P}\p{S}]+|TO)?MP3(?:変換|化)?|WAV(?:の)?MP3化)(?:320KBPS)?$"))return true;
        if(name.StartsWith("AVIUTL",StringComparison.OrdinalIgnoreCase))return false;
        string bat=Path.GetFileNameWithoutExtension(p.Bat??"")??"";
        var ex=(p.Extensions??"").Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries);
        return bat.StartsWith("MP3化",StringComparison.OrdinalIgnoreCase)&&ex.Any(x=>String.Equals(x.TrimStart('*','.'),"wav",StringComparison.OrdinalIgnoreCase))
            &&ex.All(x=>String.Equals(x.TrimStart('*','.'),"wav",StringComparison.OrdinalIgnoreCase)||x.Equals("folder",StringComparison.OrdinalIgnoreCase));
    }
    internal static bool Migrate(Preset p){
        if(!IsPreset(p))return false;
        bool changed=!p.ConvertWav||p.Name!="WAV → MP3変換"||p.Extensions!=".wav,folder"||!p.Automatic||p.PerFile||!String.IsNullOrEmpty(p.Bat);
        // Keep the original path/snapshot in local settings for recovery, but
        // remove the live BAT binding entirely from this native preset.
        if(!String.IsNullOrEmpty(p.Bat)&&String.IsNullOrEmpty(p.WavLegacyBat))p.WavLegacyBat=p.Bat;
        p.Bat="";p.ConvertWav=true;p.Name="WAV → MP3変換";p.Extensions=".wav,folder";p.Automatic=true;p.PerFile=false;
        return changed;
    }
    internal static string Python(){
        // Resolve the real interpreter: a modern py.exe may already be a Python executable, not the legacy launcher.
        foreach(string name in new[]{"python","py"}){
            try{
                string candidate=AudioNormalizer.FindTool(name);
                string real=AudioNormalizer.RunTool(candidate,new[]{"-c","import sys; assert sys.version_info >= (3, 10); print(sys.executable)"},CancellationToken.None).Trim();
                if(File.Exists(real))return real;
            }catch(Exception){}
        }
        throw new FileNotFoundException("Python 3.10 以上の実行環境が見つかりません。");
    }
    internal static void CheckTools(){Python();AudioNormalizer.FindTool("ffmpeg");AudioNormalizer.FindTool("ffprobe");}
    internal static int Run(string[] inputs,Action<string> log,Func<bool> stop,Action<int,int> progress,string outputRoot=null){
        string python=Python(),ffmpeg=AudioNormalizer.FindTool("ffmpeg"),ffprobe=AudioNormalizer.FindTool("ffprobe");
        string drive=Path.GetPathRoot(Path.GetFullPath(inputs[0])),media=outputRoot??drive;
        if(inputs.Any(x=>!String.Equals(Path.GetPathRoot(Path.GetFullPath(x)),drive,StringComparison.OrdinalIgnoreCase)))throw new IOException("異なるドライブのWAVは別ジョブにしてください。");
        string temp=Path.Combine(Path.GetTempPath(),"BATLauncher-wav-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try{
            string script=Path.Combine(temp,"WavMp3.py"),manifest=Path.Combine(temp,"inputs.json"),marker=Path.Combine(temp,"stop");
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("WavMp3.py"))
            using(var target=new FileStream(script,FileMode.CreateNew)){
                if(source==null)throw new IOException("内蔵WAV変換リソースがありません。");
                source.CopyTo(target);
            }
            File.WriteAllText(manifest,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{inputs=inputs,media=media,stop=marker}),new UTF8Encoding(false));
            var args=new List<string>();
            args.AddRange(new[]{"-X","utf8","-u",script,manifest});
            var start=new ProcessStartInfo{FileName=python,Arguments=String.Join(" ",args.Select(AudioNormalizer.Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            start.EnvironmentVariables["PATH"]=Path.GetDirectoryName(ffmpeg)+Path.PathSeparator+Path.GetDirectoryName(ffprobe)+Path.PathSeparator+(Environment.GetEnvironmentVariable("PATH")??"");
            log("[Launcher] WAV → MP3 内蔵専用処理 / BAT起動・登録なし");
            using(var process=new Process{StartInfo=start}){
                process.OutputDataReceived+=(s,e)=>{if(e.Data!=null){var m=Regex.Match(e.Data,@"^\[WAV_PROGRESS\] (\d+) (\d+)$");if(m.Success)progress(int.Parse(m.Groups[1].Value),int.Parse(m.Groups[2].Value));else log(e.Data);}};
                process.ErrorDataReceived+=(s,e)=>{if(!String.IsNullOrWhiteSpace(e.Data))log(e.Data);};
                try{process.Start();process.StandardInput.Close();}catch(System.ComponentModel.Win32Exception ex){throw new IOException("工程: 内蔵Python起動 / 原因: Win32 "+ex.NativeErrorCode+" / 対処: Launcherを再起動し、Python実行ファイルを確認 / 詳細: "+python+" / "+ex.Message,ex);}
                process.BeginOutputReadLine();process.BeginErrorReadLine();
                bool requested=false;
                while(!process.WaitForExit(100)){if(!requested&&stop()){File.WriteAllText(marker,"stop");requested=true;}}
                process.WaitForExit();return process.ExitCode;
            }
        }finally{try{Directory.Delete(temp,true);}catch{}}
    }
}
