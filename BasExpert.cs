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
    internal static bool ValidTheme(string id){return Themes.Contains(id)||ImageLighting.Find(id)!=null;}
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
            var imageThemes=ImageLighting.List();
            foreach(var theme in imageThemes)light.Items.Add("画像: "+theme.Name);
            var themeIds=Themes.Concat(imageThemes.Select(t=>t.Id)).ToArray();
            mode.SelectedIndex=Math.Max(0,Array.IndexOf(Modes,source.ExpertMode));action.SelectedIndex=Math.Max(0,Array.IndexOf(Actions,source.ExpertAction));light.SelectedIndex=Math.Max(0,Array.IndexOf(themeIds,source.ExpertTheme));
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
            var result=source.Snapshot();result.ExpertMode=Modes[mode.SelectedIndex];result.ExpertAction=Actions[action.SelectedIndex];result.ExpertTheme=themeIds[light.SelectedIndex];return result;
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
    internal static void PrepareScripts(string bat,string dir,bool imageTheme=false){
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
        if(imageTheme)lighting=PatchImageLighting(lighting);
        File.WriteAllText(Path.Combine(dir,"Lighting.ps1"),lighting,new UTF8Encoding(true));
    }

    internal static void ValidateImageTargets(string[] folders){
        foreach(var folder in folders){
            var info=BasInitial.Object(BasInitial.Json().DeserializeObject(File.ReadAllText(Path.Combine(folder,"Info.dat"))));
            foreach(var entry in BasInitial.ArrayOf(BasInitial.Get(info,"_difficultyBeatmapSets"))){
                var set=BasInitial.Object(entry);if(BasInitial.Str(set,"_beatmapCharacteristicName")!="Standard")continue;
                foreach(var map in BasInitial.ArrayOf(BasInitial.Get(set,"_difficultyBeatmaps"))){
                    var m=BasInitial.Object(map);
                    if(!new[]{"Hard","Expert","ExpertPlus"}.Contains(BasInitial.Str(m,"_difficulty")))continue;
                    var data=BasInitial.Object(BasInitial.Json().DeserializeObject(File.ReadAllText(BasInitial.MapFile(folder,BasInitial.Str(m,"_beatmapFilename")))));
                    if(BasInitial.Get(data,"_events")==null)throw new IOException("画像ステージ演出はV2譜面が必要です: "+folder);
                }
            }
        }
    }
    internal static string PatchImageLighting(string lighting){
        const string themeAnchor="function Get-BASThemeSpec {\n    param([string]$Key)";
        const string sceneAnchor="function Process-BASLightingFolder {";
        const string callAnchor="$objectCount += Add-BASTangoScene $data $targetIsV2 $analysis $environmentName $activeTheme";
        if(!lighting.Contains(themeAnchor)||!lighting.Contains(sceneAnchor)||!lighting.Contains(callAnchor)||!lighting.Contains("ConvertTo-BASWinterV2Geometry")||!lighting.Contains("ConvertTo-BASWinterV2Material")||!lighting.Contains("BAS_OBJ_")||!lighting.Contains("BAS_Material_"))
            throw new IOException("このBAS2版は画像演出に未対応です。元BATは変更しません。");
        const string theme=@"
    if ($Key -like 'IMG_*') {
        $p=Get-Content -LiteralPath $env:BAS_IMAGE_THEME_PATH -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($p.Id -ne $Key) { throw 'Image theme ID mismatch' }
        return @{ Key=[string]$p.Scene; Name=[string]$p.Name; P=@($p.P); S=@($p.S); A=@($p.A); Image=$p }
    }
";
        const string scene=@"
function Add-BASImageScene {
    param($Data,[bool]$IsV2,$Analysis,$StageName,$Theme)
    if ($null -eq $Theme.Image) { return 0 }
    if (-not $IsV2) { throw 'Image scene requires V2 DAT' }
    $p=$Theme.Image
    $offset=Get-BASWinterStageOffset $StageName
    if ($null -eq $Data._customData) { Add-BASProperty $Data '_customData' ([pscustomobject]@{}) }
    $cd=$Data._customData
    if ($null -eq $cd._environment) { Add-BASProperty $cd '_environment' @() }
    if ($null -eq $cd._materials) { Add-BASProperty $cd '_materials' ([pscustomobject]@{}) }
    if ($null -eq $cd._customEvents) { Add-BASProperty $cd '_customEvents' @() }
    $objects=New-Object System.Collections.ArrayList
    $events=New-Object System.Collections.ArrayList
    $songBeat=([double]$Analysis.Count-1)*.25
    if ($songBeat -le .1) { throw 'Invalid image scene duration' }
    for($i=0;$i -lt 10;$i++){
        $sample=$p.Columns[$i];$brightness=[double]$sample[3]
        $side=if($i -lt 5){-1}else{1}
        $lane=if($i -lt 5){4-$i}else{$i-5}
        $x=$side*(6.0+([double]$lane*.8))+[double]$offset.X
        $z=14.0+([double]$lane*3.1)+[double]$offset.Z
        $height=1.4+4.2*$brightness
        $material='BAS_Material_Image_'+$i
        $track='BAS_OBJ_IMAGE_'+$i
        $color=@([double]$sample[0],[double]$sample[1],[double]$sample[2],1.0)
        Add-BASProperty $cd._materials $material (ConvertTo-BASWinterV2Material ([pscustomobject]@{shader='Glowing';color=$color}))
        $type=if($p.Layout -eq 'garden'){'Cylinder'}elseif($p.Layout -eq 'night' -or $p.Layout -eq 'snow'){'Sphere'}else{'Cube'}
        $scale=if($type -eq 'Sphere'){@((.55+$brightness),(.55+$brightness),(.55+$brightness))}else{@((.22+$brightness),$height,(.22+$brightness))}
        $y=if($type -eq 'Sphere'){3.5+$brightness*2}else{$height*.5}
        $geo=[pscustomobject]@{geometry=[pscustomobject]@{type=$type;material=$material;collision=$false};position=@($x,($y+[double]$offset.Y),$z);rotation=@(0,0,0);scale=$scale;track=$track}
        [void]$objects.Add((ConvertTo-BASWinterV2Geometry $geo))
        # Additional canopy / ornament distinct from lighting poles.
        $topTrack=$track+'_TOP'
        $topType=if($p.Layout -eq 'architecture'){'Cube'}else{'Sphere'}
        $topScale=if($p.Layout -eq 'garden'){@(1.3,.8,1.3)}else{@(.6,.6,.6)}
        $top=[pscustomobject]@{geometry=[pscustomobject]@{type=$topType;material=$material;collision=$false};position=@($x,($y+$scale[1]*.6+[double]$offset.Y),$z);rotation=@(0,0,0);scale=$topScale;track=$topTrack}
        [void]$objects.Add((ConvertTo-BASWinterV2Geometry $top))
        # Slow, energy-responsive motion: no rapid flicker; keep the play lane clear.
        for($beat=0.0;$beat+8.0 -lt $songBeat-20.0;$beat+=8.0){
            $idx=[int][math]::Min($Analysis.Count-1,$beat*4)
            $energy=[math]::Max(0.0,[math]::Min(1.0,[double]$Analysis.Energy[$idx]))
            $m=1.0+.22*$energy
            $keys=@(@($topScale[0],$topScale[1],$topScale[2],0),@(($topScale[0]*$m),($topScale[1]*$m),($topScale[2]*$m),.5),@($topScale[0],$topScale[1],$topScale[2],1))
            [void]$events.Add([pscustomobject]@{_time=$beat;_type='AnimateTrack';_data=[pscustomobject]@{_track=$topTrack;_duration=8;_scale=$keys;_easing='easeInOutQuad'}})
        }
    }
    $cd._environment=@($cd._environment)+@($objects)
    $cd._customEvents=@($cd._customEvents)+@($events)
    Write-Host ('[Image scene] '+$p.Name+' / '+$p.Layout+' / '+$objects.Count+' objects')
    return $objects.Count
}
";
        lighting=lighting.Replace(themeAnchor,themeAnchor+theme).Replace(sceneAnchor,scene+sceneAnchor);
        return lighting.Replace(callAnchor,callAnchor+"\n        $objectCount += Add-BASImageScene $data $targetIsV2 $analysis $environmentName $activeTheme").Replace("theme=$Theme.Key;","theme=$Theme.Image.Id; image=$Theme.Image.Name;");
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
            var image=ImageLighting.Find(p.ExpertTheme);
            if(!Themes.Contains(p.ExpertTheme)&&image==null)throw new IOException("画像ライティングが見つかりません。再登録してください。");
            if(image!=null)ValidateImageTargets(paths);
            PrepareScripts(p.Bat,dir,image!=null);
            string script=Path.Combine(dir,"Host.ps1");ExtractHost(script);
            var start=new ProcessStartInfo{FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+AudioNormalizer.Quote(script),WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            string joined=String.Join(" ",paths.Select(x=>"\""+x+"\""));if(joined.Length>26000)throw new IOException("BAS対象パスが長すぎます。複数回に分けてください。");
            var e=start.EnvironmentVariables;e["BAS_HOME"]=home;e["BAS_PATHS"]=joined;e["BAS_LIGHT_PATHS"]=joined;e["BAS_THIN_MODE"]=p.ExpertMode;
            e["BAS_MODE"]=p.ExpertMode=="TRAIN"?"TRAIN":p.ExpertAction=="RestoreOnly"?"RESTORE_FROM_BACKUPS":"";e["BAS_LAUNCHER_ACTION"]=p.ExpertAction;
            e["BAS_LIGHT_MODE"]=p.ExpertTheme=="RESTORE"?"RESTORE":p.ExpertTheme=="SKIP"?"SKIP":"GENERATE";e["BAS_LIGHT_THEME"]=p.ExpertTheme;
            if(image!=null){e["BAS_IMAGE_THEME_PATH"]=ImageLighting.Snapshot(image,dir);log("画像演出: "+image.Name+" / "+image.Scene+" / "+image.Layout);}else e.Remove("BAS_IMAGE_THEME_PATH");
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

// Locally registered Cinema artwork palettes. Never upload artwork, paths or settings.
public sealed class ImageLightPreset {
    public string Id {get;set;}
    public string Name {get;set;}
    public string Scene {get;set;}
    public string Layout {get;set;}
    public double[] P {get;set;}
    public double[] S {get;set;}
    public double[] A {get;set;}
    public double[][] Columns {get;set;}
}
internal static class ImageLighting {
    static readonly object sync=new object();
    internal static string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BATLauncher","ImageLighting");
    static System.Web.Script.Serialization.JavaScriptSerializer Json(){return new System.Web.Script.Serialization.JavaScriptSerializer();}
    static double Bright(Color c){return (.213*c.R+.715*c.G+.072*c.B)/255.0;}
    static double[] RGB(Color c){
        double max=Math.Max(c.R,Math.Max(c.G,c.B));double scale=max<140?140/Math.Max(1,max):1;
        return new[]{Math.Min(1,c.R*scale/255.0),Math.Min(1,c.G*scale/255.0),Math.Min(1,c.B*scale/255.0)};
    }
    static double Dist(Color a,Color b){return Math.Sqrt(Math.Pow(a.R-b.R,2)+Math.Pow(a.G-b.G,2)+Math.Pow(a.B-b.B,2));}
    static string Hash(string name){using(var sha=System.Security.Cryptography.SHA256.Create())return String.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(name.ToUpperInvariant())).Take(10).Select(b=>b.ToString("x2")));}
    internal static ImageLightPreset Analyze(string path){
        ExplorerFiles.RejectLink(path);
        using(var source=new Bitmap(path)){
            if(source.Width<=source.Height)throw new IOException("横長画像を指定してください。");
            using(var image=new Bitmap(60,30)){
                using(var g=Graphics.FromImage(image)){g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(source,0,0,60,30);}
                var pixels=new List<Color>();var columns=new List<double[]>();
                for(int x=0;x<60;x++)for(int y=0;y<30;y++)pixels.Add(image.GetPixel(x,y));
                var ranked=pixels.Where(c=>Bright(c)>.09).GroupBy(c=>(c.R/32)*64+(c.G/32)*8+c.B/32)
                    .OrderByDescending(g=>g.Count()*(.5+g.Average(c=>c.GetSaturation()))).Select(g=>Color.FromArgb((int)g.Average(c=>c.R),(int)g.Average(c=>c.G),(int)g.Average(c=>c.B))).ToList();
                if(ranked.Count==0)ranked.Add(Color.FromArgb(90,90,90));
                Color primary=ranked[0], secondary=ranked.Skip(1).FirstOrDefault(c=>Dist(c,primary)>65);
                if(secondary.IsEmpty)secondary=Color.FromArgb(Math.Min(255,primary.R+65),Math.Min(255,primary.G+65),Math.Min(255,primary.B+65));
                Color accent=ranked.OrderByDescending(c=>Dist(c,primary)+Dist(c,secondary)+c.GetSaturation()*60).First();
                if(Dist(accent,primary)<35||Dist(accent,secondary)<35)accent=Color.FromArgb(235,235,235);
                for(int col=0;col<10;col++){
                    var samples=new List<Color>();for(int x=col*6;x<col*6+6;x++)for(int y=0;y<30;y++)samples.Add(image.GetPixel(x,y));
                    var color=Color.FromArgb((int)samples.Average(c=>c.R),(int)samples.Average(c=>c.G),(int)samples.Average(c=>c.B));
                    var rgb=RGB(color);columns.Add(new[]{rgb[0],rgb[1],rgb[2],samples.Select(c=>Bright(c)).Average()});
                }
                string name=Path.GetFileName(path),k=name.ToUpperInvariant();
                string scene="IMAGE", layout="abstract";
                if(System.Text.RegularExpressions.Regex.IsMatch(k,"WINTER|SNOW|冬|雪|氷")){scene="WINTER";layout="snow";}
                else if(System.Text.RegularExpressions.Regex.IsMatch(k,"SPRING|SAKURA|CHERRY BLOSSOM|春|桜")){scene="SPRING";layout="garden";}
                else if(System.Text.RegularExpressions.Regex.IsMatch(k,"SUMMER|SUNFLOWER|夏|向日葵")){scene="SUMMER";layout="garden";}
                else if(System.Text.RegularExpressions.Regex.IsMatch(k,"AUTUMN|HALLOWEEN|秋|紅葉")){scene="AUTUMN";layout="garden";}
                else if(System.Text.RegularExpressions.Regex.IsMatch(k,"TANGO|GOTHIC|ゴシック|タンゴ")){scene="DARK_TANGO";layout="architecture";}
                else if(k.Contains("MEIJI")||k.Contains("明治")){scene="RETRO_MEIJI";layout="architecture";}
                else if(k.Contains("TAISHO")||k.Contains("大正")){scene="RETRO_TAISHO";layout="architecture";}
                else if(k.Contains("SHOWA")||k.Contains("昭和")){scene="RETRO_SHOWA";layout="architecture";}
                else if(pixels.Count(c=>c.G>c.R*1.15&&c.G>c.B*1.12)>pixels.Count*.22){layout="garden";}
                else if(pixels.Select(c=>Bright(c)).Average()<.24){layout="night";}
                else if(pixels.Count(c=>c.GetSaturation()<.20)>pixels.Count*.55){layout="architecture";}
                return new ImageLightPreset{Id="IMG_"+Hash(name),Name=name,Scene=scene,Layout=layout,P=RGB(primary),S=RGB(secondary),A=RGB(accent),Columns=columns.ToArray()};
            }
        }
    }
    internal static bool Valid(ImageLightPreset p){
        if(p==null||String.IsNullOrWhiteSpace(p.Name)||!System.Text.RegularExpressions.Regex.IsMatch(p.Id??"","^IMG_[0-9a-f]{20}$"))return false;
        if(!new[]{"IMAGE","WINTER","SPRING","SUMMER","AUTUMN","DARK_TANGO","RETRO_MEIJI","RETRO_TAISHO","RETRO_SHOWA"}.Contains(p.Scene)||!new[]{"abstract","garden","night","architecture","snow"}.Contains(p.Layout))return false;
        var colors=new[]{p.P,p.S,p.A};
        return colors.All(x=>x!=null&&x.Length==3&&x.All(v=>!Double.IsNaN(v)&&v>=0&&v<=1))&&p.Columns!=null&&p.Columns.Length==10&&p.Columns.All(x=>x!=null&&x.Length==4&&x.All(v=>!Double.IsNaN(v)&&v>=0&&v<=1));
    }
    internal static void Register(string path,Action<string> log){
        var p=Analyze(path);if(!Valid(p))throw new IOException("画像ライティングの解析に失敗しました。");
        lock(sync){
            Directory.CreateDirectory(DirectoryPath);string target=Path.Combine(DirectoryPath,p.Id+".json"),tmp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(tmp,Json().Serialize(p),new UTF8Encoding(false));if(File.Exists(target))File.Replace(tmp,target,null);else File.Move(tmp,target);}
            finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        log("画像ライティング登録: "+p.Name+" / "+p.Scene+" / "+p.Layout);
    }
    internal static ImageLightPreset[] List(){
        if(!Directory.Exists(DirectoryPath))return new ImageLightPreset[0];
        lock(sync){
            var result=new List<ImageLightPreset>();
            foreach(var f in Directory.GetFiles(DirectoryPath,"IMG_*.json")){
                try{ExplorerFiles.RejectLink(f);if(new FileInfo(f).Length>32768)continue;var p=Json().Deserialize<ImageLightPreset>(File.ReadAllText(f));if(Valid(p)&&Path.GetFileNameWithoutExtension(f)==p.Id)result.Add(p);}catch{}
            }
            return result.OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
    }
    internal static ImageLightPreset Find(string id){return List().FirstOrDefault(p=>p.Id==id);}
    internal static string Snapshot(ImageLightPreset p,string dir){
        if(!Valid(p))throw new IOException("画像ライティングの登録が見つかりません。");
        string path=Path.Combine(dir,"image-light.json");File.WriteAllText(path,Json().Serialize(p),new UTF8Encoding(false));return path;
    }
}
