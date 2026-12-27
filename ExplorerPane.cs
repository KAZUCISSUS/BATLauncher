using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Threading.Tasks;
using Microsoft.VisualBasic.FileIO;

public class ExplorerSortPreference {
    public int FilterMask,Column;
    public bool Descending;
}
public class ExplorerFolderNameFilter {
    public string Folder="",Text="";
    public int FilterMask;
}
public class ExplorerLocation {
    public string Name="ホーム";
    public string Path="";
    public int Filter=0,SortColumn=0,TopIndex=0;
    public bool SortDescending=false;
    // Legacy Filter/SortColumn fields are kept for settings.xml migration.
    // FilterMask -1 means the old single-choice filter has not been migrated.
    public int FilterMask=-1;
    public List<ExplorerSortPreference> SortPreferences=new List<ExplorerSortPreference>();
    internal int LoadFilter(){
        if(SortPreferences==null)SortPreferences=new List<ExplorerSortPreference>();
        if(FilterMask<0){
            FilterMask=Filter>=1&&Filter<=4?1<<(Filter-1):0;
            SortPreferences.Add(new ExplorerSortPreference{FilterMask=FilterMask,Column=Math.Max(0,Math.Min(4,SortColumn)),Descending=SortDescending});
        }
        // A previous multi-choice version may have saved several bits.
        // Keep one deterministically; existing per-type sort preferences survive.
        FilterMask=ExplorerFiles.SingleFilter(FilterMask);
        return FilterMask;
    }
    internal ExplorerSortPreference SortFor(int mask){
        LoadFilter();mask&=ExplorerFiles.AllFilterBits;
        var sort=SortPreferences.FirstOrDefault(x=>x!=null&&x.FilterMask==mask);
        if(sort==null){sort=new ExplorerSortPreference{FilterMask=mask};SortPreferences.Add(sort);}
        sort.Column=Math.Max(0,Math.Min(4,sort.Column));
        return sort;
    }
    public string NameFilter="",CurrentFolder="",TopPath="";
    public int NameFilterRevision;
    public List<ExplorerFolderNameFilter> FolderNameFilters=new List<ExplorerFolderNameFilter>();
    static string FolderKey(string folder){
        if(String.IsNullOrWhiteSpace(folder))return "";
        try{string full=System.IO.Path.GetFullPath(folder.Trim().Trim('"')).TrimEnd('\\','/');return full.EndsWith(":",StringComparison.Ordinal)?full+System.IO.Path.DirectorySeparatorChar:full;}catch{return folder.TrimEnd('\\','/');}
    }
    void MigrateNameFilters(){
        if(FolderNameFilters==null)FolderNameFilters=new List<ExplorerFolderNameFilter>();
        if(NameFilterRevision>=2)return;
        int mask=LoadFilter();
        if(NameFilterRevision==1){foreach(var item in FolderNameFilters.Where(x=>x!=null))item.FilterMask=mask;NameFilterRevision=2;return;}
        string oldFolder=FolderKey(String.IsNullOrWhiteSpace(CurrentFolder)?Path:CurrentFolder);
        if(oldFolder!=""&&!String.IsNullOrEmpty(NameFilter)&&!FolderNameFilters.Any(x=>x!=null&&String.Equals(FolderKey(x.Folder),oldFolder,StringComparison.OrdinalIgnoreCase)))
            FolderNameFilters.Add(new ExplorerFolderNameFilter{Folder=oldFolder,Text=NameFilter,FilterMask=mask});
        NameFilterRevision=2;
    }
    internal string NameFor(string folder){return NameFor(folder,LoadFilter());}
    internal string NameFor(string folder,int mask){
        MigrateNameFilters();string key=FolderKey(folder);
        var match=FolderNameFilters.FirstOrDefault(x=>x!=null&&x.FilterMask==mask&&String.Equals(FolderKey(x.Folder),key,StringComparison.OrdinalIgnoreCase));
        return match==null?"":match.Text??"";
    }
    internal void RememberName(string folder,string text){RememberName(folder,LoadFilter(),text);}
    internal void RememberName(string folder,int mask,string text){
        MigrateNameFilters();string key=FolderKey(folder);
        NameFilter=text??"";
        if(key=="")return;
        FolderNameFilters.RemoveAll(x=>x==null||x.FilterMask==mask&&String.Equals(FolderKey(x.Folder),key,StringComparison.OrdinalIgnoreCase));
        if(NameFilter.Length>0)FolderNameFilters.Add(new ExplorerFolderNameFilter{Folder=key,Text=NameFilter,FilterMask=mask});
    }
    internal void RemapNames(string oldPath,string newPath){
        MigrateNameFilters();
        foreach(var item in FolderNameFilters.Where(x=>x!=null))item.Folder=ExplorerFiles.Remap(item.Folder??"",oldPath,newPath);
        FolderNameFilters.RemoveAll(x=>x==null||String.IsNullOrEmpty(x.Folder));
    }
    public int[] ColumnWidths=new[]{260,95,131,80,78};
    public string[] SelectedPaths=new string[0];
}
public class RenameRule {
    public string Search="",Replacement="";
    public override string ToString(){
        return "「"+Search+"」 → "+(String.IsNullOrEmpty(Replacement)?"（空欄・削除）":"「"+Replacement+"」");
    }
}
internal static class RenameHistory {
    internal static List<RenameRule> Rules(Settings settings){
        if(settings.ExplorerRenameHistory==null)settings.ExplorerRenameHistory=new List<RenameRule>();
        return settings.ExplorerRenameHistory;
    }
    internal static void Remember(Settings settings,string search,string replacement){
        if(String.IsNullOrEmpty(search))return;
        var rules=Rules(settings);
        replacement=replacement??"";
        rules.RemoveAll(x=>x==null||(x.Search==search&&x.Replacement==replacement));
        rules.Insert(0,new RenameRule{Search=search,Replacement=replacement});
    }
}
internal sealed class RenameRulePicker:TableLayoutPanel {
    readonly Settings settings;
    readonly Action save;
    readonly ComboBox history=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill,AccessibleName="置換履歴",IntegralHeight=true,MaxDropDownItems=12};
    readonly Button remove=new Button{Text="×",Dock=DockStyle.Fill,AccessibleName="選択した置換履歴を削除",Margin=new Padding(3,0,0,0)};
    bool refreshing;
    internal RenameRulePicker(Settings settings,Action save,Action<RenameRule> chosen){
        this.settings=settings;this.save=save;
        Dock=DockStyle.Fill;ColumnCount=2;RowCount=1;Margin=new Padding(0);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,40));
        Controls.Add(history,0,0);Controls.Add(remove,1,0);
        history.SelectedIndexChanged+=delegate{
            var rule=history.SelectedItem as RenameRule;remove.Enabled=rule!=null;
            if(!refreshing&&rule!=null)chosen(rule);
        };
        remove.Click+=delegate{
            var rule=history.SelectedItem as RenameRule;
            if(rule==null)return;
            RenameHistory.Rules(settings).Remove(rule);
            RefreshHistory();save();
        };
        RefreshHistory();
    }
    void RefreshHistory(){
        refreshing=true;
        try{
            history.BeginUpdate();
            try{
                history.Items.Clear();history.Items.Add("置換履歴を選択");
                foreach(var rule in RenameHistory.Rules(settings).Where(r=>r!=null&&!String.IsNullOrEmpty(r.Search)))history.Items.Add(rule);
                history.SelectedIndex=0;remove.Enabled=false;
            }finally{history.EndUpdate();}
        }finally{refreshing=false;}
    }
}
internal sealed class ExplorerEntry {
    internal string Path,Name;
    internal bool Folder;
    internal DateTime Modified;
    internal long Bytes;
    internal int MapStatus=-2; // -2 = not MP3, -1 = unreadable
}
internal static class ExplorerFiles {
    internal static System.Diagnostics.ProcessStartInfo ScriptStartInfo(string path){
        string full=Path.GetFullPath(path);
        if(!File.Exists(full)||!new[]{".bat",".cmd"}.Contains(Path.GetExtension(full),StringComparer.OrdinalIgnoreCase))
            throw new IOException("BAT/CMDファイルを確認してください。");
        if(full.IndexOfAny(new[]{'"','\r','\n','\0'})>=0)throw new IOException("BATのパスに使用できない文字があります。");
        string directory=Path.GetDirectoryName(full);
        // CMD cannot start with a UNC current directory. PUSHD maps a UNC
        // share temporarily and also selects the drive of a local folder.
        // Do not CALL: its extra expansion would reinterpret percent signs.
        var start=new System.Diagnostics.ProcessStartInfo{
            FileName=Path.Combine(Environment.SystemDirectory,"cmd.exe"),
            WorkingDirectory=directory.StartsWith(@"\\")?Environment.SystemDirectory:directory,
            UseShellExecute=false,CreateNoWindow=false,
            Arguments="/d /v:off /s /c \"pushd \"%BL_OPEN_DIR%\" && \".\\%BL_OPEN_NAME%\" \""
        };
        start.EnvironmentVariables["BL_OPEN_DIR"]=directory;
        start.EnvironmentVariables["BL_OPEN_NAME"]=Path.GetFileName(full);
        return start;
    }

