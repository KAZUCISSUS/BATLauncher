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
    internal string InfoPath, MapPath;
    string original;
    Dictionary<string,object> root,row;
    List<Dictionary<string,object>> all=new List<Dictionary<string,object>>();
    Dictionary<string,string> characteristic=new Dictionary<string,string>();
    internal bool Legacy;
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
                if(f.Length>0&&String.Equals(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(m.InfoPath),f)),m.MapPath,StringComparison.OrdinalIgnoreCase))hits.Add(d);
            }
        }
        if(hits.Count!=1||!String.Equals(Str(hits[0],"_difficulty"),"Expert",StringComparison.OrdinalIgnoreCase))return null;
        m.row=hits[0];return m;
    }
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
    internal void Apply(string left,string right,string stage,decimal? speed){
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
        if(left==null&&stage==null&&!speed.HasValue)return;
        ExplorerFiles.RejectLink(InfoPath);
        if(File.ReadAllText(InfoPath)!=original)throw new IOException("Info.dat が他の処理で変更されました。開き直してください。");
        string temp=InfoPath+".launcher-"+Guid.NewGuid().ToString("N")+".tmp", backup=InfoPath+".backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        try{File.WriteAllText(temp,json.Serialize(root),new UTF8Encoding(false));File.Replace(temp,InfoPath,backup);original=File.ReadAllText(InfoPath);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static List<MapColorPreset> DefaultPresets(){return new List<MapColorPreset>{new MapColorPreset{Name="赤 / 青"},new MapColorPreset{Name="黄 / ピンク",Left="#FFD329",Right="#FF55AA"},new MapColorPreset{Name="白 / 紫",Left="#FFFFFF",Right="#9A55FF"}};}
}
internal sealed class MapAppearanceDialog : Form {
    static readonly Color Bg=Color.FromArgb(21,26,35), Panel=Color.FromArgb(32,40,53), Fg=Color.FromArgb(237,242,250);
    readonly MapAppearance map;readonly Settings settings;readonly Action save;readonly Func<string[],bool> approve;
    readonly ComboBox presets=new ComboBox(),stage=new ComboBox();
    readonly TextBox name=new TextBox(),left=new TextBox(),right=new TextBox(),njs=new TextBox();
    readonly CheckBox useColors=new CheckBox(),useStage=new CheckBox(),useSpeed=new CheckBox();
    readonly Label leftSwatch=new Label(),rightSwatch=new Label();
    public MapAppearanceDialog(MapAppearance m,Settings s,Action persist,Func<string[],bool> canChange){
        map=m;settings=s;save=persist;approve=canChange;
        if(settings.MapColorPresets==null)settings.MapColorPresets=MapAppearance.DefaultPresets();
        if(settings.MapStageCandidates==null)settings.MapStageCandidates=MapAppearance.Stages.ToList();
        Text="Expert 譜面設定";Size=new Size(620,510);MinimumSize=new Size(550,510);StartPosition=FormStartPosition.CenterParent;BackColor=Bg;ForeColor=Fg;Font=new Font("Yu Gothic UI",11);
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=10,Padding=new Padding(10),AutoScroll=true};
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,115));
        for(int i=0;i<9;i++)body.RowStyles.Add(new RowStyle(SizeType.Absolute,i==8?62:38));body.RowStyles.Add(new RowStyle(SizeType.Percent,100));Controls.Add(body);
        var heading=LabelFor(Path.GetFileName(m.MapPath)+"  /  "+m.Stage);body.Controls.Add(heading,0,0);body.SetColumnSpan(heading,3);
        useColors.Text="セイバー色を変更";useColors.Dock=DockStyle.Fill;body.Controls.Add(useColors,0,1);body.SetColumnSpan(useColors,3);
        presets.DropDownStyle=ComboBoxStyle.DropDownList;body.Controls.Add(LabelFor("プリセット"),0,2);body.Controls.Add(presets,1,2);body.Controls.Add(Btn("削除",RemovePreset),2,2);
        body.Controls.Add(LabelFor("プリセット名"),0,3);body.Controls.Add(name,1,3);body.Controls.Add(Btn("登録 / 更新",StorePreset),2,3);
        body.Controls.Add(LabelFor("左セイバー"),0,4);body.Controls.Add(left,1,4);body.Controls.Add(leftSwatch,2,4);
        body.Controls.Add(LabelFor("右セイバー"),0,5);body.Controls.Add(right,1,5);body.Controls.Add(rightSwatch,2,5);
        useStage.Text="ステージを変更";useStage.Dock=DockStyle.Fill;body.Controls.Add(useStage,0,6);stage.DropDownStyle=ComboBoxStyle.DropDownList;body.Controls.Add(stage,1,6);body.Controls.Add(Btn("候補 ON/OFF",EditStages),2,6);
        useSpeed.Text="NJS (m/s) 変更";useSpeed.Dock=DockStyle.Fill;body.Controls.Add(useSpeed,0,7);body.Controls.Add(njs,1,7);body.Controls.Add(LabelFor("現在: "+m.Njs.ToString(CultureInfo.InvariantCulture)),2,7);
        var warning=LabelFor("Expertのみ変更。色はSongCoreの曲別カラーを使用。ステージ変更は旧形式のInfo.datを2.1に更新する場合があります。");warning.AutoEllipsis=false;body.Controls.Add(warning,0,8);body.SetColumnSpan(warning,3);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var apply=Btn("保存",Apply);apply.Dock=DockStyle.None;apply.Width=110;apply.Height=42;var cancel=Btn("戻る",delegate{Close();});cancel.Dock=DockStyle.None;cancel.Width=110;cancel.Height=42;buttons.Controls.Add(apply);buttons.Controls.Add(cancel);body.Controls.Add(buttons,0,9);body.SetColumnSpan(buttons,3);
        foreach(Control c in new Control[]{presets,stage,name,left,right,njs}){c.Dock=DockStyle.Fill;c.BackColor=Panel;c.ForeColor=Fg;c.Margin=new Padding(3,5,3,3);}
        leftSwatch.Dock=DockStyle.Fill;rightSwatch.Dock=DockStyle.Fill;
        njs.Text=m.Njs.ToString(CultureInfo.InvariantCulture);left.Text=m.Saber(true);right.Text=m.Saber(false);
        left.TextChanged+=delegate{useColors.Checked=true;PaintColor(left,leftSwatch);};right.TextChanged+=delegate{useColors.Checked=true;PaintColor(right,rightSwatch);};
        PaintColor(left,leftSwatch);PaintColor(right,rightSwatch);
        ReloadPresets(null);presets.SelectedIndexChanged+=delegate{var p=presets.SelectedItem as MapColorPreset;if(p!=null){name.Text=p.Name;left.Text=p.Left;right.Text=p.Right;useColors.Checked=true;}};
        ReloadStages(m.Stage);stage.SelectedIndexChanged+=delegate{useStage.Checked=stage.SelectedItem!=null&&!String.Equals(stage.SelectedItem.ToString(),map.Stage,StringComparison.Ordinal);};
        njs.TextChanged+=delegate{useSpeed.Checked=true;};
    }
    Label LabelFor(string text){return new Label{Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};}
    Button Btn(string text,Action a){var b=new Button{Text=text,Dock=DockStyle.Fill,BackColor=Panel,ForeColor=Fg,FlatStyle=FlatStyle.Flat};b.Click+=delegate{try{a();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};return b;}
    static void PaintColor(TextBox field,Label swatch){try{swatch.BackColor=MapAppearance.ParseColor(field.Text);swatch.Text="";}catch{swatch.BackColor=Panel;swatch.Text="未指定";}}
    void ReloadPresets(MapColorPreset selected){presets.Items.Clear();foreach(var p in settings.MapColorPresets)presets.Items.Add(p);if(selected!=null)presets.SelectedItem=selected;}
    void StorePreset(){if(String.IsNullOrWhiteSpace(name.Text))throw new ArgumentException("プリセット名を入力してください。");MapAppearance.ParseColor(left.Text);MapAppearance.ParseColor(right.Text);var p=settings.MapColorPresets.FirstOrDefault(x=>x.Name==name.Text.Trim());if(p==null){p=new MapColorPreset{Name=name.Text.Trim()};settings.MapColorPresets.Add(p);}p.Left=left.Text.Trim();p.Right=right.Text.Trim();save();ReloadPresets(p);}
    void RemovePreset(){var p=presets.SelectedItem as MapColorPreset;if(p==null)return;if(MessageBox.Show(this,p.Name+" を削除しますか？",Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;settings.MapColorPresets.Remove(p);save();ReloadPresets(null);}
    void ReloadStages(string wanted){stage.Items.Clear();foreach(string v in settings.MapStageCandidates.Distinct(StringComparer.OrdinalIgnoreCase))stage.Items.Add(v);if(stage.Items.Contains(wanted))stage.SelectedItem=wanted;else stage.SelectedIndex=-1;}
    void EditStages(){
        using(var d=new Form{Text="ステージ候補 ON/OFF",Size=new Size(440,620),StartPosition=FormStartPosition.CenterParent,BackColor=Bg,ForeColor=Fg}){
            var list=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,BackColor=Panel,ForeColor=Fg};
            foreach(var v in MapAppearance.Stages.Concat(settings.MapStageCandidates).Concat(new[]{map.Stage}).Distinct(StringComparer.OrdinalIgnoreCase))list.Items.Add(v,settings.MapStageCandidates.Contains(v));
            var ok=new Button{Text="保存",Dock=DockStyle.Bottom,Height=44,DialogResult=DialogResult.OK};d.Controls.Add(list);d.Controls.Add(ok);d.AcceptButton=ok;
            if(d.ShowDialog(this)==DialogResult.OK){string old=stage.SelectedItem as string;settings.MapStageCandidates=list.CheckedItems.Cast<string>().ToList();save();ReloadStages(old??map.Stage);}
        }
    }
    void Apply(){
        if(!useColors.Checked&&!useStage.Checked&&!useSpeed.Checked){Close();return;}
        decimal v=0;if(useSpeed.Checked&&!Decimal.TryParse(njs.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v))throw new ArgumentException("NJSを数字で指定してください。");
        string st=useStage.Checked?stage.SelectedItem as string:null;if(useStage.Checked&&st==null)throw new ArgumentException("ONのステージを選択してください。");
        if(!approve(new[]{map.InfoPath,map.MapPath}))return;
        map.Apply(useColors.Checked?left.Text:null,useColors.Checked?right.Text:null,st,useSpeed.Checked?(decimal?)v:null);DialogResult=DialogResult.OK;Close();
    }
}
