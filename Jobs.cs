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
        return p.ArtworkKind==0&&!p.Cinema&&!p.Bmax&&!p.NormalizeAudio&&!p.ConvertWav&&!p.ConvertM4a&&!p.NativeInitial&&!p.NativeExpert&&(p.Name??"").StartsWith("AviUtl2 プロジェクト生成",StringComparison.OrdinalIgnoreCase);
    }
    internal static bool IsProjectImage(string f){
        return !Directory.Exists(f)&&new[]{".png",".jpg",".jpeg"}.Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase);
    }
    internal static bool HasProjectImages(Preset p,string[] inputs){return p.ArtworkKind!=0&&inputs.Any(IsProjectImage);}
    internal static bool ValidProjectInputs(Preset p,string[] inputs){
        if(p.ArtworkKind==0)return !IsAviProject(p)||!inputs.Any(IsProjectImage);
        if(inputs.Length==0)return true;
        if(!HasProjectImages(p,inputs))return false;
        int images=inputs.Count(IsProjectImage);
        return images==inputs.Length||(images==1&&inputs.Where(x=>!IsProjectImage(x)).All(x=>!Directory.Exists(x)&&Path.GetExtension(x).Equals(".mp3",StringComparison.OrdinalIgnoreCase)));
    }
    internal static bool Matches(Preset p,string f){
        // The existing project BAT accepts PNG/JPEG as theme-registration
        // inputs. Do not change other presets or their saved extensions.
        if(p.Bmax)return BmaxClient.IsSource(f);
        if(p.ArtworkKind!=0)return IsProjectImage(f)||(!Directory.Exists(f)&&Path.GetExtension(f).Equals(".mp3",StringComparison.OrdinalIgnoreCase));
        if(IsAviProject(p)&&IsProjectImage(f))return false;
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
            foreach(var song in remote.Inputs)foreach(var target in LockedPaths(local)){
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
        if(a.Preset.ConvertWav&&b.Preset.ConvertWav)return "WAV共有素材";
        if(a.Preset.NativeExpert&&b.Preset.NativeExpert)return "BAS2共有学習データ";
        if(JobPaths.Overlap(a.Preset.Bat,b.Preset.Bat))return "同一BAT";
        foreach(var f in LockedPaths(a))foreach(var g in LockedPaths(b))if(JobPaths.Overlap(f,g))return "対象重複: "+f;
        return null;
    }
    internal static IEnumerable<string> LockedPaths(LauncherJob job){
        return job.Preset.ConvertM4a?job.Inputs.Concat(job.Inputs.Select(x=>Path.ChangeExtension(x,".mp3"))):job.Inputs;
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
        return LockedPaths(job).Any(input=>JobPaths.Overlap(input,path));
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
internal enum WorkPhase { Idle, Working, Waiting, Attention, Complete, Error, Stopped }
internal sealed class WorkProgress {
    internal readonly int Done, Total;
    internal readonly WorkPhase Phase;
    internal readonly string Label;
    internal WorkProgress(WorkPhase phase,int done=0,int total=0,string label=""){
        Phase=phase;Total=Math.Max(0,total);Done=Math.Max(0,Math.Min(done,Total));Label=label;
    }
    internal bool Animated {get{return Phase==WorkPhase.Working&&Total==0;}}
    internal static WorkProgress ForPreset(Preset preset,IEnumerable<LauncherJob> history){
        var jobs=history.Where(j=>j.OwnerPreset==preset).ToArray();
        var running=jobs.Where(j=>j.Running).ToArray();
        var waiting=jobs.Where(j=>j.Waiting).ToArray();
        if(running.Length==0){
            if(waiting.Length>0)return new WorkProgress(WorkPhase.Waiting,0,0,"順番待ち "+waiting.Length+"件");
            return jobs.Length>0?jobs.Last().Progress:new WorkProgress(WorkPhase.Idle);
        }
        var states=running.Select(j=>j.Progress).ToArray();
        bool unknown=states.Any(x=>x.Total==0);
        int done=unknown?0:states.Sum(x=>x.Done),total=unknown?0:states.Sum(x=>x.Total);
        var phase=states.Any(x=>x.Phase==WorkPhase.Error)?WorkPhase.Error:
            states.Any(x=>x.Phase==WorkPhase.Attention)?WorkPhase.Attention:
            states.All(x=>x.Phase==WorkPhase.Waiting)?WorkPhase.Waiting:WorkPhase.Working;
        string label=running.Length==1?states[0].Label:"実行 "+running.Length+"件";
        if(total>0)label=(String.IsNullOrEmpty(label)?"":label+"  ")+done+"/"+total;
        if(waiting.Length>0)label+="  待ち "+waiting.Length;
        if(String.IsNullOrWhiteSpace(label))label="処理中";
        return new WorkProgress(phase,done,total,label);
    }
}
internal sealed class OperationButton:SkinButton {
    WorkProgress progress=new WorkProgress(WorkPhase.Idle);
    int animation;
    internal void Display(WorkProgress value,int tick){
        var pad=value.Phase==WorkPhase.Idle?new Padding(5,0,5,0):new Padding(5,0,5,LauncherSkin.Height(19));
        if(progress.Phase==value.Phase&&progress.Done==value.Done&&progress.Total==value.Total&&progress.Label==value.Label&&!value.Animated&&Padding==pad)return;
        progress=value;animation=tick;
        if(Padding!=pad)Padding=pad;
        AccessibleDescription=value.Label;Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        if(progress.Phase==WorkPhase.Idle)return;
        Color color=progress.Phase==WorkPhase.Complete?Color.FromArgb(54,213,139):
            progress.Phase==WorkPhase.Error?Color.FromArgb(255,112,112):
            progress.Phase==WorkPhase.Working?Color.FromArgb(50,200,255):Color.FromArgb(245,198,76);
        int inset=LauncherSkin.Current.Material=="Classic"?1:Math.Max(3,LauncherSkin.Current.Radius/2);
        int w=Math.Max(0,ClientSize.Width-2*inset),h=ClientSize.Height;
        if(w==0||h<10)return;
        using(var background=new SolidBrush(Color.FromArgb(16,24,33)))e.Graphics.FillRectangle(background,inset,h-6,w,5);
        int fill=progress.Total>0?(int)((long)w*progress.Done/progress.Total):0;
        if(progress.Phase==WorkPhase.Complete)fill=w;
        using(var brush=new SolidBrush(color)){
            if(progress.Animated){int length=Math.Max(8,w/4),x=(animation*12)%(w+length)-length;int left=Math.Max(x,0),right=Math.Min(x+length,w);if(right>left)e.Graphics.FillRectangle(brush,inset+left,h-6,right-left,5);}
            else if(fill>0)e.Graphics.FillRectangle(brush,inset,h-6,fill,5);
            else if(progress.Phase!=WorkPhase.Working)e.Graphics.FillRectangle(brush,inset,h-6,Math.Min(8,w),5);
        }
        using(var f=new Font(Font.FontFamily,Math.Max(7f,Font.Size-2f))){
            TextRenderer.DrawText(e.Graphics,progress.Label,f,new Rectangle(5,h-LauncherSkin.Height(22),Math.Max(0,w-9),LauncherSkin.Height(15)),LauncherSkin.Era(LauncherSkin.Current.Material)==null?color:LauncherSkin.StatusInk(color,BackColor),TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
}
internal sealed class LauncherJob {
    internal int Id;
    internal Preset Preset,OwnerPreset;
    internal volatile WorkProgress Progress=new WorkProgress(WorkPhase.Waiting);
    internal string[] Inputs;
    internal volatile bool Stop,Running,Waiting,SourcesStaged;
    internal string WorkingDirectory,BmaxQueue;
    internal volatile string Status;
    readonly object errorSync=new object();
    readonly List<string> errors=new List<string>();
    internal string ErrorDetail {get{lock(errorSync)return String.Join(Environment.NewLine,errors.ToArray());}}
    internal string ErrorPreview {get{lock(errorSync)return errors.FirstOrDefault(x=>x.Contains(" / 対処:"))??(errors.Count==0?"":errors[0]);}}
    static string ErrorField(string message,string name){
        int i=message.IndexOf(name+": ",StringComparison.Ordinal);if(i<0)return "";
        i+=name.Length+2;int end=message.IndexOf(" / ",i,StringComparison.Ordinal);return end<0?message.Substring(i):message.Substring(i,end-i);
    }
    internal string ErrorCardReason {get{
        string raw=ErrorPreview,stage=ErrorField(raw,"工程"),reason=ErrorField(raw,"原因");
        return stage.Length==0?raw:stage+(reason.Length==0?"":"： "+reason);
    }}
    internal string ErrorCardAction {get{
        string raw=ErrorPreview,action=ErrorField(raw,"対処");
        if(action.Length>0)return action;
        if(raw.Contains("WinError 6")||raw.Contains("ハンドルが無効"))return "Launcherを再起動。再発時は処理名・エラー詳細を確認";
        if(raw.Contains("ジャケット未取得")||raw.Contains("表紙がありません"))return "対応曲の正しいジャケット素材を確認";
        if(raw.Contains("アクセス拒否")||raw.Contains("Access is denied")||raw.Contains("使用中"))return "対象を開いているアプリと書込権限を確認";
        if(raw.Contains("見つかりません")||raw.Contains("存在しません"))return "詳細にあるファイル・フォルダのパスを確認";
        return "ダブルクリックで詳細を確認・コピー";
    }}
    internal void RecordError(string message){
        if(String.IsNullOrWhiteSpace(message))return;
        message=message.Trim();if(message.Length>4000)message=message.Substring(0,4000);
        lock(errorSync){if(!errors.Contains(message)&&errors.Count<30)errors.Add(message);}
    }
    internal void ObserveLog(string message){
        if(String.IsNullOrEmpty(message))return;
        if(System.Text.RegularExpressions.Regex.IsMatch(message,@"(?i)(^\s*(?:\[ERROR\]|\[エラー\]|ERROR\b|FAIL(?:ED)?\b|stderr:|Traceback|エラー[:：]|変換失敗|失敗[(（:：]|例外[:：]|終了コード|BAS2 終了コード|AI学習済みデータが不足)|\b(?:Exception|Error):)"))
            RecordError(message);
    }
    internal volatile string QueueFolder;
    internal ConsolePanel Console;
    internal System.Diagnostics.Process Process;
    internal bool CanSafeStop {get{return !Stop&&(Waiting||Running&&(Preset.PerFile||Preset.Bmax||Preset.NormalizeAudio||Preset.ConvertM4a||Preset.ConvertWav||Preset.NativeInitial||Preset.NativeExpert));}}
    internal bool CanForceStop {get{try{return !Stop&&Running&&Process!=null&&!Process.HasExited;}catch{return false;}}}
    internal bool CanStop {get{return CanSafeStop||CanForceStop;}}
    public override string ToString(){return "#"+Id+"  "+Preset.Name+"  |  "+Status;}
}
// One owner-drawn row per job, using the same real progress model as Android.
internal sealed class JobCardList:ListBox {
    readonly bool compact;
    int animation;
    bool hasErrorRows;
    readonly ToolTip errorTip=new ToolTip{AutoPopDelay=18000,InitialDelay=350,ReshowDelay=150,ShowAlways=true};
    LauncherJob hovered;
    string hoverMessage="";
    internal Action<LauncherJob> RequestStop;
    internal JobCardList(bool compactRows=false){
        compact=compactRows;Dock=DockStyle.Fill;DrawMode=DrawMode.OwnerDrawFixed;
        IntegralHeight=false;BorderStyle=BorderStyle.None;HorizontalScrollbar=false;
        AccessibleName="ジョブカード一覧";BackColor=LauncherSkin.Palette.Background;
        ForeColor=LauncherSkin.Palette.Text;RefreshSkin();
    }
    protected override void Dispose(bool disposing){if(disposing)errorTip.Dispose();base.Dispose(disposing);}
    protected override void OnMouseMove(MouseEventArgs e){
        base.OnMouseMove(e);int index=IndexFromPoint(e.Location);
        var job=index>=0&&index<Items.Count?Items[index] as LauncherJob:null;
        string msg=job!=null&&PhaseOf(job,job.Progress)==WorkPhase.Error?job.ErrorDetail:"";
        if(job==hovered&&msg==hoverMessage)return;
        hovered=job;hoverMessage=msg;errorTip.SetToolTip(this,msg);
    }
    protected override void OnMouseLeave(EventArgs e){hovered=null;hoverMessage="";errorTip.SetToolTip(this,"");base.OnMouseLeave(e);}
    internal LauncherJob SelectedJob {get{return SelectedItem as LauncherJob;}}
    internal void SelectJob(LauncherJob job){if(job!=null&&Items.Contains(job))SelectedItem=job;}
    internal void RefreshJobs(IList<LauncherJob> jobs,int tick){
        animation=tick;
        bool errors=jobs.Any(j=>PhaseOf(j,j.Progress)==WorkPhase.Error);if(errors!=hasErrorRows){hasErrorRows=errors;AdjustHeight();}
        // Append without rebuilding: selection, focus and scroll survive progress updates.
        if(Items.Count<jobs.Count){
            bool follow=SelectedIndex<0||SelectedIndex==Items.Count-1;
            int top=TopIndex;
            BeginUpdate();
            try{
                for(int n=Items.Count;n<jobs.Count;n++)Items.Add(jobs[n]);
                if(follow)SelectedIndex=Items.Count-1;
                else if(top>=0)TopIndex=top;
            }finally{EndUpdate();}
        }
        if(Visible)Invalidate();
    }
    internal void RefreshSkin(){
        BackColor=LauncherSkin.Palette.Background;ForeColor=LauncherSkin.Palette.Text;
        Font=LauncherSkin.FontFor(LauncherSkin.Current.FontSize,FontStyle.Regular);
        AdjustHeight();Invalidate();
    }
    void AdjustHeight(){
        int target=Math.Max(Font.Height*(hasErrorRows?4:3)+19,LauncherSkin.Height(hasErrorRows?(compact?96:106):(compact?72:88)));
        if(compact&&ClientSize.Height>0)target=Math.Min(target,Math.Max(Font.Height+12,ClientSize.Height));
        if(ItemHeight!=target)ItemHeight=target;
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);AdjustHeight();}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);AdjustHeight();}
    internal static WorkPhase PhaseOf(LauncherJob job,WorkProgress p){
        if(job.Waiting)return job.Stop?WorkPhase.Attention:WorkPhase.Waiting;
        if(job.Running&&job.Stop)return WorkPhase.Attention;
        return p.Phase;
    }
    internal static string PhaseName(LauncherJob job,WorkPhase phase){
        if(job.Stop&&(job.Waiting||job.Running))return "停止要求";
        switch(phase){
            case WorkPhase.Working:return "実行中";
            case WorkPhase.Waiting:return "待機中";
            case WorkPhase.Attention:return "要確認";
            case WorkPhase.Complete:return "完了";
            case WorkPhase.Error:return "エラー";
            case WorkPhase.Stopped:return "停止";
            default:return "待機中";
        }
    }
    internal static int FillWidth(WorkProgress p,WorkPhase phase,int width){
        return phase==WorkPhase.Complete?width:p.Total>0?(int)((long)width*p.Done/p.Total):0;
    }
    static Color PhaseColor(WorkPhase phase){
        switch(phase){
            case WorkPhase.Complete:return Color.FromArgb(54,213,139);
            case WorkPhase.Error:return Color.FromArgb(255,112,112);
            case WorkPhase.Working:return Color.FromArgb(50,200,255);
            case WorkPhase.Attention:return Color.FromArgb(245,198,76);
            case WorkPhase.Stopped:return Color.FromArgb(150,155,166);
            default:return Color.FromArgb(177,155,95);
        }
    }
    Rectangle StopBounds(Rectangle row){
        int width=TextRenderer.MeasureText("停止",Font).Width+12;
        return new Rectangle(row.Right-width-12,row.Top+5,width,Font.Height+4);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        int index=IndexFromPoint(e.Location);
        if(index>=0&&index<Items.Count){
            var job=(LauncherJob)Items[index];
            if(e.Button==MouseButtons.Right)SelectedIndex=index;
            if(e.Button==MouseButtons.Left&&RequestStop!=null&&job.CanStop&&StopBounds(GetItemRectangle(index)).Contains(e.Location)){
                SelectedIndex=index;if(RequestStop!=null)RequestStop(job);return;
            }
        }
        base.OnMouseDown(e);
    }
    protected override void OnDrawItem(DrawItemEventArgs e){
        if(e.Index<0||e.Index>=Items.Count)return;
        var j=(LauncherJob)Items[e.Index];var p=j.Progress;
        var phase=PhaseOf(j,p);string state=PhaseName(j,phase);
        var palette=LauncherSkin.Palette;
        bool selected=(e.State&DrawItemState.Selected)!=0;
        var g=e.Graphics;
        using(var background=new SolidBrush(BackColor))g.FillRectangle(background,e.Bounds);
        var r=new Rectangle(e.Bounds.X+3,e.Bounds.Y+2,Math.Max(1,e.Bounds.Width-6),Math.Max(1,e.Bounds.Height-4));
        Color surface=selected?LauncherSkin.Mix(palette.Panel,palette.Accent,.22f):palette.Panel;
        Color ink=LauncherSkin.Ink(surface,palette.Text);
        Color accent=LauncherSkin.StatusInk(PhaseColor(phase),surface);
        using(var brush=new SolidBrush(surface))g.FillRectangle(brush,r);
        using(var pen=new Pen(selected?LauncherSkin.StatusInk(palette.Accent,surface):palette.Border))g.DrawRectangle(pen,r.X,r.Y,r.Width-1,r.Height-1);
        using(var brush=new SolidBrush(accent))g.FillRectangle(brush,r.X,r.Y+1,3,Math.Max(0,r.Height-2));
        int x=r.X+9,w=Math.Max(0,r.Width-18),y=r.Y+3;
        int line=Font.Height+2;
        const TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
        var bold=LauncherSkin.FontFor(Font.SizeInPoints,FontStyle.Bold);
        if(r.Height<3*line+7&&p.Total>0)state+=" "+p.Done+"/"+p.Total;
        if(j.CanStop&&RequestStop!=null){
            var action=StopBounds(e.Bounds);
            int buttonWidth=action.Width+4;
            if(w>buttonWidth){
                Color stopInk=LauncherSkin.StatusInk(Color.FromArgb(255,112,112),surface);
                using(var pen=new Pen(stopInk))g.DrawRectangle(pen,action.X,action.Y,action.Width-1,action.Height-1);
                TextRenderer.DrawText(g,"停止",Font,action,stopInk,flags|TextFormatFlags.HorizontalCenter);
                w-=buttonWidth;
            }
        }
        int badge=Math.Min(w,TextRenderer.MeasureText(state,bold).Width+4);
        if(w>0){
            TextRenderer.DrawText(g,"#"+j.Id+"  "+j.Preset.Name,bold,new Rectangle(x,y,Math.Max(0,w-badge-5),line),ink,flags);
            TextRenderer.DrawText(g,state,bold,new Rectangle(x+w-badge,y,badge,line),accent,flags|TextFormatFlags.Right);
        }
        w=Math.Max(0,r.Width-18);
        int gaugeHeight=5,barY=r.Bottom-7;
        if(barY>=y+2*line){
            string units=p.Total>0?p.Done+" / "+p.Total:
                phase==WorkPhase.Complete?"完了":phase==WorkPhase.Working?"進捗計測不可":"";
            string msg=String.IsNullOrEmpty(p.Label)?j.Status:p.Label;
            if(phase==WorkPhase.Error){
                string error=j.ErrorCardReason;if(String.IsNullOrEmpty(error))error=j.Status;
                if(String.IsNullOrWhiteSpace(error))error="詳細なし（ジョブの終了状態を確認）";
                int available=barY-y-line-1;
                if(available>=2*line){
                    TextRenderer.DrawText(g,error,Font,new Rectangle(x,y+line,w,line),accent,flags);
                    TextRenderer.DrawText(g,"対処: "+j.ErrorCardAction,Font,new Rectangle(x,y+2*line,w,Math.Max(0,available-line)),ink,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
                }else TextRenderer.DrawText(g,error+" / "+j.ErrorCardAction,Font,new Rectangle(x,y+line,w,Math.Max(0,available)),accent,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            }else{
            if(!String.IsNullOrEmpty(units)&&!(msg??"").Contains(units))msg=(msg??"")+"   "+units;
            TextRenderer.DrawText(g,msg??"",Font,new Rectangle(x,y+line,w,line),ink,flags);
            if(barY>=y+3*line)TextRenderer.DrawText(g,j.Status??"",Font,new Rectangle(x,y+2*line,w,line),LauncherSkin.Ink(surface,palette.Muted),flags);
            }
        }
        if(w>0&&barY>=y+line){
            using(var brush=new SolidBrush(LauncherSkin.Mix(surface,ink,.16f)))g.FillRectangle(brush,x,barY,w,gaugeHeight);
            using(var brush=new SolidBrush(accent)){
                int fill=FillWidth(p,phase,w);
                if(phase==WorkPhase.Working&&p.Total==0){
                    int length=Math.Max(8,w/4),pos=(animation*12)%(w+length)-length;
                    int left=Math.Max(0,pos),right=Math.Min(w,pos+length);
                    if(right>left)g.FillRectangle(brush,x+left,barY,right-left,gaugeHeight);
                }else if(fill>0)g.FillRectangle(brush,x,barY,fill,gaugeHeight);
            }
        }
        if((e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-2,-2),ink,surface);
    }
}
internal sealed class JobWindow:Form {
    readonly List<LauncherJob> jobs;
    readonly Action<LauncherJob> changed;
    readonly JobCardList list=new JobCardList();
    readonly TextBox detail=new TextBox();
    TableLayoutPanel body;
    readonly Button openConsole=new SkinButton{Text="操作パネル",AutoSize=true};
    readonly Button stop=new SkinButton{Text="停止",AutoSize=true};
    readonly Button folder=new SkinButton{Text="キューを開く",AutoSize=true};
    readonly Button copy=new SkinButton{Text="詳細コピー",AutoSize=true};
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=120};
    int tick;
    internal JobWindow(List<LauncherJob> source,Action<LauncherJob> onChanged){
        jobs=source;changed=onChanged;list.RequestStop=onChanged;Text="BAT Launcher - ジョブ一覧";Size=new Size(670,520);MinimumSize=new Size(390,300);
        body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(8)};
        body.RowStyles.Add(new RowStyle(SizeType.Percent,65));body.RowStyles.Add(new RowStyle(SizeType.Percent,35));body.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        body.Controls.Add(list,0,0);
        detail.Dock=DockStyle.Fill;detail.Multiline=true;detail.ReadOnly=true;detail.ScrollBars=ScrollBars.Vertical;detail.WordWrap=true;body.Controls.Add(detail,0,1);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};bar.Controls.Add(openConsole);bar.Controls.Add(stop);bar.Controls.Add(folder);bar.Controls.Add(copy);body.Controls.Add(bar,0,2);Controls.Add(body);
        list.SelectedIndexChanged+=delegate{UpdateDetails();};
        openConsole.Click+=delegate{var j=Selected();if(j!=null&&j.Console!=null&&!j.Console.IsDisposed){j.Console.Show();j.Console.WindowState=FormWindowState.Normal;j.Console.Activate();}};
        stop.Click+=delegate{var j=Selected();if(j!=null&&stop.Enabled){changed(j);RefreshRows();}};
        folder.Click+=delegate{var j=Selected();if(j!=null&&!String.IsNullOrEmpty(j.QueueFolder))try{System.Diagnostics.Process.Start("explorer.exe","\""+j.QueueFolder+"\"");}catch(Exception ex){MessageBox.Show(ex.Message);}};
        copy.Click+=delegate{if(!String.IsNullOrWhiteSpace(detail.Text))try{Clipboard.SetText(detail.Text);}catch(Exception ex){MessageBox.Show(ex.Message);}};
        timer.Tick+=delegate{RefreshRows();};timer.Start();FormClosed+=delegate{timer.Dispose();};RefreshRows();RefreshSkin();
    }
    internal void RefreshSkin(){
        var palette=LauncherSkin.Palette;
        BackColor=palette.Background;ForeColor=palette.Text;
        Font=LauncherSkin.FontFor(LauncherSkin.Current.FontSize,FontStyle.Regular);
        detail.BackColor=palette.Panel;detail.ForeColor=LauncherSkin.Ink(palette.Panel,palette.Text);
        foreach(var button in new[]{openConsole,stop,folder,copy}){
            button.BackColor=palette.Panel;button.ForeColor=LauncherSkin.Ink(palette.Panel,palette.Text);
            button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderColor=palette.Border;
        }
        body.RowStyles[2].Height=LauncherSkin.Height(44);
        list.RefreshSkin();
    }
    internal void SelectJob(LauncherJob job){RefreshRows();list.SelectJob(job);}
    LauncherJob Selected(){return list.SelectedJob;}
    void RefreshRows(){
        tick=(tick+1)%100000;list.RefreshJobs(jobs,tick);UpdateDetails();
    }
    void UpdateDetails(){
        var j=Selected();string value=j==null?"":j.Status+Environment.NewLine+(String.IsNullOrEmpty(j.ErrorDetail)?"":j.ErrorDetail+Environment.NewLine)+String.Join(Environment.NewLine,j.Inputs)+(j.QueueFolder==null?"":Environment.NewLine+j.QueueFolder);
        if(detail.Text!=value)detail.Text=value;
        openConsole.Enabled=j!=null&&j.Console!=null&&!j.Console.IsDisposed;
        stop.Enabled=j!=null&&j.CanStop;
        folder.Enabled=j!=null&&!String.IsNullOrEmpty(j.QueueFolder);copy.Enabled=j!=null;
    }
}
internal static class BmaxClient {
    static readonly Encoding Utf8=new UTF8Encoding(false);
    internal const int PatternsPerSong=8;
    internal static bool IsSource(string path){return !Directory.Exists(path)&&new[]{".mp3",".m4a",".wav"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);}
    internal static int PatternCount(int songs){return checked(songs*PatternsPerSong);}
    // One audio copy per song; each distinct attempt has its own claim/result/ZIP.
    internal static List<string> StageItems(LauncherJob job,string path){
        var items=new List<string>();
        string sources=Path.Combine(path,"sources");
        Directory.CreateDirectory(sources);
        for(int i=0;i<job.Inputs.Length;i++){
            if(job.Stop)return null;
            job.Status="音源転送 "+(i+1)+" / "+job.Inputs.Length;
            job.Progress=new WorkProgress(WorkPhase.Working,0,0,job.Status);
            string song=Path.Combine(sources,(i+1).ToString("D6"));
            Directory.CreateDirectory(song);
            string input=job.Inputs[i];if(!IsSource(input)||!File.Exists(input))throw new IOException("MP3/M4A/WAV音源を指定してください。");
            string output=Path.Combine(song,Path.GetFileNameWithoutExtension(input)+".mp3");
            if(Path.GetExtension(input).Equals(".mp3",StringComparison.OrdinalIgnoreCase))File.Copy(input,output);
            else AudioNormalizer.RunTool(AudioNormalizer.FindTool("ffmpeg"),new[]{"-hide_banner","-loglevel","error","-nostdin","-n","-i",input,"-map","0:a:0","-vn","-c:a","libmp3lame","-b:a","320k","-ar","44100","-ac","2",output},CancellationToken.None);
            if(!File.Exists(output)||new FileInfo(output).Length==0)throw new IOException("BMAX送信用音源を生成できませんでした。");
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
                    int done=0,failed=0,canceled=0,running=0;bool retry=false;
                    foreach(string item in items){
                        string result=Path.Combine(item,"result.txt");
                        if(File.Exists(result)){
                            string value=File.ReadAllText(result,Utf8);
                            if(value.StartsWith("OK"))done++;else if(value.StartsWith("CANCELED"))canceled++;else{failed++;job.RecordError(Path.GetFileName(item)+": "+value.Trim());}
                            if(reported.Add(item))log(Path.GetFileName(item)+": "+value.Replace("\r","").Replace("\n"," / "));
                        }else if(Directory.Exists(Path.Combine(item,"claim"))){
                            running++;
                            try{string info=Path.Combine(item,"status.txt");if(File.Exists(info)){string msg=File.ReadAllText(info,Utf8);retry|=msg.Contains("再試行")||msg.Contains("再開");}}catch(IOException){}catch(UnauthorizedAccessException){}
                        }
                    }
                    DateTime heartbeat=File.GetLastWriteTimeUtc(Path.Combine(queue,"agent-heartbeat.txt"));
                    string status="完了 "+done+"/"+items.Count+" / 実行 "+running+" / 失敗 "+failed+" / 停止 "+canceled;
                    if(DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(45))status+=" / BMAX未接続（Edge拡張機能を確認）";
                    if(cancelSent)status+=" / 停止要求済";
                    string edgeStatus="";
                    try{string stateFile=Path.Combine(queue,"edge-status.txt");if(File.Exists(stateFile)&&DateTime.UtcNow-File.GetLastWriteTimeUtc(stateFile)<TimeSpan.FromSeconds(45)){string info=File.ReadAllText(stateFile,Utf8);if(info.StartsWith("既存BeatSage")||info.StartsWith("要確認:"))edgeStatus=info;}}catch(IOException){}catch(UnauthorizedAccessException){}
                    if(edgeStatus.Length>0)status+=" / "+edgeStatus;
                    job.Status=status;
                    bool disconnected=DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(45);
                    var phase=disconnected||cancelSent||edgeStatus.StartsWith("要確認:")?WorkPhase.Attention:failed>0?WorkPhase.Error:retry?WorkPhase.Attention:(edgeStatus.Length>0||running==0&&done+failed+canceled<items.Count)?WorkPhase.Waiting:WorkPhase.Working;
                    job.Progress=new WorkProgress(phase,done,items.Count,disconnected?"BMAX未接続":cancelSent?"停止要求":failed>0?"失敗 "+failed:edgeStatus.Length>0?edgeStatus:retry?"再試行中":running==0?"処理待ち":"生成中");
                    if(status!=last){log(status);last=status;}
                    lastContact=DateTime.UtcNow;
                    if(done+failed+canceled==items.Count){
                        job.Progress=new WorkProgress(failed>0?WorkPhase.Error:canceled>0?WorkPhase.Stopped:WorkPhase.Complete,done,items.Count,failed>0?"失敗 "+failed:canceled>0?"停止 "+canceled:"完了");
                        return "BMAX "+status;
                    }
                    if(cancelSent&&DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(45))return "停止要求を保存（BMAX未接続（Edge拡張機能を確認）・既実行分は未確認）: "+path;
                }catch(IOException ex){job.Status="共有再接続待ち: "+ex.Message;job.Progress=new WorkProgress(WorkPhase.Attention,job.Progress.Done,job.Progress.Total,"共有再接続待ち");}
                catch(UnauthorizedAccessException ex){job.Status="共有へのアクセス不可: "+ex.Message;job.Progress=new WorkProgress(WorkPhase.Attention,job.Progress.Done,job.Progress.Total,"共有アクセス不可");}
                if(DateTime.UtcNow-lastContact>TimeSpan.FromMinutes(10))return "監視中断（BMAX側の処理は継続する可能性あり）: "+path;
                Thread.Sleep(2000);
            }
        });
    }
}


