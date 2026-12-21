using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;
internal static class BasExpert {
    internal const string PresetName="Beat Saber Expert生成・方向修正・採点・ライティング";
    internal const string OldBat="2. Expert 生成・方向修正・採点・ライティング.bat";
    internal const string ModelName="BAS_LearnedModel_v1.json";
    internal static string Home(Preset p){
        if(!String.IsNullOrWhiteSpace(p.ExpertHome)){if(!Directory.Exists(p.ExpertHome))throw new IOException("指定のAI学習データフォルダがありません: "+p.ExpertHome);return Path.GetFullPath(p.ExpertHome);}
        if(!String.IsNullOrWhiteSpace(p.Bat)){
            string dir=Path.GetDirectoryName(Path.GetFullPath(p.Bat));
            if(!Directory.Exists(dir))throw new IOException("従来のBATフォルダが見つかりません。AI学習データの場所を確認してください: "+dir);
            return dir;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BATLauncher","BAS");
    }
    internal static bool SelectSource(IWin32Window owner,Preset p){
        using(var d=new OpenFileDialog{Title="既存の Expert生成・方向修正・採点・ライティング BATを指定",Filter="BATファイル|*.bat;*.cmd",CheckFileExists=true}){
            if(!String.IsNullOrWhiteSpace(p.Bat))d.FileName=p.Bat;
            if(d.ShowDialog(owner)!=DialogResult.OK)return false;
            p.Bat=d.FileName;return true;
        }
    }
    internal static void Configure(IWin32Window owner,Preset p){
        var answer=MessageBox.Show(owner,"処理元BATを変更しますか？（いいえ：AI学習データの場所を設定）","BAS2設定",MessageBoxButtons.YesNoCancel);if(answer==DialogResult.Cancel)return;if(answer==DialogResult.Yes){SelectSource(owner,p);return;}
        using(var d=new FolderBrowserDialog{Description="BAS_LearnedModel_v1.json がある既存フォルダを指定（従来BATのフォルダなど）",ShowNewFolderButton=true}){
            try{d.SelectedPath=Home(p);}catch{}
            if(d.ShowDialog(owner)==DialogResult.OK)p.ExpertHome=d.SelectedPath;
        }
    }
    internal static string[] Modes={"MIN","HYBRID","AI","ARCADE","TRAIN"};
    internal static string[] Actions={"Keep","Restore","RebuildExpert","Score","LightingOnly","RestoreOnly"};
    internal static string[] Themes={"SKIP","SPRING","SUMMER","AUTUMN","WINTER","GOSPEL","RETRO_MEIJI","RETRO_TAISHO","RETRO_SHOWA","VOCALOID","SENGOKU","RPG","ARCAEA","DEEMO","NOTE_DUAL","NOTE_CHASE","NOTE_FUSION","DARK_TANGO","RESTORE"};
    static ComboBox Combo(string[] values){var c=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};c.Items.AddRange(values);c.SelectedIndex=0;return c;}
    internal static Preset Choose(IWin32Window owner,Preset source){
        using(var d=new Form{Text="Expert生成・方向修正・採点・ライティング（内蔵）",Size=new Size(670,365),StartPosition=FormStartPosition.CenterParent,TopMost=true,BackColor=Color.FromArgb(21,26,35),ForeColor=Color.White,Font=new Font("Yu Gothic UI",11)}){
            var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=7,Padding=new Padding(12)};
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<3;i++)table.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
            table.RowStyles.Add(new RowStyle(SizeType.Absolute,54));table.RowStyles.Add(new RowStyle(SizeType.Absolute,54));table.RowStyles.Add(new RowStyle(SizeType.Percent,100));table.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            var mode=Combo(new[]{"MIN","HYBRID","AI（学習済み）","Arcaea / DEEMO","TRAIN（学習のみ）"});
            var action=Combo(new[]{"復元せず処理","バックアップから復元して開始","Expertを再生成＋方向修正","Expert採点のみ","ライティングのみ","Easy/Normalから復元のみ"});
            var light=Combo(new[]{"スキップ","春","夏","秋","冬","ゴスペル","明治","大正","昭和","ボカロ","戦国","RPG","Arcaea","DEEMO","DUAL","CHASE","FUSION","DARK TANGO","ライティング復元"});
            mode.SelectedIndex=Math.Max(0,Array.IndexOf(Modes,source.ExpertMode));action.SelectedIndex=Math.Max(0,Array.IndexOf(Actions,source.ExpertAction));light.SelectedIndex=Math.Max(0,Array.IndexOf(Themes,source.ExpertTheme));
            table.Controls.Add(new Label{Text="Expert生成方式",Dock=DockStyle.Fill},0,0);table.Controls.Add(mode,1,0);
            table.Controls.Add(new Label{Text="処理内容",Dock=DockStyle.Fill},0,1);table.Controls.Add(action,1,1);
            table.Controls.Add(new Label{Text="ライティング",Dock=DockStyle.Fill},0,2);table.Controls.Add(light,1,2);
            var model=new Label{Text="AI学習データ: "+Path.Combine(Home(source),ModelName),Dock=DockStyle.Fill,AutoEllipsis=true};table.Controls.Add(model,0,3);table.SetColumnSpan(model,2);
            var warning=new Label{Text="採点を伴う処理は従来通り曲ごとに6位（同点含む）まで残し、下位フォルダを削除します。",Dock=DockStyle.Fill,ForeColor=Color.Gold};table.Controls.Add(warning,0,4);table.SetColumnSpan(warning,2);
            var go=new Button{Text="実行",Dock=DockStyle.Fill,DialogResult=DialogResult.OK,BackColor=Color.FromArgb(21,126,81),FlatStyle=FlatStyle.Flat};
            var cancel=new Button{Text="取消",Dock=DockStyle.Fill,DialogResult=DialogResult.Cancel,BackColor=Color.FromArgb(32,40,53),FlatStyle=FlatStyle.Flat};
            table.Controls.Add(cancel,0,6);table.Controls.Add(go,1,6);
            Action refresh=delegate{bool train=mode.SelectedIndex==4;action.Enabled=!train;light.Enabled=!train&&action.SelectedIndex!=3&&action.SelectedIndex!=5;bool rank=!train&&action.SelectedIndex<4;warning.Visible=rank;go.Text=rank?"実行（採点・下位削除あり）":"実行";go.Enabled=train||action.SelectedIndex!=4||light.SelectedIndex!=0;};
            mode.SelectedIndexChanged+=delegate{refresh();};action.SelectedIndexChanged+=delegate{refresh();};light.SelectedIndexChanged+=delegate{refresh();};refresh();
            d.Controls.Add(table);d.AcceptButton=go;d.CancelButton=cancel;
            if(d.ShowDialog(owner)!=DialogResult.OK)return null;
            var result=source.Snapshot();result.ExpertMode=Modes[mode.SelectedIndex];result.ExpertAction=Actions[action.SelectedIndex];result.ExpertTheme=Themes[light.SelectedIndex];return result;
        }
    }
    static void ExtractHost(string path){
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("BasExpertHost.ps1")){
            if(source==null)throw new IOException("内蔵BASホストがありません");
            using(var target=new FileStream(path,FileMode.CreateNew))source.CopyTo(target);
        }
    }
    static string Section(string raw,string name){
        string begin="# === BAS_"+name+"_PS_BEGIN ===",end="# === BAS_"+name+"_PS_END ===";
        int a=raw.IndexOf(begin,StringComparison.Ordinal),b=raw.IndexOf(end,StringComparison.Ordinal);
        if(a<0||b<=a+begin.Length)throw new IOException("BASの処理ブロックが見つかりません: "+name);
        return raw.Substring(a+begin.Length,b-a-begin.Length);
    }
    internal static void PrepareScripts(string bat,string dir){
        // The user's existing implementation stays local. The BAT is data, never launched.
        if(!File.Exists(bat))throw new IOException("元のBAS2 BATが見つかりません。設定で選択してください。");
        string raw=File.ReadAllText(bat,new UTF8Encoding(false,true)).Replace("\r\n","\n");
        string direction=Section(raw,"DIRECTION"),lighting=Section(raw,"LIGHTING");
        const string marker="function Select-BASGlobalAction {";
        if(direction.IndexOf(marker,StringComparison.Ordinal)<0)throw new IOException("このBAS2版は内蔵ホストに未対応です。元BATは変更していません。");
        const string choose=@" 
    if ($env:BAS_INTERNAL_STABILIZE -ne '1' -and $env:BAS_MODE -ne 'RESTORE_FROM_BACKUPS') {
        if ($env:BAS_LAUNCHER_ACTION -in @('Restore','Keep','RebuildExpert','Score')) { $global:backupAction = [string]$env:BAS_LAUNCHER_ACTION; return }
        throw 'Invalid launcher action'
    }
";
        direction=direction.Replace(marker,marker+choose);
        // Convert reported per-map failures into stop conditions before batch ranking.
        direction=direction.Replace("Process-Replace -Folder $path | Out-Null","if (-not (Process-Replace -Folder $path)) { throw \"BAS map failed: $path\" }");
        // An explicit failure to create Expert must not be treated as a normal cycle.
        direction=System.Text.RegularExpressions.Regex.Replace(direction,@"(Expertを生成できませんでした。[^\n]*\n\s*)exit 11","$1exit 1");
        File.WriteAllText(Path.Combine(dir,"Direction.ps1"),direction,new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(dir,"Lighting.ps1"),lighting,new UTF8Encoding(true));
    }
    // Preflight all named maps and audio references, and do not follow filesystem links inside map folders.
    internal static string[] ValidateFolders(IEnumerable<string> inputs){
        var folders=BasInitial.Folders(inputs);
        foreach(var folder in folders){
            ExplorerFiles.RejectTreeLinks(folder);
            var info=BasInitial.Object(BasInitial.Json().DeserializeObject(File.ReadAllText(Path.Combine(folder,"Info.dat"))));
            if(BasInitial.Get(info,"_difficultyBeatmapSets")==null)throw new IOException("未対応 Info.dat: "+folder);
            foreach(var item in BasInitial.ArrayOf(BasInitial.Get(info,"_difficultyBeatmapSets")))
                foreach(var map in BasInitial.ArrayOf(BasInitial.Get(BasInitial.Object(item),"_difficultyBeatmaps")))
                    BasInitial.MapFile(folder,BasInitial.Str(BasInitial.Object(map),"_beatmapFilename"));
            string audio=BasInitial.Str(info,"_songFilename");if(audio.Length>0)BasInitial.MapFile(folder,audio);
        }
        return folders;
    }
    internal static int Run(Preset p,IEnumerable<string> inputs,Action<string> log,Func<bool> stop){
        string[] paths=ValidateFolders(inputs);string home=Home(p);Directory.CreateDirectory(home);
        if(stop())return 130;
        var dir=Path.Combine(Path.GetTempPath(),"BATLauncher-BAS2-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try{
            PrepareScripts(p.Bat,dir);
            string script=Path.Combine(dir,"Host.ps1");ExtractHost(script);
            var start=new ProcessStartInfo{FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+AudioNormalizer.Quote(script),WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            string joined=String.Join(" ",paths.Select(x=>"\""+x+"\""));if(joined.Length>26000)throw new IOException("BAS対象パスが長すぎます。複数回に分けてください。");
            var e=start.EnvironmentVariables;e["BAS_HOME"]=home;e["BAS_PATHS"]=joined;e["BAS_LIGHT_PATHS"]=joined;e["BAS_THIN_MODE"]=p.ExpertMode;
            e["BAS_MODE"]=p.ExpertMode=="TRAIN"?"TRAIN":p.ExpertAction=="RestoreOnly"?"RESTORE_FROM_BACKUPS":"";e["BAS_LAUNCHER_ACTION"]=p.ExpertAction;
            e["BAS_LIGHT_MODE"]=p.ExpertTheme=="RESTORE"?"RESTORE":p.ExpertTheme=="SKIP"?"SKIP":"GENERATE";e["BAS_LIGHT_THEME"]=p.ExpertTheme;
            // No BAT launched. Keep a single PowerShell process, so Add-Type assemblies survive FullStable passes.
            log("BAS2 内蔵 / "+paths.Length+" マップ / "+p.ExpertMode+" / "+p.ExpertAction+" / "+p.ExpertTheme);
            log("AI データ: "+Path.Combine(home,ModelName));
            using(var proc=new Process{StartInfo=start}){
                proc.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs a){if(a.Data!=null)log(a.Data);};
                proc.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs a){if(a.Data!=null)log(a.Data);};
                proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();
                bool requested=false;
                while(!proc.WaitForExit(200)){if(!requested&&stop()){File.WriteAllText(Path.Combine(dir,"stop"),"stop");requested=true;log("現在の処理区間が終わり次第停止します。");}}
                proc.WaitForExit();return proc.ExitCode;
            }
        }finally{try{Directory.Delete(dir,true);}catch{}}
    }
}
