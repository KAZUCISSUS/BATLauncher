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
        using(var proc=new Process{StartInfo=new ProcessStartInfo{FileName=tool,Arguments=String.Join(" ",args.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}}){
            proc.Start();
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