internal sealed class LocalBatLease:IDisposable {
    readonly string path;
    readonly byte[] payload;
    readonly bool created;
    LocalBatLease(string path,byte[] payload,bool created){this.path=path;this.payload=payload;this.created=created;}
    internal static bool Supported(Preset p){
        return !p.Bmax&&!p.NativeInitial&&!p.NormalizeAudio&&!p.ConvertWav&&!p.ConvertM4a&&!p.Cinema&&p.ArtworkKind==0;
    }
    internal static bool HasCopy(Preset p){return !String.IsNullOrEmpty(p.BatPayload)&&String.Equals(p.Bat,p.BatPayloadPath,StringComparison.OrdinalIgnoreCase);}
    internal static bool Available(Preset p){return File.Exists(p.Bat)||HasCopy(p);}
    internal static bool Capture(Preset p){
        if(!Supported(p)||!File.Exists(p.Bat))return false;
        if(!new[]{".bat",".cmd"}.Contains(Path.GetExtension(p.Bat),StringComparer.OrdinalIgnoreCase))return false;
        var fi=new FileInfo(p.Bat);if(fi.Length>16*1024*1024)throw new IOException("BATが16MBを超えるため内蔵できません: "+p.Name);
        string value=Convert.ToBase64String(File.ReadAllBytes(p.Bat));
        if(HasCopy(p)&&p.BatPayload==value)return false;
        p.BatPayload=value;p.BatPayloadPath=p.Bat;return true;
    }
    internal static void UseSource(Preset destination,Preset source){
        destination.Bat=source.Bat;destination.BatPayload=source.BatPayload;destination.BatPayloadPath=source.BatPayloadPath;
    }
    internal static LocalBatLease Acquire(Preset p){
        if(p.ConvertWav||!HasCopy(p))return new LocalBatLease(null,null,false);
        byte[] bytes=Convert.FromBase64String(p.BatPayload);
        string path=Path.GetFullPath(p.Bat);
        if(File.Exists(path)){
            if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new IOException("登録後にBATが更新されました。PC側の設定から再取り込みしてください: "+p.Name);
            return new LocalBatLease(path,bytes,false);
        }
        // Exact original location and filename preserve %~dp0, %~nx0 and self-reading hybrids.
        if(!Directory.Exists(Path.GetDirectoryName(path)))throw new IOException("元のBATフォルダがありません: "+Path.GetDirectoryName(path));
        bool made=false;
        try{using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){made=true;f.Write(bytes,0,bytes.Length);}}
        catch{if(made)try{File.Delete(path);}catch{}throw;}
        return new LocalBatLease(path,bytes,true);
    }
    public void Dispose(){
        if(!created)return;
        // Do not delete a file modified by the BAT or any other process.
        try{if(File.Exists(path)&&File.ReadAllBytes(path).SequenceEqual(payload))File.Delete(path);}catch{}
    }
}