    internal const int Mp3Filter=1,Mp4Filter=2,FolderFilter=4,TextFilter=8,ImageFilter=16,M4aFilter=32,WavFilter=64,AllFilterBits=127;
    internal static int SingleFilter(int mask){
        mask&=AllFilterBits;
        return mask&-mask;
    }
    internal static int ToggleFilter(int current,int choice){
        choice=SingleFilter(choice);
        return SingleFilter(current)==choice?0:choice;
    }
    internal static bool IsImage(string path){
        return new[]{".png",".jpg",".jpeg",".webp",".bmp",".gif",".tif",".tiff",".ico",".heic",".heif",".avif",".svg"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    }
    internal static bool IsText(string path){
        return new[]{".txt",".text",".lrc",".srt",".vtt",".md",".csv",".log"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
    }
    internal static int FileType(ExplorerEntry e){
        if(e.Folder)return FolderFilter;
        string ext=Path.GetExtension(e.Name);
        if(ext.Equals(".mp3",StringComparison.OrdinalIgnoreCase))return Mp3Filter;
        if(ext.Equals(".mp4",StringComparison.OrdinalIgnoreCase))return Mp4Filter;
        if(ext.Equals(".m4a",StringComparison.OrdinalIgnoreCase))return M4aFilter;
        if(ext.Equals(".wav",StringComparison.OrdinalIgnoreCase))return WavFilter;
        if(IsText(e.Name))return TextFilter;
        if(IsImage(e.Name))return ImageFilter;
        return 0;
    }
    internal static bool Matches(ExplorerEntry e,int filter,string text){
        if(filter!=0&&(FileType(e)&filter)==0)return false;
        text=(text??"").Trim();
        if(text.Length==0)return true;
        if(Regex.IsMatch(text,@"^[0-9]+[xX]+$"))return Regex.IsMatch(e.Name,@"(?<![0-9])"+Regex.Replace(text,"[xX]","[0-9]")+@"(?![0-9])",RegexOptions.CultureInvariant);
        // A bare series ID is exact, never a prefix of another width.
        var bare=Regex.Match(text,@"^(?:\[(?<id>[0-9]{4}|[0-9]{5}|[0-9]{8})\]|(?<id>[0-9]{4}|[0-9]{5}|[0-9]{8}))$");
        if(bare.Success)return Regex.IsMatch(e.Name,@"(?<![0-9])"+Regex.Escape(bare.Groups["id"].Value)+@"(?![0-9])",RegexOptions.CultureInvariant);
        // A series ID plus track number is an ordered numeric search. Brackets,
        // spaces and intervening title text are optional; longer numbers are not.
        var song=Regex.Match(text,@"^(?:\[(?<series>[0-9]{4}|[0-9]{5}|[0-9]{8})\]|(?<series>[0-9]{4}|[0-9]{5}|[0-9]{8}))\s+(?<track>[0-9]{1,2})$",RegexOptions.CultureInvariant);
        if(song.Success){
            string series=Regex.Escape(song.Groups["series"].Value),track=song.Groups["track"].Value;
            return Regex.IsMatch(e.Name,@"(?<![0-9])"+series+"(?:"+track+@"|[^0-9].*?(?<![0-9])"+track+@")(?![0-9])",RegexOptions.CultureInvariant);
        }
        if(text.IndexOfAny(new[]{'*','?'})<0)return e.Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0;
        // Wildcards are literal filename patterns, never executable expressions.
        string pattern=Regex.Escape(text).Replace(@"\*",".*").Replace(@"\?",".");
        return Regex.IsMatch(e.Name,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    internal static ExplorerEntry[] Read(string directory){
        var rows=new List<ExplorerEntry>();
        foreach(var path in Directory.EnumerateFileSystemEntries(directory)){
            try{
                var attrs=File.GetAttributes(path);
                bool folder=(attrs&FileAttributes.Directory)!=0;
                rows.Add(new ExplorerEntry{Path=path,Name=System.IO.Path.GetFileName(path),Folder=folder,Modified=File.GetLastWriteTime(path),Bytes=folder?0:new FileInfo(path).Length,MapStatus=!folder&&System.IO.Path.GetExtension(path).Equals(".mp3",StringComparison.OrdinalIgnoreCase)?Mp3MapStatus.ReadState(path):-2});
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return rows.OrderByDescending(e=>e.Folder).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    internal static ExplorerEntry[] Sort(IEnumerable<ExplorerEntry> source,int column,bool descending){
        // Keep directories together, as Explorer does; compare dates and status by their values.
        var grouped=source.OrderByDescending(e=>e.Folder);
        IOrderedEnumerable<ExplorerEntry> sorted;
        if(column==1)sorted=descending?grouped.ThenByDescending(e=>e.MapStatus):grouped.ThenBy(e=>e.MapStatus);
        else if(column==2)sorted=descending?grouped.ThenByDescending(e=>e.Modified):grouped.ThenBy(e=>e.Modified);
        else if(column==3)sorted=descending?grouped.ThenByDescending(e=>System.IO.Path.GetExtension(e.Name),StringComparer.CurrentCultureIgnoreCase):grouped.ThenBy(e=>System.IO.Path.GetExtension(e.Name),StringComparer.CurrentCultureIgnoreCase);
        else if(column==4)sorted=descending?grouped.ThenByDescending(e=>e.Bytes):grouped.ThenBy(e=>e.Bytes);
        else sorted=descending?grouped.ThenByDescending(e=>e.Name,StringComparer.CurrentCultureIgnoreCase):grouped.ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase);
        return sorted.ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(e=>e.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static string SafeName(string name){
        if(String.IsNullOrWhiteSpace(name)||name=="."||name==".."||name.EndsWith(".")||name.EndsWith(" ")||name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||name.IndexOfAny(new[]{'\\','/',':'})>=0||
            Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",RegexOptions.IgnoreCase))
            throw new IOException("使用できない名前です: "+name);
        return name;
    }
    internal static string RenameTarget(string source,string stem){
        SafeName(stem);
        string name=SafeName(stem+(Directory.Exists(source)?"":System.IO.Path.GetExtension(source)));
        return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source),name);
    }
    internal static bool Exists(string path){return File.Exists(path)||Directory.Exists(path);}
    internal static void RejectLink(string path){
        // The selected item itself must not be a link. A navigated parent may
        // be a junction (e.g. Beat Saber CustomLevels).
        if(Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("リンク・ジャンクションそのものは変更できません: "+path);
    }
    internal static void RejectTreeLinks(string path){
        RejectLink(path);
        if(Directory.Exists(path))
            foreach(var child in Directory.EnumerateFileSystemEntries(path))RejectTreeLinks(child);
    }
    internal static void ValidatePairs(string[] source,string[] target,bool rename){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<source.Length;i++){
            string a=System.IO.Path.GetFullPath(source[i]),b=System.IO.Path.GetFullPath(target[i]);
            if(!seen.Add(b))throw new IOException("同じ出力名が複数あります: "+b);
            if(!Exists(a))throw new IOException("対象がありません: "+a);
            RejectLink(a);
            bool same=String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
            if(same&&rename)continue;
            if(JobPaths.Overlap(a,b)||Exists(b))throw new IOException("同名または重複する場所には上書きできません: "+b);
            for(int j=0;j<source.Length;j++)if(i!=j&&JobPaths.Overlap(b,source[j]))throw new IOException("対象同士が重複しています: "+b);
        }
    }
    internal static void Move(string source,string target){
        if(source==target)return;
        RejectLink(source);
        bool folder=Directory.Exists(source);
        Action<string,string> move=delegate(string a,string b){if(folder)Directory.Move(a,b);else File.Move(a,b);};
        if(String.Equals(source,target,StringComparison.OrdinalIgnoreCase)){
            string temp=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source),".BATLauncher-"+Guid.NewGuid().ToString("N"));
            move(source,temp);
            try{move(temp,target);}catch{try{move(temp,source);}catch{}throw;}
        }else{
            if(Exists(target))throw new IOException("同名の項目があります: "+target);
            if(folder&&!String.Equals(System.IO.Path.GetPathRoot(source),System.IO.Path.GetPathRoot(target),StringComparison.OrdinalIgnoreCase))
                throw new IOException("別ドライブへのフォルダ移動は、コピーして確認後に削除してください。");
            move(source,target);
        }
    }
    static void CopyTree(string source,string target){
        RejectLink(source);
        Directory.CreateDirectory(target);
        foreach(string p in Directory.EnumerateFileSystemEntries(source)){
            string dest=System.IO.Path.Combine(target,System.IO.Path.GetFileName(p));
            RejectLink(p);
            if(Directory.Exists(p))CopyTree(p,dest);else File.Copy(p,dest,false);
        }
    }
    internal static void Copy(string source,string target){
        if(Exists(target)||JobPaths.Overlap(source,target))throw new IOException("同名または重複する場所にはコピーできません: "+target);
        if(!Directory.Exists(source)){RejectLink(source);File.Copy(source,target,false);return;}
        // Publish a completed directory atomically; never merge into an existing destination.
        string temp=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(target),".BATLauncher-copy-"+Guid.NewGuid().ToString("N"));
        try{CopyTree(source,temp);Directory.Move(temp,target);}catch{if(Directory.Exists(temp))try{Directory.Delete(temp,true);}catch{}throw;}
    }
    internal static string Remap(string path,string oldPath,string newPath){
        if(String.Equals(path,oldPath,StringComparison.OrdinalIgnoreCase))return newPath;
        string prefix=oldPath.TrimEnd('\\','/')+System.IO.Path.DirectorySeparatorChar;
        if(path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return newPath==null?null:System.IO.Path.Combine(newPath,path.Substring(prefix.Length));
        return path;
    }
}
internal sealed class ExplorerPane:UserControl {
    static Color Bg {get{return LauncherSkin.Palette.Background;}}
    static Color PanelBg {get{return LauncherSkin.Palette.Panel;}}
    static Color Fg {get{return LauncherSkin.Palette.Text;}}
    static Color Accent {get{return LauncherSkin.Palette.Accent;}}
    readonly Settings settings;
    readonly Action save;
    readonly Action<IEnumerable<string>> add;
    readonly Func<string[],bool> approve;
    readonly Func<string,bool> approveMapStatus;
    readonly Action<bool> workState;
    readonly Action<string,string> changed;
    readonly Dictionary<ExplorerLocation,string> paths=new Dictionary<ExplorerLocation,string>();
    readonly Dictionary<ExplorerLocation,Stack<string>> back=new Dictionary<ExplorerLocation,Stack<string>>();
    sealed class ExplorerList : ListView {
        internal bool CreatingNativeHandle{get;private set;}
        protected override void CreateHandle(){
            CreatingNativeHandle=true;try{base.CreateHandle();}finally{CreatingNativeHandle=false;}
        }
    }
    readonly ExplorerList list=new ExplorerList();
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Auto)]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);
    internal static int ScrollTarget(int count,int top,int page,int direction){
        page=Math.Max(1,page);int last=Math.Max(0,count-page);
        if(direction==-2)return 0;
        if(direction==2)return last;
        return Math.Max(0,Math.Min(last,top+direction*page));
    }
    void ScrollList(int direction){
        if(loading||list.CreatingNativeHandle||!list.IsHandleCreated||list.Items.Count==0)return;
        int page=Math.Max(1,SendMessage(list.Handle,0x1028,IntPtr.Zero,IntPtr.Zero).ToInt32());
        int index=ScrollTarget(list.Items.Count,list.TopItem==null?0:list.TopItem.Index,page,direction);
        list.TopItem=list.Items[index];
        if(direction==2)list.Items[list.Items.Count-1].EnsureVisible();
        RememberView();ScheduleSave();
    }
    readonly TextBox address=new TextBox(),search=new TextBox();
    readonly Label info=new Label();
    readonly FlowLayoutPanel tabs=new FlowLayoutPanel();
    readonly Button[] filters=new Button[7];
    readonly Button multi,paste;
    readonly Button mapAppearance;
    readonly ImageList icons=new ImageList();
    ExplorerEntry[] entries=new ExplorerEntry[0];
    int selectedTab,filter,request;
    bool working,loading,checkMode,rendering;
    ExplorerLocation loadingTab;
    string current="";
    string[] clip=new string[0];
    bool cut;
    AudioMiniPlayer audio;
    readonly List<ExplorerPreview> previews=new List<ExplorerPreview>();
    readonly System.Windows.Forms.Timer persistTimer=new System.Windows.Forms.Timer{Interval=400};
    bool applyingTab=true;
    static readonly string[] columnNames={"名前","譜面状態","更新日時","種類","サイズ"};
    sealed class ViewState {internal string[] Selected;internal string Top;internal int Index;}
    readonly Dictionary<ExplorerLocation,Dictionary<string,ViewState>> views=new Dictionary<ExplorerLocation,Dictionary<string,ViewState>>();
    ViewState SavedView(string folder){
        var tab=LocationTab;Dictionary<string,ViewState> folders;ViewState result;
        if(views.TryGetValue(tab,out folders)&&folders.TryGetValue(folder,out result))return result;
        if(String.Equals(tab.CurrentFolder,folder,StringComparison.OrdinalIgnoreCase))
            return new ViewState{Selected=tab.SelectedPaths??new string[0],Top=tab.TopPath,Index=Math.Max(0,tab.TopIndex)};
        return null;
    }
    void RememberView(){
        if(loading||current==""||!Visible)return;
        var tab=LocationTab;var folder=current;var state=CaptureView();if(loading||current!=folder||tab!=LocationTab)return;Dictionary<string,ViewState> folders;
        if(!views.TryGetValue(tab,out folders))views[tab]=folders=new Dictionary<string,ViewState>(StringComparer.OrdinalIgnoreCase);
        folders[folder]=state;
        tab.CurrentFolder=folder;tab.SelectedPaths=state.Selected;tab.TopPath=state.Top??"";tab.TopIndex=state.Index;
    }
    internal void SaveCurrentView(bool persist=true){
        persistTimer.Stop();if(!applyingTab&&!loading)LocationTab.RememberName(current!=""?current:Destination(),search.Text);RememberView();if(persist)save();
    }
    void ScheduleSave(){if(applyingTab)return;persistTimer.Stop();persistTimer.Start();}
    void UpdateHeaders(){
        var sort=LocationTab.SortFor(filter);
        for(int i=0;i<columnNames.Length;i++)list.Columns[i].Text=columnNames[i]+(i==sort.Column?(sort.Descending?" ▼":" ▲"):"");
    }
    void ApplyTab(){
        applyingTab=true;
        try{
            var tab=LocationTab;
            filter=tab.LoadFilter();
            if(tab.ColumnWidths==null||tab.ColumnWidths.Length!=columnNames.Length)tab.ColumnWidths=new[]{260,95,131,80,78};
            for(int i=0;i<columnNames.Length;i++)list.Columns[i].Width=Math.Max(0,Math.Min(10000,tab.ColumnWidths[i]));
            search.Text=tab.NameFor(Destination());UpdateHeaders();
            for(int i=0;i<filters.Length;i++)if(filters[i]!=null)filters[i].BackColor=(filter&(1<<i))!=0?Accent:PanelBg;
        }finally{applyingTab=false;}
    }
    void SwitchTab(int n){
        if(n==selectedTab)return;
        SaveCurrentView();current="";selectedTab=n;settings.ExplorerTab=n;
        ApplyTab();RebuildTabs();OpenCurrent();save();
    }
    
    internal void ClosePreviews(string[] affected){
        if(audio!=null&&audio.SourcePath!=null&&(affected==null||affected.Any(p=>JobPaths.Overlap(p,audio.SourcePath))))audio.Stop();
        foreach(var preview in previews.ToArray())
            if(!preview.IsDisposed&&(affected==null||affected.Any(p=>JobPaths.Overlap(p,preview.SourcePath))))preview.Close();
    }
    ViewState CaptureView(){
        var t=!list.CreatingNativeHandle&&list.IsHandleCreated&&list.Items.Count>0?list.TopItem:null;
        return new ViewState{Selected=Selection(),Top=t==null?null:(string)t.Tag,Index=t==null?0:t.Index};
    }
    void RestoreView(ViewState view){
        if(view==null)return;
        var selected=new HashSet<string>(view.Selected,StringComparer.OrdinalIgnoreCase);
        ListViewItem top=null;
        foreach(ListViewItem item in list.Items){
            if(checkMode)item.Checked=selected.Contains((string)item.Tag);else item.Selected=selected.Contains((string)item.Tag);
            if(String.Equals((string)item.Tag,view.Top,StringComparison.OrdinalIgnoreCase))top=item;
        }
        if(!list.CreatingNativeHandle&&list.IsHandleCreated&&list.Items.Count>0)list.TopItem=top??list.Items[Math.Max(0,Math.Min(view.Index,list.Items.Count-1))];
    }
    internal ExplorerPane(Settings config,Action persist,Action<IEnumerable<string>> append,Func<string[],bool> canChange,Func<string,bool> canChangeMapStatus,Action<bool> busy,Action<string,string> onChange,AudioMiniPlayer player){
        settings=config;save=persist;add=append;approve=canChange;approveMapStatus=canChangeMapStatus;workState=busy;changed=onChange;audio=player;
        Dock=DockStyle.Fill;BackColor=Bg;ForeColor=Fg;Font=new Font("Yu Gothic UI",10F);
        if(settings.ExplorerLocations==null)settings.ExplorerLocations=new List<ExplorerLocation>();
        if(settings.ExplorerLocations.Count==0)settings.ExplorerLocations.Add(new ExplorerLocation{Name="ホーム",Path=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)});
        selectedTab=Math.Max(0,Math.Min(settings.ExplorerTab,settings.ExplorerLocations.Count-1));
        var frame=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(5),Margin=new Padding(0)};
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,96));
        var content=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Margin=new Padding(0)};
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,114));
        content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,70));
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,27));
        var nav=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Margin=new Padding(0)};
        foreach(int n in new[]{44,44,44})nav.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,n));
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));nav.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,54));
        nav.Controls.Add(Make("←",Back),0,0);nav.Controls.Add(Make("↑",Up),1,0);nav.Controls.Add(Make("↻",delegate{LoadFolder(address.Text);}),2,0);
        StyleText(address);address.Dock=DockStyle.Fill;address.Margin=new Padding(3,6,3,3);address.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Navigate(address.Text);}};
        nav.Controls.Add(address,3,0);nav.Controls.Add(Make("移動",delegate{Navigate(address.Text);}),4,0);content.Controls.Add(nav,0,0);
        var find=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0)};
        find.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,85));find.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));find.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,68));
        find.Controls.Add(new Label{Text="名前絞り込み",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);StyleText(search);search.Name="NameFilter";search.Dock=DockStyle.Fill;search.Margin=new Padding(3,5,3,3);search.TextChanged+=delegate{if(!applyingTab&&!loading){LocationTab.RememberName(current!=""?current:Destination(),search.Text);Render();ScheduleSave();}};find.Controls.Add(search,1,0);var clearSearch=Make("クリア",delegate{search.Clear();LocationTab.RememberName(current,filter,"");save();});var clearMenu=new ContextMenuStrip();clearMenu.Items.Add("このタブの絞り込み履歴を全削除",null,delegate{if(loading||!Confirm("このタブに保存した名前絞り込みをすべて削除しますか？"))return;LocationTab.FolderNameFilters.Clear();LocationTab.NameFilter="";search.Clear();save();});clearSearch.ContextMenuStrip=clearMenu;find.Controls.Add(clearSearch,2,0);content.Controls.Add(find,0,1);
        var tools=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=3,Margin=new Padding(0)};
        for(int i=0;i<5;i++)tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
        for(int i=0;i<3;i++)tools.RowStyles.Add(new RowStyle(SizeType.Percent,100f/3));
        tools.Controls.Add(Make("開く",OpenSelected),0,0);tools.Controls.Add(Make("名前変更",Rename),1,0);tools.Controls.Add(Make("一括変更",BulkRename),2,0);
        multi=Make("複数選択",ToggleMulti);tools.Controls.Add(multi,3,0);var send=Make("Launcherへ追加",AddSelected);send.BackColor=LauncherSkin.Palette.Green;tools.Controls.Add(send,4,0);
        tools.Controls.Add(Make("コピー",delegate{CopySelect(false);}),0,1);tools.Controls.Add(Make("切り取り",delegate{CopySelect(true);}),1,1);paste=Make("貼り付け",Paste);tools.Controls.Add(paste,2,1);tools.Controls.Add(Make("新規フォルダ",NewFolder),3,1);tools.Controls.Add(Make("削除",DeleteSelected),4,1);
        var editBat=Make("BAT編集",EditBat);tools.Controls.Add(editBat,0,2);tools.SetColumnSpan(editBat,2);
        mapAppearance=Make("Expert譜面設定",EditMapAppearance);tools.Controls.Add(mapAppearance,2,2);tools.SetColumnSpan(mapAppearance,3);mapAppearance.Visible=false;
        list.SelectedIndexChanged+=delegate{UpdateMapAppearance();};list.ItemChecked+=delegate{UpdateMapAppearance();};
        content.Controls.Add(tools,0,2);
        list.Dock=DockStyle.Fill;list.View=View.Details;list.BackColor=PanelBg;list.ForeColor=Fg;list.FullRowSelect=true;list.HideSelection=false;list.MultiSelect=true;list.BorderStyle=BorderStyle.FixedSingle;
        list.Columns.Add("名前",260);list.Columns.Add("譜面状態",95);list.Columns.Add("更新日時",131);list.Columns.Add("種類",80);list.Columns.Add("サイズ",78);
        icons.ImageSize=new Size(22,28);icons.ColorDepth=ColorDepth.Depth32Bit;
        foreach(var k in new[]{"folder","audio","video","text","image","file"}){
            var bmp=new Bitmap(22,28);using(var g=Graphics.FromImage(bmp)){g.Clear(Color.Transparent);using(var brush=new SolidBrush(k=="folder"?Color.Gold:k=="audio"?Color.DeepSkyBlue:k=="video"?Color.MediumPurple:k=="image"?Color.LightGreen:Color.Gainsboro)){g.FillRectangle(brush,3,8,16,15);if(k=="folder")g.FillRectangle(brush,3,5,8,5);}}icons.Images.Add(k,bmp);
        }
        list.SmallImageList=icons;
        list.MouseDoubleClick+=delegate(object s,MouseEventArgs e){var hit=list.HitTest(e.Location);if(!checkMode&&hit.Item!=null&&hit.SubItem==hit.Item.SubItems[0])OpenSelected();};
        list.MouseUp+=delegate(object s,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left||working||loading)return;
            var hit=list.HitTest(e.Location);
            if(hit.Item==null)return;
            if(hit.SubItem==hit.Item.SubItems[1]){
                if(Path.GetExtension((string)hit.Item.Tag).Equals(".mp3",StringComparison.OrdinalIgnoreCase)&&File.Exists((string)hit.Item.Tag))CycleMapStatus((string)hit.Item.Tag);
                return;
            }
            if(checkMode&&(hit.Location&ListViewHitTestLocations.StateImage)==0)hit.Item.Checked=!hit.Item.Checked;
        };
        list.ItemDrag+=delegate{var rows=Selection();if(rows.Length>0){var d=new DataObject(DataFormats.FileDrop,rows);list.DoDragDrop(d,DragDropEffects.Copy);}};
        list.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.F2){e.SuppressKeyPress=true;Rename();}else if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;OpenSelected();}else if(e.Control&&e.KeyCode==Keys.C){CopySelect(false);e.SuppressKeyPress=true;}else if(e.Control&&e.KeyCode==Keys.X){CopySelect(true);e.SuppressKeyPress=true;}else if(e.Control&&e.KeyCode==Keys.V){Paste();e.SuppressKeyPress=true;}};
        list.ColumnWidthChanged+=delegate(object s,ColumnWidthChangedEventArgs e){
            if(applyingTab||list.CreatingNativeHandle||!Visible||IsDisposed||e.ColumnIndex<0||e.ColumnIndex>=list.Columns.Count||e.ColumnIndex>=LocationTab.ColumnWidths.Length)return;
            LocationTab.ColumnWidths[e.ColumnIndex]=list.Columns[e.ColumnIndex].Width;ScheduleSave();
        };
        list.ColumnClick+=delegate(object s,ColumnClickEventArgs e){
            if(working||loading)return;
            var sort=LocationTab.SortFor(filter);
            if(sort.Column==e.Column)sort.Descending=!sort.Descending;
            else{sort.Column=e.Column;sort.Descending=false;}
            UpdateHeaders();Render();ScheduleSave();
        };
        var scrollBar=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0),Name="ExplorerPageNavigation"};
        string[] labels={"最上段","頁 ↑","頁 ↓","最下段"};
        string[] tips={"最上段へ移動","ページアップ（表示1ページ分）","ページダウン（表示1ページ分）","最下段へ移動"};
        int[] directions={-2,-1,1,2};
        for(int i=3;i>=0;i--){
            int direction=directions[i];
            var button=Make(labels[i],delegate{ScrollList(direction);});button.Name="ExplorerScroll"+i;button.AccessibleName=tips[i];button.TabStop=false;
            button.Dock=DockStyle.Top;button.Height=LauncherSkin.Height(42);scrollBar.Controls.Add(button);
        }
        content.Controls.Add(list,0,3);
        var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=2,Margin=new Padding(0)};
        for(int i=0;i<4;i++)row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));row.RowStyles.Add(new RowStyle(SizeType.Percent,50));row.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        string[] names={"MP3のみ","MP4のみ","フォルダのみ","テキストのみ","画像のみ","M4Aのみ","WAVのみ"};
        for(int i=0;i<names.Length;i++){int n=i;filters[i]=Make(names[i],delegate{if(loading)return;LocationTab.RememberName(current,filter,search.Text);filter=ExplorerFiles.ToggleFilter(filter,1<<n);LocationTab.FilterMask=filter;applyingTab=true;try{search.Text=LocationTab.NameFor(current,filter);}finally{applyingTab=false;}UpdateHeaders();Render();ScheduleSave();});row.Controls.Add(filters[i],i%4,i/4);}
        content.Controls.Add(row,0,4);info.Dock=DockStyle.Fill;info.TextAlign=ContentAlignment.MiddleLeft;info.AutoEllipsis=true;content.Controls.Add(info,0,5);
        var right=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Margin=new Padding(3,0,0,0)};
        right.RowStyles.Add(new RowStyle(SizeType.Percent,100));right.RowStyles.Add(new RowStyle(SizeType.Absolute,LauncherSkin.Height(168)));right.RowStyles.Add(new RowStyle(SizeType.Absolute,44));right.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        tabs.Dock=DockStyle.Fill;tabs.FlowDirection=FlowDirection.TopDown;tabs.WrapContents=false;tabs.AutoScroll=true;
        right.Controls.Add(tabs,0,0);right.Controls.Add(scrollBar,0,1);right.Controls.Add(Make("＋ タブ",delegate{EditLocation(true);}),0,2);right.Controls.Add(Make("タブ設定",delegate{EditLocation(false);}),0,3);
        frame.Controls.Add(content,0,0);frame.Controls.Add(right,1,0);Controls.Add(frame);ApplyTab();RebuildTabs();Render();
        persistTimer.Tick+=delegate{SaveCurrentView();};
        Disposed+=delegate{persistTimer.Stop();persistTimer.Dispose();ClosePreviews(null);icons.Dispose();};
    }
    static void StyleText(TextBox b){b.BackColor=PanelBg;b.ForeColor=Fg;b.BorderStyle=BorderStyle.FixedSingle;}
    Button Make(string text,Action click){var b=new SkinButton{Text=text,Dock=DockStyle.Fill,Margin=new Padding(2),FlatStyle=FlatStyle.Flat,BackColor=PanelBg,ForeColor=Fg,Cursor=Cursors.Hand};b.FlatAppearance.BorderColor=LauncherSkin.Palette.Border;b.Click+=delegate{if(!working)click();};return b;}
    ExplorerLocation LocationTab{get{return settings.ExplorerLocations[selectedTab];}}
    string Destination(){var tab=LocationTab;return paths.ContainsKey(tab)?paths[tab]:String.IsNullOrWhiteSpace(tab.CurrentFolder)?tab.Path:tab.CurrentFolder;}
    internal void OpenCurrent(){
        string dest=Destination();
        if(loading&&loadingTab==LocationTab)return;
        if(!working&&(loading||!String.Equals(current,dest,StringComparison.OrdinalIgnoreCase)))LoadFolder(dest);
        else if(!loading&&current!=""){RestoreView(SavedView(current));UpdateMapAppearance();}
    }
    void RebuildTabs(){
        foreach(Control c in tabs.Controls.Cast<Control>().ToArray())c.Dispose();tabs.Controls.Clear();
        for(int i=0;i<settings.ExplorerLocations.Count;i++){int n=i;var b=Make(settings.ExplorerLocations[i].Name,delegate{SwitchTab(n);});b.Dock=DockStyle.None;b.Width=76;b.Height=LauncherSkin.Height(54);b.Margin=new Padding(2);b.BackColor=i==selectedTab?Accent:PanelBg;tabs.Controls.Add(b);}
    }
    void LoadFolder(string path){
        if(!loading&&current!="")LocationTab.RememberName(current,search.Text);
        RememberView();
        persistTimer.Stop();
        int id=++request;
        if(String.IsNullOrWhiteSpace(path)){loading=false;loadingTab=null;current="";entries=new ExplorerEntry[0];Render(false);list.Enabled=true;address.Text="";search.Enabled=false;info.Text="タブ設定でロケーションを指定してください。";return;}
        loading=true;loadingTab=LocationTab;search.Enabled=false;list.Enabled=false;mapAppearance.Visible=false;address.Text=path;info.Text="読み込み中…";current="";
        string p;
        try{p=Path.GetFullPath(path.Trim().Trim('"'));}catch(Exception ex){FolderError(id,ex);return;}
        // Only disk enumeration is background work. Always dispatch results to the
        // owning Windows Forms thread (including hosts without a SynchronizationContext).
        Control owner=(Control)FindForm()??this;
        if(!owner.IsHandleCreated){try{ApplyFolder(id,p,ExplorerFiles.Read(p));}catch(Exception ex){FolderError(id,ex);}return;}
        Task.Run(()=>ExplorerFiles.Read(p)).ContinueWith(t=>{
            Exception error=t.IsFaulted?t.Exception.GetBaseException():t.IsCanceled?new OperationCanceledException():null;
            try{
                if(owner.IsDisposed||!owner.IsHandleCreated)return;
                owner.BeginInvoke((Action)delegate{
                    if(IsDisposed||Disposing||id!=request)return;
                    try{if(error!=null)FolderError(id,error);else ApplyFolder(id,p,t.Result);}catch(Exception ex){FolderError(id,ex);}
                });
            }catch(InvalidOperationException){} // window closed before the result was posted
        },TaskScheduler.Default);
    }
    void ApplyFolder(int id,string p,ExplorerEntry[] result){
        if(id!=request||IsDisposed||Disposing)return;
        current=p;paths[LocationTab]=p;address.Text=p;entries=result;loading=false;loadingTab=null;
        var tab=LocationTab;string query=tab.NameFor(p,filter);
        applyingTab=true;try{search.Text=query;tab.RememberName(p,query);}finally{applyingTab=false;}
        search.Enabled=true;
        var view=SavedView(p);Render(false);RestoreView(view);list.Enabled=true;
        if(!Visible){if(view==null)LocationTab.CurrentFolder=p;}
        else RememberView();
        ScheduleSave();
    }
    void FolderError(int id,Exception ex){
        if(id!=request||IsDisposed||Disposing)return;
        loading=false;loadingTab=null;current="";entries=new ExplorerEntry[0];Render(false);search.Enabled=true;list.Enabled=true;info.Text="開けません: "+ex.Message;
    }
    void Navigate(string path){
        if(loading)return;
        string dest;try{dest=Path.GetFullPath(path.Trim().Trim('"'));}catch(Exception ex){Fail(ex);return;}
        if(current!=""&&!String.Equals(current.TrimEnd('\\','/'),dest.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase)){
            if(!back.ContainsKey(LocationTab))back[LocationTab]=new Stack<string>();
            back[LocationTab].Push(current);
        }
        LoadFolder(dest);
    }
    void Back(){if(!loading&&back.ContainsKey(LocationTab)&&back[LocationTab].Count>0)LoadFolder(back[LocationTab].Pop());}
    void Up(){if(current!=""){var p=Directory.GetParent(current);if(p!=null)Navigate(p.FullName);}}
    static Color MapStatusColor(int state){
        Color color=state==5?Color.OrangeRed:state==4?Color.LimeGreen:state==3?Color.LightGreen:state==2?Color.DeepSkyBlue:state==1?Color.Gold:Fg;
        return LauncherSkin.Era(LauncherSkin.Current.Material)==null?color:LauncherSkin.StatusInk(color,PanelBg);
    }
    internal void RefreshSkinColors(){
        var states=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);foreach(var e in entries)states[e.Path]=e.MapStatus;
        foreach(ListViewItem item in list.Items){
            int state; if(item.Tag is string&&states.TryGetValue((string)item.Tag,out state)){
                for(int i=0;i<item.SubItems.Count;i++){
                    item.SubItems[i].BackColor=PanelBg;item.SubItems[i].ForeColor=i==1?MapStatusColor(state):Fg;
                }
            }
        }
        list.Invalidate();
    }
    void Render(bool retainView=true){
        rendering=true;
        try{
        for(int i=0;i<filters.Length;i++)if(filters[i]!=null)filters[i].BackColor=(filter&(1<<i))!=0?Accent:PanelBg;
        var view=retainView?CaptureView():null;
        var sort=LocationTab.SortFor(filter);
        var rows=ExplorerFiles.Sort(entries.Where(e=>ExplorerFiles.Matches(e,filter,search.Text)),sort.Column,sort.Descending);
        list.BeginUpdate();try{list.Items.Clear();foreach(var e in rows){
            string ext=Path.GetExtension(e.Name).ToLowerInvariant();
            string icon=e.Folder?"folder":ext==".mp3"||ext==".wav"||ext==".m4a"?"audio":ext==".mp4"?"video":ExplorerFiles.IsText(e.Name)?"text":ExplorerFiles.IsImage(e.Name)?"image":"file";
            var item=new ListViewItem(e.Name,icon){Tag=e.Path};
            item.SubItems.Add(e.MapStatus==-2?"":Mp3MapStatus.Label(e.MapStatus));item.SubItems[1].ForeColor=MapStatusColor(e.MapStatus);item.UseItemStyleForSubItems=false;
            item.SubItems.Add(e.Modified.ToString("yyyy/MM/dd HH:mm"));item.SubItems.Add(e.Folder?"フォルダ":ext.TrimStart('.').ToUpperInvariant());item.SubItems.Add(e.Folder?"":(e.Bytes/1024.0).ToString("N0")+" KB");
            for(int i=0;i<item.SubItems.Count;i++){if(i!=1)item.SubItems[i].ForeColor=Fg;item.SubItems[i].BackColor=PanelBg;}
            list.Items.Add(item);
        }}finally{list.EndUpdate();}
        RestoreView(view);
        if(!loading&&current!="")info.Text=rows.Length+" 件 / "+entries.Length+" 件  |  MP3の譜面状態をクリックで変更";
        }finally{rendering=false;}
        UpdateMapAppearance();
    }
    string[] Selection(){if(loading)return new string[0];return (checkMode?list.CheckedItems.Cast<ListViewItem>():list.SelectedItems.Cast<ListViewItem>()).Where(x=>x!=null&&x.Tag is string).Select(x=>(string)x.Tag).ToArray();}
    void ToggleMulti(){var old=Selection();checkMode=!checkMode;list.CheckBoxes=checkMode;multi.BackColor=checkMode?Accent:PanelBg;foreach(ListViewItem x in list.Items){bool selected=old.Contains((string)x.Tag);if(checkMode)x.Checked=selected;else{x.Checked=false;x.Selected=selected;}}UpdateMapAppearance();}
    void AddSelected(){var rows=Selection();if(rows.Length>0)add(rows);}
    void OpenSelected(){var a=Selection();if(a.Length!=1)return;try{
        if(Directory.Exists(a[0])){Navigate(a[0]);return;}
        var ext=Path.GetExtension(a[0]);
        bool text=ExplorerFiles.IsText(a[0]);
        if(AudioNormalizer.IsAudio(a[0])){audio.Open(a[0]);return;}
        if(text||ext.Equals(".mp3",StringComparison.OrdinalIgnoreCase)||ext.Equals(".mp4",StringComparison.OrdinalIgnoreCase)){
            var existing=previews.FirstOrDefault(p=>!p.IsDisposed&&String.Equals(p.SourcePath,a[0],StringComparison.OrdinalIgnoreCase));
            if(existing!=null){if(existing.WindowState==FormWindowState.Minimized)existing.WindowState=FormWindowState.Normal;existing.Activate();return;}
            var owner=FindForm();var preview=new ExplorerPreview(a[0],settings,save,text);
            preview.StartPosition=FormStartPosition.CenterScreen;
            preview.TopMost=owner!=null&&owner.TopMost;preview.ShowInTaskbar=true;
            previews.Add(preview);preview.FormClosed+=delegate{previews.Remove(preview);};preview.Show();
        }else if(new[]{".bat",".cmd"}.Contains(ext,StringComparer.OrdinalIgnoreCase)){
            using(var process=System.Diagnostics.Process.Start(ExplorerFiles.ScriptStartInfo(a[0]))){}
        }else System.Diagnostics.Process.Start(a[0]);
    }catch(Exception e){Fail(e);}}
    void UpdateMapAppearance(){
        if(loading||rendering||IsDisposed||Disposing||list.CreatingNativeHandle)return;
        int count=MapAppearance.TryForExplorer(current,Selection()).Select(m=>m.InfoPath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        mapAppearance.Visible=count>0;mapAppearance.Text=count>1?"Expert譜面設定（"+count+"）":"Expert譜面設定";
    }
    MapAppearance ChooseExpert(MapAppearance[] maps){
        if(maps.Length==1)return maps[0];
        using(var dialog=new Form{Text="Expert 譜面選択 / "+Path.GetFileName(Path.GetDirectoryName(maps[0].InfoPath)),StartPosition=FormStartPosition.CenterParent,Size=new Size(500,310),MinimizeBox=false,MaximizeBox=false,BackColor=Bg,ForeColor=Fg}){
            var choices=new ListBox{Dock=DockStyle.Fill,BackColor=PanelBg,ForeColor=Fg};
            foreach(var map in maps)choices.Items.Add(map.CharacteristicName+" / Expert / "+Path.GetFileName(map.MapPath));
            choices.SelectedIndex=0;
            var ok=new Button{Text="選択",Dock=DockStyle.Bottom,Height=40,DialogResult=DialogResult.OK};
            var cancel=new Button{Text="キャンセル",Dock=DockStyle.Bottom,Height=36,DialogResult=DialogResult.Cancel};
            dialog.Controls.Add(choices);dialog.Controls.Add(ok);dialog.Controls.Add(cancel);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
            dialog.TopMost=FindForm()!=null&&FindForm().TopMost;
            return dialog.ShowDialog(this)==DialogResult.OK&&choices.SelectedIndex>=0?maps[choices.SelectedIndex]:null;
        }
    }
    void EditMapAppearance(){
        if(loading||working)return;
        try{
            var selected=Selection();var maps=MapAppearance.ForExplorer(current,selected);
            if(maps.Length==0)throw new IOException("Info.dat・song.ogg・登録済みExpert譜面が揃ったフォルダを選択または開いてください。");
            var targets=new List<MapAppearance>();
            foreach(var group in maps.GroupBy(m=>m.InfoPath,StringComparer.OrdinalIgnoreCase)){
                var target=ChooseExpert(group.ToArray());if(target==null)return;targets.Add(target);
            }
            if(selected.Length>1){
                var valid=new HashSet<string>(targets.Select(m=>Path.GetDirectoryName(m.InfoPath)),StringComparer.OrdinalIgnoreCase);
                var skipped=selected.Where(path=>!valid.Contains(path.TrimEnd('\\','/'))).ToArray();
                if(skipped.Length>0&&!Confirm("対象 "+targets.Count+" フォルダ / 対象外 "+skipped.Length+" 件\n以下は変更しません：\n"+String.Join("\n",skipped)+"\n有効なフォルダだけ続行しますか？"))return;
            }
            if(!approve(targets.SelectMany(m=>new[]{m.InfoPath,m.MapPath}).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))return;
            using(var d=new MapAppearanceDialog(targets.ToArray(),settings,save,approve)){d.TopMost=FindForm()!=null&&FindForm().TopMost;d.ShowDialog(this);}
        }catch(Exception ex){Fail(ex);}
        finally{UpdateMapAppearance();}
    }
    void EditBat(){
        var a=Selection();if(a.Length!=1||!File.Exists(a[0])||!new[]{".bat",".cmd"}.Contains(Path.GetExtension(a[0]),StringComparer.OrdinalIgnoreCase)){Fail(new IOException("BAT/CMDファイルを1件選択してください。"));return;}
        if(!approve(a))return;
        try{ExplorerFiles.RejectLink(a[0]);var owner=FindForm();ExplorerPreview.EditScript(a[0],owner,approve);}catch(Exception ex){Fail(ex);}
    }
    void Fail(Exception ex){MessageBox.Show(this,ex.Message,"エクスプローラー",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    bool Confirm(string text){return MessageBox.Show(this,text,"確認",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    string Ask(string title,string label,string value){
        using(var d=new Form{Text=title,Width=500,Height=165,StartPosition=FormStartPosition.CenterParent,TopMost=FindForm()!=null&&FindForm().TopMost,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false}){
            var t=new TextBox{Text=value,Dock=DockStyle.Top,Font=new Font("Yu Gothic UI",13)};var ok=new Button{Text="確定",Dock=DockStyle.Bottom,Height=42,DialogResult=DialogResult.OK};
            d.Controls.Add(t);d.Controls.Add(new Label{Text=label,Dock=DockStyle.Top,Height=28});d.Controls.Add(ok);d.AcceptButton=ok;d.Shown+=delegate{t.Focus();t.SelectAll();};
            return d.ShowDialog(this)==DialogResult.OK?t.Text:null;
        }
    }
    void EditLocation(bool create){
        using(var d=new Form{Text=create?"タブ追加":"タブ設定",Width=560,Height=235,StartPosition=FormStartPosition.CenterParent,TopMost=FindForm()!=null&&FindForm().TopMost}){
            var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4,Padding=new Padding(10)};body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute,25));body.RowStyles.Add(new RowStyle(SizeType.Absolute,38));body.RowStyles.Add(new RowStyle(SizeType.Absolute,38));body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var name=new TextBox{Text=create?"":LocationTab.Name,Dock=DockStyle.Fill};var path=new TextBox{Text=create?current:LocationTab.Path,Dock=DockStyle.Fill};
            var label=new Label{Text="タブ名と固定ロケーションを指定",Dock=DockStyle.Fill};body.Controls.Add(label,0,0);body.SetColumnSpan(label,2);body.Controls.Add(name,0,1);body.SetColumnSpan(name,2);body.Controls.Add(path,0,2);
            var browse=new Button{Text="参照",Dock=DockStyle.Fill};browse.Click+=delegate{using(var f=new FolderBrowserDialog{SelectedPath=path.Text})if(f.ShowDialog(d)==DialogResult.OK)path.Text=f.SelectedPath;};body.Controls.Add(browse,1,2);
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};var ok=new Button{Text="保存",Height=38,Width=100,DialogResult=DialogResult.OK};bar.Controls.Add(ok);
            if(!create&&settings.ExplorerLocations.Count>1){var remove=new Button{Text="タブ削除",Height=38,Width=100,DialogResult=DialogResult.Abort};bar.Controls.Add(remove);}
            body.Controls.Add(bar,0,3);body.SetColumnSpan(bar,2);d.Controls.Add(body);d.AcceptButton=ok;
            var result=d.ShowDialog(this);
            if(result==DialogResult.Abort){SaveCurrentView();paths.Remove(LocationTab);back.Remove(LocationTab);views.Remove(LocationTab);current="";settings.ExplorerLocations.RemoveAt(selectedTab);selectedTab=Math.Min(selectedTab,settings.ExplorerLocations.Count-1);}
            else if(result==DialogResult.OK){try{
                if(String.IsNullOrWhiteSpace(name.Text))throw new IOException("タブ名が必要です。");string p=Path.GetFullPath(path.Text.Trim().Trim('"'));
                if(!Directory.Exists(p))throw new IOException("フォルダが見つかりません。");
                if(create){SaveCurrentView();current="";settings.ExplorerLocations.Add(new ExplorerLocation{Name=name.Text.Trim(),Path=p});selectedTab=settings.ExplorerLocations.Count-1;}
                else {SaveCurrentView();LocationTab.Name=name.Text.Trim();if(!String.Equals(LocationTab.Path,p,StringComparison.OrdinalIgnoreCase)){LocationTab.Path=p;++request;loading=false;loadingTab=null;paths.Remove(LocationTab);back.Remove(LocationTab);views.Remove(LocationTab);LocationTab.CurrentFolder="";LocationTab.TopPath="";LocationTab.TopIndex=0;LocationTab.SelectedPaths=new string[0];current="";}}
            }catch(Exception ex){Fail(ex);return;}}else return;
            settings.ExplorerTab=selectedTab;ApplyTab();save();RebuildTabs();OpenCurrent();
        }
    }
    void Rename(){var a=Selection();if(a.Length!=1){if(a.Length>1)BulkRename();return;}
        string stem=Directory.Exists(a[0])?Path.GetFileName(a[0]):Path.GetFileNameWithoutExtension(a[0]);
        string name=Ask("名前変更","拡張子は維持されます",stem);if(name==null)return;
        try{RenameMany(a,new[]{ExplorerFiles.RenameTarget(a[0],name)});}catch(Exception ex){Fail(ex);}
    }
    void BulkRename(){
        var a=Selection();if(a.Length==0)return;
        if(a.Any(p=>Directory.Exists(p))&&a.Any(p=>File.Exists(p))){Fail(new IOException("ファイルとフォルダを分けて選択してください。"));return;}
        try{
            using(var d=new Form{Text="一括リネーム",Width=560,Height=345,StartPosition=FormStartPosition.CenterParent,TopMost=FindForm()!=null&&FindForm().TopMost}){
                var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(10)};
                for(int i=0;i<7;i++)table.RowStyles.Add(new RowStyle(SizeType.Percent,100f/7));
                var replace=new RadioButton{Text="文字列置換",Checked=true,Dock=DockStyle.Fill};var serial=new RadioButton{Text="連番（接頭辞＋01から）",Dock=DockStyle.Fill};
                var one=new TextBox{Dock=DockStyle.Fill};var two=new TextBox{Dock=DockStyle.Fill};
                var picker=new RenameRulePicker(settings,save,rule=>{replace.Checked=true;one.Text=rule.Search;two.Text=rule.Replacement??"";});
                var hint=new Label{Text="検索文字列 / 置換文字列（大文字・小文字を区別）",Dock=DockStyle.Fill};serial.CheckedChanged+=delegate{hint.Text=serial.Checked?"1個目の欄に接頭辞を入力":"検索文字列 / 置換文字列（大文字・小文字を区別）";two.Enabled=!serial.Checked;picker.Enabled=!serial.Checked;};
                var ok=new Button{Text="変更内容を確認",Dock=DockStyle.Fill,DialogResult=DialogResult.OK};foreach(Control c in new Control[]{replace,serial,picker,hint,one,two,ok})table.Controls.Add(c);d.Controls.Add(table);d.AcceptButton=ok;
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                if(!serial.Checked&&one.Text.Length==0)throw new IOException("検索文字列を入力してください。");
                var target=a.Select((p,i)=>ExplorerFiles.RenameTarget(p,serial.Checked?one.Text+(i+1).ToString("D2"):(Directory.Exists(p)?Path.GetFileName(p):Path.GetFileNameWithoutExtension(p)).Replace(one.Text,two.Text))).ToArray();
                if(Confirm("次の名前に変更します（"+a.Length+"件）:\n"+String.Join("\n",a.Zip(target,(x,y)=>Path.GetFileName(x)+" → "+Path.GetFileName(y)).Take(12))+(a.Length>12?"\nほか "+(a.Length-12)+" 件":""))){
                    string find=one.Text,replacement=two.Text;
                    Action remember=serial.Checked?(Action)null:()=>RenameHistory.Remember(settings,find,replacement);
                    RenameMany(a,target,remember);
                }
            }
        }catch(Exception ex){Fail(ex);}
    }
    async void CycleMapStatus(string path){
        if(working||loading||!approveMapStatus(path))return;
        try{ExplorerFiles.RejectLink(path);}catch(Exception ex){Fail(ex);return;}
        ClosePreviews(new[]{path});
        working=true;Enabled=false;workState(true);info.Text="MP3コメント更新中…";
        try{
            var result=await Task.Run(delegate{
                string value=Mp3MapStatus.Cycle(path);
                var file=new FileInfo(path);
                return new ExplorerEntry{Path=path,MapStatus=Mp3MapStatus.State(value),Modified=file.LastWriteTime,Bytes=file.Length};
            });
            var e=entries.FirstOrDefault(x=>String.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase));
            if(e!=null){e.MapStatus=result.MapStatus;e.Modified=result.Modified;e.Bytes=result.Bytes;}
            // Update the visible cells in place. A status click must never
            // move the target or its neighbours under the pointer. Re-sort
            // only on an explicit header/filter/refresh/navigation action.
            foreach(ListViewItem item in list.Items)if(String.Equals((string)item.Tag,path,StringComparison.OrdinalIgnoreCase)){
                item.SubItems[1].Text=Mp3MapStatus.Label(result.MapStatus);
                item.SubItems[1].ForeColor=MapStatusColor(result.MapStatus);
                item.SubItems[2].Text=result.Modified.ToString("yyyy/MM/dd HH:mm");
                item.SubItems[4].Text=(result.Bytes/1024.0).ToString("N0")+" KB";break;
            }
            info.Text="コメント更新: "+Path.GetFileName(path)+" / "+Mp3MapStatus.Label(result.MapStatus);
        }catch(Exception ex){Fail(ex);info.Text="コメントを更新できませんでした。";}
        finally{working=false;Enabled=true;workState(false);}
    }
    void RenameMany(string[] a,string[] b,Action success=null){ExplorerFiles.ValidatePairs(a,b,true);Work(a.Concat(b).ToArray(),results=>{for(int i=0;i<a.Length;i++){ExplorerFiles.Move(a[i],b[i]);if(a[i]!=b[i])results.Add(new KeyValuePair<string,string>(a[i],b[i]));}},success);}
    void CopySelect(bool move){var a=Selection();if(a.Length==0)return;clip=a;cut=move;try{var data=new DataObject();data.SetData(DataFormats.FileDrop,a);data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(move?2:1)));Clipboard.SetDataObject(data,true);}catch{}paste.BackColor=Accent;info.Text=(move?"切り取り":"コピー")+" "+a.Length+" 件";}
    void Paste(){if(current=="")return;string[] a=clip;bool move=cut;
        try{var data=Clipboard.GetDataObject();if(data!=null&&!data.GetDataPresent(DataFormats.FileDrop))return;if(data!=null&&data.GetDataPresent(DataFormats.FileDrop)){a=(string[])data.GetData(DataFormats.FileDrop);move=false;var m=data.GetData("Preferred DropEffect") as MemoryStream;if(m!=null&&m.Length>=4)move=(BitConverter.ToInt32(m.ToArray(),0)&2)!=0;}}catch{}
        if(a==null||a.Length==0)return;try{
            var b=a.Select(p=>Path.Combine(current,Path.GetFileName(p.TrimEnd('\\','/')))).ToArray();ExplorerFiles.ValidatePairs(a,b,false);
            if(move&&!Confirm("選択した "+a.Length+" 件をこのフォルダに移動しますか？"))return;
            string[] src=a;bool mv=move;
            Work(src.Concat(b).ToArray(),results=>{for(int i=0;i<src.Length;i++){if(mv){ExplorerFiles.Move(src[i],b[i]);results.Add(new KeyValuePair<string,string>(src[i],b[i]));}else ExplorerFiles.Copy(src[i],b[i]);}});
        }catch(Exception ex){Fail(ex);}
    }
    void NewFolder(){if(current=="")return;string n=Ask("新規フォルダ","フォルダ名","新しいフォルダ");if(n==null)return;try{string p=Path.Combine(current,ExplorerFiles.SafeName(n));if(ExplorerFiles.Exists(p))throw new IOException("同名の項目があります。");Work(new[]{p},r=>{if(ExplorerFiles.Exists(p))throw new IOException("同名の項目があります。");Directory.CreateDirectory(p);});}catch(Exception ex){Fail(ex);}}
    void DeleteSelected(){var a=Selection();if(a.Length==0)return;if(!Confirm(a.Length+" 件を削除しますか？\n共有フォルダなどではごみ箱に入らず完全削除になる場合があります。\n"+String.Join("\n",a.Select(Path.GetFileName).Take(8))))return;
        try{foreach(string p in a)ExplorerFiles.RejectLink(p);Work(a,r=>{foreach(string p in a)ExplorerFiles.RejectTreeLinks(p);foreach(string p in a){string real=JobPaths.Resolve(p);if(Directory.Exists(p))FileSystem.DeleteDirectory(real,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);else FileSystem.DeleteFile(real,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);r.Add(new KeyValuePair<string,string>(p,null));}});}catch(Exception ex){Fail(ex);}
    }
    async void Work(string[] affected,Action<List<KeyValuePair<string,string>>> action,Action success=null){
        if(working||loading||!approve(affected))return;
        ClosePreviews(affected);
        working=true;Enabled=false;workState(true);info.Text="ファイル操作中…";var changes=new List<KeyValuePair<string,string>>();
        try{await Task.Run(()=>action(changes));if(changes.Count>0&&success!=null)success();}catch(Exception ex){Fail(ex);}
        finally{
            foreach(var pair in changes){
                foreach(var tab in settings.ExplorerLocations){
                    string p=ExplorerFiles.Remap(tab.Path,pair.Key,pair.Value);if(p!=null)tab.Path=p;
                    if(paths.ContainsKey(tab)){p=ExplorerFiles.Remap(paths[tab],pair.Key,pair.Value);if(p==null)paths.Remove(tab);else paths[tab]=p;}
                    views.Remove(tab);tab.RemapNames(pair.Key,pair.Value);
                    tab.CurrentFolder=ExplorerFiles.Remap(tab.CurrentFolder??"",pair.Key,pair.Value)??"";
                    tab.TopPath=ExplorerFiles.Remap(tab.TopPath??"",pair.Key,pair.Value)??"";
                    tab.SelectedPaths=(tab.SelectedPaths??new string[0]).Select(x=>ExplorerFiles.Remap(x,pair.Key,pair.Value)).Where(x=>x!=null).ToArray();
                }
                changed(pair.Key,pair.Value);
            }
            if(changes.Count>0)save();
            working=false;Enabled=true;workState(false);LoadFolder(paths.ContainsKey(LocationTab)?paths[LocationTab]:LocationTab.Path);
        }
    }
}
