using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

internal static class JobPaths {
    static string Normalize(string p){return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,StringBuilder path,uint size,uint flags);
    internal static string Resolve(string value){
        // Resolve alias paths for job locks and deletion through a navigated
        // junction. Resolve the closest existing ancestor of pending outputs.
        string full=Path.GetFullPath(value),p=full;
        string suffix="";
        try{
            while(!File.Exists(p)&&!Directory.Exists(p)){
                string parent=Path.GetDirectoryName(p);
                if(String.IsNullOrEmpty(parent)||parent==p)return full;
                suffix=Path.Combine(Path.GetFileName(p),suffix);p=parent;
            }
            using(var handle=CreateFile(p,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                if(handle.IsInvalid)return full;
                var buffer=new StringBuilder(32768);
                uint count=GetFinalPathNameByHandle(handle,buffer,(uint)buffer.Capacity,0);
                if(count==0||count>=buffer.Capacity)return full;
                string result=buffer.ToString();
                if(result.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))result=@"\\"+result.Substring(8);
                else if(result.StartsWith(@"\\?\",StringComparison.OrdinalIgnoreCase))result=result.Substring(4);
                return suffix.Length==0?result:Path.Combine(result,suffix);
            }
        }catch{return full;}
    }
    static bool SameTree(string a,string b){
        return String.Equals(a,b,StringComparison.OrdinalIgnoreCase)
            ||a.StartsWith(b+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
            ||b.StartsWith(a+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    internal static bool Overlap(string a,string b){
        if(String.IsNullOrWhiteSpace(a)||String.IsNullOrWhiteSpace(b))return false;
        if(SameTree(Normalize(a),Normalize(b)))return true;
        return SameTree(Normalize(Resolve(a)),Normalize(Resolve(b)));
    }
}
internal static class PresetTargets {
    internal static bool IsAviProject(Preset p){
        return !p.Cinema&&!p.Bmax&&!p.NormalizeAudio&&!p.NativeInitial&&!p.NativeExpert&&(p.Name??"").StartsWith("AviUtl2 プロジェクト生成",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool IsProjectImage(string f){
        return !Directory.Exists(f)&&new[]{".png",".jpg",".jpeg"}.Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase);
    }
    internal static bool HasProjectImages(Preset p,string[] inputs){return IsAviProject(p)&&inputs.Any(IsProjectImage);}
    internal static bool ValidProjectInputs(Preset p,string[] inputs){
        if(!HasProjectImages(p,inputs))return true;
        int images=inputs.Count(IsProjectImage);
        return images==inputs.Length||(images==1&&inputs.Where(x=>!IsProjectImage(x)).All(x=>!Directory.Exists(x)&&Path.GetExtension(x).Equals(".mp3",StringComparison.OrdinalIgnoreCase)));
    }
    internal static bool Matches(Preset p,string f){
        // The existing project BAT accepts PNG/JPEG as theme-registration
        // inputs. Do not change other presets or their saved extensions.
        if(IsAviProject(p)&&IsProjectImage(f))return true;
        var ex=(p.Extensions??"*").Split(new[]{',',';',' '},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.ToLowerInvariant()).ToArray();
        if(ex.Length==0||ex.Contains("*")||ex.Contains("*.*"))return true;
        if(Directory.Exists(f))return ex.Contains("folder");
        string ext=Path.GetExtension(f).ToLowerInvariant();
        return ex.Any(x=>x==ext||"."+x==ext||x=="*"+ext);
    }
    internal static Preset[] Visible(IEnumerable<Preset> presets,string[] inputs){
        return presets.Where(p=>(!p.Cinema||inputs.Length==1)&&inputs.All(x=>Matches(p,x))&&ValidProjectInputs(p,inputs)).ToArray();
    }
}
internal static class JobScheduling {
    internal static string ConflictReason(LauncherJob a,LauncherJob b){
        if(a.Preset.Bmax&&b.Preset.Bmax){
            // The agent already serializes songs globally. Serialize only the
            // publication of queue jobs so a later job cannot overtake a copy.
            return a.SourcesStaged||b.SourcesStaged?null:"BMAX音源転送待ち";
        }
        if(a.Preset.Bmax||b.Preset.Bmax){
            var remote=a.Preset.Bmax?a:b;
            var local=a.Preset.Bmax?b:a;
            // A staged BMAX song never reads the original MP3 again.
            // Keep the actual shared job folder protected from local BATs.
            if(!String.IsNullOrWhiteSpace(remote.QueueFolder)&&local.Inputs.Any(f=>JobPaths.Overlap(f,remote.QueueFolder)))
                return "BMAX共有ジョブフォルダ重複";
            if(remote.SourcesStaged)return null;
            foreach(var song in remote.Inputs)foreach(var target in local.Inputs){
                if(!JobPaths.Overlap(song,target))continue;
                // The supplied Expert BAT enumerates map directories, not
                // loose MP3s directly in a non-map parent folder.
                bool expert=local.Preset.NativeExpert||String.Equals(Path.GetFileName(local.Preset.Bat),"2. Expert 生成・方向修正・採点・ライティング.bat",StringComparison.OrdinalIgnoreCase);
                bool looseAudio=expert&&Directory.Exists(target)&&!File.Exists(Path.Combine(target,"Info.dat"))&&
                    String.Equals(Path.GetDirectoryName(Path.GetFullPath(song)),Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),StringComparison.OrdinalIgnoreCase);
                if(!looseAudio)return "音源転送前の対象重複: "+song;
            }
            return null;
        }
        if(a.Preset.NativeExpert&&b.Preset.NativeExpert)return "BAS2共有学習データ";
        if(JobPaths.Overlap(a.Preset.Bat,b.Preset.Bat))return "同一BAT";
        foreach(var f in a.Inputs)foreach(var g in b.Inputs)if(JobPaths.Overlap(f,g))return "対象重複: "+f;
        return null;
    }
    internal static bool Conflicts(LauncherJob a,LauncherJob b){return ConflictReason(a,b)!=null;}
    internal static string WaitingReason(LauncherJob job,IList<LauncherJob> waiting,IList<LauncherJob> running){
        foreach(var prior in running.Concat(waiting.TakeWhile(x=>x!=job).Where(x=>!x.Stop))){
            string reason=ConflictReason(job,prior);
            if(reason!=null)return "#"+prior.Id+" "+prior.Preset.Name+" / "+reason;
        }
        return null;
    }
    // ID3-only edits are not destructive folder operations. Protect actual
    // live inputs, but not unrelated files sharing a name stem or work directory.
    internal static bool MapStatusConflicts(LauncherJob job,string path){
        if(job.Preset.Bmax){
            if(!String.IsNullOrWhiteSpace(job.QueueFolder)&&JobPaths.Overlap(job.QueueFolder,path))return true;
            if(job.SourcesStaged)return false;
        }
        return job.Inputs.Any(input=>JobPaths.Overlap(input,path));
    }
    // Independent work may pass blocked work, but conflicting requests stay FIFO.
    internal static LauncherJob NextReady(IList<LauncherJob> waiting,IList<LauncherJob> running){
        for(int i=0;i<waiting.Count;i++){
            var j=waiting[i];
            if(j.Stop||running.Any(r=>Conflicts(j,r)))continue;
            if(waiting.Take(i).Any(r=>!r.Stop&&Conflicts(j,r)))continue;
            return j;
        }
        return null;
    }
}
internal sealed class LauncherJob {
    internal int Id;
    internal Preset Preset;
    internal string[] Inputs;
    internal volatile bool Stop,Running,Waiting,SourcesStaged;
    internal string WorkingDirectory,BmaxQueue;
    internal volatile string Status;
    internal volatile string QueueFolder;
    internal ConsolePanel Console;
    public override string ToString(){return "#"+Id+"  "+Preset.Name+"  |  "+Status;}
}
internal sealed class JobWindow:Form {
    readonly List<LauncherJob> jobs;
    readonly Action changed;
    readonly ListBox list=new ListBox();
    readonly TextBox detail=new TextBox();
    readonly Button openConsole=new Button{Text="操作パネル",AutoSize=true};
    readonly Button stop=new Button{Text="未開始分を停止",AutoSize=true};
    readonly Button folder=new Button{Text="キューを開く",AutoSize=true};
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=500};
    internal JobWindow(List<LauncherJob> source,Action onChanged){
        jobs=source;changed=onChanged;Text="BAT Launcher - ジョブ一覧";Size=new Size(670,430);MinimumSize=new Size(390,300);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(8)};
        body.RowStyles.Add(new RowStyle(SizeType.Percent,55));body.RowStyles.Add(new RowStyle(SizeType.Percent,45));body.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        list.Dock=DockStyle.Fill;list.HorizontalScrollbar=true;body.Controls.Add(list,0,0);
        detail.Dock=DockStyle.Fill;detail.Multiline=true;detail.ReadOnly=true;detail.ScrollBars=ScrollBars.Both;detail.WordWrap=false;body.Controls.Add(detail,0,1);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};bar.Controls.Add(openConsole);bar.Controls.Add(stop);bar.Controls.Add(folder);body.Controls.Add(bar,0,2);Controls.Add(body);
        list.SelectedIndexChanged+=delegate{UpdateDetails();};
        openConsole.Click+=delegate{var j=Selected();if(j!=null&&j.Console!=null&&!j.Console.IsDisposed){j.Console.Show();j.Console.WindowState=FormWindowState.Normal;j.Console.Activate();}};
        stop.Click+=delegate{var j=Selected();if(j!=null&&(j.Waiting||j.Running)&&!j.Stop){j.Stop=true; j.Status="停止要求（未開始分）";changed();RefreshRows();}};
        folder.Click+=delegate{var j=Selected();if(j!=null&&!String.IsNullOrEmpty(j.QueueFolder))try{System.Diagnostics.Process.Start("explorer.exe","\""+j.QueueFolder+"\"");}catch(Exception ex){MessageBox.Show(ex.Message);}};
        timer.Tick+=delegate{RefreshRows();};timer.Start();FormClosed+=delegate{timer.Dispose();};RefreshRows();
    }
    LauncherJob Selected(){return list.SelectedIndex>=0&&list.SelectedIndex<jobs.Count?jobs[list.SelectedIndex]:null;}
    void RefreshRows(){
        int i=list.SelectedIndex;var rows=jobs.Select(j=>j.ToString()).ToArray();
        if(!list.Items.Cast<string>().SequenceEqual(rows)){
            list.BeginUpdate();list.Items.Clear();list.Items.AddRange(rows);if(rows.Length>0)list.SelectedIndex=i>=0&&i<rows.Length?i:rows.Length-1;list.EndUpdate();
        }UpdateDetails();
    }
    void UpdateDetails(){
        var j=Selected();string value=j==null?"":j.Status+Environment.NewLine+String.Join(Environment.NewLine,j.Inputs)+(j.QueueFolder==null?"":Environment.NewLine+j.QueueFolder);
        if(detail.Text!=value)detail.Text=value;
        openConsole.Enabled=j!=null&&j.Console!=null&&!j.Console.IsDisposed;
        stop.Enabled=j!=null&&!j.Stop&&(j.Waiting||(j.Running&&(j.Preset.PerFile||j.Preset.Bmax||j.Preset.NormalizeAudio||j.Preset.NativeInitial||j.Preset.NativeExpert)));
        folder.Enabled=j!=null&&!String.IsNullOrEmpty(j.QueueFolder);
    }
}
internal static class BmaxClient {
    static readonly Encoding Utf8=new UTF8Encoding(false);
    internal const int PatternsPerSong=8;
    internal static int PatternCount(int songs){return checked(songs*PatternsPerSong);}
    // One audio copy per song; each distinct attempt has its own claim/result/ZIP.
    internal static List<string> StageItems(LauncherJob job,string path){
        var items=new List<string>();
        string sources=Path.Combine(path,"sources");
        Directory.CreateDirectory(sources);
        for(int i=0;i<job.Inputs.Length;i++){
            if(job.Stop)return null;
            job.Status="音源転送 "+(i+1)+" / "+job.Inputs.Length;
            string song=Path.Combine(sources,(i+1).ToString("D6"));
            Directory.CreateDirectory(song);
            File.Copy(job.Inputs[i],Path.Combine(song,Path.GetFileName(job.Inputs[i])));
            for(int n=0;n<PatternsPerSong;n++){
                string item=Path.Combine(path,(items.Count+1).ToString("D6"));
                Directory.CreateDirectory(item);
                items.Add(item);
            }
        }
        if(job.Stop)return null;
        string ready=Path.Combine(path,"ready");
        string temp=Path.Combine(path,"ready.tmp");
        File.WriteAllText(temp,"BATLauncher/2",Utf8);
        File.Move(temp,ready);
        return items;
    }
    internal static Task<string> Run(LauncherJob job,string queue,Action<string> log,Action staged){
        return Task.Run<string>(delegate{
            // Only publish the job after all files have been copied successfully.
            if(!Directory.Exists(queue))throw new IOException("共有キューが見つかりません。BMAX Agentと同じ共有パスを設定してください。");
            string name="job-"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff")+"-"+Guid.NewGuid().ToString("N");
            string path=Path.Combine(queue,name);
            Directory.CreateDirectory(path);job.QueueFolder=path;
            List<string> items;
            try{
                items=StageItems(job,path);
                if(items==null){Directory.Delete(path,true);job.QueueFolder=null;return "送信前に停止";}
                // All eight workers use the staged audio, not the original.
                job.SourcesStaged=true;
            }catch{if(!File.Exists(Path.Combine(path,"ready")))try{Directory.Delete(path,true);}catch{}throw;}
            log("BMAXへ送信: "+job.Inputs.Length+"曲 / "+items.Count+"パターン（曲ごとに8画面）: "+name);
            // The queue's ready marker is published; let another submission
            // start without waiting for the eight browser windows to finish.
            if(staged!=null)staged();
            bool cancelSent=false;string last="";
            var reported=new HashSet<string>();
            DateTime lastContact=DateTime.UtcNow;
            while(true){
                try{
                    if(!Directory.Exists(path))throw new IOException("キューフォルダが見つかりません");
                    if(job.Stop&&!cancelSent){File.WriteAllText(Path.Combine(path,"cancel"),"stop pending",Utf8);cancelSent=true;}
                    int done=0,failed=0,canceled=0,running=0;
                    foreach(string item in items){
                        string result=Path.Combine(item,"result.txt");
                        if(File.Exists(result)){
                            string value=File.ReadAllText(result,Utf8);
                            if(value.StartsWith("OK"))done++;else if(value.StartsWith("CANCELED"))canceled++;else failed++;
                            if(reported.Add(item))log(Path.GetFileName(item)+": "+value.Replace("\r","").Replace("\n"," / "));
                        }else if(Directory.Exists(Path.Combine(item,"claim")))running++;
                    }
                    DateTime heartbeat=File.GetLastWriteTimeUtc(Path.Combine(queue,"agent-heartbeat.txt"));
                    string status="完了 "+done+"/"+items.Count+" / 実行 "+running+" / 失敗 "+failed+" / 停止 "+canceled;
                    if(DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(45))status+=" / BMAX未接続（Edge拡張機能を確認）";
                    if(cancelSent)status+=" / 停止要求済";
                    job.Status=status;
                    if(status!=last){log(status);last=status;}
                    lastContact=DateTime.UtcNow;
                    if(done+failed+canceled==items.Count)return "BMAX "+status;
                    if(cancelSent&&DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(45))return "停止要求を保存（BMAX未接続（Edge拡張機能を確認）・既実行分は未確認）: "+path;
                }catch(IOException ex){job.Status="共有再接続待ち: "+ex.Message;}
                catch(UnauthorizedAccessException ex){job.Status="共有へのアクセス不可: "+ex.Message;}
                if(DateTime.UtcNow-lastContact>TimeSpan.FromMinutes(10))return "監視中断（BMAX側の処理は継続する可能性あり）: "+path;
                Thread.Sleep(2000);
            }
        });
    }
}
