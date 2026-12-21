using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.IO;
using System.Xml;
using System.Globalization;

public class LauncherAppearance {
    public string Material="Classic",FontName="Yu Gothic UI";
    public float FontSize=10;
    public int Radius=10,Depth=65,AccentArgb=0;
    public bool Acrylic=true;
    internal LauncherAppearance Copy(){return (LauncherAppearance)MemberwiseClone();}
}
internal sealed class SkinPalette {
    internal Color Background,Panel,Text,Muted,Accent,Green,Border;
    internal SkinPalette(Color background,Color panel,Color text,Color muted,Color accent,Color green,Color border){
        Background=background;Panel=panel;Text=text;Muted=muted;Accent=accent;Green=green;Border=border;
    }
}
// External definitions are data-only. Built-in defaults are also embedded so EXE-only updates work.
internal sealed class EraSkin {
    internal string Id,Name,Font,Style;
    internal int Radius,Depth;
    internal int[] Colors;
    internal EraSkin(string id,string name,string font,string style,int radius,int depth,params int[] colors){
        Id=id;Name=name;Font=font;Style=style;Radius=radius;Depth=depth;Colors=colors;
    }
    static readonly string[] Keys={"background","panel","text","muted","accent","green","border"};
    internal static EraSkin[] Defaults(){return new[]{
        new EraSkin("Win95","Windows 95風","MS UI Gothic","bevel",0,85,0xc7c7c7,0xe6e6e6,0x161616,0x515151,0x233f76,0x256747,0x777777),
        new EraSkin("Win98","Windows 98風","MS UI Gothic","bevel",0,75,0xc4cacd,0xeaf0f2,0x14252e,0x48535a,0x266b92,0x286e59,0x7c878a),
        new EraSkin("WinME","Windows Me風","MS UI Gothic","gradient",2,65,0xdae0d5,0xf3f5e9,0x192f30,0x4c625b,0x286d6c,0x327442,0x89998e),
        new EraSkin("WinXP","Windows XP風","MS UI Gothic","gloss",6,82,0xe6e5d6,0xfaf9ef,0x203c59,0x576477,0x285da8,0x3b7435,0x7a96b4),
        new EraSkin("Win7","Windows 7風","Meiryo UI","glass",5,75,0xd9e6f1,0xf2f8fc,0x173451,0x526779,0x2b658f,0x2d725c,0x8fa9bb),
        new EraSkin("Win10","Windows 10風","Yu Gothic UI","flat",0,0,0xf1f1f1,0xffffff,0x1e1e1e,0x575757,0x0067ac,0x267052,0xb6b6b6),
        new EraSkin("Win11","Windows 11風","Yu Gothic UI","soft",9,22,0xedf0f6,0xf9fafc,0x20242c,0x5c6270,0x285dbe,0x28765b,0xc6cbd5)
    };}
    internal static string Folder{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BATLauncher","Skins");}}
    internal void Write(string path){
        using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
        using(var w=XmlWriter.Create(stream,new XmlWriterSettings{Indent=true,Encoding=new System.Text.UTF8Encoding(false)})){
            w.WriteStartElement("skin");w.WriteAttributeString("id",Id);w.WriteAttributeString("name",Name);
            w.WriteAttributeString("font",Font);w.WriteAttributeString("style",Style);
            w.WriteAttributeString("radius",Radius.ToString(CultureInfo.InvariantCulture));w.WriteAttributeString("depth",Depth.ToString(CultureInfo.InvariantCulture));
            for(int i=0;i<Keys.Length;i++)w.WriteAttributeString(Keys[i],"#"+Colors[i].ToString("X6"));
            w.WriteEndElement();
        }
    }
    static string Required(XmlElement e,string name,int max){
        string v=e.GetAttribute(name).Trim();if(v.Length==0||v.Length>max)throw new FormatException(name);return v;
    }
    static int Range(XmlElement e,string name,int max){
        int n;if(!Int32.TryParse(Required(e,name,4),NumberStyles.None,CultureInfo.InvariantCulture,out n)||n<0||n>max)throw new FormatException(name);return n;
    }
    internal static EraSkin Read(string path){
        var doc=new XmlDocument();doc.XmlResolver=null;
        using(var r=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16000}))doc.Load(r);
        var e=doc.DocumentElement;if(e==null||e.Name!="skin")throw new FormatException("skin");
        string id=Required(e,"id",40),style=Required(e,"style",12);
        if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[A-Za-z0-9_-]+$")||!new[]{"bevel","gradient","gloss","glass","flat","soft"}.Contains(style))throw new FormatException("id/style");
        var colors=new int[Keys.Length];
        for(int i=0;i<colors.Length;i++){
            string value=Required(e,Keys[i],7);
            if(value.Length!=7||value[0]!='#'||!Int32.TryParse(value.Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out colors[i]))throw new FormatException(Keys[i]);
        }
        return new EraSkin(id,Required(e,"name",64),Required(e,"font",100),style,Range(e,"radius",18),Range(e,"depth",100),colors);
    }
    internal static List<EraSkin> Load(string folder,IEnumerable<string> reserved,List<string> warnings){
        var result=Defaults().ToList();
        var seen=new HashSet<string>(reserved,StringComparer.OrdinalIgnoreCase);
        try{
            Directory.CreateDirectory(folder);
            foreach(var d in result.ToArray()){
                string path=Path.Combine(folder,d.Id+".xml");
                if(!File.Exists(path))try{d.Write(path);}catch(Exception ex){warnings.Add(d.Id+": "+ex.Message);}
                if(File.Exists(path))try{
                    var value=Read(path);
                    if(value.Id!=d.Id)throw new FormatException("id");
                    result[result.IndexOf(d)]=value;
                }catch(Exception ex){warnings.Add(d.Id+": "+ex.Message);}
                seen.Add(d.Id);
            }
            // A custom skin can be installed by copying a new XML file with a unique id.
            var files=Directory.GetFiles(folder,"*.xml");Array.Sort(files,StringComparer.OrdinalIgnoreCase);
            foreach(string path in files){
                if(result.Any(x=>String.Equals(Path.GetFileName(path),x.Id+".xml",StringComparison.OrdinalIgnoreCase)))continue;
                try{
                    var value=Read(path);
                    if(!seen.Add(value.Id))throw new FormatException("duplicate id");
                    result.Add(value);
                }catch(Exception ex){warnings.Add(Path.GetFileName(path)+": "+ex.Message);}
            }
        }catch(Exception ex){warnings.Add("Skins: "+ex.Message);}
        return result;
    }
}
internal static class LauncherSkin {
    static readonly string[] LegacyIds={"Classic","Glossy","Matte","Glass","Obsidian","Wood","Sapphire"};
    static readonly string[] LegacyNames={"現在の標準","光沢プラスチック","ザラザラマット","すりガラス","黒曜石","木目調","サファイア"};
    internal static readonly List<string> SkinWarnings=new List<string>();
    internal static readonly List<EraSkin> Eras=EraSkin.Load(EraSkin.Folder,LegacyIds,SkinWarnings);
    internal static readonly string[] Ids=LegacyIds.Concat(Eras.Select(x=>x.Id)).ToArray();
    internal static readonly string[] Names=LegacyNames.Concat(Eras.Select(x=>x.Name)).ToArray();
    internal static EraSkin Era(string id){return Eras.FirstOrDefault(x=>x.Id==id);}
    internal static LauncherAppearance EraDefaults(string id){
        var d=Era(id);
        return d==null?null:new LauncherAppearance{Material=id,FontName=d.Font,Radius=d.Radius,Depth=d.Depth,Acrylic=false};
    }
    internal static bool Light(Color c){return (c.R*299+c.G*587+c.B*114)/1000>=145;}
    internal static Color Ink(Color bg,Color preferred){
        // Retain the requested foreground when possible; otherwise contrast with the surface.
        if(Contrast(bg,preferred)>=4.5)return preferred;
        return Contrast(bg,Color.Black)>Contrast(bg,Color.White)?Color.Black:Color.White;
    }
    static double Luminance(Color c){
        Func<int,double> channel=v=>{double x=v/255.0;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);};
        return .2126*channel(c.R)+.7152*channel(c.G)+.0722*channel(c.B);
    }
    internal static double Contrast(Color a,Color b){
        double x=Luminance(a),y=Luminance(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    internal static Color StatusInk(Color value,Color bg){
        // Preserve the status hue while adjusting brightness against light or dark skins.
        Color end=Light(bg)?Color.Black:Color.White;
        for(int i=0;i<20&&Contrast(value,bg)<4.5;i++)value=Mix(value,end,.16f);
        return Ink(bg,value);
    }
    internal static LauncherAppearance Current=new LauncherAppearance();
    internal static SkinPalette Palette=Get(Current);
    internal static bool GlassActive;
    internal static Color C(int value){return Color.FromArgb(255,(value>>16)&255,(value>>8)&255,value&255);}
    internal static Color Mix(Color a,Color b,float k){k=Math.Max(0,Math.Min(1,k));return Color.FromArgb((int)(a.R+(b.R-a.R)*k),(int)(a.G+(b.G-a.G)*k),(int)(a.B+(b.B-a.B)*k));}
    internal sealed class InstalledFont {
        internal string Name;
        internal bool Japanese;
    }
    // Inspect glyphs of the actual selected face, without display-time font fallback.
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint GetGlyphIndicesW(IntPtr dc,string text,int count,[Out] ushort[] glyphs,uint flags);
    internal const string JapaneseSample="あいうえおアイウエオ日本語漢字";
    internal static Font CreateFont(string name,float size,FontStyle style){
        try{
            using(var family=new FontFamily(name)){
                var face=style&(FontStyle.Bold|FontStyle.Italic);
                if(!family.IsStyleAvailable(face)){
                    face=new[]{FontStyle.Regular,FontStyle.Bold,FontStyle.Italic,FontStyle.Bold|FontStyle.Italic}.First(f=>family.IsStyleAvailable(f));
                }
                return new Font(family,size,face|(style&(FontStyle.Underline|FontStyle.Strikeout)));
            }
        }catch{return new Font("Yu Gothic UI",size,style);}
    }
    static bool HasJapaneseGlyphs(IntPtr dc,Font font){
        if(dc==IntPtr.Zero)return false;
        IntPtr handle=IntPtr.Zero,old=IntPtr.Zero;
        try{
            handle=font.ToHfont();old=SelectObject(dc,handle);
            if(old==IntPtr.Zero||old==new IntPtr(-1))return false;
            var glyphs=new ushort[JapaneseSample.Length];
            return GetGlyphIndicesW(dc,JapaneseSample,JapaneseSample.Length,glyphs,1)!=UInt32.MaxValue&&glyphs.All(g=>g!=0xffff&&g!=0);
        }catch{return false;}
        finally{
            if(old!=IntPtr.Zero&&old!=new IntPtr(-1))SelectObject(dc,old);
            if(handle!=IntPtr.Zero)DeleteObject(handle);
        }
    }
    internal static InstalledFont[] InstalledFonts(){
        var results=new List<InstalledFont>();IntPtr dc=IntPtr.Zero;
        try{dc=CreateCompatibleDC(IntPtr.Zero);}catch{}
        try{
            foreach(var family in FontFamily.Families){
                using(family){
                    try{
                        string name=family.Name;
                        using(var f=CreateFont(name,10,FontStyle.Regular)){
                            if(!String.Equals(name,f.FontFamily.Name,StringComparison.OrdinalIgnoreCase))continue;
                            results.Add(new InstalledFont{Name=name,Japanese=HasJapaneseGlyphs(dc,f)});
                        }
                    }catch{}
                }
            }
        }finally{if(dc!=IntPtr.Zero)DeleteDC(dc);}
        return results.GroupBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    internal static LauncherAppearance Safe(LauncherAppearance a){
        a=a==null?new LauncherAppearance():a.Copy();
        if(!Ids.Contains(a.Material))a.Material="Classic";
        if(Single.IsNaN(a.FontSize)||Single.IsInfinity(a.FontSize))a.FontSize=10;
        a.FontSize=Math.Max(8,Math.Min(13,a.FontSize));a.Radius=Math.Max(0,Math.Min(18,a.Radius));a.Depth=Math.Max(0,Math.Min(100,a.Depth));
        if(String.IsNullOrWhiteSpace(a.FontName))a.FontName="Yu Gothic UI";
        try{using(var f=CreateFont(a.FontName,a.FontSize,FontStyle.Regular))a.FontName=f.FontFamily.Name;}catch{a.FontName="Yu Gothic UI";}
        return a;
    }
    internal static SkinPalette Get(LauncherAppearance a){
        int[] c;
        var era=Era(a.Material);
        if(era!=null)c=era.Colors;else switch(a.Material){
            case "Glossy":c=new[]{0x131c2c,0x223955,0xf5f9ff,0xb5c9e4,0x2166ae,0x197e60,0x52789d};break;
            case "Matte":c=new[]{0x242526,0x34383c,0xf0f1ee,0xc3c8c7,0x376a76,0x31674f,0x626a6b};break;
            case "Glass":c=new[]{0x202838,0x354254,0xffffff,0xd3e0f2,0x246d99,0x227459,0x9fb5c8};break;
            case "Obsidian":c=new[]{0x101016,0x1c2029,0xf6f5ff,0xc1c0ce,0x343e79,0x1d745b,0x616273};break;
            case "Wood":c=new[]{0x221812,0x493027,0xfff3e3,0xddc4ad,0x80502b,0x406644,0x987452};break;
            case "Sapphire":c=new[]{0x08172d,0x142c55,0xf3f9ff,0xb1c9eb,0x145caa,0x196d70,0x537fb5};break;
            default:c=new[]{0x151a23,0x202835,0xedf2fa,0xa0b1c3,0x2f79be,0x157e51,0x415062};break;
        }
        Color accent=a.AccentArgb==0?C(c[4]):Color.FromArgb(255,Color.FromArgb(a.AccentArgb));
        // Darken light accents so white labels retain readable contrast.
        while(era==null&&(accent.R*299+accent.G*587+accent.B*114)/1000>120)accent=Mix(accent,Color.Black,.15f);
        return new SkinPalette(C(c[0]),C(c[1]),era==null?C(c[2]):Ink(C(c[1]),C(c[2])),era==null?C(c[3]):Ink(C(c[0]),C(c[3])),accent,C(c[5]),C(c[6]));
    }
    internal static int Height(int baseline){return (int)Math.Round(baseline*Math.Max(1,Current.FontSize/10f));}
    static readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
    internal static Font FontFor(float size,FontStyle style){
        string name=Current.FontName,key=name+"|"+size.ToString(System.Globalization.CultureInfo.InvariantCulture)+"|"+style;
        Font f;if(!fonts.TryGetValue(key,out f)){f=CreateFont(name,size,style);fonts[key]=f;}return f;
    }
    static Color ConvertColor(Color c,SkinPalette before,SkinPalette after){
        if(c==before.Background||c==Color.Black&&before.Background==Color.Black)return after.Background;
        if(c==before.Panel)return after.Panel;
        if(c==before.Accent)return after.Accent;
        if(c==before.Green||c==C(0x157e51))return after.Green;
        if(c==before.Text||c==Color.White)return after.Text;
        if(c==before.Muted)return after.Muted;
        if(c==before.Border)return after.Border;
        return c;
    }
    sealed class Baseline {internal float Size;internal int Height;internal float Value;}
    static readonly ConditionalWeakTable<object,Baseline> baselines=new ConditionalWeakTable<object,Baseline>();
    static IEnumerable<Control> Walk(Control c){yield return c;foreach(Control x in c.Controls)foreach(var y in Walk(x))yield return y;}
    // Apply in-place, preserving controls, scroll positions, active jobs and media playback.
    internal static void Apply(Form form,LauncherAppearance appearance,bool requestGlass){
        var old=Palette;var previous=Current;
        var controls=Walk(form).ToArray();
        var snapshots=controls.Select(c=>new{Control=c,Back=c.BackColor,Fore=c.ForeColor,Size=c.Font.SizeInPoints,Style=c.Font.Style}).ToArray();
        Current=Safe(appearance);Palette=Get(Current);
        bool glass=Current.Material=="Glass"&&Current.Acrylic&&requestGlass&&GlassBackdrop.Apply(form,true);
        if(!glass&&requestGlass)GlassBackdrop.Apply(form,false);
        GlassActive=glass;
        form.SuspendLayout();
        try{
            foreach(var x in snapshots){
                var c=x.Control;
                var baseline=baselines.GetValue(c,k=>new Baseline{Size=x.Size-previous.FontSize+10,Height=(int)Math.Round(c.Height/Math.Max(1,previous.FontSize/10f))});
                c.BackColor=previous.Material=="Glass"&&x.Back==Color.Black?Palette.Background:ConvertColor(x.Back,old,Palette);
                bool eraTransition=Era(previous.Material)!=null||Era(Current.Material)!=null;
                if(eraTransition&&(x.Fore.ToArgb()==old.Text.ToArgb()||x.Fore.ToArgb()==Color.White.ToArgb()||x.Fore.ToArgb()==Color.Black.ToArgb()))
                    c.ForeColor=Palette.Text;
                else if(eraTransition&&x.Fore.ToArgb()==old.Muted.ToArgb())c.ForeColor=Palette.Muted;
                else c.ForeColor=ConvertColor(x.Fore,old,Palette);
                c.Font=FontFor(Math.Max(7,Current.FontSize+baseline.Size-10),x.Style);
                if(eraTransition&&(c is Form||c is Label||c is TextBoxBase||c is ListBox||c is ListView||c is CheckBox||c is Button))
                    c.ForeColor=Ink(c.BackColor.A==0&&c.Parent!=null?c.Parent.BackColor:c.BackColor,c.ForeColor);
                // Only expose glass through layout surfaces, not through readable lists or edit fields.
                if((c is Form||c is TableLayoutPanel||c is FlowLayoutPanel||c is ExplorerPane)&&
                   (x.Back==old.Background||x.Back==Color.Black||x.Back==Color.Transparent))
                    c.BackColor=glass?Color.Black:Palette.Background;
                if(c is Button){
                    var b=(Button)c;b.FlatAppearance.BorderColor=Palette.Border;
                    b.AutoEllipsis=true;
                    if(b.Dock==DockStyle.None||b is OperationButton)b.Height=Height(baseline.Height);
                }
                if(c is ListView){
                    var list=(ListView)c;
                    foreach(ListViewItem item in list.Items)foreach(ListViewItem.ListViewSubItem sub in item.SubItems){
                        sub.BackColor=ConvertColor(sub.BackColor,old,Palette);sub.ForeColor=ConvertColor(sub.ForeColor,old,Palette);
                    }
                }
                var t=c as TableLayoutPanel;if(t!=null)foreach(RowStyle row in t.RowStyles)if(row.SizeType==SizeType.Absolute&&row.Height<170){
                    var size=baselines.GetValue(row,k=>new Baseline{Value=row.Height/Math.Max(1,previous.FontSize/10f)});
                    row.Height=Height((int)Math.Round(size.Value));
                }
                c.Invalidate();
            }
        }finally{form.ResumeLayout(true);}
    }
    // Windows 11 compositor, no screenshot capture or transparent hit-test holes.
    internal static class GlassBackdrop {
        [StructLayout(LayoutKind.Sequential)]struct Margins {internal int Left,Right,Top,Bottom;}
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")]static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd,ref Margins margins);
        internal static bool Apply(Form form,bool on){
            try{
                if(!form.IsHandleCreated&&!on)return false;
                var handle=form.Handle;int material=on?3:1,dark=on?1:0;
                if(DwmSetWindowAttribute(handle,38,ref material,4)!=0)return false;
                DwmSetWindowAttribute(handle,20,ref dark,4);
                var m=new Margins{Left=on?-1:0,Right=on?-1:0,Top=on?-1:0,Bottom=on?-1:0};
                if(DwmExtendFrameIntoClientArea(handle,ref m)==0)return on;
                material=1;DwmSetWindowAttribute(handle,38,ref material,4);return false;
            }catch{return false;}
        }
    }
    internal static GraphicsPath Rounded(Rectangle r,int radius){
        var path=new GraphicsPath();int d=Math.Min(Math.Min(r.Width,r.Height),radius*2);
        if(d<=1){path.AddRectangle(r);return path;}
        path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    // Deterministic small material swatches; cached once, no generated files or per-frame random allocations.
    static readonly Dictionary<string,Bitmap> textures=new Dictionary<string,Bitmap>();
    internal static Bitmap Texture(string material){
        Bitmap bmp;if(textures.TryGetValue(material,out bmp))return bmp;
        bmp=new Bitmap(192,96,System.Drawing.Imaging.PixelFormat.Format32bppArgb);var rng=new Random(24119);
        for(int y=0;y<bmp.Height;y++)for(int x=0;x<bmp.Width;x++){
            double grain=rng.NextDouble()*2-1;int shade=0;double alpha=0;
            if(material=="Matte"||material=="Glass"){shade=grain>0?255:0;alpha=Math.Abs(grain)*(material=="Matte"?38:22);}
            else if(material=="Wood"){
                double line=Math.Sin(y*.37+Math.Sin(x*.027)*1.7+Math.Sin(x*.061+y*.043)*.8)+.38*Math.Sin(y*1.52+Math.Sin(x*.025)*2);
                shade=line>0?255:0;alpha=Math.Abs(line)*25+Math.Abs(grain)*7;
            }else if(material=="Obsidian"){
                double vein=Math.Sin(x*.055+y*.095+Math.Sin(x*.066)*1.8);
                shade=vein>.89?200:0;alpha=vein>.89?22:Math.Abs(grain)*12;
            }else if(material=="Sapphire"){
                double facet=Math.Sin(x*.075+y*.10)*Math.Cos(x*.031-y*.14);
                shade=facet>0?220:0;alpha=Math.Abs(facet)*28;
            }
            bmp.SetPixel(x,y,Color.FromArgb(Math.Max(0,Math.Min(75,(int)alpha)),shade,shade,shade));
        }
        textures[material]=bmp;return bmp;
    }
}
internal class SkinButton:Button {
    bool hover,pressed;
    protected override void OnMouseEnter(EventArgs e){hover=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hover=false;pressed=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)pressed=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var a=LauncherSkin.Current;if(a.Material=="Classic"){base.OnPaint(e);return;}
        PaintSurface(e.Graphics,ClientRectangle,BackColor,a,hover,pressed,Enabled,Parent==null?LauncherSkin.Palette.Background:Parent.BackColor);
        Rectangle text=new Rectangle(Padding.Left+4,Padding.Top+2,Math.Max(0,Width-Padding.Horizontal-8),Math.Max(0,Height-Padding.Vertical-4));
        var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
        flags|=TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter;
        flags|=this is OperationButton?TextFormatFlags.SingleLine:TextFormatFlags.WordBreak;
        if(text.Width>0&&text.Height>0)TextRenderer.DrawText(e.Graphics,Text,Font,text,Enabled?(LauncherSkin.Era(a.Material)==null?ForeColor:LauncherSkin.Ink(BackColor,LauncherSkin.Palette.Text)):(LauncherSkin.Era(a.Material)==null?LauncherSkin.Palette.Muted:LauncherSkin.StatusInk(LauncherSkin.Palette.Muted,BackColor)),flags);
        if(Focused&&ShowFocusCues&&text.Width>0&&text.Height>0)ControlPaint.DrawFocusRectangle(e.Graphics,text,ForeColor,BackColor);
    }
    internal static void PaintSurface(Graphics g,Rectangle rect,Color color,LauncherAppearance a,bool hover,bool pressed,bool enabled,Color background){
        if(rect.Width<4||rect.Height<4)return;
        g.Clear(background);g.SmoothingMode=SmoothingMode.AntiAlias;
        if(a.Material=="Classic"){using(var b=new SolidBrush(color))g.FillRectangle(b,rect);using(var pen=new Pen(LauncherSkin.Get(a).Border))g.DrawRectangle(pen,rect.X,rect.Y,rect.Width-1,rect.Height-1);return;}
        var r=new Rectangle(rect.X+1,rect.Y+1,rect.Width-3,rect.Height-3);
        float depth=a.Depth/100f;
        var era=LauncherSkin.Era(a.Material);
        if(era!=null){
            PaintEra(g,r,color,a,era,hover,pressed,enabled,background);return;
        }
        if(hover)color=LauncherSkin.Mix(color,Color.White,.08f);
        if(pressed)color=LauncherSkin.Mix(color,Color.Black,.20f);
        if(!enabled)color=LauncherSkin.Mix(color,background,.45f);
        bool gloss=a.Material=="Glossy"||a.Material=="Obsidian"||a.Material=="Sapphire";
        using(var shape=LauncherSkin.Rounded(r,a.Radius)){
            using(var grad=new LinearGradientBrush(r,LauncherSkin.Mix(color,Color.White,(gloss?.28f:.10f)*depth),LauncherSkin.Mix(color,Color.Black,.35f*depth),90f)){
                if(gloss){grad.InterpolationColors=new ColorBlend{Colors=new[]{LauncherSkin.Mix(color,Color.White,.38f*depth),LauncherSkin.Mix(color,Color.White,.12f*depth),color,LauncherSkin.Mix(color,Color.Black,.38f*depth)},Positions=new[]{0f,.44f,.48f,1f}};}
                g.FillPath(grad,shape);
            }
            if(a.Material!="Glossy"){
                using(var brush=new TextureBrush(LauncherSkin.Texture(a.Material),WrapMode.Tile))g.FillPath(brush,shape);
            }
            using(var border=new Pen(LauncherSkin.Mix(color,Color.White,.26f+.20f*depth)))g.DrawPath(border,shape);
            if(depth>0&&r.Height>7){
                var inside=new Rectangle(r.X+2,r.Y+2,r.Width-4,r.Height-4);
                if(inside.Width>0&&inside.Height>0)using(var p=LauncherSkin.Rounded(inside,Math.Max(0,a.Radius-2)))using(var pen=new Pen(Color.FromArgb((int)(65*depth),Color.White)))g.DrawPath(pen,p);
            }
        }
    }
    static void PaintEra(Graphics g,Rectangle r,Color color,LauncherAppearance a,EraSkin era,bool hover,bool pressed,bool enabled,Color background){
        float depth=a.Depth/100f;
        if(!enabled)color=LauncherSkin.Mix(color,background,.40f);
        else if(pressed)color=LauncherSkin.Mix(color,Color.Black,.12f);
        else if(hover)color=LauncherSkin.Mix(color,LauncherSkin.Light(color)?Color.Black:Color.White,.07f);
        var palette=Object.ReferenceEquals(a,LauncherSkin.Current)?LauncherSkin.Palette:LauncherSkin.Get(a);
        bool bevel=era.Style=="bevel",flat=era.Style=="flat";
        g.SmoothingMode=a.Radius==0?SmoothingMode.None:SmoothingMode.AntiAlias;
        using(var path=LauncherSkin.Rounded(r,a.Radius)){
            if(bevel||flat||era.Style=="soft"&&depth==0){
                using(var b=new SolidBrush(color))g.FillPath(b,path);
            }else{
                float strength=(era.Style=="glass"?.24f:era.Style=="gloss"?.29f:era.Style=="soft"?.09f:.17f)*depth;
                if(!LauncherSkin.Light(color))strength*=.45f;
                using(var b=new LinearGradientBrush(r,LauncherSkin.Mix(color,Color.White,strength),LauncherSkin.Mix(color,Color.Black,.13f*depth),90f)){
                    if(era.Style=="gloss")b.InterpolationColors=new ColorBlend{Colors=new[]{LauncherSkin.Mix(color,Color.White,strength),color,LauncherSkin.Mix(color,Color.Black,.05f*depth),LauncherSkin.Mix(color,Color.Black,.16f*depth)},Positions=new[]{0f,.44f,.50f,1f}};
                    g.FillPath(b,path);
                }
            }
            using(var pen=new Pen(palette.Border))g.DrawPath(pen,path);
        }
        if(bevel&&r.Width>5&&r.Height>5){
            Color hi=LauncherSkin.Mix(color,Color.White,.75f*depth),lo=LauncherSkin.Mix(color,Color.Black,.63f*depth);
            using(var pen=new Pen(pressed?lo:hi)){g.DrawLine(pen,r.Left+1,r.Bottom-1,r.Left+1,r.Top+1);g.DrawLine(pen,r.Left+1,r.Top+1,r.Right-1,r.Top+1);}
            using(var pen=new Pen(pressed?hi:lo)){g.DrawLine(pen,r.Left+1,r.Bottom-1,r.Right-1,r.Bottom-1);g.DrawLine(pen,r.Right-1,r.Bottom-1,r.Right-1,r.Top+1);}
        }
    }
}
internal sealed class SkinDropLabel:Label {
    protected override void OnPaint(PaintEventArgs e){
        var a=LauncherSkin.Current;
        if(LauncherSkin.Era(a.Material)==null){base.OnPaint(e);return;}
        SkinButton.PaintSurface(e.Graphics,ClientRectangle,BackColor,a,false,false,true,Parent==null?LauncherSkin.Palette.Background:Parent.BackColor);
        var rect=new Rectangle(5,2,Math.Max(0,Width-10),Math.Max(0,Height-4));
        TextRenderer.DrawText(e.Graphics,Text,Font,rect,LauncherSkin.Ink(BackColor,LauncherSkin.Palette.Text),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
    }
}
internal sealed class AppearanceDialog:Form {
    internal LauncherAppearance Result;
    readonly ComboBox theme=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
    readonly ComboBox font=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill,MaxDropDownItems=15,AutoCompleteSource=AutoCompleteSource.ListItems,AutoCompleteMode=AutoCompleteMode.SuggestAppend};
    readonly CheckBox allFonts=new CheckBox{Text="全フォント",Dock=DockStyle.Fill};
    internal string[] FontChoices{get{return font.Items.Cast<string>().ToArray();}}
    internal void ShowAllFonts(bool value){allFonts.Checked=value;}
    readonly NumericUpDown fontSize=new NumericUpDown{Minimum=8,Maximum=13,DecimalPlaces=1,Increment=.5m,Dock=DockStyle.Fill};
    readonly TrackBar radius=new TrackBar{Minimum=0,Maximum=18,TickStyle=TickStyle.None,Dock=DockStyle.Fill};
    readonly TrackBar depth=new TrackBar{Minimum=0,Maximum=100,TickStyle=TickStyle.None,Dock=DockStyle.Fill};
    readonly CheckBox acrylic=new CheckBox{Text="Windowsのすりガラス背景を使用",Dock=DockStyle.Fill};
    readonly Button accent=new Button{Text="アクセント色を選択",Dock=DockStyle.Fill};
    readonly Panel preview=new Panel{Dock=DockStyle.Fill};
    int accentArgb;
    internal AppearanceDialog(LauncherAppearance original){
        var a=LauncherSkin.Safe(original);accentArgb=a.AccentArgb;
        Text="Launcher 外観設定";Width=570;Height=535;MinimumSize=new Size(450,500);StartPosition=FormStartPosition.CenterParent;Font=new Font("Yu Gothic UI",10f);TopMost=true;
        BackColor=LauncherSkin.C(0x202835);ForeColor=Color.White;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=9,Padding=new Padding(12)};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<7;i++)layout.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        theme.Items.AddRange(LauncherSkin.Names);theme.SelectedIndex=Array.IndexOf(LauncherSkin.Ids,a.Material);
        var installed=LauncherSkin.InstalledFonts();
        Action<string> populate=delegate(string selected){
            var names=installed.Where(f=>allFonts.Checked||f.Japanese).Select(f=>f.Name).ToArray();
            font.BeginUpdate();
            try{
                font.Items.Clear();font.Items.AddRange(names.Cast<object>().ToArray());
                if(names.Length==0)font.Items.Add(a.FontName);
                font.SelectedItem=selected;
                if(font.SelectedIndex<0&&font.Items.Count>0)font.SelectedIndex=0;
            }finally{font.EndUpdate();}
        };
        allFonts.Checked=!installed.Any(f=>f.Japanese)||installed.Any(f=>String.Equals(f.Name,a.FontName,StringComparison.OrdinalIgnoreCase)&&!f.Japanese);
        populate(a.FontName);
        allFonts.CheckedChanged+=delegate{populate(font.SelectedItem as string??a.FontName);};
        fontSize.Value=(decimal)a.FontSize;radius.Value=a.Radius;depth.Value=a.Depth;acrylic.Checked=a.Acrylic;
        Action<string,Control,int> row=(label,c,n)=>{layout.Controls.Add(new Label{Text=label,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,n);layout.Controls.Add(c,1,n);};
        var fontRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
        fontRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));fontRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));fontRow.Controls.Add(font,0,0);fontRow.Controls.Add(allFonts,1,0);
        row("スキン / 質感",theme,0);row("フォント",fontRow,1);row("文字サイズ (pt)",fontSize,2);row("角丸",radius,3);row("立体感",depth,4);
        var colors=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
        colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));colors.Controls.Add(accent,0,0);
        var resetColor=new Button{Text="標準色",Dock=DockStyle.Fill};colors.Controls.Add(resetColor,1,0);row("アクセント",colors,5);row("背景",acrylic,6);
        layout.Controls.Add(preview,0,7);layout.SetColumnSpan(preview,2);
        var bottom=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
        var openSkins=new Button{Text="スキンフォルダ",Width=128,Height=35};
        openSkins.Click+=delegate{try{Directory.CreateDirectory(EraSkin.Folder);System.Diagnostics.Process.Start("explorer.exe","\""+EraSkin.Folder+"\"");}catch(Exception ex){MessageBox.Show(this,ex.Message);}};
        var ok=new Button{Text="適用・保存",DialogResult=DialogResult.OK,Width=118,Height=35};var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Width=80,Height=35};bottom.Controls.Add(ok);bottom.Controls.Add(cancel);bottom.Controls.Add(openSkins);layout.Controls.Add(bottom,0,8);layout.SetColumnSpan(bottom,2);
        Controls.Add(layout);AcceptButton=ok;CancelButton=cancel;
        Action redraw=delegate{acrylic.Enabled=theme.SelectedIndex>=0&&LauncherSkin.Ids[theme.SelectedIndex]=="Glass";var p=LauncherSkin.Get(Value());accent.BackColor=p.Accent;accent.ForeColor=LauncherSkin.Ink(p.Accent,p.Text);preview.Invalidate();};
        theme.SelectedIndexChanged+=delegate{
            var d=theme.SelectedIndex<0?null:LauncherSkin.EraDefaults(LauncherSkin.Ids[theme.SelectedIndex]);
            if(d!=null){
                accentArgb=0;radius.Value=d.Radius;depth.Value=d.Depth;acrylic.Checked=false;
                var match=font.Items.Cast<string>().FirstOrDefault(x=>String.Equals(x,d.FontName,StringComparison.OrdinalIgnoreCase));
                if(match!=null)font.SelectedItem=match;
            }
            redraw();
        };font.SelectedIndexChanged+=delegate{redraw();};fontSize.ValueChanged+=delegate{redraw();};radius.ValueChanged+=delegate{redraw();};depth.ValueChanged+=delegate{redraw();};acrylic.CheckedChanged+=delegate{redraw();};
        accent.Click+=delegate{using(var dialog=new ColorDialog{Color=LauncherSkin.Get(Value()).Accent,FullOpen=true})if(dialog.ShowDialog(this)==DialogResult.OK){accentArgb=dialog.Color.ToArgb();redraw();}};
        resetColor.Click+=delegate{accentArgb=0;redraw();};
        preview.Paint+=delegate(object sender,PaintEventArgs e){
            var value=Value();var palette=LauncherSkin.Get(value);e.Graphics.Clear(palette.Background);
            int w=Math.Max(20,preview.ClientSize.Width-18),h=Math.Min(48,Math.Max(30,(preview.ClientSize.Height-24)/2));
            // PaintSurface uses Graphics.Clear; draw each sample to independent small bitmap.
            using(var bmp=new Bitmap(w,h))using(var g=Graphics.FromImage(bmp)){
                SkinButton.PaintSurface(g,new Rectangle(0,0,w,h),palette.Panel,value,false,false,true,palette.Background);
                using(var f=LauncherSkin.CreateFont(value.FontName,value.FontSize,FontStyle.Regular))TextRenderer.DrawText(g,"BeatSage BMAX（8画面）  5 / 8",f,new Rectangle(10,0,w-20,h-6),LauncherSkin.Ink(palette.Panel,palette.Text),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                using(var brush=new SolidBrush(Color.DeepSkyBlue))g.FillRectangle(brush,4,h-6,(w-8)*5/8,4);
                e.Graphics.DrawImageUnscaled(bmp,9,6);
                SkinButton.PaintSurface(g,new Rectangle(0,0,w,h),palette.Accent,value,false,false,true,palette.Background);
                using(var f=LauncherSkin.CreateFont(value.FontName,value.FontSize,FontStyle.Regular))TextRenderer.DrawText(g,"あいうえお・アイウエオ・日本語・譜面設定",f,new Rectangle(8,0,w-16,h),LauncherSkin.Ink(palette.Accent,palette.Text),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                e.Graphics.DrawImageUnscaled(bmp,9,h+12);
            }
        };
        ok.Click+=delegate{Result=Value();};redraw();
    }
    LauncherAppearance Value(){return LauncherSkin.Safe(new LauncherAppearance{Material=LauncherSkin.Ids[Math.Max(0,theme.SelectedIndex)],FontName=font.SelectedItem as string??"Yu Gothic UI",FontSize=(float)fontSize.Value,Radius=radius.Value,Depth=depth.Value,AccentArgb=accentArgb,Acrylic=acrylic.Checked});}
}
