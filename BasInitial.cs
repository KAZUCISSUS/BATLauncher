using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string, object>;
using System.Windows.Forms;
using System.Drawing;
internal static class BasInitial {
    internal const string PresetName="Beat Saber 初期設定・位置水平修正";
    internal static int Choose(IWin32Window owner){
        using(var d=new Form{Text="初期設定・位置水平修正",Width=470,Height=320,StartPosition=FormStartPosition.CenterParent,TopMost=true,BackColor=Color.FromArgb(21,26,35),ForeColor=Color.White,Font=new Font("Yu Gothic UI",11)}){
            var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
            panel.Controls.Add(new Label{Text="ステージ設定 / NJS=12（既存処理と同じ）",Width=420,Height=36});
            int choice=-1;
            string[] items={"変更しない","Billie","Imagine Dragons","Lady Gaga"};
            for(int i=0;i<items.Length;i++){int n=i;var b=new Button{Text=items[i],Width=410,Height=43,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};b.Click+=delegate{choice=n;d.DialogResult=DialogResult.OK;d.Close();};panel.Controls.Add(b);}
            d.Controls.Add(panel);d.ShowDialog(owner);return choice;
        }
    }
    // Legacy reference implementation is retained for differential CI tests.
    internal static void RunLegacy(string path,int envChoice,Action<string> log){
        if(!Directory.Exists(path))throw new IOException("譜面フォルダを指定してください。");
        string script=Path.Combine(Path.GetTempPath(),"BATLauncher-BAS1-"+Guid.NewGuid().ToString("N")+".ps1");
        try{
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("BasInitial.ps1"))
            using(var target=new FileStream(script,FileMode.CreateNew)){if(source==null)throw new IOException("初期設定スクリプトがありません。");source.CopyTo(target);}
            var start=new ProcessStartInfo{FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+AudioNormalizer.Quote(script),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            start.EnvironmentVariables["TARGET_DIR"]=Path.GetFullPath(path);start.EnvironmentVariables["ENV_CHOICE"]=envChoice.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using(var p=new Process{StartInfo=start}){
                p.OutputDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};
                p.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};
                p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();p.WaitForExit();
                if(p.ExitCode!=0)throw new IOException("初期設定・位置水平修正 エラー: "+p.ExitCode);
            }
        }finally{if(File.Exists(script))try{File.Delete(script);}catch{}}
    }
    internal static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue,RecursionLimit=128};}
    internal static object Get(D d,string k){object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
    internal static D Object(object value){var d=value as D;if(d==null)throw new IOException("JSON object expected");return d;}
    internal static object[] ArrayOf(object value){if(value==null)return new object[0];var a=value as object[];if(a==null)throw new IOException("JSON array expected");return a;}
    internal static string Str(D d,string k){return Convert.ToString(Get(d,k),CultureInfo.InvariantCulture)??"";}
    static double Num(D d,string k,double fallback=0){var v=Get(d,k);return v==null?fallback:Convert.ToDouble(v,CultureInfo.InvariantCulture);}
    internal static string[] Folders(IEnumerable<string> paths){
        var found=new List<string>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in paths){
            if(!Directory.Exists(path))throw new IOException("譜面フォルダがありません: "+path);
            var root=JobPaths.Resolve(path);
            var candidates=File.Exists(Path.Combine(root,"Info.dat"))?new[]{root}:Directory.EnumerateDirectories(root).Where(d=>(File.GetAttributes(d)&FileAttributes.ReparsePoint)==0&&File.Exists(Path.Combine(d,"Info.dat"))).ToArray();
            foreach(var f in candidates){var canonical=JobPaths.Resolve(f);if(seen.Add(canonical))found.Add(canonical);}
        }
        if(found.Count==0)throw new IOException("Info.dat を含むマップフォルダがありません。");
        return found.ToArray();
    }
    internal static string MapFile(string folder,string name){
        if(String.IsNullOrWhiteSpace(name)||Path.GetFileName(name)!=name||name=="."||name==".."||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new IOException("無効な譜面ファイル名: "+name);
        var path=Path.Combine(folder,name);ExplorerFiles.RejectLink(path);return path;
    }
    sealed class JsonFile {
        internal readonly string PathName;internal readonly byte[] Original;internal readonly D Data;
        internal JsonFile(string path){PathName=path;ExplorerFiles.RejectLink(path);Original=File.ReadAllBytes(path);using(var r=new StreamReader(new MemoryStream(Original),Encoding.UTF8,true))Data=Object(Json().DeserializeObject(r.ReadToEnd()));}
        internal void Save(){
            ExplorerFiles.RejectLink(PathName);
            if(!Original.SequenceEqual(File.ReadAllBytes(PathName)))throw new IOException("処理中に変更されました: "+PathName);
            string id=Guid.NewGuid().ToString("N"),tmp=PathName+".launcher-"+id+".tmp";
            try{File.WriteAllText(tmp,Json().Serialize(Data),new UTF8Encoding(false));File.Replace(tmp,PathName,PathName+".backup-"+id);}
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
    sealed class Note {
        internal readonly D Data;internal readonly double Time;internal readonly int Type;internal int Lane,Layer,Dir;
        internal Note(object value){Data=Object(value);Time=Num(Data,"_time");Type=(int)Num(Data,"_type");Lane=(int)Num(Data,"_lineIndex");Layer=(int)Num(Data,"_lineLayer");Dir=(int)Num(Data,"_cutDirection");}
        internal void Write(){Data["_lineIndex"]=Lane;Data["_lineLayer"]=Layer;Data["_cutDirection"]=Dir;}
    }
    static bool Up(int dir){return dir==0||dir==4||dir==5;}
    static bool Down(int dir){return dir==1||dir==6||dir==7;}
    static D Bookmark(double time,string name,bool red=false){return new D{{"_time",time},{"_name",name},{"_color",red?new[]{1,0,0}:new[]{1,1,1}}};}
    static Note Stack(List<Note> notes,HashSet<Note> changed,ref int count){
        if(notes.Count==0)return null;
        // Same decision order as the reference: lowest lane, then layer zero if available.
        var ordered=notes.ToList();ordered.Sort((a,b)=>a.Lane.CompareTo(b.Lane));var n=ordered.FirstOrDefault(x=>x.Layer==0)??ordered.FirstOrDefault(x=>x.Layer>0);
        if(n==null)throw new IOException("不正なノーツレイヤー");
        count=ordered.Count-1;foreach(var other in ordered)if(other!=n)changed.Add(other);
        return n;
    }
    static void Cut(Note n,double cutoff,int[] lastLane,int[] lastDir,HashSet<Note> changed){
        bool edit=false;if(n.Layer>0){n.Layer=0;edit=true;}
        if(n.Time<=cutoff&&n.Dir>=4&&n.Dir<=7){n.Dir=Up(n.Dir)?0:1;edit=true;}
        int t=n.Type;bool lane=lastLane[t]!=-1&&lastLane[t]!=n.Lane;
        if(n.Dir==2||n.Dir==3){n.Dir=Up(lastDir[t])?1:0;edit=true;}
        else if(lane){if(Up(lastDir[t])&&Up(n.Dir)){n.Dir=1;edit=true;}else if(Down(lastDir[t])&&Down(n.Dir)){n.Dir=0;edit=true;}}
        lastDir[t]=n.Dir;lastLane[t]=n.Lane;if(edit)changed.Add(n);
    }
    internal static int Adjust(D data,double bpm){
        if(Get(data,"_notes")==null)return -1;
        var list=ArrayOf(Get(data,"_notes")).Select(x=>new Note(x)).ToList();list.Sort((a,b)=>a.Time.CompareTo(b.Time));var sorted=list.ToArray();
        var changed=new HashSet<Note>();var marks=new List<object>();var final=new List<object>();
        foreach(var n in sorted)if((n.Type==0||n.Type==1)&&n.Dir==8){n.Dir=1;changed.Add(n);}
        // Both look-ahead scans observe the already updated notes exactly as in BAS1.
        for(int i=0;i<sorted.Length;i++){
            var c=sorted[i];
            if((c.Type==0&&c.Lane==2)||(c.Type==1&&c.Lane==1)){
                int target=c.Type==0?0:3;
                for(int j=i+1;j<sorted.Length&&sorted[j].Time-c.Time<=.25;j++)if(sorted[j].Type==c.Type&&sorted[j].Lane==target){c.Lane=c.Type==0?1:2;changed.Add(c);marks.Add(Bookmark(c.Time,c.Type==0?"[MOV] R2 > 1":"[MOV] B1 > 2"));break;}
            }
            if(c.Lane==1||c.Lane==2)
                for(int j=i+1;j<sorted.Length&&sorted[j].Time-c.Time<=.25;j++){
                    var n=sorted[j];if(n.Lane==c.Lane){if((c.Type==0&&n.Type==1)||(c.Type==1&&n.Type==0))marks.Add(Bookmark(c.Time,"[MEM] 連続ノーツ",true));break;}
                }
        }
        int[] lanes={-1,-1},dirs={-1,-1};
        // LINQ GroupBy preserves both the first appearance of each time and input order.
        foreach(var grouping in sorted.GroupBy(n=>Math.Round(n.Time,3))){
            double time=grouping.Key;var group=grouping.ToList();
            Note r=group.FirstOrDefault(n=>n.Type==0&&n.Lane==0),b=group.FirstOrDefault(n=>n.Type==1&&n.Lane==1);
            if(r!=null&&b!=null){group.Remove(b);changed.Add(b);marks.Add(Bookmark(time,"[DEL] R0+B1 LR"));}
            r=group.FirstOrDefault(n=>n.Type==0&&n.Lane==2);b=group.FirstOrDefault(n=>n.Type==1&&n.Lane==3);
            if(r!=null&&b!=null){group.Remove(r);changed.Add(r);marks.Add(Bookmark(time,"[DEL] R2+B3 LR"));}
            foreach(var n in group){if(n.Type==0&&n.Lane==3){n.Lane=1;changed.Add(n);}else if(n.Type==1&&n.Lane==0){n.Lane=2;changed.Add(n);}}
            r=group.FirstOrDefault(n=>n.Type==0&&n.Lane==1);b=group.FirstOrDefault(n=>n.Type==1&&n.Lane==2);
            if(r!=null&&b!=null&&Up(r.Dir)!=Up(b.Dir)){var remove=Up(r.Dir)?r:b;group.Remove(remove);changed.Add(remove);marks.Add(Bookmark(time,"[DEL] R1/B2 Up"));}
            int rc=0,bc=0;r=Stack(group.Where(n=>n.Type==0).ToList(),changed,ref rc);b=Stack(group.Where(n=>n.Type==1).ToList(),changed,ref bc);
            if(rc+bc>0)marks.Add(Bookmark(time,"[SC:"+(rc>0?" R"+rc:"")+(bc>0?(rc>0?"B":" B")+bc:"")+"]"));
            foreach(var n in new[]{r,b})if(n!=null){Cut(n,40.0/60.0*bpm,lanes,dirs,changed);n.Write();final.Add(n.Data);}
        }
        // Preserve the reference's behavior: do not rewrite if no rule changed anything.
        if(changed.Count==0&&marks.Count==0)return -1;
        data["_notes"]=final.ToArray();
        if(marks.Count>0){
            var custom=Get(data,"_customData") as D;if(custom==null){custom=new D();data["_customData"]=custom;}
            custom["_bookmarks"]=ArrayOf(Get(custom,"_bookmarks")).Concat(marks).ToArray();
        }
        return changed.Count;
    }
    static void RunFolder(string folder,int envChoice,Action<string> log){
        var info=new JsonFile(MapFile(folder,"Info.dat"));var sets=ArrayOf(Get(info.Data,"_difficultyBeatmapSets"));if(Get(info.Data,"_difficultyBeatmapSets")==null)throw new IOException("未対応の Info.dat: "+folder);
        double bpm=Num(info.Data,"_beatsPerMinute",120);bool dirty=false;
        var targets=new List<string>();var backupNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var si in sets){var set=Object(si);foreach(var mi in ArrayOf(Get(set,"_difficultyBeatmaps"))){
            var m=Object(mi);string name=Str(m,"_beatmapFilename"),diff=Str(m,"_difficulty");
            if(String.Equals(Str(set,"_beatmapCharacteristicName"),"Standard",StringComparison.OrdinalIgnoreCase)&&Num(m,"_noteJumpMovementSpeed")!=12){m["_noteJumpMovementSpeed"]=12;dirty=true;}
            if(String.Equals(diff,"Easy",StringComparison.OrdinalIgnoreCase)||String.Equals(diff,"Normal",StringComparison.OrdinalIgnoreCase))backupNames.Add(name);else targets.Add(name);
        }}
        string[] stages={null,"BillieEnvironment","DragonsEnvironment","GagaEnvironment"};if(envChoice<0||envChoice>=stages.Length)throw new ArgumentOutOfRangeException("envChoice");
        if(envChoice>0&&!String.Equals(Str(info.Data,"_environmentName"),stages[envChoice],StringComparison.OrdinalIgnoreCase)){info.Data["_environmentName"]=stages[envChoice];dirty=true;}
        var edits=new List<JsonFile>();
        foreach(var name in targets.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(backupNames.Contains(name))throw new IOException("バックアップ難易度と実譜面が同一ファイルです: "+name);
            string path=MapFile(folder,name);if(!File.Exists(path))continue;
            var map=new JsonFile(path);int count=Adjust(map.Data,bpm);if(count>=0){edits.Add(map);log(Path.GetFileName(folder)+" / "+name+": 修正 "+count+" 件");}
        }
        foreach(var m in edits)m.Save();if(dirty)info.Save();
        log(Path.GetFileName(folder)+": "+edits.Count+" 譜面更新"+(dirty?" / Info.dat 更新":""));
    }
    internal static void Run(string path,int envChoice,Action<string> log){RunBatch(new[]{path},envChoice,log,()=>false,null);}
    internal static int RunBatch(IEnumerable<string> paths,int envChoice,Action<string> log,Func<bool> stop,Action<int,int> progress){
        var folders=Folders(paths);int done=0;var errors=new System.Collections.Concurrent.ConcurrentQueue<Exception>();var watch=Stopwatch.StartNew();
        int concurrency=Math.Min(4,Math.Max(1,Environment.ProcessorCount));log("C# 内蔵 / "+folders.Length+" フォルダ / 最大 "+concurrency+" 並列");
        Parallel.ForEach(folders,new ParallelOptions{MaxDegreeOfParallelism=concurrency},(folder,loop)=>{
            if(stop()){loop.Stop();return;}
            try{RunFolder(folder,envChoice,log);}catch(Exception ex){errors.Enqueue(new IOException(folder+": "+ex.Message,ex));log("失敗: "+folder+" / "+ex.Message);}
            lock(errors){done++;if(progress!=null)progress(done,folders.Length);}
        });
        log("初期設定実行時間: "+watch.Elapsed.TotalSeconds.ToString("F2",CultureInfo.InvariantCulture)+" 秒");
        if(!errors.IsEmpty)throw new AggregateException(errors);
        return done;
    }
}
