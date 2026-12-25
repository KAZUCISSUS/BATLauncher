using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

public class MapColorPreset {
    public string Name="", Left="#FF3030", Right="#307CFF";
    public override string ToString(){return Name;}
}
internal sealed class MapAppearance {
    internal static readonly string[] Stages=("Default Triangle Nice BigMirror KDA Monstercat CrabRave Dragons Origins Panic Rocket GreenDay GreenDayGrenade Timbaland FitBeat LinkinPark BTS Kaleidoscope Interscope Skrillex Billie Halloween Gaga Halloween2 GlassDesert Weave Pyro EDM TheSecond Lizzo TheWeeknd RockMixtape Dragons2 Panic2 Queen LinkinPark2 TheRollingStones Lattice DaftPunk HipHop Collider Britney Monstercat2 Metallica Grid Coldplay").Split(' ').Select(x=>x+"Environment").ToArray();
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216,RecursionLimit=128};
    internal string InfoPath, MapPath, CharacteristicName;
    string original;
    Dictionary<string,object> root,row;
    List<Dictionary<string,object>> all=new List<Dictionary<string,object>>();
    Dictionary<string,string> characteristic=new Dictionary<string,string>();
    internal bool Legacy;
    bool completeFolder;
    static Dictionary<string,object> Obj(object o){return o as Dictionary<string,object>;}
    static object Get(Dictionary<string,object> d,string k){object v;return d!=null&&d.TryGetValue(k,out v)?v:null;}
    static string Str(Dictionary<string,object> d,string k){return Get(d,k) as string??"";}
    static List<object> Arr(object o){var a=o as IEnumerable;return a!=null&&!(o is string)&&!(o is IDictionary)?a.Cast<object>().ToList():new List<object>();}
    static int Idx(Dictionary<string,object> d,string k,int fallback){int i;return Int32.TryParse(Convert.ToString(Get(d,k),CultureInfo.InvariantCulture),out i)?i:fallback;}
    static string FindInfo(string path){return Directory.EnumerateFiles(Path.GetDirectoryName(path)).FirstOrDefault(p=>String.Equals(Path.GetFileName(p),"Info.dat",StringComparison.OrdinalIgnoreCase));}
    internal static MapAppearance TryOpen(string path){try{return Open(path);}catch{return null;}}
    internal static MapAppearance Open(string path){
        if(!File.Exists(path)||!Path.GetExtension(path).Equals(".dat",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(path).Equals("Info.dat",StringComparison.OrdinalIgnoreCase))return null;
        var m=new MapAppearance{MapPath=Path.GetFullPath(path)};
        m.InfoPath=FindInfo(m.MapPath);if(m.InfoPath==null)return null;
        ExplorerFiles.RejectLink(m.InfoPath);ExplorerFiles.RejectLink(m.MapPath);
        m.original=File.ReadAllText(m.InfoPath);m.root=Obj(m.json.DeserializeObject(m.original));if(m.root==null)return null;
        string version=Str(m.root,"_version");
        if(version!="2.0.0"&&version!="2.1.0")return null;
        m.Legacy=version=="2.0.0";
        var hits=new List<Dictionary<string,object>>();
        foreach(var s in Arr(Get(m.root,"_difficultyBeatmapSets"))){
            var set=Obj(s);var mode=Str(set,"_beatmapCharacteristicName");
            foreach(var b in Arr(Get(set,"_difficultyBeatmaps"))){
                var d=Obj(b);if(d==null)continue;m.all.Add(d);
                if(String.Equals(mode,"360Degree",StringComparison.OrdinalIgnoreCase)||String.Equals(mode,"90Degree",StringComparison.OrdinalIgnoreCase))m.characteristic[m.all.Count.ToString()]=mode;
                string f=Str(d,"_beatmapFilename");
                if(f.Length>0&&String.Equals(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(m.InfoPath),f)),m.MapPath,StringComparison.OrdinalIgnoreCase)){hits.Add(d);m.CharacteristicName=mode;}
            }
        }
        if(hits.Count!=1||!String.Equals(Str(hits[0],"_difficulty"),"Expert",StringComparison.OrdinalIgnoreCase))return null;
        m.row=hits[0];return m;
    }
    // A folder is eligible only when all three required files exist at its
    // top level. The map filename comes from Info.dat, never a naming guess.
    internal static MapAppearance[] OpenFolder(string folder){
        if(String.IsNullOrWhiteSpace(folder)||!Directory.Exists(folder))return new MapAppearance[0];
        folder=Path.GetFullPath(folder);
        string info=Path.Combine(folder,"Info.dat"),song=Path.Combine(folder,"song.ogg");
        if(!File.Exists(info)||!File.Exists(song))return new MapAppearance[0];
        ExplorerFiles.RejectLink(folder);ExplorerFiles.RejectLink(info);ExplorerFiles.RejectLink(song);
        var reader=new MapAppearance();
        var data=Obj(reader.json.DeserializeObject(File.ReadAllText(info)));
        string version=Str(data,"_version");if(version!="2.0.0"&&version!="2.1.0")return new MapAppearance[0];
        var result=new List<MapAppearance>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in Arr(Get(data,"_difficultyBeatmapSets"))){
            foreach(var item in Arr(Get(Obj(value),"_difficultyBeatmaps"))){
                var difficulty=Obj(item);
                if(!String.Equals(Str(difficulty,"_difficulty"),"Expert",StringComparison.OrdinalIgnoreCase))continue;
                string name=Str(difficulty,"_beatmapFilename");
                // Reject rooted, traversal and nested references: settings are
                // available only for a complete map in this exact folder.
                if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||Path.GetFileName(name)!=name||
                    !Path.GetExtension(name).Equals(".dat",StringComparison.OrdinalIgnoreCase)||!seen.Add(name))continue;
                var map=TryOpen(Path.Combine(folder,name));
                if(map!=null){map.completeFolder=true;result.Add(map);}
            }
        }
        return result.OrderByDescending(m=>String.Equals(m.CharacteristicName,"Standard",StringComparison.OrdinalIgnoreCase)).ThenBy(m=>m.CharacteristicName,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    // Selected folder wins. Inside a map folder, no file selection is needed;
    // the old exact Expert selection can still disambiguate multiple Expert maps.
    internal static MapAppearance[] ForExplorer(string current,string[] selected){
        if(selected==null)return new MapAppearance[0];
        if(selected.Length>1){
            var result=new List<MapAppearance>();
            foreach(string selectedPath in selected.Distinct(StringComparer.OrdinalIgnoreCase)){
                // Incomplete, malformed, nonfolder and inaccessible selections
                // are omitted independently; they must not hide valid folders.
                try{if(Directory.Exists(selectedPath))result.AddRange(OpenFolder(selectedPath));}catch{}
            }
            return result.GroupBy(m=>m.MapPath,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToArray();
        }
        string path=selected.Length==1?selected[0]:null;
        bool selectedFolder=path!=null&&Directory.Exists(path);
        var maps=OpenFolder(selectedFolder?path:current);
        if(path!=null&&!selectedFolder){
            var exact=maps.FirstOrDefault(m=>String.Equals(m.MapPath,path,StringComparison.OrdinalIgnoreCase));
            if(exact!=null)return new[]{exact};
        }
        return maps;
    }
    internal static MapAppearance[] TryForExplorer(string current,string[] selected){
        try{return ForExplorer(current,selected);}catch{return new MapAppearance[0];}
    }
    internal static bool CanEditInExplorer(string current,string[] selected){return TryForExplorer(current,selected).Length>0;}
    internal string Stage{
        get{
            var stages=Arr(Get(root,"_environmentNames"));int i=Idx(row,"_environmentNameIdx",-1);
            if(i>=0&&i<stages.Count&&stages[i] is string)return (string)stages[i];
            int n=all.IndexOf(row)+1;
            string fallback=Str(root,characteristic.ContainsKey(n.ToString())?"_allDirectionsEnvironmentName":"_environmentName");
            return fallback.Length>0?fallback:"DefaultEnvironment";
        }
    }
    internal decimal Njs {get{decimal v;return Decimal.TryParse(Convert.ToString(Get(row,"_noteJumpMovementSpeed"),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out v)?v:12;}}
    static string Hex(object value){
        var d=Obj(value);if(d==null)return "";double r,g,b;
        if(!Double.TryParse(Convert.ToString(Get(d,"r"),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out r)||!Double.TryParse(Convert.ToString(Get(d,"g"),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out g)||!Double.TryParse(Convert.ToString(Get(d,"b"),CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out b))return "";
        return String.Format("#{0:X2}{1:X2}{2:X2}",Channel(r),Channel(g),Channel(b));
    }
    static int Channel(double d){return (int)Math.Round(Math.Max(0,Math.Min(1,d))*255);}
    internal static Color ParseColor(string text){string s=(text??"").Trim();if(s.StartsWith("#"))s=s.Substring(1);int n;if(s.Length!=6||!Int32.TryParse(s,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out n))throw new ArgumentException("カラーコードは #RRGGBB 形式で指定してください。");return Color.FromArgb((n>>16)&255,(n>>8)&255,n&255);}
    static Dictionary<string,object> RGB(string s){var c=ParseColor(s);return new Dictionary<string,object>{{"r",c.R/255.0},{"g",c.G/255.0},{"b",c.B/255.0},{"a",1}};}
    Dictionary<string,object> NativeScheme(){var schemes=Arr(Get(root,"_colorSchemes"));int i=Idx(row,"_beatmapColorSchemeIdx",-1);return i>=0&&i<schemes.Count?Obj(schemes[i]):null;}
    internal string Saber(bool left){var data=Obj(Get(row,"_customData"));string h=Hex(Get(data,left?"_colorLeft":"_colorRight"));if(h!="")return h;return Hex(Get(Obj(Get(NativeScheme(),"colorScheme")),left?"saberAColor":"saberBColor"));}
    static void ValidateChange(string left,string right,decimal? speed){
        if(left!=null||right!=null){
            if(left==null||right==null)throw new ArgumentException("左右両方の色を指定してください。");
            ParseColor(left);ParseColor(right);
        }
        if(speed.HasValue&&(speed.Value<=0||speed.Value>100))throw new ArgumentException("NJS は 0 より大きく100以下で指定してください。");
    }
    void ValidateSnapshot(){
        if(!File.Exists(InfoPath)||!File.Exists(MapPath))throw new IOException("Info.dat または Expert 譜面が見つかりません。");
        ExplorerFiles.RejectLink(InfoPath);ExplorerFiles.RejectLink(MapPath);
        if(completeFolder){
            string folder=Path.GetDirectoryName(InfoPath),song=Path.Combine(folder,"song.ogg");
            if(!File.Exists(song))throw new IOException("song.ogg が見つかりません。");
            ExplorerFiles.RejectLink(folder);ExplorerFiles.RejectLink(song);
        }
        if(File.ReadAllText(InfoPath)!=original)throw new IOException("Info.dat が他の処理で変更されました。開き直してください。");
    }
    // Preflight every chosen folder before touching any file. One Expert per
    // Info.dat avoids stale snapshots and multiple writes to the same metadata.
    // A later I/O failure is reported per folder; successful files retain backups.
    internal static string[] ApplyBatch(MapAppearance[] maps,string left,string right,string stage,decimal? speed){
        ValidateChange(left,right,speed);
        if(maps==null||maps.Length==0)throw new ArgumentException("対象譜面がありません。");
        if(maps.GroupBy(m=>m.InfoPath,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1))throw new ArgumentException("同じフォルダのExpert譜面を複数指定できません。");
        foreach(var map in maps){
            try{map.ValidateSnapshot();if(left!=null&&Get(map.row,"_customData")!=null&&Obj(Get(map.row,"_customData"))==null)throw new IOException("未対応の customData です。");}
            catch(Exception ex){throw new IOException(Path.GetDirectoryName(map.InfoPath)+" / "+ex.Message);}
        }
        var failures=new List<string>();
        foreach(var map in maps){
            try{map.Apply(left,right,stage,speed);}
            catch(Exception ex){failures.Add(Path.GetDirectoryName(map.InfoPath)+" / "+ex.Message);}
        }
        return failures.ToArray();
    }
    internal void Apply(string left,string right,string stage,decimal? speed){
        if(left==null&&right==null&&stage==null&&!speed.HasValue)return;
        ValidateChange(left,right,speed);ValidateSnapshot();
        if(left!=null||right!=null){
            if(left==null||right==null)throw new ArgumentException("左右両方の色を指定してください。");
            var l=RGB(left);var r=RGB(right);
            var custom=Obj(Get(row,"_customData"));if(custom==null){if(Get(row,"_customData")!=null)throw new IOException("未対応の customData です。");row["_customData"]=custom=new Dictionary<string,object>();}
            custom["_colorLeft"]=l;custom["_colorRight"]=r;
            // Keep any native override isolated from other difficulties.
            var native=NativeScheme();
            if(native!=null&&Get(native,"useOverride") is bool&&(bool)Get(native,"useOverride")&&Obj(Get(native,"colorScheme"))!=null){
                var copy=Obj(json.DeserializeObject(json.Serialize(native)));var scheme=Obj(Get(copy,"colorScheme"));
                scheme["saberAColor"]=l;scheme["saberBColor"]=r;
                var schemes=Arr(Get(root,"_colorSchemes"));int index=Idx(row,"_beatmapColorSchemeIdx",-1);
                if(all.Any(d=>!Object.ReferenceEquals(d,row)&&Idx(d,"_beatmapColorSchemeIdx",-1)==index)){index=schemes.Count;schemes.Add(copy);}else schemes[index]=copy;
                root["_colorSchemes"]=schemes;row["_beatmapColorSchemeIdx"]=index;
            }
        }
        if(stage!=null&&stage!=Stage){
            // Migrate the old global stage to explicit per-difficulty references.
            // Existing references and the legacy fallback are retained.
            var stages=Arr(Get(root,"_environmentNames"));
            foreach(var d in all){
                int i=Idx(d,"_environmentNameIdx",-1);if(i>=0&&i<stages.Count)continue;
                string old=Str(root,characteristic.ContainsKey((all.IndexOf(d)+1).ToString())?"_allDirectionsEnvironmentName":"_environmentName");
                if(old=="")old="DefaultEnvironment";
                if(!stages.Contains(old))stages.Add(old);d["_environmentNameIdx"]=stages.IndexOf(old);
            }
            if(!stages.Contains(stage))stages.Add(stage);
            root["_environmentNames"]=stages;row["_environmentNameIdx"]=stages.IndexOf(stage);
            if(Legacy){root["_version"]="2.1.0";if(Get(root,"_colorSchemes")==null)root["_colorSchemes"]=new object[0];foreach(var d in all)if(Get(d,"_beatmapColorSchemeIdx")==null)d["_beatmapColorSchemeIdx"]=-1;}
        }
        if(speed.HasValue){if(speed.Value<=0||speed.Value>100)throw new ArgumentException("NJS は 0 より大きく100以下で指定してください。");row["_noteJumpMovementSpeed"]=speed.Value;}
        ValidateSnapshot();
        string temp=InfoPath+".launcher-"+Guid.NewGuid().ToString("N")+".tmp", backup=InfoPath+".backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        try{File.WriteAllText(temp,json.Serialize(root),new UTF8Encoding(false));File.Replace(temp,InfoPath,backup);original=File.ReadAllText(InfoPath);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static List<MapColorPreset> DefaultPresets(){return new List<MapColorPreset>{new MapColorPreset{Name="赤 / 青"},new MapColorPreset{Name="黄 / ピンク",Left="#FFD329",Right="#FF55AA"},new MapColorPreset{Name="白 / 紫",Left="#FFFFFF",Right="#9A55FF"}};}
}
internal sealed class MapAppearanceDialog : Form {
    static readonly Color Bg=Color.FromArgb(21,26,35), Panel=Color.FromArgb(32,40,53), Fg=Color.FromArgb(237,242,250);
    readonly MapAppearance map;readonly MapAppearance[] maps;readonly Settings settings;readonly Action save;readonly Func<string[],bool> approve;
    readonly ComboBox presets=new ComboBox(),stage=new ComboBox();
    readonly TextBox name=new TextBox(),left=new TextBox(),right=new TextBox(),njs=new TextBox();
    readonly CheckBox useColors=new CheckBox(),useStage=new CheckBox(),useSpeed=new CheckBox();
    readonly Button leftSwatch=new Button(),rightSwatch=new Button();
    static string Common(IEnumerable<string> items){var values=items.Distinct().ToArray();return values.Length==1?values[0]:"";}
    public MapAppearanceDialog(MapAppearance[] targets,Settings s,Action persist,Func<string[],bool> canChange){
        if(targets==null||targets.Length==0)throw new ArgumentException("対象譜面がありません。");
        maps=targets;var m=targets[0];map=m;settings=s;save=persist;approve=canChange;
        bool batch=maps.Length>1;
        string commonStage=Common(maps.Select(x=>x.Stage)),commonNjs=Common(maps.Select(x=>x.Njs.ToString(CultureInfo.InvariantCulture)));
        if(settings.MapColorPresets==null)settings.MapColorPresets=MapAppearance.DefaultPresets();
        if(settings.MapStageCandidates==null)settings.MapStageCandidates=MapAppearance.Stages.ToList();
        Text=batch?"Expert 譜面一括設定（"+maps.Length+" フォルダ）":"Expert 譜面設定";Size=new Size(620,510);MinimumSize=new Size(550,510);StartPosition=FormStartPosition.CenterParent;BackColor=Bg;ForeColor=Fg;Font=new Font("Yu Gothic UI",11);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=10,Padding=new Padding(10),AutoScroll=true};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,115));
        for(int i=0;i<9;i++)body.RowStyles.Add(new RowStyle(SizeType.Absolute,i==8?62:38));body.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(body);
        var heading=LabelFor(batch?maps.Length+" フォルダ / Expert限定":Path.GetFileName(m.MapPath)+"  /  "+m.Stage);body.Controls.Add(heading,0,0);body.SetColumnSpan(heading,batch?2:3);
        if(batch)body.Controls.Add(Btn("対象一覧",ShowTargets),2,0);
        useColors.Text="セイバー色を変更";useColors.Dock=DockStyle.Fill;body.Controls.Add(useColors,0,1);body.SetColumnSpan(useColors,3);
        presets.DropDownStyle=ComboBoxStyle.DropDownList;body.Controls.Add(LabelFor("プリセット"),0,2);body.Controls.Add(presets,1,2);body.Controls.Add(Btn("削除",RemovePreset),2,2);
        body.Controls.Add(LabelFor("プリセット名"),0,3);body.Controls.Add(name,1,3);body.Controls.Add(Btn("登録 / 更新",StorePreset),2,3);
        body.Controls.Add(LabelFor("左セイバー"),0,4);body.Controls.Add(left,1,4);body.Controls.Add(leftSwatch,2,4);
        body.Controls.Add(LabelFor("右セイバー"),0,5);body.Controls.Add(right,1,5);body.Controls.Add(rightSwatch,2,5);
        useStage.Text="ステージを変更";useStage.Dock=DockStyle.Fill;body.Controls.Add(useStage,0,6);stage.DropDownStyle=ComboBoxStyle.DropDownList;body.Controls.Add(stage,1,6);body.Controls.Add(Btn("候補 ON/OFF",EditStages),2,6);
        useSpeed.Text="NJS (m/s) 変更";useSpeed.Dock=DockStyle.Fill;body.Controls.Add(useSpeed,0,7);body.Controls.Add(njs,1,7);body.Controls.Add(LabelFor("現在: "+(commonNjs==""?"混在":commonNjs)),2,7);
        var warning=LabelFor((batch?"チェックした項目を選択フォルダへ一括反映。混在する値は空欄。":"Expertのみ変更。色はSongCoreの曲別カラーを使用。")+" ステージ変更は旧形式のInfo.datを2.1に更新する場合があります。");warning.AutoEllipsis=false;body.Controls.Add(warning,0,8);body.SetColumnSpan(warning,3);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var apply=Btn("保存",Apply);apply.Dock=DockStyle.None;apply.Width=110;apply.Height=42;var cancel=Btn("戻る",delegate{Close();});cancel.Dock=DockStyle.None;cancel.Width=110;cancel.Height=42;buttons.Controls.Add(apply);buttons.Controls.Add(cancel);body.Controls.Add(buttons,0,9);body.SetColumnSpan(buttons,3);
        foreach(Control c in new Control[]{presets,stage,name,left,right,njs}){c.Dock=DockStyle.Fill;c.BackColor=Panel;c.ForeColor=Fg;c.Margin=new Padding(3,5,3,3);}
        ConfigureSwatch(leftSwatch,"左セイバーのカラーパレット",left);
        ConfigureSwatch(rightSwatch,"右セイバーのカラーパレット",right);
        njs.Text=commonNjs;left.Text=Common(maps.Select(x=>x.Saber(true)));right.Text=Common(maps.Select(x=>x.Saber(false)));
        left.TextChanged+=delegate{useColors.Checked=true;PaintColor(left,leftSwatch);};right.TextChanged+=delegate{useColors.Checked=true;PaintColor(right,rightSwatch);};
        PaintColor(left,leftSwatch);PaintColor(right,rightSwatch);
        ReloadPresets(null);presets.SelectedIndexChanged+=delegate{var p=presets.SelectedItem as MapColorPreset;if(p!=null){name.Text=p.Name;left.Text=p.Left;right.Text=p.Right;useColors.Checked=true;}};
        ReloadStages(commonStage);stage.SelectedIndexChanged+=delegate{useStage.Checked=stage.SelectedItem!=null&&maps.Any(x=>!String.Equals(stage.SelectedItem.ToString(),x.Stage,StringComparison.Ordinal));};
        njs.TextChanged+=delegate{useSpeed.Checked=true;};
    }
    Label LabelFor(string text){return new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};}
    Button Btn(string text,Action a){var b=new Button{Text=text,Dock=DockStyle.Fill,BackColor=Panel,ForeColor=Fg,FlatStyle=FlatStyle.Flat};b.Click+=delegate{try{a();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};return b;}
    void ConfigureSwatch(Button swatch,string title,TextBox field){
        swatch.Dock=DockStyle.Fill;swatch.FlatStyle=FlatStyle.Flat;swatch.UseVisualStyleBackColor=false;swatch.Cursor=Cursors.Hand;swatch.AccessibleName=title;swatch.Name=field==left?"LeftColorSwatch":"RightColorSwatch";
        swatch.Click+=delegate{try{using(var picker=new MapColorPickerDialog(settings,save,field.Text,title)){if(picker.ShowDialog(this)==DialogResult.OK){field.Text=picker.SelectedColor;useColors.Checked=true;}}}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};
    }
    static void PaintColor(TextBox field,Button swatch){try{swatch.BackColor=MapAppearance.ParseColor(field.Text);swatch.ForeColor=MapPaletteCatalog.Contrast(swatch.BackColor);swatch.Text="選択 ▾";}catch{swatch.BackColor=Panel;swatch.ForeColor=Fg;swatch.Text="色を選択";}}
    void ReloadPresets(MapColorPreset selected){presets.Items.Clear();foreach(var p in settings.MapColorPresets)presets.Items.Add(p);if(selected!=null)presets.SelectedItem=selected;}
    void StorePreset(){if(String.IsNullOrWhiteSpace(name.Text))throw new ArgumentException("プリセット名を入力してください。");MapAppearance.ParseColor(left.Text);MapAppearance.ParseColor(right.Text);var p=settings.MapColorPresets.FirstOrDefault(x=>x.Name==name.Text.Trim());if(p==null){p=new MapColorPreset{Name=name.Text.Trim()};settings.MapColorPresets.Add(p);}p.Left=left.Text.Trim();p.Right=right.Text.Trim();save();ReloadPresets(p);}
    void RemovePreset(){var p=presets.SelectedItem as MapColorPreset;if(p==null)return;if(MessageBox.Show(this,p.Name+" を削除しますか？",Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;settings.MapColorPresets.Remove(p);save();ReloadPresets(null);}
    void ReloadStages(string wanted){stage.Items.Clear();foreach(string v in settings.MapStageCandidates.Distinct(StringComparer.OrdinalIgnoreCase))stage.Items.Add(v);if(stage.Items.Contains(wanted))stage.SelectedItem=wanted;else stage.SelectedIndex=-1;}
    void EditStages(){
        using(var d=new Form{Text="ステージ候補 ON/OFF",Size=new Size(440,620),StartPosition=FormStartPosition.CenterParent,BackColor=Bg,ForeColor=Fg}){
            var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,BackColor=Panel,ForeColor=Fg};
            foreach(var v in MapAppearance.Stages.Concat(settings.MapStageCandidates).Concat(maps.Select(x=>x.Stage)).Distinct(StringComparer.OrdinalIgnoreCase))list.Items.Add(v,settings.MapStageCandidates.Contains(v));
            var ok=new Button{Text="保存",Dock=DockStyle.Bottom,Height=44,DialogResult=DialogResult.OK};d.Controls.Add(list);d.Controls.Add(ok);d.AcceptButton=ok;
            if(d.ShowDialog(this)==DialogResult.OK){string old=stage.SelectedItem as string;settings.MapStageCandidates=list.CheckedItems.Cast<string>().ToList();save();ReloadStages(old??Common(maps.Select(x=>x.Stage)));}
        }
    }
    void ShowTargets(){
        using(var d=new Form{Text="変更対象（Expertのみ）",Size=new Size(700,430),StartPosition=FormStartPosition.CenterParent,BackColor=Bg,ForeColor=Fg}){
            var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,BackColor=Panel,ForeColor=Fg};
            foreach(var item in maps)list.Items.Add(Path.GetDirectoryName(item.InfoPath)+" / "+item.CharacteristicName+" / "+Path.GetFileName(item.MapPath));
            d.Controls.Add(list);d.Controls.Add(new Button{Text="閉じる",Dock=DockStyle.Bottom,Height=40,DialogResult=DialogResult.OK});d.ShowDialog(this);
        }
    }
    void Apply(){
        if(!useColors.Checked&&!useStage.Checked&&!useSpeed.Checked){Close();return;}
        decimal v=0;if(useSpeed.Checked&&!Decimal.TryParse(njs.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v))throw new ArgumentException("NJSを数字で指定してください。");
        string st=useStage.Checked?stage.SelectedItem as string:null;if(useStage.Checked&&st==null)throw new ArgumentException("ONのステージを選択してください。");
        if(!approve(maps.SelectMany(item=>new[]{item.InfoPath,item.MapPath}).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))return;
        string l=useColors.Checked?left.Text:null,r=useColors.Checked?right.Text:null;decimal? speed=useSpeed.Checked?(decimal?)v:null;
        if(maps.Length==1)map.Apply(l,r,st,speed);
        else{
            var failures=MapAppearance.ApplyBatch(maps,l,r,st,speed);
            MessageBox.Show(this,"Expert一括変更: "+(maps.Length-failures.Length)+" / "+maps.Length+" フォルダ 完了"+(failures.Length==0?"":"\n失敗: "+failures.Length+" 件\n"+String.Join("\n",failures)),Text,MessageBoxButtons.OK,failures.Length==0?MessageBoxIcon.Information:MessageBoxIcon.Warning);
        }
        DialogResult=DialogResult.OK;Close();
    }

}

// Single-color groups are independent of the existing left/right pair presets.
public class MapColorPalette {
    public string Name="";
    public List<string> Colors=new List<string>();
    public override string ToString(){return Name;}
}
internal static class MapPaletteCatalog {
    internal static string Hex(Color c){return String.Format(CultureInfo.InvariantCulture,"#{0:X2}{1:X2}{2:X2}",c.R,c.G,c.B);}
    internal static Color Contrast(Color c){return (0.299*c.R+0.587*c.G+0.114*c.B)>145?Color.Black:Color.White;}
    static MapColorPalette Group(string name,string colors){return new MapColorPalette{Name=name,Colors=colors.Split(' ').ToList()};}
    internal static List<MapColorPalette> Defaults(){
        // Median RGB values sampled from the center of the user's four screenshots.
        return new List<MapColorPalette>{
            Group("基本","#984128 #0B6542 #FE0000 #7386AB #FE653D #C01FDE #BABABA #6575E3 #FFA600 #2DB265 #F8FE02 #820281 #FA6A8A #42A2C6 #504975 #0D69FC #FFFFFF #242424 #DF3D78 #009A8A #4D3E7A #A6895C #9B7CAB #F7C200"),
            Group("Arcaea","#FA6A8A #42A2C6 #504975 #6061DC #FFFFFF #000000 #C01FDE #0D69FC #FFA600 #BABABA #C60B0D #009A8A"),
            Group("BABYMONSTER","#FE0000 #FEA200 #FED801 #018100 #0062FE #FFFFFF #C01FDE"),
            Group("Cytus","#E14D68 #42A2C6 #005A50 #A675D1 #42A2C6")
        };
    }
    internal static bool Initialize(Settings s){
        bool changed=false;
        if(s.MapPaletteRevision==0){
            if(s.MapColorPalettes==null||s.MapColorPalettes.Count==0)s.MapColorPalettes=Defaults();
            s.MapPaletteRevision=1;changed=true;
        }
        if(s.MapColorPalettes==null){s.MapColorPalettes=new List<MapColorPalette>();changed=true;}
        string selected=s.MapColorPalettes.Any(x=>x.Name==s.MapPaletteSelected)?s.MapPaletteSelected:(s.MapColorPalettes.FirstOrDefault()==null?"":s.MapColorPalettes[0].Name);
        if(selected!=s.MapPaletteSelected){s.MapPaletteSelected=selected;changed=true;}
        return changed;
    }
    static string ValidateName(Settings s,string value,MapColorPalette except){
        string name=(value??"").Trim();
        if(name.Length==0||name.Length>80)throw new ArgumentException("グループ名は1～80文字で入力してください。");
        if(s.MapColorPalettes.Any(p=>p!=except&&String.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("同じ名前のグループがあります。");
        return name;
    }
    internal static MapColorPalette AddGroup(Settings s,string name){
        var group=new MapColorPalette{Name=ValidateName(s,name,null)};s.MapColorPalettes.Add(group);s.MapPaletteSelected=group.Name;return group;
    }
    internal static void RenameGroup(Settings s,MapColorPalette group,string name){
        group.Name=ValidateName(s,name,group);s.MapPaletteSelected=group.Name;
    }
    internal static void RemoveGroup(Settings s,MapColorPalette group){
        s.MapColorPalettes.Remove(group);s.MapPaletteSelected=s.MapColorPalettes.Count==0?"":s.MapColorPalettes[0].Name;
    }
    internal static bool AddColor(MapColorPalette group,string value){
        string hex=Hex(MapAppearance.ParseColor(value));
        if(group.Colors.Any(x=>String.Equals(x,hex,StringComparison.OrdinalIgnoreCase)))return false;
        group.Colors.Add(hex);return true;
    }
    internal static void RemoveColor(MapColorPalette group,int index){group.Colors.RemoveAt(index);}
}
internal sealed class MapColorPickerDialog : Form {
    static Color Bg{get{return LauncherSkin.Palette.Background;}}
    static Color PanelBg{get{return LauncherSkin.Palette.Panel;}}
    static Color Fg{get{return LauncherSkin.Palette.Text;}}
    readonly Settings settings;readonly Action save;
    readonly ComboBox groups=new ComboBox();
    readonly FlowLayoutPanel swatches=new FlowLayoutPanel();
    readonly TextBox hex=new TextBox();
    readonly CheckBox deleteMode=new CheckBox();
    readonly Label hint=new Label();
    readonly Button addColor,renameGroup,removeGroup;
    bool reloading;
    MapColorPalette Current{get{return groups.SelectedItem as MapColorPalette;}}
    internal string SelectedColor{get;private set;}
    public MapColorPickerDialog(Settings s,Action persist,string existing,string title){
        settings=s;save=persist;
        if(MapPaletteCatalog.Initialize(s))save();
        Text=title;Name="MapColorPicker";StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(660,475);MinimumSize=new Size(540,390);AutoScaleMode=AutoScaleMode.Font;BackColor=Bg;ForeColor=Fg;Font=new Font("Yu Gothic UI",11);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(12)};
        body.RowStyles.Add(new RowStyle(SizeType.Absolute,48));body.RowStyles.Add(new RowStyle(SizeType.Percent,100));body.RowStyles.Add(new RowStyle(SizeType.Absolute,52));body.RowStyles.Add(new RowStyle(SizeType.Absolute,45));Controls.Add(body);
        var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1};
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<3;i++)top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,94));
        groups.Name="PaletteGroups";groups.Dock=DockStyle.Fill;groups.DropDownStyle=ComboBoxStyle.DropDownList;groups.BackColor=PanelBg;groups.ForeColor=Fg;
        groups.AccessibleName="色グループ";top.Controls.Add(groups,0,0);
        top.Controls.Add(ActionButton("＋ グループ",AddGroup),1,0);
        renameGroup=ActionButton("名前変更",RenameGroup);top.Controls.Add(renameGroup,2,0);
        removeGroup=ActionButton("削除",RemoveGroup);top.Controls.Add(removeGroup,3,0);body.Controls.Add(top,0,0);
        swatches.Dock=DockStyle.Fill;swatches.AutoScroll=true;swatches.WrapContents=true;swatches.BackColor=PanelBg;swatches.Padding=new Padding(6);swatches.Name="PaletteSwatches";body.Controls.Add(swatches,0,1);
        var tools=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1};
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,95));tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));
        hex.Dock=DockStyle.Fill;hex.MaxLength=7;hex.BackColor=PanelBg;hex.ForeColor=Fg;hex.AccessibleName="追加するカラーコード";hex.Name="PaletteHex";hex.Margin=new Padding(3,10,3,3);
        try{hex.Text=MapPaletteCatalog.Hex(MapAppearance.ParseColor(existing));}catch(ArgumentException){hex.Text="#FFFFFF";}
        tools.Controls.Add(hex,0,0);tools.Controls.Add(ActionButton("色を選ぶ…",PickNewColor),1,0);
        addColor=ActionButton("＋ 色追加",AddColor);tools.Controls.Add(addColor,2,0);
        deleteMode.Text="色の削除モード";deleteMode.Appearance=Appearance.Button;deleteMode.TextAlign=ContentAlignment.MiddleCenter;deleteMode.Dock=DockStyle.Fill;deleteMode.FlatStyle=FlatStyle.Flat;deleteMode.BackColor=PanelBg;deleteMode.ForeColor=Fg;deleteMode.CheckedChanged+=delegate{UpdateHint();};tools.Controls.Add(deleteMode,3,0);body.Controls.Add(tools,0,2);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
        hint.Dock=DockStyle.Fill;hint.TextAlign=ContentAlignment.MiddleLeft;bottom.Controls.Add(hint,0,0);
        var close=ActionButton("戻る",delegate{DialogResult=DialogResult.Cancel;Close();});bottom.Controls.Add(close,1,0);CancelButton=close;body.Controls.Add(bottom,0,3);
        groups.SelectedIndexChanged+=delegate{if(reloading)return;deleteMode.Checked=false;settings.MapPaletteSelected=Current==null?"":Current.Name;save();ReloadColors();};
        ReloadGroups(settings.MapPaletteSelected);
    }
    Button ActionButton(string text,Action action){
        var b=new Button{Text=text,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=PanelBg,ForeColor=Fg,UseVisualStyleBackColor=false};
        b.Click+=delegate{try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};return b;
    }
    void ReloadGroups(string selected){
        reloading=true;try{groups.Items.Clear();foreach(var p in settings.MapColorPalettes)groups.Items.Add(p);groups.SelectedItem=settings.MapColorPalettes.FirstOrDefault(p=>p.Name==selected);if(groups.SelectedIndex<0&&groups.Items.Count>0)groups.SelectedIndex=0;}
        finally{reloading=false;}
        deleteMode.Checked=false;ReloadColors();
    }
    void UpdateHint(){
        hint.Text=Current==null?"グループを追加してください。":deleteMode.Checked?"削除する色をクリック（確認あり）":"色をクリックするとセイバー色に反映します。";
        deleteMode.BackColor=deleteMode.Checked?Color.FromArgb(145,43,55):PanelBg;
    }
    void ReloadColors(){
        swatches.SuspendLayout();try{
            while(swatches.Controls.Count>0){var control=swatches.Controls[0];swatches.Controls.RemoveAt(0);control.Dispose();}
            var p=Current;
            if(p!=null){
                if(p.Colors==null)p.Colors=new List<string>();
                for(int i=0;i<p.Colors.Count;i++){
                    int index=i;string value=p.Colors[i];Color color;try{color=MapAppearance.ParseColor(value);}catch(ArgumentException){continue;}
                    string normalized=MapPaletteCatalog.Hex(color);
                    var tile=new Button{Text=normalized,Tag=normalized,Name="PaletteColor"+i.ToString(CultureInfo.InvariantCulture),AccessibleName=normalized,Size=new Size(93,63),Margin=new Padding(4),BackColor=color,ForeColor=MapPaletteCatalog.Contrast(color),FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,Cursor=Cursors.Hand,Font=Font};
                    tile.FlatAppearance.BorderColor=Color.FromArgb(110,110,110);
                    tile.Click+=delegate{
                        if(deleteMode.Checked){
                            if(MessageBox.Show(this,normalized+" をこのグループから削除しますか？",Text,MessageBoxButtons.YesNo)==DialogResult.Yes){MapPaletteCatalog.RemoveColor(p,index);save();ReloadColors();}
                        }else{SelectedColor=normalized;DialogResult=DialogResult.OK;Close();}
                    };
                    swatches.Controls.Add(tile);
                }
            }
            addColor.Enabled=renameGroup.Enabled=removeGroup.Enabled=deleteMode.Enabled=p!=null;
        }finally{swatches.ResumeLayout();}
        UpdateHint();
    }
    string AskName(string title,string current){
        using(var d=new Form{Text=title,ClientSize=new Size(380,115),FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,BackColor=Bg,ForeColor=Fg,Font=Font,MaximizeBox=false,MinimizeBox=false}){
            var box=new TextBox{Text=current,Dock=DockStyle.Top,BackColor=PanelBg,ForeColor=Fg,MaxLength=80,Margin=new Padding(8)};
            var ok=new Button{Text="保存",DialogResult=DialogResult.OK,Width=100,Height=38};var cancel=new Button{Text="戻る",DialogResult=DialogResult.Cancel,Width=100,Height=38};
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=46,FlowDirection=FlowDirection.RightToLeft};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);d.Controls.Add(box);d.Controls.Add(buttons);d.AcceptButton=ok;d.CancelButton=cancel;box.SelectAll();
            return d.ShowDialog(this)==DialogResult.OK?box.Text:null;
        }
    }
    void AddGroup(){string value=AskName("色グループの追加","");if(value==null)return;var p=MapPaletteCatalog.AddGroup(settings,value);save();ReloadGroups(p.Name);}
    void RenameGroup(){var p=Current;if(p==null)return;string value=AskName("グループ名を変更",p.Name);if(value==null)return;MapPaletteCatalog.RenameGroup(settings,p,value);save();ReloadGroups(p.Name);}
    void RemoveGroup(){var p=Current;if(p==null)return;if(MessageBox.Show(this,"「"+p.Name+"」とその登録色を削除しますか？",Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;MapPaletteCatalog.RemoveGroup(settings,p);save();ReloadGroups(settings.MapPaletteSelected);}
    void PickNewColor(){using(var dialog=new ColorDialog{FullOpen=true,AnyColor=true}){try{dialog.Color=MapAppearance.ParseColor(hex.Text);}catch(ArgumentException){}if(dialog.ShowDialog(this)==DialogResult.OK)hex.Text=MapPaletteCatalog.Hex(dialog.Color);}}
    void AddColor(){var p=Current;if(p==null)return;if(!MapPaletteCatalog.AddColor(p,hex.Text)){MessageBox.Show(this,"同じ色が登録済みです。",Text);return;}save();deleteMode.Checked=false;ReloadColors();}
}