// Only the recognized Python-based wrappers can bypass cmd.exe. Arbitrary
// user BATs keep their existing semantics and are labelled local snapshots.
internal sealed class DirectPythonBatch:IDisposable {
    internal const string UploadCode="import os,sys,importlib.util,pathlib; p=pathlib.Path('upload_youtube.py').resolve(); s=importlib.util.spec_from_file_location('yt_upload',p); m=importlib.util.module_from_spec(s); s.loader.exec_module(m); a=os.environ['YT_UPLOAD_ACCOUNT']; m.TOKEN_PATH=m.BASE_DIR/('token.json' if a=='A' else 'token_'+a+'.json'); m.PLAYLIST_RULES_PATH=m.BASE_DIR/('playlist_rules.json' if a=='A' else 'playlist_rules_'+a+'.json'); sys.exit(m.main())";
    internal System.Diagnostics.ProcessStartInfo Start;
    string temp;
    internal static bool ManagedPayload(string raw){
        if(String.IsNullOrEmpty(raw))return false;
        raw=raw.TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n');
        var lines=raw.Split('\n');
        if(lines.Length<3||!lines[0].Trim().Equals("@echo off",StringComparison.OrdinalIgnoreCase)||lines[1].Trim()!="rem = r\"\"\"")return false;
        int end=raw.IndexOf("\nrem \"\"\"",StringComparison.Ordinal);
        if(end<0)return false;
        string code=raw.Substring(end);
        return new[]{"def profile(path):","def project_profile(","def project_bytes(","def convert(","def update_tag(old, fields, source, output, item=None):","def verify_id3(tag, fields, picture):","def trailing_tags(tag, fields, picture):","def main("}.All(x=>code.Contains(x));
    }
    internal static bool IsManagedWav(Preset p){
        return !p.Bmax&&!p.ConvertWav&&!p.ConvertM4a&&!p.NormalizeAudio&&!p.Cinema&&p.ArtworkKind==0&&!p.NativeInitial&&!p.NativeExpert&&
            (String.Equals(p.Name,"WAV → MP3変換",StringComparison.OrdinalIgnoreCase)||(Path.GetFileNameWithoutExtension(p.Bat)??"").StartsWith("MP3化",StringComparison.OrdinalIgnoreCase));
    }
    internal static string ReadSource(Preset p){
        byte[] bytes;
        if(LocalBatLease.HasCopy(p))bytes=Convert.FromBase64String(p.BatPayload);
        else if(File.Exists(p.Bat)&&new FileInfo(p.Bat).Length<=16*1024*1024)bytes=File.ReadAllBytes(p.Bat);
        else return "";
        if(bytes.Length>=2&&bytes[0]==255&&bytes[1]==254)return Encoding.Unicode.GetString(bytes).TrimStart('\uFEFF');
        if(bytes.Length>=2&&bytes[0]==254&&bytes[1]==255)return Encoding.BigEndianUnicode.GetString(bytes).TrimStart('\uFEFF');
        try{return new UTF8Encoding(false,true).GetString(bytes);}
        catch(DecoderFallbackException){return Encoding.GetEncoding(932,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(bytes);}
    }
    internal static string Kind(string raw){
        if(String.IsNullOrEmpty(raw))return "";
        raw=raw.TrimStart('\uFEFF').Replace("\r\n","\n");
        // Recognize the managed Python hybrid across bootstrap syntax revisions.
        // Only bypass the known py/python launcher, never a custom shell workflow.
        if(raw.StartsWith("@echo off\nrem = r\"\"\"\n",StringComparison.OrdinalIgnoreCase)
           &&raw.Contains("def project_profile(")&&raw.Contains("def project_bytes(")
           &&(raw.Contains("def run_logged(")||(raw.Contains("def profile(")&&raw.Contains("def convert(")&&raw.Contains("def update_tag(")&&raw.Contains("def verify_id3(")&&raw.Contains("def trailing_tags(")))){
            int end=raw.IndexOf("\nrem \"\"\"",StringComparison.Ordinal);
            if(end>0){
                var header=raw.Substring(0,end).Split('\n').Select(x=>x.Trim()).ToArray();
                bool py=header.Any(x=>System.Text.RegularExpressions.Regex.IsMatch(x,@"^py(?:\.exe)?\s+-3\s+-u\s+-x\s+""%~f0""\s+%\*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                bool python=header.Any(x=>System.Text.RegularExpressions.Regex.IsMatch(x,@"^python(?:\.exe)?\s+-u\s+-x\s+""%~f0""\s+%\*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if(py&&python&&header.Where(x=>x.StartsWith("set ",StringComparison.OrdinalIgnoreCase))
                    .All(x=>new[]{"set \"ERRORLEVEL=\"","set \"MP3_START_LOG=%~dp0MP3_start.log\"","set \"MP3_RC=%errorlevel%\""}.Contains(x,StringComparer.OrdinalIgnoreCase)))return "mp3";
            }
        }
        // Match the exact known three-account upload wrapper; no general BAT interpreter.
        string[] lines=raw.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0&&!x.StartsWith("REM ",StringComparison.OrdinalIgnoreCase)).ToArray();
        var account=lines.Select(x=>System.Text.RegularExpressions.Regex.Match(x,@"^set ""YT_UPLOAD_ACCOUNT=([ABC])""?$")).FirstOrDefault(x=>x.Success);
        if(account==null)return "";
        string a=account.Groups[1].Value;
        string[] expected={
            "@echo off","setlocal","cd /d \"%~dp0\"",account.Value,"if \"%~1\"==\"\" (","echo Drag one or more video files onto this BAT.","pause","exit /b 1",")",
            "where py >nul 2>nul","if not errorlevel 1 (","set \"PYTHON_CMD=py -3\"","goto run",")","where python >nul 2>nul","if not errorlevel 1 (","set \"PYTHON_CMD=python\"","goto run",")",
            "echo Python was not found.","pause","exit /b 1",":run","echo ==========================================","echo YouTube Upload - Account "+a,"echo ==========================================",
            "%PYTHON_CMD% -c \""+UploadCode+"\" %*","set \"UPLOAD_RC=%ERRORLEVEL%\"","echo.","if \"%UPLOAD_RC%\"==\"0\" (","echo Upload complete - Account "+a,") else (","echo Upload finished with errors.","echo Exit code: %UPLOAD_RC%",")","pause","exit /b %UPLOAD_RC%"};
        return lines.SequenceEqual(expected)?"youtube:"+a:"";
    }
    internal static string StoredKind(Preset p){
        try{
            string raw=ReadSource(p),kind=Kind(raw);
            // Known full MP3/AviUtl2 payload: the shell wrapper is only a
            // bootstrap. For the requested managed preset, use verified Python
            // instead of rejecting due to wrapper spelling or text encoding.
            if(kind==""&&(IsManagedWav(p)||PresetTargets.IsAviProject(p))&&ManagedPayload(raw))return "mp3";
            return kind;
        }catch{return "";}
    }
    internal static Preset SharedWavSource(Preset p,IEnumerable<Preset> presets){
        if(!IsManagedWav(p)||PresetTargets.IsAviProject(p)||StoredKind(p)=="mp3")return null;
        // Only a previously registered AviUtl2 source with the complete
        // WAV tag writer is eligible; don't infer or run arbitrary BATs.
        var candidates=new List<Preset>();
        foreach(var candidate in presets.Where(x=>x!=p&&PresetTargets.IsAviProject(x)&&LocalBatLease.Available(x))){
            try{if(StoredKind(candidate)=="mp3"&&ManagedPayload(ReadSource(candidate)))candidates.Add(candidate);}catch{}
        }
        var unique=candidates.GroupBy(x=>Path.GetFullPath(x.Bat),StringComparer.OrdinalIgnoreCase).ToArray();
        return unique.Length==1?unique[0].First():null;
    }
    internal static DirectPythonBatch Prepare(Preset p,string workingDirectory,string[] argv){
        string kind=StoredKind(p);
        if(kind==""){
            // Never silently run a stale MP3 converter for a numbered Suno WAV.
            // An ordinary custom BAT remains untouched.
            if(IsManagedWav(p)&&argv.Any(x=>String.Equals(Path.GetExtension(x),".wav",StringComparison.OrdinalIgnoreCase)||Directory.Exists(x)))
                throw new IOException("MP3化の互換処理を確認できません。タグなし変換を防ぐため停止しました。登録BATの設定を確認してください。");
            return null;
        }
        // The local snapshot was verified by LocalBatLease; don't execute a different source.
        var d=new DirectPythonBatch();
        try{
            var args=new List<string>();string python;
            try{python=AudioNormalizer.FindTool("py");args.Add("-3");}catch(FileNotFoundException){python=AudioNormalizer.FindTool("python");}
            args.AddRange(new[]{"-X","utf8","-u"});
            if(kind=="mp3"){
                d.temp=CinemaProject.ExtractRunner();
                args.AddRange(new[]{d.temp,"--run-legacy",Path.GetFullPath(p.Bat)});
            }else{
                workingDirectory=Path.GetDirectoryName(Path.GetFullPath(p.Bat));
                if(!File.Exists(Path.Combine(workingDirectory,"upload_youtube.py")))throw new IOException("upload_youtube.py が見つかりません。");
                args.AddRange(new[]{"-c",UploadCode});
            }
            args.AddRange(argv);
            d.Start=new System.Diagnostics.ProcessStartInfo{FileName=python,Arguments=String.Join(" ",args.Select(AudioNormalizer.Quote)),WorkingDirectory=workingDirectory,UseShellExecute=false,CreateNoWindow=p.Automatic,RedirectStandardInput=p.Automatic,RedirectStandardOutput=p.Automatic,RedirectStandardError=p.Automatic};
            d.Start.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
            if(kind=="mp3")d.Start.EnvironmentVariables["MP3_START_LOG"]=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(p.Bat)),"MP3_start.log");
            else d.Start.EnvironmentVariables["YT_UPLOAD_ACCOUNT"]=kind.Substring("youtube:".Length);
            return d;
        }catch{d.Dispose();throw;}
    }
    public void Dispose(){if(temp!=null)try{File.Delete(temp);}catch{}}
}
