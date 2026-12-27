using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Xml.Serialization;
using System.Globalization;

public class Preset {
    public string Name = "新しい処理";
    public string Bat = "";
    public string Extensions = "*";
    public string WorkingDirectory = "";
    public string Before = "";
    public string After = "";
    public string Input = "";
    public bool Automatic = false;
    public bool PerFile = false;
    public bool Bmax = false;
    public bool NormalizeAudio = false;
    public bool ConvertM4a = false;
    public bool ConvertWav = false;
    public bool GenerateSuno = false;
    public string SunoAccounts="春,夏,秋,冬",SunoCategory="休日",SunoEvent="",SunoSerials="";
    public int SunoCount=5;
    public string WavLegacyBat = "";
    // Private local settings only; never sent over the remote API or committed.
    public string BatPayload="",BatPayloadPath="";
    public bool Cinema = false;
    public int ArtworkKind = 0; // 1 portrait, 2 Cinema landscape
    public bool NativeInitial = false;
    public int InitialEnvironment = 0;
    public bool NativeExpert = false;
    public string ExpertMode="MIN", ExpertAction="Keep", ExpertTheme="SKIP", ExpertHome="";
    internal Preset Snapshot(){return (Preset)MemberwiseClone();}
}
public class Settings {
    public List<Preset> Presets = new List<Preset>();
    public int X = -1, Y = -1, Width = 480, Height = 780;
    public bool Topmost = true;
    public int MenuRevision = 0;
    public string BmaxQueue = "";
    public List<ExplorerLocation> ExplorerLocations=new List<ExplorerLocation>();
    public List<RenameRule> ExplorerRenameHistory=new List<RenameRule>();
    public LauncherAppearance Appearance=new LauncherAppearance();
    public int ExplorerTab=0,ExplorerWidth=760;
    public bool ExplorerExpanded=false, ExplorerHover=false, ExplorerPinned=false;
    public int CompactWidth=0,CompactHeight=0;
    public string ExplorerTextApp="";
    public List<MapColorPreset> MapColorPresets;
    public int MapPaletteRevision;
    public List<MapColorPalette> MapColorPalettes;
    public string MapPaletteSelected="";
    public List<string> MapStageCandidates;
}
static class Program {
    [STAThread] static void Main(string[] args) {
        if(args.Length>0&&args[0]==SunoGenerate.Origin){Environment.ExitCode=SunoGenerate.Native();return;}
        if(args.Length>0&&args[0]=="--normalize-audio"){
            var report=new List<string>();int code=1;
            try{code=AudioNormalizer.Run(args.Skip(1),report.Add,delegate{return false;});}catch(Exception ex){report.Add(ex.Message);}
            MessageBox.Show(String.Join(Environment.NewLine,report.Take(100)), "音楽オートマキシマイズ -13 LUFS");
            Environment.ExitCode=code;return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if((args.Length>0&&args[0]=="--suno-bmax-setup")||String.Equals(Path.GetFileName(Application.ExecutablePath),"SunoBMAXSetup.exe",StringComparison.OrdinalIgnoreCase)){Environment.ExitCode=SunoGenerate.SetupBmax();return;}
        if(args.Length>0&&args[0]=="--apply-update"){OnlineUpdate.Apply(args);return;}
        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) {
            MessageBox.Show(e.Exception.Message, "BAT Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.Run(new Launcher(args));
    }
}
class Launcher : Form {
    static Color Bg {get{return LauncherSkin.Palette.Background;}}
    static Color PanelBg {get{return LauncherSkin.Palette.Panel;}}
    static Color Fg {get{return LauncherSkin.Palette.Text;}}
    static Color Muted {get{return LauncherSkin.Palette.Muted;}}
    static Color Accent {get{return LauncherSkin.Palette.Accent;}}
    static Color Green {get{return LauncherSkin.Palette.Green;}}
    readonly string configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BATLauncher");
    string ConfigFile { get { return Path.Combine(configDir,"settings.xml"); } }
    Settings config;
    List<string> files = new List<string>();
    ListBox fileList = new ListBox();
    FlowLayoutPanel buttons = new FlowLayoutPanel();
    Label status = new Label(), count = new Label(), selected = new Label();
    TextBox log = new TextBox();
    readonly JobCardList jobCards=new JobCardList(true);
    Button logToggle;
    bool textLogVisible;
    Button run, edit, delete, clear, remove, addFiles, addFolder, newPreset, stop, showConsole;
    readonly List<LauncherJob> running = new List<LauncherJob>();
    readonly List<LauncherJob> waiting = new List<LauncherJob>();
    bool pumping;
    readonly List<LauncherJob> history = new List<LauncherJob>();
    JobWindow jobWindow;
    readonly System.Windows.Forms.Timer progressTimer=new System.Windows.Forms.Timer{Interval=120};
    int progressTick;
    int nextJobId = 1;
    bool busy { get { return running.Count > 0||waiting.Count>0||explorerBusy; } }
    TableLayoutPanel root, compactRoot,normalHost;
    ExplorerPane explorer;
    Button explorerFold;
    Button explorerManual, explorerPin;
    readonly System.Windows.Forms.Timer explorerHoverTimer=new System.Windows.Forms.Timer{Interval=100};
    int hoverTicks; bool hoverBlocked, hoverWaitForEntry;
    bool explorerExpanded,explorerBusy,adjustingLayout;
    // Preferred column widths are independent of the actual transient layout.
    // Only a real resize can change them, not an open/close or screen clamp.
    int leftWidth, observedNormalClientWidth=-1;
    const int Seam=36;
    Label compactDrop;
    Button pin, collapse;
    bool compact, restoreMaximized;
    Size fullSize,fullMinimum;
    int fullLeftWidth,fullExplorerWidth,fullDisplayedLeftWidth;
    readonly Size normalMinimum = new Size(355, 700);
    Preset active;
    bool refreshingFiles;
    bool updating;
    ReleaseInfo latestRelease;
    Button updateButton;
    VrKeyboard vrKeyboard;
    RemoteServer remoteServer;
    readonly Dictionary<string,int> remoteRequests=new Dictionary<string,int>();
    ToolStripMenuItem remoteMenu;
    
    string startupWarning = "";
    public Launcher(string[] args,string settingsDirectory=null,bool skipStartupUpdate=false) {
        if(settingsDirectory!=null)configDir=settingsDirectory;
        LoadSettings();
        if(config.MenuRevision<2){UpgradePresets();config.MenuRevision=2;SaveSettings();}
        if(config.MenuRevision<3){
            config.Presets.Add(new Preset{Name="BeatSage BMAX（8画面）",Extensions=".mp3,.m4a,.wav",Bmax=true});
            config.MenuRevision=3;SaveSettings();
        }
        try{
            string bat=AudioNormalizer.InstallBat();
            var audio=config.Presets.FirstOrDefault(x=>x.NormalizeAudio);
            if(audio==null){audio=new Preset{NormalizeAudio=true};config.Presets.Add(audio);}
            audio.Name="音楽オートマキシマイズ (-13 LUFS)";
            audio.Bat=bat;audio.Extensions=AudioNormalizer.Extensions+",folder";audio.Automatic=true;audio.PerFile=false;SaveSettings();
        }catch(Exception ex){startupWarning+=" "+ex.Message;}
        if(!config.Presets.Any(x=>x.Cinema)){config.Presets.Add(new Preset{Name="Cinema 背景動画プロジェクト生成",Extensions=".mp3",Cinema=true,Automatic=true});SaveSettings();}
        if(config.MenuRevision<4){
            var initial=config.Presets.FirstOrDefault(x=>x.Name==BasInitial.PresetName&&String.IsNullOrWhiteSpace(x.Before)&&String.IsNullOrWhiteSpace(x.After));
            if(initial==null){initial=new Preset{Name=BasInitial.PresetName+"（内蔵）",Extensions="folder"};config.Presets.Add(initial);}
            initial.NativeInitial=true;initial.Automatic=true;initial.PerFile=true;initial.Extensions="folder";config.MenuRevision=4;SaveSettings();
        }
        if(config.MenuRevision<5){
            var expert=config.Presets.FirstOrDefault(x=>(x.Name==BasExpert.PresetName||String.Equals(Path.GetFileName(x.Bat),BasExpert.OldBat,StringComparison.OrdinalIgnoreCase))&&String.IsNullOrWhiteSpace(x.Before)&&String.IsNullOrWhiteSpace(x.After));
            if(expert==null){expert=new Preset{Name=BasExpert.PresetName+"（内蔵）",Extensions="folder"};config.Presets.Add(expert);}
            expert.NativeExpert=true;expert.Automatic=true;expert.PerFile=false;expert.Extensions="folder";config.MenuRevision=5;SaveSettings();
        }
        if(config.MenuRevision<6){
            if(!config.Presets.Any(p=>p.ArtworkKind==1))config.Presets.Add(new Preset{Name=CinemaProject.PortraitName,ArtworkKind=1,Extensions=".png,.jpg,.jpeg",Automatic=true});
            if(!config.Presets.Any(p=>p.ArtworkKind==2))config.Presets.Add(new Preset{Name=CinemaProject.WideName,ArtworkKind=2,Extensions=".png,.jpg,.jpeg",Automatic=true});
            config.MenuRevision=6;SaveSettings();
        }
        foreach(var bp in config.Presets.Where(x=>x.Bmax))if(bp.Extensions!=".mp3,.m4a,.wav"){bp.Extensions=".mp3,.m4a,.wav";SaveSettings();}
        if(!config.Presets.Any(x=>x.GenerateSuno)){config.Presets.Add(new Preset{Name="Suno 楽曲生成（試験版）",GenerateSuno=true,Automatic=true,Extensions=""});SaveSettings();}
        if(!config.Presets.Any(x=>x.ConvertM4a)){
            config.Presets.Add(new Preset{Name="M4A → MP3 (320 kbps)",Extensions=".m4a",ConvertM4a=true,Automatic=true,PerFile=true});
            SaveSettings();
        }
        var wavPresets=config.Presets.Where(WavMp3Converter.IsPreset).ToList();
        if(wavPresets.Count==0){var wav=new Preset{Name="WAV → MP3変換"};config.Presets.Insert(0,wav);wavPresets.Add(wav);}
        foreach(var wav in wavPresets)WavMp3Converter.Migrate(wav);
        SaveSettings();
        bool imported=false;
        foreach(var preset in config.Presets){
            try{if(!LocalBatLease.HasCopy(preset)&&LocalBatLease.Capture(preset))imported=true;}
            catch(Exception ex){startupWarning+=" BAT内蔵: "+preset.Name+" / "+ex.Message;}
        }
        if(imported)SaveSettings();
        Text = "BAT Launcher  "+OnlineUpdate.CurrentVersion;
        BackColor = Bg; ForeColor = Fg; Font = new Font("Yu Gothic UI", 10F);
        MinimumSize = new Size(normalMinimum.Width+Seam,normalMinimum.Height); Size = new Size(config.Width+Seam,config.Height);
        leftWidth=Math.Max(MinLeftWidth(Width-ClientSize.Width),config.Width-(Width-ClientSize.Width));
        TopMost = config.Topmost; AllowDrop = true;
        if(config.X!=-1 && Screen.AllScreens.Any(s=>s.WorkingArea.IntersectsWith(new Rectangle(config.X,config.Y,80,80)))) {
            StartPosition=FormStartPosition.Manual; Location=new Point(config.X,config.Y);
        } else StartPosition = FormStartPosition.CenterScreen;
        root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=10,Padding=new Padding(12),BackColor=Bg};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,77));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,210));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,32));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,65));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,140));
        normalHost=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Padding=new Padding(0),Margin=new Padding(0),BackColor=Bg};
        normalHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        normalHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Seam));
        normalHost.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,0));
        normalHost.Controls.Add(root,0,0);
        root.Margin=new Padding(0);
        explorerFold=Make("»\n展\n開",delegate{hoverBlocked=true;hoverTicks=0;SetExplorer(!explorerExpanded);},48);
        explorerFold.Name="explorerFold";explorerFold.AutoSize=false;explorerFold.Dock=DockStyle.Fill;explorerFold.Margin=new Padding(0,4,0,4);
        var seam=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=new Padding(0),Padding=new Padding(0),BackColor=Bg};
        seam.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        seam.RowStyles.Add(new RowStyle(SizeType.Absolute,62));seam.RowStyles.Add(new RowStyle(SizeType.Absolute,46));seam.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        explorerManual=MakeExplorerModeButton("手\n動","explorerManualMode","手動開閉",0);
        explorerPin=MakeExplorerModeButton("常\n時\n開","explorerPinnedMode","エクスプローラー常時開",2);
        var hoverTip=new ToolTip();
        hoverTip.SetToolTip(explorerManual,"手動ON：カーソルで開閉しない。境界ボタンだけで開閉。再クリックで自動開閉");
        hoverTip.SetToolTip(explorerPin,"常時開ON：開いたまま固定。再クリックで自動開閉");
        seam.Controls.Add(explorerPin,0,0);seam.Controls.Add(explorerManual,0,1);seam.Controls.Add(explorerFold,0,2);
        normalHost.Controls.Add(seam,1,0);
        UpdateExplorerModeButtons();
        explorerHoverTimer.Tick+=delegate{CheckExplorerHover();};explorerHoverTimer.Start();
        FormClosed+=delegate{explorerHoverTimer.Dispose();hoverTip.Dispose();};
        Controls.Add(normalHost);
        var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=new Padding(0),BackColor=Bg};
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,92));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,76));
        var title=new Label{Text="BAT Launcher",AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,13,FontStyle.Bold)};
        var appearanceMenu=new ContextMenuStrip();appearanceMenu.Items.Add("外観設定",null,delegate{EditAppearance();});
        remoteMenu=new ToolStripMenuItem("Android 遠隔操作を有効化");remoteMenu.Click+=delegate{RemoteToggle();};appearanceMenu.Items.Add(remoteMenu);
        appearanceMenu.Items.Add("Android ペアリングキー表示",null,delegate{if(remoteServer!=null)RemoteSetup.ShowPairing(this,remoteServer);else MessageBox.Show(this,"遠隔操作を有効化してください。");});
        title.ContextMenuStrip=appearanceMenu;top.Controls.Add(title,0,0);
        FormClosed+=delegate{RemoteStop();appearanceMenu.Dispose();};
        pin=Make("",delegate{TopMost=!TopMost;config.Topmost=TopMost;UpdatePin();SaveSettings();},36);pin.AutoSize=false;pin.Dock=DockStyle.Fill;top.Controls.Add(pin,1,0);UpdatePin();
        collapse=Make("折りたたむ",delegate{SetCompact(true);},36);collapse.AutoSize=false;collapse.Dock=DockStyle.Fill;top.Controls.Add(collapse,2,0);
        root.Controls.Add(top,0,0);
        vrKeyboard=new VrKeyboard(configDir);
        var vrKey=Make("VRキー",delegate{vrKeyboard.Toggle();},36);vrKey.AutoSize=false;vrKey.Dock=DockStyle.Fill;top.Controls.Add(vrKey,3,0);
        FormClosed+=delegate{vrKeyboard.Dispose();};
        var drop=new SkinDropLabel{Text="ここへドラッグ＆ドロップ\nWAV / M4A / MP3 / ZIP / 動画 / フォルダ",TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill,BackColor=Accent,Font=new Font(Font.FontFamily,12,FontStyle.Bold),Margin=new Padding(0,3,0,5)};
        root.Controls.Add(drop,0,1);
        var fileBar=Bar();count.AutoSize=true;count.Margin=new Padding(0,7,8,0);fileBar.Controls.Add(count);
        addFiles=Make("＋ファイル",delegate{using(var d=new OpenFileDialog{Multiselect=true,Filter="すべてのファイル|*.*"})if(d.ShowDialog(this)==DialogResult.OK)Append(d.FileNames);},30);
        addFolder=Make("＋フォルダ",delegate{using(var d=new FolderBrowserDialog())if(d.ShowDialog(this)==DialogResult.OK)Append(new[]{d.SelectedPath});},30);
        fileBar.Controls.Add(addFiles);fileBar.Controls.Add(addFolder);root.Controls.Add(fileBar,0,2);
        fileList.Dock=DockStyle.Fill;fileList.BackColor=PanelBg;fileList.ForeColor=Fg;fileList.BorderStyle=BorderStyle.None;fileList.SelectionMode=SelectionMode.MultiExtended;fileList.HorizontalScrollbar=true;fileList.IntegralHeight=false;root.Controls.Add(fileList,0,3);
        FixFileListHeight();fileList.FontChanged+=delegate{FixFileListHeight();};Shown+=delegate{FixFileListHeight();};
        var controls=Bar();remove=Make("選択解除",delegate{foreach(string p in fileList.SelectedItems.Cast<string>().ToArray())files.Remove(p);RefreshFiles();},34);
        clear=Make("全クリア",delegate{files.Clear();RefreshFiles();},34);
        newPreset=Make("＋処理登録",delegate{EditPreset(null);},34);
        controls.Controls.Add(remove);controls.Controls.Add(clear);controls.Controls.Add(newPreset);var look=Make("外観",EditAppearance,34);look.ContextMenuStrip=appearanceMenu;controls.Controls.Add(look);root.Controls.Add(controls,0,4);
        buttons.Dock=DockStyle.Fill;buttons.AutoScroll=true;buttons.WrapContents=false;buttons.FlowDirection=FlowDirection.TopDown;buttons.BackColor=PanelBg;root.Controls.Add(buttons,0,5);
        buttons.SizeChanged+=delegate{SizeButtons();};
        progressTimer.Tick+=delegate{RefreshProgress();};progressTimer.Start();FormClosed+=delegate{progressTimer.Dispose();};
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=2,Margin=new Padding(0)};
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,26));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,26));
        selected.Dock=DockStyle.Fill;selected.AutoEllipsis=true;selected.ForeColor=Muted;bottom.Controls.Add(selected,0,0);bottom.SetColumnSpan(selected,3);
        bottom.RowStyles.Add(new RowStyle(SizeType.Absolute,24));bottom.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        run=Make("処理開始",delegate{StartRun();},38);run.BackColor=Green;run.Dock=DockStyle.Fill;
        edit=Make("設定",delegate{if(active!=null)EditPreset(active);},38);edit.Dock=DockStyle.Fill;
        delete=Make("登録削除",delegate{DeletePreset();},38);delete.Dock=DockStyle.Fill;
        bottom.Controls.Add(run,0,1);bottom.Controls.Add(edit,1,1);bottom.Controls.Add(delete,2,1);root.Controls.Add(bottom,0,6);
        var statBar=Bar();status.AutoSize=true;status.ForeColor=Muted;status.Margin=new Padding(0,7,5,0);statBar.Controls.Add(status);
        stop=Make("ジョブ一覧",delegate{ShowJobs();},28);statBar.Controls.Add(stop);
        showConsole=Make("操作パネル",delegate{ShowJobs();},28);showConsole.Visible=false;statBar.Controls.Add(showConsole);
        updateButton=Make("更新",delegate{CheckUpdate(true);},28);statBar.Controls.Add(updateButton);
        logToggle=Make("ログ",ToggleLog,28);statBar.Controls.Add(logToggle);root.Controls.Add(statBar,0,7);
        log.Multiline=true;log.ReadOnly=true;log.ScrollBars=ScrollBars.Vertical;log.Dock=DockStyle.Fill;log.BackColor=PanelBg;log.ForeColor=Fg;log.BorderStyle=BorderStyle.None;log.Font=new Font("Yu Gothic UI",9F);
        var logHost=new Panel{Dock=DockStyle.Fill,BackColor=PanelBg};
        logHost.Controls.Add(log);logHost.Controls.Add(jobCards);log.Visible=false;jobCards.BringToFront();
        var logMenu=new ContextMenuStrip();logMenu.Items.Add("カード / 詳細ログ切替",null,delegate{ToggleLog();});
        jobCards.RequestStop=RequestJobStop;
        var stopItem=logMenu.Items.Add("選択ジョブを停止",null,delegate{if(jobCards.SelectedJob!=null)RequestJobStop(jobCards.SelectedJob);});
        logMenu.Opening+=delegate{stopItem.Enabled=!textLogVisible&&jobCards.SelectedJob!=null&&jobCards.SelectedJob.CanStop;};
        jobCards.ContextMenuStrip=logMenu;log.ContextMenuStrip=logMenu;FormClosed+=delegate{logMenu.Dispose();};
        jobCards.DoubleClick+=delegate{if(jobCards.SelectedJob!=null)ShowJobs(jobCards.SelectedJob);};
        jobCards.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter&&jobCards.SelectedJob!=null){ShowJobs(jobCards.SelectedJob);e.Handled=true;e.SuppressKeyPress=true;}else if(e.KeyCode==Keys.Delete&&jobCards.SelectedJob!=null){RequestJobStop(jobCards.SelectedJob);e.Handled=true;e.SuppressKeyPress=true;}};
        root.Controls.Add(logHost,0,8);
        compactRoot=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(6),BackColor=Bg,Visible=false};
        compactRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));compactRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,104));
        compactDrop=new SkinDropLabel{Dock=DockStyle.Fill,BackColor=Accent,ForeColor=Fg,TextAlign=ContentAlignment.MiddleCenter,Font=new Font(Font.FontFamily,11,FontStyle.Bold),Margin=new Padding(0,0,4,0)};
        compactRoot.Controls.Add(compactDrop,0,0);
        var expand=Make("元に戻す",delegate{SetCompact(false);},42);expand.AutoSize=false;expand.Dock=DockStyle.Fill;expand.Margin=new Padding(0);compactRoot.Controls.Add(expand,1,0);
        Controls.Add(compactRoot);BindDrop(normalHost);BindDrop(compactRoot);
        // The explorer has its own drag source. Do not bind its children as Launcher drop targets.
        var miniPlayer=new AudioMiniPlayer();root.Controls.Add(miniPlayer,0,9);
        explorer=new ExplorerPane(config,SaveSettings,Append,ApproveExplorerChange,ApproveMapStatusChange,SetExplorerBusy,ExplorerChanged,miniPlayer);
        explorer.Visible=false;normalHost.Controls.Add(explorer,2,0);
        ResizeEnd+=delegate{if(!adjustingLayout&&WindowState==FormWindowState.Normal){RememberWindowSize();SaveSettings();}};
        fileList.SelectedIndexChanged+=delegate{if(!refreshingFiles)UpdateState();};
        HandleCreated+=delegate{if(LauncherSkin.Current.Material=="Glass"&&LauncherSkin.Current.Acrylic)LauncherSkin.GlassBackdrop.Apply(this,true);};
        Shown+=delegate{ApplyAppearance();TrackNormalGeometry();if(config.ExplorerPinned||(config.ExplorerExpanded&&!config.ExplorerHover))SetExplorer(true);if(!skipStartupUpdate)CheckUpdate(false);};
        FormClosing+=delegate(object s,FormClosingEventArgs e){if(busy||updating){e.Cancel=true;MessageBox.Show(this,"処理中です。BAT終了後に閉じてください。");return;}if(WindowState==FormWindowState.Normal){config.X=Left;config.Y=Top;RememberWindowSize();}explorer.SaveCurrentView();SaveSettings();};
        if(!String.IsNullOrEmpty(startupWarning))WriteLog(startupWarning);
        foreach(string warning in LauncherSkin.SkinWarnings)WriteLog("スキン: "+warning);
        RefreshFiles();Append(args.Where(p=>File.Exists(p)||Directory.Exists(p)));
    }
    void RemoteStop(){
        var server=remoteServer;remoteServer=null;if(server!=null)server.Dispose();
        remoteRequests.Clear();
        if(remoteMenu!=null&&!remoteMenu.IsDisposed)remoteMenu.Text="Android 遠隔操作を有効化";
    }
    void RemoteToggle(){
        if(remoteServer!=null){RemoteStop();WriteLog("Android遠隔操作を停止しました。実行中ジョブは継続します。");return;}
        using(var d=new RemoteSetup(config.ExplorerLocations,config.Presets.Where(p=>!p.GenerateSuno).ToList())){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            try{
                remoteRequests.Clear();
                remoteServer=new RemoteServer(d.Roots,d.Presets,RemoteDispatch);
                remoteMenu.Text="Android 遠隔操作を停止";
                WriteLog("Android遠隔操作を有効化しました（localhost:18765、認証必須）。");
                RemoteSetup.ShowPairing(this,remoteServer);
            }catch(Exception ex){RemoteStop();MessageBox.Show(this,"Android遠隔操作を有効化できません: "+ex.Message);}
        }
    }
    object RemoteDispatch(RemoteServer server,string route,Dictionary<string,object> data){
        var completion=new System.Threading.Tasks.TaskCompletionSource<object>();int pending=0;
        try{
            BeginInvoke(new Action(delegate{
                if(System.Threading.Interlocked.CompareExchange(ref pending,1,0)!=0)return;
                try{
                    if(remoteServer!=server||server.Stopped||IsDisposed)throw new RemoteFault(503,"遠隔操作は停止しています。");
                    completion.SetResult(RemoteOnUi(server,route,data));
                }catch(Exception ex){completion.SetException(ex);}
            }));
        }catch{throw new RemoteFault(503,"Launcherに接続できません。");}
        try{
            if(!completion.Task.Wait(20000)){
                System.Threading.Interlocked.CompareExchange(ref pending,2,0);
                throw new RemoteFault(503,"応答待ち。ジョブ一覧で結果を確認してください。");
            }
            return completion.Task.Result;
        }catch(AggregateException ex){var fault=ex.GetBaseException() as RemoteFault;if(fault!=null)throw fault;throw new RemoteFault(500,"処理に失敗しました。PC側を確認してください。");}
    }
    bool RemoteCanSee(RemoteServer server,LauncherJob job){
        if(remoteRequests.Values.Contains(job.Id))return true;
        if(!server.Presets.Any(p=>p.Owner==job.OwnerPreset))return false;
        try{return job.Inputs.All(x=>RemoteGuard.Contains(RemoteGuard.Canonical(x),server.Roots));}catch{return false;}
    }
    object RemoteOnUi(RemoteServer server,string route,Dictionary<string,object> data){
        if(route=="/v1/state"){
            return new{version=OnlineUpdate.CurrentVersion,computer=Environment.MachineName,
                presets=server.Presets.Where(x=>config.Presets.Contains(x.Owner)&&x.Unchanged()).Select(x=>new{id=x.Id,name=x.Value.Name,extensions=x.Value.Extensions,
                kind=x.Value.NativeExpert?"expert":x.Value.NativeInitial?"initial":x.Value.Bmax?"bmax":x.Value.NormalizeAudio?"normalize":x.Value.ConvertM4a?"bat":x.Value.Cinema?"cinema":x.Value.ArtworkKind!=0?"artwork":"bat",
                mode=x.Value.ExpertMode,action=x.Value.ExpertAction,theme=x.Value.ExpertTheme}).ToArray(),
                jobs=history.Where(j=>RemoteCanSee(server,j)).Reverse().Take(100).Select(j=>{var p=j.Progress;return new{id=j.Id,name=j.Preset.Name,status=j.Status,phase=p.Phase.ToString(),done=p.Done,total=p.Total,label=p.Label,
                    inputs=j.Inputs.Select(Path.GetFileName).ToArray(),canStop=j.CanSafeStop,
                    console=j.Console!=null&&!j.Console.IsDisposed?j.Console.RemotePrompt():null};}).ToArray(),
                imageThemes=ImageLighting.List().Select(t=>new{id=t.Id,name=t.Name}).ToArray(),
                skins=LauncherSkin.Ids.Select((id,i)=>new{id=id,name=LauncherSkin.Names[i]}).ToArray(),skin=LauncherSkin.Current.Material,busy=updating||explorerBusy};
        }
        if(updating||explorerBusy)throw new RemoteFault(409,"PC側の処理が完了してから再試行してください。");
        if(route=="/v1/start")return RemoteStart(server,data);
        if(route=="/v1/skin"){
            string id=RemoteGuard.Text(data,"id",40);
            if(!LauncherSkin.Ids.Contains(id))throw new RemoteFault(400,"スキンがありません。");
            var value=LauncherSkin.EraDefaults(id)??config.Appearance.Copy();value.Material=id;
            config.Appearance=value;ApplyAppearance();SaveSettings();return new{ok=true};
        }
        int jobId=RemoteGuard.Number(data,"id",1,Int32.MaxValue);
        var job=history.FirstOrDefault(j=>j.Id==jobId&&RemoteCanSee(server,j));
        if(job==null)throw new RemoteFault(404,"ジョブがありません。");
        if(route=="/v1/stop"){
            if(job.Stop)return new{ok=true};
            if(!job.CanSafeStop)throw new RemoteFault(409,"このジョブは停止要求できません。");
            job.Stop=true;job.Status="停止要求（未開始分・安全な処理区間）";PumpJobs();return new{ok=true};
        }
        if(route=="/v1/console"){
            if(job.Console==null||job.Console.IsDisposed)throw new RemoteFault(409,"操作パネルがありません。");
            string nonce=RemoteGuard.Text(data,"prompt",64),key=RemoteGuard.Text(data,"key",1);
            if(!job.Console.RemoteChoose(nonce,key))throw new RemoteFault(409,"選択肢が変わったか、既に回答済みです。");
            return new{ok=true};
        }
        throw new RemoteFault(404,"未対応です。");
    }
    object RemoteStart(RemoteServer server,Dictionary<string,object> data){
        string request=RemoteGuard.Text(data,"requestId",36);Guid g;
        if(!Guid.TryParseExact(request,"D",out g))throw new RemoteFault(400,"リクエストIDが不正です。");
        int previous;if(remoteRequests.TryGetValue(request,out previous))return new{id=previous,duplicate=true};
        if(remoteRequests.Count>=5000)throw new RemoteFault(409,"遠隔操作を再有効化してください。");
        object confirm;if(!data.TryGetValue("confirmed",out confirm)||!(confirm is bool)||!(bool)confirm)throw new RemoteFault(400,"処理内容の確認が必要です。");
        var definition=server.Presets.FirstOrDefault(x=>x.Id==RemoteGuard.Text(data,"preset",40));
        if(definition==null||!config.Presets.Contains(definition.Owner)||!definition.Unchanged())throw new RemoteFault(403,"処理が変更されたか、許可されていません。PCで再許可してください。");
        var p=definition.Value.Snapshot();WavMp3Converter.Migrate(p);
        if(p.GenerateSuno)throw new RemoteFault(400,"Suno生成はPCで条件を指定してください。");
        var inputs=RemoteGuard.Paths(data,server.Roots);
        if(!PresetTargets.Visible(new[]{p},inputs).Contains(p))throw new RemoteFault(400,"対象拡張子または件数が処理に一致しません。");
        string wd=null,queue=null;
        if(p.Bmax){
            if(String.IsNullOrWhiteSpace(config.BmaxQueue)||inputs.Any(x=>!File.Exists(x)))throw new RemoteFault(400,"BMAX共有キューまたはMP3/M4A/WAVを確認してください。");queue=config.BmaxQueue;
        }else if(p.ConvertWav){
            try{WavMp3Converter.CheckTools();}catch(Exception ex){throw new RemoteFault(400,ex.Message);}
        }else if(p.ConvertM4a){
            if(!inputs.All(x=>File.Exists(x)&&M4aConverter.IsM4a(x)))throw new RemoteFault(400,"M4Aファイルを指定してください。");
            try{AudioNormalizer.FindTool("ffmpeg");AudioNormalizer.FindTool("ffprobe");}catch{throw new RemoteFault(400,"ffmpeg/ffprobeを確認してください。");}
        }else if(p.NativeInitial){
            if(!inputs.All(Directory.Exists))throw new RemoteFault(400,"譜面フォルダを指定してください。");p.InitialEnvironment=RemoteGuard.Number(data,"environment",0,3);
        }else if(p.NativeExpert){
            if(!inputs.All(Directory.Exists)||!LocalBatLease.Available(p))throw new RemoteFault(400,"譜面フォルダ・処理元BATを確認してください。");
            p.ExpertMode=RemoteGuard.Text(data,"mode",32);p.ExpertAction=RemoteGuard.Text(data,"action",32);p.ExpertTheme=RemoteGuard.Text(data,"theme",32);
            if(!BasExpert.Modes.Contains(p.ExpertMode)||!BasExpert.Actions.Contains(p.ExpertAction)||!BasExpert.ValidTheme(p.ExpertTheme)||p.ExpertMode!="TRAIN"&&p.ExpertAction=="LightingOnly"&&p.ExpertTheme=="SKIP")throw new RemoteFault(400,"Expert設定が不正です。");
        }else if(p.Cinema||p.ArtworkKind!=0){
            var basePreset=CinemaBase();if(basePreset==null||!inputs.All(File.Exists))throw new RemoteFault(400,"AviUtl2 BATまたは対象ファイルを確認してください。");
            LocalBatLease.UseSource(p,basePreset);wd=Path.GetDirectoryName(p.Bat);
        }else{
            if(String.IsNullOrWhiteSpace(p.Bat)||!LocalBatLease.Available(p)||!(p.Bat.EndsWith(".bat",StringComparison.OrdinalIgnoreCase)||p.Bat.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase)))throw new RemoteFault(400,"PC側でBAT/CMDを設定してください。");
            wd=String.IsNullOrWhiteSpace(p.WorkingDirectory)?Path.GetDirectoryName(p.Bat):p.WorkingDirectory;
            if(!Directory.Exists(wd))throw new RemoteFault(400,"作業フォルダがありません。");
            foreach(var batch in p.PerFile?inputs.Select(x=>new[]{x}).ToArray():new[]{inputs}){
                var argv=Lines(p.Before).Concat(batch).Concat(Lines(p.After)).ToArray();
                if(!ValidArgument(p.Bat)||argv.Any(x=>!ValidArgument(x))||p.Bat.Length+argv.Sum(x=>x.Length+3)+64>7900)throw new RemoteFault(400,"BATの引数またはコマンド長に問題があります。");
            }
            if(p.NormalizeAudio)try{AudioNormalizer.FindTool("ffmpeg");AudioNormalizer.FindTool("ffprobe");}catch{throw new RemoteFault(400,"ffmpeg/ffprobeを確認してください。");}
        }
        int id=nextJobId;remoteRequests.Add(request,id);
        try{EnqueueJob(p,inputs,wd,queue,definition.Owner);}
        catch{if(!history.Any(j=>j.Id==id))remoteRequests.Remove(request);throw;}
        WriteLog("Androidからジョブ #"+id+" を受付: "+p.Name);
        return new{id=id,duplicate=false};
    }
    void EditAppearance(){
        using(var d=new AppearanceDialog(config.Appearance)){
            if(d.ShowDialog(this)!=DialogResult.OK||d.Result==null)return;
            config.Appearance=d.Result;ApplyAppearance();SaveSettings();
        }
    }
    void ApplyAppearance(){
        if(observedNormalClientWidth>=0)RememberWindowSize();
        LauncherSkin.Apply(this,config.Appearance,true);
        UpdateExplorerModeButtons();
        if(!compact)MinimumSize=new Size(MinimumSize.Width,AppearanceMinHeight());
        FixFileListHeight();jobCards.RefreshSkin();if(jobWindow!=null&&!jobWindow.IsDisposed)jobWindow.RefreshSkin();RefreshProgress();if(explorer!=null)explorer.RefreshSkinColors();if(vrKeyboard!=null)vrKeyboard.RefreshSkin();
        if(LauncherSkin.Current.Material=="Glass"&&LauncherSkin.Current.Acrylic&&!LauncherSkin.GlassActive)WriteLog("すりガラス背景効果が利用できないため、不透明な質感で表示します。");
        TrackNormalGeometry();
    }
    int AppearanceMinHeight(){return Math.Min(Screen.FromControl(this).WorkingArea.Height,LauncherSkin.Height(normalMinimum.Height));}
    void FixFileListHeight(){
        if(root!=null&&root.RowStyles.Count>3)root.RowStyles[3].Height=fileList.ItemHeight*10+SystemInformation.HorizontalScrollBarHeight+fileList.Margin.Vertical+2;
    }
    void UpdatePin(){pin.Text=TopMost?"最前面 ON":"最前面 OFF";pin.BackColor=TopMost?Accent:PanelBg;}
    // Snapshot expanded geometry only before folding. Compact resizes and
    // background layout/hover ticks must never replace it.
    internal void SetCompact(bool value){
        if(value==compact||adjustingLayout)return;
        if(value){
            restoreMaximized=WindowState==FormWindowState.Maximized;
            if(restoreMaximized)WindowState=FormWindowState.Normal;
            RememberWindowSize();
            fullSize=Size;fullMinimum=MinimumSize;fullLeftWidth=leftWidth;fullExplorerWidth=config.ExplorerWidth;fullDisplayedLeftWidth=explorerExpanded?(int)normalHost.ColumnStyles[0].Width:leftWidth;
            explorer.SaveCurrentView();
        }else RememberWindowSize();
        adjustingLayout=true;hoverTicks=0;
        SuspendLayout();normalHost.SuspendLayout();
        try{
            if(value){
                compact=true;TopMost=true;UpdatePin();
                normalHost.Visible=false;compactRoot.Visible=true;compactRoot.BringToFront();
                MinimumSize=new Size(260,90);MaximizeBox=false;
                int border=Width-ClientSize.Width,caption=Height-ClientSize.Height;
                Size=new Size(config.CompactWidth>0?config.CompactWidth:fullLeftWidth+Seam+border,config.CompactHeight>0?config.CompactHeight:52+caption);
                UpdateCompactText();
            }else{
                compact=false;TopMost=config.Topmost;UpdatePin();compactRoot.Visible=false;
                MaximizeBox=true;leftWidth=fullLeftWidth;config.ExplorerWidth=fullExplorerWidth;
                MinimumSize=new Size(Math.Min(fullMinimum.Width,fullSize.Width),Math.Min(fullMinimum.Height,fullSize.Height));
                if(explorerExpanded)normalHost.ColumnStyles[0].Width=fullDisplayedLeftWidth;
                normalHost.Visible=true;normalHost.BringToFront();FixFileListHeight();
                Size=fullSize;
            }
        }finally{normalHost.ResumeLayout(true);ResumeLayout(true);}
        try{
            if(!value){
                // Restore after child layout and handle recreation, not before.
                Size=fullSize;TrackNormalGeometry();
                if(restoreMaximized)WindowState=FormWindowState.Maximized;
                else{var area=Screen.FromControl(this).WorkingArea;Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Math.Min(Width,area.Width))),Math.Max(area.Top,Math.Min(Top,area.Bottom-Math.Min(Height,area.Height))));}
                // Do not immediately auto-close a previously open explorer
                // merely because the mouse is on the compact restore button.
                hoverWaitForEntry=explorerExpanded;hoverBlocked=!explorerExpanded;
                if(explorerExpanded)explorer.OpenCurrent();
            }
        }finally{adjustingLayout=false;}
        SaveSettings();
    }
    int MinLeftWidth(int border){return Math.Max(315,normalMinimum.Width-border);}
    void TrackNormalGeometry(){
        if(!compact&&WindowState==FormWindowState.Normal)observedNormalClientWidth=ClientSize.Width;
    }
    void RememberWindowSize(){
        if(adjustingLayout||WindowState!=FormWindowState.Normal)return;
        if(compact){config.CompactWidth=Width;config.CompactHeight=Height;return;}
        int client=ClientSize.Width;
        // Reading explorer.Width loses its left/right margins every time.
        // Record actual *column* geometry only when the outer window has
        // really changed since the last settled layout. Screen-fit results,
        // hidden controls and view restoration cannot overwrite preferences.
        if(observedNormalClientWidth>=0&&client!=observedNormalClientWidth){
            int border=Width-client;
            if(explorerExpanded){
                // The first column is absolute while open; window resize
                // changes only the right-side column.
                int displayedLeft=(int)Math.Round(normalHost.ColumnStyles[0].Width);
                config.ExplorerWidth=Math.Max(420,client-Seam-displayedLeft);
            }else{
                leftWidth=Math.Max(MinLeftWidth(border),client-Seam);
                config.Width=leftWidth+border;
            }
        }
        observedNormalClientWidth=client;
        config.Height=Height;
        if(!config.ExplorerHover)config.ExplorerExpanded=explorerExpanded;
    }
    // Pure calculation: screen-fit values must never be written into settings.
    internal static Size FitExplorerColumns(int preferredLeft,int preferredRight,int available,int minimumLeft){
        available=Math.Max(2,available);
        int minLeft=Math.Min(Math.Max(1,minimumLeft),available-1);
        int minRight=Math.Min(420,available-minLeft);
        int left=Math.Max(minLeft,Math.Min(preferredLeft,available-minRight));
        int right=Math.Max(minRight,Math.Min(preferredRight,available-left));
        return new Size(left,right);
    }
    Button MakeExplorerModeButton(string text,string name,string accessible,int mode){
        var b=Make(text,delegate{int current=config.ExplorerPinned?2:config.ExplorerHover?1:0;SetExplorerMode(current==mode?1:mode);},46);
        b.Name=name;b.AccessibleName=accessible;b.AutoSize=false;b.Dock=DockStyle.Fill;
        b.Margin=new Padding(0,1,0,1);b.Padding=new Padding(0);b.TextAlign=ContentAlignment.MiddleCenter;
        b.UseVisualStyleBackColor=false;b.TabStop=true;
        return b;
    }
    void UpdateExplorerModeButtons(){
        if(explorerManual==null||explorerPin==null)return;
        var choices=new[]{explorerManual,explorerPin};
        int mode=config.ExplorerPinned?2:config.ExplorerHover?1:0;
        for(int i=0;i<choices.Length;i++){
            var b=choices[i];
            bool selected=mode==(i==0?0:2);
            b.BackColor=selected?Accent:PanelBg;
            b.ForeColor=LauncherSkin.Ink(b.BackColor,Fg);
            b.AccessibleDescription=selected?"選択中":"未選択";
            b.Invalidate();
        }
        explorerFold.Enabled=!config.ExplorerPinned;
    }
    internal void SetExplorerMode(int mode){
        if(mode<0||mode>2)return;
        config.ExplorerHover=mode==1;config.ExplorerPinned=mode==2;
        UpdateExplorerModeButtons();
        hoverTicks=0;hoverBlocked=true;hoverWaitForEntry=false;
        if(config.ExplorerPinned)SetExplorer(true);
        else if(!config.ExplorerHover)config.ExplorerExpanded=explorerExpanded;
        SaveSettings();
    }
    void CheckExplorerHover(){
        if(config.ExplorerPinned||!config.ExplorerHover||compact||adjustingLayout||explorerBusy||!Visible||WindowState!=FormWindowState.Normal||Application.OpenForms.Cast<Form>().Any(f=>f!=this&&f.Modal)||Control.MouseButtons!=MouseButtons.None){hoverTicks=0;return;}
        if(explorerFold==null||!explorerFold.Visible)return;
        var cursor=Cursor.Position;bool seam=explorerFold.RectangleToScreen(explorerFold.ClientRectangle).Contains(cursor)||explorerManual.RectangleToScreen(explorerManual.ClientRectangle).Contains(cursor)||explorerPin.RectangleToScreen(explorerPin.ClientRectangle).Contains(cursor);
        bool inside=seam||(explorerExpanded&&explorer.RectangleToScreen(explorer.ClientRectangle).Contains(cursor));
        if(hoverWaitForEntry){if(inside)hoverWaitForEntry=false;hoverTicks=0;return;}
        if(hoverBlocked){if(!seam)hoverBlocked=false;hoverTicks=0;return;}
        bool change=explorerExpanded?!inside:seam;
        if(!change){hoverTicks=0;return;}
        if(++hoverTicks<(explorerExpanded?5:2))return;
        hoverTicks=0;SetExplorer(!explorerExpanded,true);
        if(!explorerExpanded)hoverBlocked=true;
    }
    internal void SetExplorer(bool expanded,bool hover=false){
        if(compact||adjustingLayout||expanded==explorerExpanded||(!expanded&&config.ExplorerPinned))return;
        hoverWaitForEntry=false;
        if(WindowState==FormWindowState.Maximized)WindowState=FormWindowState.Normal;
        RememberWindowSize();
        if(!expanded)explorer.SaveCurrentView(!hover);
        adjustingLayout=true;
        SuspendLayout();normalHost.SuspendLayout();
        int targetWidth=Width;
        try{
            var area=Screen.FromControl(this).WorkingArea;
            int border=Width-ClientSize.Width;
            int available=area.Width-border-Seam;
            explorerExpanded=expanded;
            if(expanded){
                var columns=FitExplorerColumns(leftWidth,config.ExplorerWidth,available,MinLeftWidth(border));
                MinimumSize=new Size(Math.Min(area.Width,columns.Width+Seam+420+border),AppearanceMinHeight());
                normalHost.ColumnStyles[0].SizeType=SizeType.Absolute;normalHost.ColumnStyles[0].Width=columns.Width;
                normalHost.ColumnStyles[2].SizeType=SizeType.Percent;normalHost.ColumnStyles[2].Width=100;
                explorer.Visible=true;explorerFold.Text="«\n収\n納";
                targetWidth=Math.Min(area.Width,columns.Width+Seam+columns.Height+border);
            }else{
                explorer.Visible=false;explorerFold.Text="»\n展\n開";
                normalHost.ColumnStyles[0].SizeType=SizeType.Percent;normalHost.ColumnStyles[0].Width=100;
                normalHost.ColumnStyles[2].SizeType=SizeType.Absolute;normalHost.ColumnStyles[2].Width=0;
                MinimumSize=new Size(Math.Min(area.Width,normalMinimum.Width+Seam),AppearanceMinHeight());
                targetWidth=Math.Min(area.Width,leftWidth+Seam+border);
            }
            Width=targetWidth;
            Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Top);
            if(!hover)config.ExplorerExpanded=expanded;
        }finally{
            normalHost.ResumeLayout(true);ResumeLayout(true);
            // Layout and minimum-size changes can trigger intermediate resize
            // events. Store only the final programmatic width as the baseline.
            Width=targetWidth;TrackNormalGeometry();adjustingLayout=false;
        }
        if(!hover)SaveSettings();
        if(expanded)explorer.OpenCurrent();
    }
    bool ApproveExplorerChange(string[] paths){
        if(updating||explorerBusy)return false;
        // Protect both running and queued inputs, scripts and their working folders.
        var locked=running.Concat(waiting).SelectMany(j=>JobScheduling.LockedPaths(j).Concat(new[]{j.Preset.Bat,j.WorkingDirectory,j.BmaxQueue})).Where(x=>!String.IsNullOrWhiteSpace(x)).ToArray();
        if(paths.Any(p=>locked.Any(q=>JobPaths.Overlap(p,q)))){
            MessageBox.Show(this,"実行中・待機中のジョブと重複しています。ジョブ終了後に操作してください。");return false;
        }
        return true;
    }
    bool ApproveMapStatusChange(string path){
        if(updating||explorerBusy)return false;
        if(running.Any(j=>JobScheduling.MapStatusConflicts(j,path))){
            MessageBox.Show(this,"このMP3自体が処理に使用されています。音源転送またはBAT終了後に変更してください。");return false;
        }
        return true;
    }
    void SetExplorerBusy(bool value){explorerBusy=value;UpdateState();if(!value)PumpJobs();}
    void ExplorerChanged(string source,string target){
        // Follow renamed/moved registered paths, or remove deleted entries.
        var chosen=fileList.SelectedItems.Cast<string>().Select(p=>ExplorerFiles.Remap(p,source,target)).Where(p=>p!=null).ToArray();
        files=files.Select(p=>ExplorerFiles.Remap(p,source,target)).Where(p=>p!=null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        RefreshFiles(chosen);
    }
    void UpdateCompactText(){if(compactDrop!=null)compactDrop.Text=busy?"実行 "+running.Count+" / 待機 "+waiting.Count+" · "+files.Count+"件":"ここへドラッグ＆ドロップ · "+files.Count+"件";}
    void LoadSettings(){
        try{if(File.Exists(ConfigFile))using(var f=File.OpenRead(ConfigFile))config=(Settings)new XmlSerializer(typeof(Settings)).Deserialize(f);}
        catch(Exception e){startupWarning="設定読み込み失敗: "+e.Message+" (元の設定はバックアップします)";try{File.Copy(ConfigFile,ConfigFile+".broken-"+DateTime.Now.ToString("yyyyMMddHHmmss"),false);}catch{}}
        if(config==null){config=new Settings();config.Presets.Add(new Preset{Name="WAV → MP3変換",Extensions=".wav"});config.Presets.Add(new Preset{Name="AviUtl2 プロジェクト生成",Extensions=".mp3"});}
    }
    void UpgradePresets(){
        string[] names={"Beat Saber 初期設定・位置水平修正","Beat Saber Expert生成・方向修正・採点・ライティング","YouTube 春夏秋冬 (A)","YouTube 音藝 (B)","YouTube 動画 (C)"};
        string[] bats={"1. 初期設定・位置水平修正 [Beatmap Analysis System].bat","2. Expert 生成・方向修正・採点・ライティング.bat","YouTube_Upload_春夏秋冬.bat","YouTube_Upload_音藝.bat","YouTube_Upload_動画.bat"};
        var dirs=config.Presets.Where(x=>!String.IsNullOrWhiteSpace(x.Bat)).Select(x=>Path.GetDirectoryName(x.Bat)).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // Empty legacy placeholders can be replaced; preserve every configured custom preset.
        config.Presets.RemoveAll(x=>String.IsNullOrWhiteSpace(x.Bat)&&(x.Name=="Beat Saber 譜面処理"||x.Name=="YouTube アップロード"));
        for(int i=0;i<names.Length;i++){
            var existing=config.Presets.FirstOrDefault(x=>String.Equals(Path.GetFileName(x.Bat),bats[i],StringComparison.OrdinalIgnoreCase)||x.Name==names[i]);
            if(existing!=null){
                if(existing.Name=="Beat Saber 譜面処理"||existing.Name=="YouTube アップロード"){existing.Name=names[i];existing.Extensions=i<2?"folder":".mp4,.mkv,.avi,.mov,.webm";}
                continue;
            }
            var paths=dirs.Select(d=>Path.Combine(d,bats[i])).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            config.Presets.Add(new Preset{Name=names[i],Extensions=i<2?"folder":".mp4,.mkv,.avi,.mov,.webm",Bat=paths.Length==1?paths[0]:""});
        }
    }
    void SaveSettings(){try{Directory.CreateDirectory(configDir);string tmp=ConfigFile+".tmp";using(var f=File.Create(tmp))new XmlSerializer(typeof(Settings)).Serialize(f,config);if(File.Exists(ConfigFile))File.Replace(tmp,ConfigFile,ConfigFile+".bak",true);else File.Move(tmp,ConfigFile);}catch(Exception e){MessageBox.Show(this,"設定保存失敗: "+e.Message);}}
    FlowLayoutPanel Bar(){return new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0),BackColor=Bg};}
    Button Make(string t,Action a,int h){var b=new SkinButton{Text=t,Height=LauncherSkin.Height(h),AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=PanelBg,ForeColor=Fg,Margin=new Padding(0,1,4,1),Cursor=Cursors.Hand};b.FlatAppearance.BorderColor=LauncherSkin.Palette.Border;b.Click+=delegate{a();};return b;}
    void BindDrop(Control c){c.AllowDrop=true;c.DragEnter+=DragCheck;c.DragOver+=DragCheck;c.DragDrop+=delegate(object s,DragEventArgs e){if(e.Data.GetDataPresent(DataFormats.FileDrop)){var p=e.Data.GetData(DataFormats.FileDrop) as string[];if(p!=null)Append(p);}};foreach(Control x in c.Controls)BindDrop(x);}
    void DragCheck(object s,DragEventArgs e){e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;}
    void Append(IEnumerable<string> paths){bool valid=false;foreach(string p in paths)if(File.Exists(p)||Directory.Exists(p)){valid=true;if(!files.Contains(p,StringComparer.OrdinalIgnoreCase))files.Add(p);}RefreshFiles();if(compact&&valid)SetCompact(false);}
    bool Matches(Preset p,string f){return PresetTargets.Matches(p,f);}
    // Snapshot only selected rows; an empty selection retains the original all-files behavior.
    string[] TargetInputs(){
        var chosen=fileList.SelectedItems.Cast<string>().ToArray();
        return chosen.Length>0?chosen:files.ToArray();
    }
    void RefreshFiles(IEnumerable<string> selectedPaths=null){
        var chosen=new HashSet<string>(selectedPaths??fileList.SelectedItems.Cast<string>(),StringComparer.OrdinalIgnoreCase);
        refreshingFiles=true;
        fileList.BeginUpdate();
        try{
            fileList.Items.Clear();fileList.Items.AddRange(files.Cast<object>().ToArray());
            for(int i=0;i<fileList.Items.Count;i++)if(chosen.Contains((string)fileList.Items[i]))fileList.SetSelected(i,true);
        }finally{fileList.EndUpdate();refreshingFiles=false;}
        UpdateState();
    }
    Preset[] DisplayPresets(Preset[] valid){
        return config.Presets.Where(p=>valid.Contains(p)||running.Concat(waiting).Any(j=>j.OwnerPreset==p)).ToArray();
    }
    void RefreshProgress(){
        progressTick=(progressTick+1)%100000;
        foreach(var b in buttons.Controls.OfType<OperationButton>())b.Display(WorkProgress.ForPreset((Preset)b.Tag,history),progressTick);
        jobCards.RefreshJobs(history,progressTick);
    }
    void RebuildButtons(){
        var inputs=TargetInputs();
        var visible=PresetTargets.Visible(config.Presets,inputs);
        if(!visible.Contains(active))active=inputs.Length>0?visible.FirstOrDefault():null;
        buttons.SuspendLayout();
        try{
            foreach(Control c in buttons.Controls.Cast<Control>().ToArray())c.Dispose();
            buttons.Controls.Clear();
            foreach(var p in DisplayPresets(visible)){
                Preset item=p;
                bool shared=DirectPythonBatch.SharedWavSource(item,config.Presets)!=null;
                string title=item.Name+(item.ConvertWav||item.GenerateSuno?"  [内蔵]":shared?"  [共通BAT内蔵]":(LocalBatLease.HasCopy(item))?(item.NativeExpert||DirectPythonBatch.StoredKind(item)!=""?"  [内蔵]":"  [BAT保存]"):"")+((item.Bmax?String.IsNullOrEmpty(config.BmaxQueue):(item.Cinema||item.ArtworkKind!=0)?CinemaBase()==null:!item.NativeInitial&&!item.ConvertM4a&&!item.ConvertWav&&!item.GenerateSuno&&String.IsNullOrEmpty(item.Bat))?"  [未設定]":"");
                var b=new OperationButton{Text=title,Height=LauncherSkin.Height(43),FlatStyle=FlatStyle.Flat,ForeColor=Fg,Margin=new Padding(0,1,4,1),Cursor=Cursors.Hand,AutoEllipsis=true};
                b.FlatAppearance.BorderColor=LauncherSkin.Palette.Border;
                b.Click+=delegate{if(PresetTargets.Visible(config.Presets,TargetInputs()).Contains(item)){active=item;UpdateState();}else ShowJobs();};
                b.AutoSize=false;b.TextAlign=ContentAlignment.MiddleLeft;b.BackColor=active==item?Accent:PanelBg;b.Tag=item;buttons.Controls.Add(b);BindDrop(b);
            }
            SizeButtons();RefreshProgress();
        }finally{buttons.ResumeLayout(true);}
    }
    void SizeButtons(){foreach(Control c in buttons.Controls)c.Width=Math.Max(100,buttons.ClientSize.Width-23);}
    void RequestJobStop(LauncherJob job){
        if(job==null||!job.CanStop)return;
        bool force=job.CanForceStop;
        string message=job.Waiting?"開始前のジョブを取り消しますか？":force?
            "このBATと子プロセスを終了します。作成途中のファイルが残る場合があります。終了しますか？":
            "安全な処理区間の終了後、残りの処理を停止しますか？";
        if(MessageBox.Show(this,"#"+job.Id+" "+job.Preset.Name+"\n"+message,"ジョブ停止",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(!job.CanStop)return;
        if(force&&job.CanForceStop){
            try{
                var process=job.Process;
                using(var killer=Process.Start(new ProcessStartInfo{FileName=Path.Combine(Environment.SystemDirectory,"taskkill.exe"),Arguments="/PID "+process.Id+" /T /F",UseShellExecute=false,CreateNoWindow=true})){
                    if(!killer.WaitForExit(5000))throw new IOException("終了要求がタイムアウトしました。");
                    if(killer.ExitCode!=0&&!process.HasExited)throw new IOException("対象プロセスの終了に失敗しました。");
                }
            }catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
        }else if(!job.CanSafeStop)return;
        job.Stop=true;job.Status="停止要求（安全な処理区間・未開始分）";JobLog(job,job.Status);PumpJobs();
    }
    void ToggleLog(){
        textLogVisible=!textLogVisible;log.Visible=textLogVisible;jobCards.Visible=!textLogVisible;
        logToggle.Text=textLogVisible?"カード":"ログ";
        if(textLogVisible){log.BringToFront();log.SelectionStart=log.TextLength;log.ScrollToCaret();}else jobCards.BringToFront();
    }
    void ShowJobs(LauncherJob selectedJob=null){
        if(jobWindow==null||jobWindow.IsDisposed)jobWindow=new JobWindow(history,RequestJobStop);
        if(selectedJob!=null)jobWindow.SelectJob(selectedJob);
        jobWindow.Show();jobWindow.WindowState=FormWindowState.Normal;jobWindow.Activate();
    }
    void UpdateState(){
        var inputs=TargetInputs();
        var visible=PresetTargets.Visible(config.Presets,inputs);
        if(!visible.Contains(active))active=inputs.Length>0?visible.FirstOrDefault():null;
        if(!buttons.Controls.Cast<Control>().Select(c=>c.Tag as Preset).SequenceEqual(DisplayPresets(visible)))RebuildButtons();
        foreach(Control c in buttons.Controls)c.BackColor=c.Tag==active?Accent:PanelBg;RefreshProgress();
        selected.Text=active==null?(inputs.Length>0&&visible.Length==0?"共通の処理なし：対象の種類を選択":"処理を選択"):active.Name+"   "+(active.GenerateSuno?"生成条件選択":active.ConvertWav?"内蔵専用":active.Bmax?"BMAX":active.Automatic?"自動入力":"コンソール表示");
        count.Text=files.Count+" 件"+(fileList.SelectedItems.Count>0?" / 選択 "+inputs.Length:"");
        run.Text="処理開始"+(inputs.Length>0?(active!=null&&active.Bmax?" ("+inputs.Length+"曲 / "+BmaxClient.PatternCount(inputs.Length)+"譜面)":" ("+inputs.Length+"件)"):"");
        if(updateButton!=null){updateButton.Enabled=!busy&&!updating;updateButton.Text=latestRelease!=null&&OnlineUpdate.IsNewer(latestRelease)?"更新あり":"更新";}
        run.Enabled=active!=null&&(inputs.Length>0||active.GenerateSuno)&&!updating&&!explorerBusy;edit.Enabled=active!=null;delete.Enabled=active!=null&&!running.Concat(waiting).Any(j=>j.OwnerPreset==active)&&!active.Bmax&&!active.NormalizeAudio&&!active.ConvertM4a&&!active.ConvertWav&&!active.Cinema&&active.ArtworkKind==0&&!active.NativeInitial&&!active.NativeExpert&&!active.GenerateSuno;
        clear.Enabled=remove.Enabled=addFiles.Enabled=addFolder.Enabled=newPreset.Enabled=true;
        status.Text=busy?"実行 "+running.Count+" / 待機 "+waiting.Count:"待機中";showConsole.Visible=running.Any(j=>j.Console!=null);UpdateCompactText();
    }
    int EnqueueJob(Preset p,string[] inputs,string wd,string queue,Preset owner=null){
        WavMp3Converter.Migrate(p);
        Preset actual=p;string sharedLog=null;
        if(inputs.Length>0&&inputs.All(x=>String.Equals(Path.GetExtension(x),".wav",StringComparison.OrdinalIgnoreCase)||Directory.Exists(x))){
            var shared=DirectPythonBatch.SharedWavSource(p,config.Presets);
            if(shared!=null){
                actual=p.Snapshot();
                LocalBatLease.UseSource(actual,shared);
                wd=String.IsNullOrWhiteSpace(shared.WorkingDirectory)?Path.GetDirectoryName(shared.Bat):shared.WorkingDirectory;
                sharedLog="WAV変換専用の共通Python処理を使用: "+Path.GetFileName(shared.Bat);
            }
        }
        var j=new LauncherJob{Id=nextJobId++,Preset=actual.Snapshot(),OwnerPreset=owner??active??p,Inputs=(string[])inputs.Clone(),Status="順番待ち",Waiting=true,WorkingDirectory=wd,BmaxQueue=queue};
        waiting.Add(j);history.Add(j);
        if(sharedLog!=null)JobLog(j,sharedLog);
        string reason=JobScheduling.WaitingReason(j,waiting,running);
        if(reason!=null){j.Status="順番待ち: "+reason;JobLog(j,j.Status+" / "+inputs.Length+"件");}
        PumpJobs();return j.Id;
    }
    void PumpJobs(){
        if(pumping||explorerBusy)return;
        pumping=true;
        try{
            foreach(var j in waiting.Where(x=>x.Stop).ToArray()){
                waiting.Remove(j);j.Waiting=false;j.Progress=new WorkProgress(WorkPhase.Stopped,0,0,"開始前に停止");j.Status="開始前に停止";JobLog(j,j.Status);
            }
            LauncherJob next;
            while((next=JobScheduling.NextReady(waiting,running))!=null){
                waiting.Remove(next);next.Waiting=false;next.Running=true;next.Progress=new WorkProgress(WorkPhase.Working,0,0,"開始");next.Status="開始";
                running.Add(next);
                JobLog(next,next.Preset.Bmax?"開始 / "+next.Inputs.Length+"曲 / "+BmaxClient.PatternCount(next.Inputs.Length)+"譜面":"開始 / "+next.Inputs.Length+"件");
                RunQueuedJob(next);
            }
            foreach(var j in waiting){
                string reason=JobScheduling.WaitingReason(j,waiting,running);
                string status=reason==null?"順番待ち":"順番待ち: "+reason;
                if(j.Status!=status){j.Status=status;JobLog(j,status);}
            }
        }finally{pumping=false;UpdateState();}
    }
    void EndJob(LauncherJob j,string result,bool error){
        var prev=j.Progress;
        WorkPhase phase=error?WorkPhase.Error:j.Preset.Bmax&&prev.Phase==WorkPhase.Complete?WorkPhase.Complete:j.Stop&&(!j.Preset.Bmax||prev.Phase!=WorkPhase.Attention)?WorkPhase.Stopped:j.Preset.Bmax?prev.Phase:WorkPhase.Complete;
        if(j.Preset.Bmax&&phase!=WorkPhase.Complete&&phase!=WorkPhase.Error&&phase!=WorkPhase.Stopped)phase=WorkPhase.Attention;
        int total=prev.Total,done=phase==WorkPhase.Complete?total:prev.Done;
        string label=phase==WorkPhase.Error?"エラー":phase==WorkPhase.Stopped?"停止":phase==WorkPhase.Attention?"要確認":"完了";
        if(total>0)label+="  "+done+"/"+total;
        if(phase==WorkPhase.Error&&String.IsNullOrEmpty(j.ErrorDetail))j.RecordError(result);
        j.Progress=new WorkProgress(phase,done,total,label);
        j.Status=result;j.Running=false;running.Remove(j);JobLog(j,result);PumpJobs();
    }
    void JobLog(LauncherJob j,string message){j.ObserveLog(message);WriteLog("#"+j.Id+" "+j.Preset.Name+": "+message);}
    void ConfigureBmax(){
        using(var d=new Form{Text="BMAX 共有キュー設定",Width=560,Height=180,StartPosition=FormStartPosition.CenterParent,TopMost=true}){
            var t=new TextBox{Text=config.BmaxQueue,Dock=DockStyle.Top};
            var label=new Label{Text="BMAX Edgeと共通の共有フォルダ（UNCパス）",Dock=DockStyle.Top,Height=35};
            var save=new Button{Text="保存",Dock=DockStyle.Bottom,Height=40,DialogResult=DialogResult.OK};
            d.Controls.Add(t);d.Controls.Add(label);d.Controls.Add(save);d.AcceptButton=save;
            if(d.ShowDialog(this)==DialogResult.OK){string path=t.Text.Trim().Trim('"');if(!path.StartsWith(@"\\")||path.Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries).Length<2){MessageBox.Show(this,"UNC形式の共有パスを指定してください。");return;}config.BmaxQueue=path;SaveSettings();RebuildButtons();UpdateState();}
        }
    }
    void WriteLog(string s){if(IsDisposed)return;if(InvokeRequired){try{BeginInvoke(new Action<string>(WriteLog),s);}catch{}return;}if(log.TextLength>45000)log.Text=log.Text.Substring(log.TextLength-30000);log.AppendText("["+DateTime.Now.ToString("HH:mm:ss")+"] "+s+Environment.NewLine);}
    Preset CinemaBase(){return config.Presets.FirstOrDefault(x=>PresetTargets.IsAviProject(x)&&LocalBatLease.Available(x));}
    void EditPreset(Preset p){if(p!=null&&p.GenerateSuno){if(running.Concat(waiting).Any(j=>j.Preset.GenerateSuno)){MessageBox.Show(this,"Suno生成ジョブが実行・待機中です。");return;}SunoGenerate.Configure(this,config.BmaxQueue);return;}if(WavMp3Converter.Migrate(p))SaveSettings();if(p!=null&&p.ConvertWav){MessageBox.Show(this,"内蔵WAV → MP3 320 kbps。登録BAT不要。タグ・NUMBER・ジャケットを検証し、元WAVと既存MP3を保持します。");return;}if(p!=null&&p.ArtworkKind!=0){MessageBox.Show(this,p.ArtworkKind==1?"縦長画像をショート・フル共通テーマとして更新します。画像名または一緒に選択したMP3からテーマを特定します。":"横長画像をCinema専用テーマとして更新します。画像名または一緒に選択したMP3からテーマを特定します。");return;}if(p!=null&&p.NativeExpert){BasExpert.Configure(this,p);try{LocalBatLease.Capture(p);}catch(Exception ex){MessageBox.Show(this,ex.Message);}SaveSettings();return;}if(p!=null&&p.NativeInitial){MessageBox.Show(this,"内蔵処理：初期設定・位置水平修正。開始時にステージを選択します。従来BATファイルは変更していません。");return;}if(p!=null&&p.Cinema){MessageBox.Show(this,"既存のAviUtl2 プロジェクト生成のBAT設定を使用します。固定：2560×1440 / 60fps、曲頭2秒、曲末3秒。");return;}if(p!=null&&p.ConvertM4a){MessageBox.Show(this,"320 kbps CBR / 同一フォルダ / MP3名は元ファイルと同じ。元M4Aを保持し既存MP3は上書きしません。FFmpegとffprobeが必要です。");return;}if(p!=null&&p.NormalizeAudio){MessageBox.Show(this,"固定: -13 LUFS / True Peak -1 dBTP。FFmpegとffprobeが必要です。対象音楽ファイルを上書きします。");return;}if(p!=null&&p.Bmax){ConfigureBmax();return;}using(var d=new PresetDialog(p??new Preset(),Fg,Bg,PanelBg)){if(d.ShowDialog(this)!=DialogResult.OK)return;var n=d.Result;try{if(p!=null&&String.Equals(n.Bat,p.Bat,StringComparison.OrdinalIgnoreCase)){n.BatPayload=p.BatPayload;n.BatPayloadPath=p.BatPayloadPath;}WavMp3Converter.Migrate(n);LocalBatLease.Capture(n);}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}if(p==null)config.Presets.Add(n);else{config.Presets[config.Presets.IndexOf(p)]=n;foreach(var j in history.Where(j=>j.OwnerPreset==p))j.OwnerPreset=n;}active=n;
        if(p!=null&&String.IsNullOrEmpty(p.Bat)&&!String.IsNullOrEmpty(n.Bat)&&(p.Extensions==".wav"||p.Extensions==".mp3")){var other=config.Presets.FirstOrDefault(x=>x!=n&&!x.Bmax&&String.IsNullOrEmpty(x.Bat)&&x.Extensions==(p.Extensions==".wav"?".mp3":".wav"));if(other!=null&&MessageBox.Show(this,"WAV変換とMP3プロジェクト生成に同じBATを登録しますか？","共通BAT",MessageBoxButtons.YesNo)==DialogResult.Yes)other.Bat=n.Bat;}
        SaveSettings();RebuildButtons();UpdateState();}}
    void DeletePreset(){if(active==null)return;if(running.Concat(waiting).Any(j=>j.OwnerPreset==active)){MessageBox.Show(this,"実行・待機中の工程は削除できません。");return;}if(active.Bmax||active.NormalizeAudio||active.ConvertM4a||active.ConvertWav||active.Cinema||active.ArtworkKind!=0||active.NativeInitial||active.NativeExpert||active.GenerateSuno){MessageBox.Show(this,"組み込み処理は削除できません。");return;}if(MessageBox.Show(this,"登録「"+active.Name+"」を削除しますか？\nBAT自体は削除されません。","登録削除",MessageBoxButtons.YesNo)==DialogResult.Yes){config.Presets.Remove(active);active=null;SaveSettings();RefreshFiles();}}
    static string[] Lines(string s){return (s??"").Replace("\r","").Split('\n').Where(x=>x.Length>0).ToArray();}
    static bool ValidArgument(string s){return s.IndexOfAny(new[]{'"','\r','\n','\0'})<0;}
    async void CheckUpdate(bool interactive){
        if(updating||(interactive&&busy))return;
        string staged=null;
        if(interactive){updating=true;UpdateState();}
        try{
            var release=await System.Threading.Tasks.Task.Run<ReleaseInfo>(new Func<ReleaseInfo>(OnlineUpdate.Check));
            if(IsDisposed)return;
            latestRelease=release;UpdateState();
            if(!interactive){if(OnlineUpdate.IsNewer(release))WriteLog("最新版 "+release.Version+" が利用できます。");return;}
            if(!OnlineUpdate.IsNewer(release)){MessageBox.Show(this,"最新版です: "+OnlineUpdate.CurrentVersion);return;}
            if(MessageBox.Show(this,OnlineUpdate.CurrentVersion+" → "+release.Version+"\n更新して再起動しますか？ 登録済みの設定は保持されます。現在のファイル一覧は再起動時にクリアされます。","オンライン更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            staged=await System.Threading.Tasks.Task.Run<string>(delegate{return OnlineUpdate.Stage(release);});
            if(busy)throw new InvalidOperationException("ジョブ実行中は更新できません。");
            OnlineUpdate.StartHelper(staged,release.LauncherHash);staged=null;
            updating=false;Close();
        }catch(Exception ex){if(!IsDisposed&&interactive)MessageBox.Show(this,"更新できません: "+ex.Message);}
        finally{if(staged!=null)OnlineUpdate.TryDelete(staged);if(interactive)updating=false;if(!IsDisposed)UpdateState();}
    }
    void StartRun(){
        if(active==null||updating||explorerBusy)return;
        var inputs=TargetInputs();
        if(active.GenerateSuno){
            var chosen=SunoGenerate.Choose(this,active,config.BmaxQueue);if(chosen==null)return;
            active.SunoAccounts=chosen.SunoAccounts;active.SunoCategory=chosen.SunoCategory;active.SunoCount=chosen.SunoCount;active.SunoEvent=chosen.SunoEvent;SaveSettings();
            EnqueueJob(chosen,new string[0],null,config.BmaxQueue,active);return;
        }
        if(inputs.Length==0)return;
        if(WavMp3Converter.Migrate(active))SaveSettings();
        if(active.Bmax){StartBmax(active,inputs);return;}
        if(active.ConvertWav){try{WavMp3Converter.CheckTools();EnqueueJob(active,inputs,null,null);}catch(Exception ex){MessageBox.Show(this,ex.Message);}return;}
        if(active.ConvertM4a){
            if(!inputs.All(x=>File.Exists(x)&&M4aConverter.IsM4a(x))){MessageBox.Show(this,"M4Aファイルのみ選択してください。");return;}
            try{AudioNormalizer.FindTool("ffmpeg");AudioNormalizer.FindTool("ffprobe");}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
            EnqueueJob(active,inputs,null,null);return;
        }
        try{if(LocalBatLease.Capture(active))SaveSettings();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
        if(active.NativeExpert){
            if(!inputs.All(Directory.Exists)){MessageBox.Show(this,"譜面フォルダを選択してください。");return;}
            try{
                if(!LocalBatLease.Available(active)){if(!BasExpert.SelectSource(this,active))return;LocalBatLease.Capture(active);SaveSettings();}
                var chosen=BasExpert.Choose(this,active);if(chosen==null)return;
                active.ExpertMode=chosen.ExpertMode;active.ExpertAction=chosen.ExpertAction;active.ExpertTheme=chosen.ExpertTheme;SaveSettings();
                EnqueueJob(chosen,inputs,null,null);
            }catch(Exception ex){MessageBox.Show(this,ex.Message);}return;
        }
        if(active.NativeInitial){
            if(!inputs.All(Directory.Exists)){MessageBox.Show(this,"譜面フォルダを選択してください。");return;}
            int env=BasInitial.Choose(this);if(env<0)return;
            var preset=active.Snapshot();preset.InitialEnvironment=env;EnqueueJob(preset,inputs,null,null);return;
        }
        if(active.ArtworkKind!=0){
            var basePreset=CinemaBase();
            if(basePreset==null){MessageBox.Show(this,"既存のAviUtl2 プロジェクト生成BATを設定してください。");return;}
            if(!inputs.All(File.Exists)||!PresetTargets.ValidProjectInputs(active,inputs)){MessageBox.Show(this,"画像のみ、または画像1枚と同じテーマのMP3を選択してください。");return;}
            try{if(LocalBatLease.Capture(basePreset))SaveSettings();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
            var artwork=active.Snapshot();LocalBatLease.UseSource(artwork,basePreset);
            EnqueueJob(artwork,inputs,Path.GetDirectoryName(artwork.Bat),null);return;
        }
        if(active.Cinema){
            var basePreset=CinemaBase();
            if(basePreset==null){MessageBox.Show(this,"既存のAviUtl2 プロジェクト生成BATを設定してください。");return;}
            if(inputs.Length!=1||!File.Exists(inputs[0])||!Matches(active,inputs[0]))return;
            try{if(LocalBatLease.Capture(basePreset))SaveSettings();}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
            var cinema=active.Snapshot();LocalBatLease.UseSource(cinema,basePreset);
            EnqueueJob(cinema,inputs,Path.GetDirectoryName(cinema.Bat),null);return;
        }
        if(String.IsNullOrWhiteSpace(active.Bat)){EditPreset(active);return;}
        Preset p=active;
        if(!LocalBatLease.Available(p)||!(p.Bat.EndsWith(".bat",StringComparison.OrdinalIgnoreCase)||p.Bat.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase))){MessageBox.Show(this,"BAT/CMDのパスを設定し直してください。");return;}
        if(!inputs.All(f=>Matches(p,f))||!PresetTargets.ValidProjectInputs(p,inputs)){MessageBox.Show(this,"選択した処理に対象外ファイルが含まれています。\n対象拡張子: "+p.Extensions);return;}
        if(inputs.Any(f=>!File.Exists(f)&&!Directory.Exists(f))){MessageBox.Show(this,"存在しないファイルがあります。再登録してください。");return;}
        var jobs=p.PerFile?inputs.Select(f=>new[]{f}).ToArray():new[]{inputs};
        string wd=String.IsNullOrWhiteSpace(p.WorkingDirectory)?Path.GetDirectoryName(p.Bat):p.WorkingDirectory;
        if(!Directory.Exists(wd)){MessageBox.Show(this,"作業フォルダが存在しません。");return;}
        foreach(var job in jobs){var argv=Lines(p.Before).Concat(job).Concat(Lines(p.After)).ToArray();if(!ValidArgument(p.Bat)||argv.Any(x=>!ValidArgument(x))){MessageBox.Show(this,"引数に使用できない引用符または改行が含まれています。");return;}if(p.Bat.Length+argv.Sum(x=>x.Length+3)+64>7900){MessageBox.Show(this,"BATのコマンド長上限に達します。対象を分割するか「1件ずつ実行」を設定してください。");return;}}
        if(p.Name.StartsWith("YouTube",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(p.Bat).StartsWith("YouTube_Upload_",StringComparison.OrdinalIgnoreCase)){
            if(MessageBox.Show(this,"アップロード先："+p.Name+"\nBAT: "+Path.GetFileName(p.Bat)+"\n対象："+inputs.Length+"件\nこのアカウントで開始しますか？","アップロード先確認",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        }
        if(p.NormalizeAudio){
            if(MessageBox.Show(this,"音楽を -13 LUFS に調整し、元ファイルに上書きします。\nフォルダ内の対応音楽も再帰処理します。MP3等は再エンコードされます。\n続行しますか？","音量調整",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            try{AudioNormalizer.FindTool("ffmpeg");AudioNormalizer.FindTool("ffprobe");}catch(Exception ex){MessageBox.Show(this,ex.Message);return;}
        }
        EnqueueJob(p,inputs,wd,null);
    }
    void StartBmax(Preset p,string[] inputs){
        if(String.IsNullOrWhiteSpace(config.BmaxQueue)){ConfigureBmax();return;}
        if(inputs.Any(f=>!File.Exists(f)||!Matches(p,f))){MessageBox.Show(this,"MP3/M4A/WAVファイルを選択してください。");return;}
        EnqueueJob(p,inputs,null,config.BmaxQueue);
    }
    async void RunQueuedJob(LauncherJob state){
        var p=state.Preset;
        WavMp3Converter.Migrate(p);
        var inputs=state.Inputs;
        int done=0;bool error=false;
        string result=null;LocalBatLease lease=null;
        try{
            if(!p.ConvertWav)lease=LocalBatLease.Acquire(p);
            if(inputs.Any(f=>!File.Exists(f)&&!Directory.Exists(f)))throw new IOException("待機中に対象がなくなりました。再登録してください。");
            if(!inputs.All(f=>Matches(p,f))||!PresetTargets.ValidProjectInputs(p,inputs))throw new IOException("待機中に対象の種類が変わりました。");
            if(p.GenerateSuno){
                int code=await System.Threading.Tasks.Task.Run(()=>SunoGenerate.Run(p,state.BmaxQueue,msg=>JobLog(state,msg),()=>state.Stop,(n,total)=>state.Progress=new WorkProgress(WorkPhase.Working,n,total,"Suno生成")));
                if(code==130)state.Stop=true;error=code!=0&&code!=130;result=error?"Suno生成: 要確認":state.Stop?"Suno生成: 停止":"Suno生成: 完了";
            }else if(p.ConvertWav){
                int code=await System.Threading.Tasks.Task.Run(()=>WavMp3Converter.Run(inputs,msg=>JobLog(state,msg),()=>state.Stop,(n,total)=>state.Progress=new WorkProgress(WorkPhase.Working,n,total,"WAV → MP3")));
                if(code==130)state.Stop=true;error=code!=0&&code!=130;result=error?"WAV → MP3: 要確認":state.Stop?"WAV → MP3: 停止":"WAV → MP3: 完了";
            }else if(p.Bmax){
                result=await BmaxClient.Run(state,state.BmaxQueue,delegate(string msg){JobLog(state,msg);},delegate{
                    if(!IsDisposed&&IsHandleCreated)try{BeginInvoke(new Action(PumpJobs));}catch(InvalidOperationException){}
                });
            }else if(p.NativeExpert){
                state.Progress=new WorkProgress(WorkPhase.Working,0,0,"Expert調整・採点");
                int rc=await System.Threading.Tasks.Task.Run(()=>BasExpert.Run(p,inputs,msg=>{
                    if(msg.Contains("FullStable Pass")){var m=System.Text.RegularExpressions.Regex.Match(msg,@"FullStable Pass (\d+)");if(m.Success)state.Progress=new WorkProgress(WorkPhase.Working,0,0,"方向修正 Pass "+m.Groups[1].Value);}
                    else if(msg.Contains("direction / score:"))state.Progress=new WorkProgress(WorkPhase.Working,0,0,"採点後処理");
                    JobLog(state,msg);
                },()=>state.Stop));
                if(rc==130){state.Stop=true;result="停止（安全な処理区間終了）";}
                else if(rc!=0){error=true;JobLog(state,rc==31?"AI学習済みデータが不足しています。TRAINで3組以上学習してください。":"BAS2 終了コード "+rc);}
                else{done=inputs.Length;result="BAS2 内蔵処理完了";}
            }else if(p.NativeInitial){
                done=await System.Threading.Tasks.Task.Run(()=>BasInitial.RunBatch(inputs,p.InitialEnvironment,msg=>JobLog(state,msg),()=>state.Stop,(n,total)=>{state.Progress=new WorkProgress(WorkPhase.Working,n,total,"譜面調整");state.Status="完了 "+n+" / "+total;JobLog(state,"完了 "+n+" / "+total);}));
            }else if(p.ArtworkKind!=0){
                state.Progress=new WorkProgress(WorkPhase.Working,0,0,"画像更新中");
                await System.Threading.Tasks.Task.Run(()=>CinemaProject.UpdateArtwork(p.Bat,p.ArtworkKind,inputs,msg=>JobLog(state,msg)));
                done=inputs.Count(PresetTargets.IsProjectImage);result="画像更新完了 "+done+"件";
            }else if(p.Cinema){
                await System.Threading.Tasks.Task.Run(()=>CinemaProject.Run(p.Bat,inputs[0],msg=>JobLog(state,msg)));done=1;
            }else if(p.ConvertM4a){
                int code=await System.Threading.Tasks.Task.Run(()=>M4aConverter.Run(inputs,msg=>JobLog(state,msg),()=>state.Stop,(n,total)=>state.Progress=new WorkProgress(WorkPhase.Working,n,total,"MP3変換")));
                error=code!=0;result=error?"MP3変換: 一部失敗／要確認":state.Stop?"MP3変換: 停止":"MP3変換: 完了";
            }else if(p.NormalizeAudio){
                explorer.ClosePreviews(inputs);
                int code=await System.Threading.Tasks.Task.Run(()=>AudioNormalizer.Run(inputs,msg=>JobLog(state,msg),()=>state.Stop,(n,total)=>state.Progress=new WorkProgress(WorkPhase.Working,n,total,"音量調整")));
                error=code!=0;
                result=error?"音量調整: 一部失敗／要確認":state.Stop?"音量調整: 停止":"音量調整: 完了";
            }else{
                if(!File.Exists(p.Bat)||!Directory.Exists(state.WorkingDirectory))throw new IOException("待機中にBATまたは作業フォルダがなくなりました。");
                var jobs=p.PerFile?inputs.Select(f=>new[]{f}).ToArray():new[]{inputs};
                foreach(var batch in jobs){
                    if(state.Stop)break;
                    state.Progress=new WorkProgress(WorkPhase.Working,p.PerFile?done:0,p.PerFile?inputs.Length:0,"処理中");state.Status="実行中 "+done+" / "+inputs.Length;
                    int code=await Execute(state,p,state.WorkingDirectory,batch);
                    if(state.Stop&&code!=0)break;
                    if(code!=0){JobLog(state,"終了コード "+code+"。以降の処理は停止しました。");error=true;break;}
                    done+=batch.Length;state.Progress=new WorkProgress(WorkPhase.Working,done,inputs.Length,"処理中");state.Status="完了 "+done+" / "+inputs.Length;JobLog(state,state.Status);
                }
            }
        }catch(Exception e){error=true;JobLog(state,"エラー: "+e.Message);}
        finally{if(lease!=null)lease.Dispose();EndJob(state,error?"エラー／要確認":result??(state.Stop?"停止 "+done+"件":"処理終了 "+done+"件"),error);}
    }
    async System.Threading.Tasks.Task<int> Execute(LauncherJob state,Preset p,string wd,string[] job){
        if(WavMp3Converter.IsPreset(p))throw new InvalidOperationException("WAV → MP3は内蔵専用です。BAT経由の起動を禁止しました。");
        var argv=Lines(p.Before).Concat(job).Concat(Lines(p.After)).ToArray();
        using(var direct=DirectPythonBatch.Prepare(p,wd,argv)){
        ProcessStartInfo start;
        if(direct!=null){start=direct.Start;JobLog(state,"内蔵Python実行（BAT起動なし）");}
        else{
        JobLog(state,"登録BAT実行（互換Python処理なし）: "+Path.GetFileName(p.Bat));
        // cmd expands each environment placeholder once. Quoted paths preserve spaces and shell metacharacters.
        start=new ProcessStartInfo{FileName=Environment.GetEnvironmentVariable("ComSpec")??"cmd.exe",WorkingDirectory=wd,UseShellExecute=false,CreateNoWindow=p.Automatic,RedirectStandardInput=p.Automatic,RedirectStandardOutput=p.Automatic,RedirectStandardError=p.Automatic};
        start.EnvironmentVariables["BL_BATCH"]=p.Bat;
        var parts=new List<string>(); for(int i=0;i<argv.Length;i++){string key="BL_ARG_"+i;start.EnvironmentVariables[key]=argv[i];parts.Add("\"%"+key+"%\"");}
        start.Arguments="/d /v:off /s /c \"\"%BL_BATCH%\" "+String.Join(" ",parts)+"\"";
        if(start.Arguments.Length>7900)throw new InvalidOperationException("コマンド長上限に達しました。");
        if(p.Automatic){var enc=Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);start.StandardOutputEncoding=enc;start.StandardErrorEncoding=enc;}
        }
        if(p.Automatic&&direct!=null){start.StandardOutputEncoding=Encoding.UTF8;start.StandardErrorEncoding=Encoding.UTF8;}
        using(var process=new Process{StartInfo=start}){
            if(p.Automatic){process.OutputDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)JobLog(state,e.Data);};process.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)JobLog(state,"stderr: "+e.Data);};}
            process.Start();state.Process=process;
            if(p.Automatic){process.BeginOutputReadLine();process.BeginErrorReadLine();try{if(!String.IsNullOrEmpty(p.Input))process.StandardInput.Write(p.Input.Replace("\r","").Replace("\n","\r\n").TrimEnd('\r','\n')+"\r\n");process.StandardInput.Close();}catch(IOException){JobLog(state,"標準入力が早期に閉じられました。");}}
            ConsolePanel console=null;
            try{
                if(!p.Automatic){console=new ConsolePanel(process,"#"+state.Id+" "+p.Name);state.Console=console;console.Show();UpdateState();}
                return await System.Threading.Tasks.Task.Run<int>(delegate{process.WaitForExit();return process.ExitCode;});
            }finally{
                if(console!=null&&!console.IsDisposed){console.Finish();console.Dispose();}
                state.Console=null;state.Process=null;UpdateState();
            }
        }
        }
    }
}
class PresetDialog:Form{
    public Preset Result;
    TextBox name,bat,ext,dir,before,after,input;
    CheckBox automatic,perFile;
    public PresetDialog(Preset p,Color fg,Color bg,Color panel){
        Text="処理設定";Font=new Font("Yu Gothic UI",10F);BackColor=bg;ForeColor=fg;Size=new Size(525,710);MinimumSize=new Size(410,480);StartPosition=FormStartPosition.CenterParent;TopMost=true;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};Controls.Add(body);
        name=Field(body,"ボタン名",p.Name,false,panel,fg);
        bat=Field(body,"BAT/CMDの絶対パス",p.Bat,false,panel,fg);
        body.Controls.Add(new Label{Text="対応するPython BATは直接実行。それ以外はBAT保存（従来実行）。",AutoSize=true,MaximumSize=new Size(450,0)});
        var browse=new Button{Text="BATを参照…",AutoSize=true,Height=34};browse.Click+=delegate{using(var d=new OpenFileDialog{Filter="BAT / CMD|*.bat;*.cmd"})if(d.ShowDialog(this)==DialogResult.OK)bat.Text=d.FileName;};body.Controls.Add(browse);
        ext=Field(body,"対象拡張子（例 .wav,.mp3 / folder / *）",p.Extensions,false,panel,fg);
        dir=Field(body,"作業フォルダ（空欄＝BATのフォルダ）",p.WorkingDirectory,false,panel,fg);
        before=Field(body,"ファイルより前に渡す引数（1行＝1引数）",p.Before,true,panel,fg);
        after=Field(body,"ファイルより後に渡す引数（1行＝1引数）",p.After,true,panel,fg);
        automatic=new CheckBox{Text="自動入力モード（コンソール非表示、ログ取得）",Checked=p.Automatic,AutoSize=true};body.Controls.Add(automatic);
        input=Field(body,"自動入力する回答（例：1、次の行に2）",p.Input,true,panel,fg);
        input.Enabled=automatic.Checked;automatic.CheckedChanged+=delegate{input.Enabled=automatic.Checked;};
        perFile=new CheckBox{Text="1件ずつ順番に実行（既定は全件まとめて渡す）",Checked=p.PerFile,AutoSize=true};body.Controls.Add(perFile);
        var save=new Button{Text="保存",Width=200,Height=40};save.Click+=delegate{
            if(String.IsNullOrWhiteSpace(name.Text)){MessageBox.Show(this,"名前を入力してください。");return;}
            string b=bat.Text.Trim().Trim('"');if(b.Length>0&&(!(File.Exists(b)||String.Equals(b,p.Bat,StringComparison.OrdinalIgnoreCase)&&LocalBatLease.HasCopy(p))||!(b.EndsWith(".bat",StringComparison.OrdinalIgnoreCase)||b.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase)))){MessageBox.Show(this,"有効なBAT/CMDを選んでください。");return;}
            Result=new Preset{Name=name.Text.Trim(),Bat=b,Extensions=ext.Text.Trim(),WorkingDirectory=dir.Text.Trim().Trim('"'),Before=before.Text,After=after.Text,Input=input.Text,Automatic=automatic.Checked,PerFile=perFile.Checked};DialogResult=DialogResult.OK;Close();
        };body.Controls.Add(save);body.SizeChanged+=delegate{foreach(Control c in body.Controls)if(c is TextBox)c.Width=Math.Max(180,body.ClientSize.Width-45);};
    }
    TextBox Field(FlowLayoutPanel body,string label,string value,bool multi,Color panel,Color fg){body.Controls.Add(new Label{Text=label,AutoSize=true,Margin=new Padding(0,7,0,0)});var t=new TextBox{Text=value??"",Width=455,Height=multi?54:28,Multiline=multi,ScrollBars=multi?ScrollBars.Vertical:ScrollBars.None,BackColor=panel,ForeColor=fg};body.Controls.Add(t);return t;}
}
