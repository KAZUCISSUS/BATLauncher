using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Serialization;

public class VrSkinSide {
    [DisplayName("画像ファイル")] public string ImagePath {get;set;}
    [DisplayName("画像濃度 (0-100)")] public int ImageOpacity {get;set;}
    [DisplayName("キー濃度 (0-100)")] public int KeyOpacity {get;set;}
    [DisplayName("画像拡大率 (%)")] public int Zoom {get;set;}
    [DisplayName("画像位置 X (%)")] public int OffsetX {get;set;}
    [DisplayName("画像位置 Y (%)")] public int OffsetY {get;set;}
    [DisplayName("文字色 (#RRGGBB)")] public string TextColor {get;set;}
    [DisplayName("枠線色 (#RRGGBB)")] public string BorderColor {get;set;}
    public VrSkinSide(){ImagePath="";ImageOpacity=100;KeyOpacity=82;Zoom=100;TextColor="#EDF2FA";BorderColor="#506B87";}
}
public class VrSkin {
    public string Name="標準";
    public VrSkinSide Vowels=new VrSkinSide(), Consonants=new VrSkinSide();
}
public class VrKeyboardSettings {
    public int X=int.MinValue,Y=int.MinValue,Gap=280,KeySize=54,SelectedSkin=0;
    public bool Mirror=false, ShowNumpad=false, ShowPhrases=false;
    public List<VrSkin> Skins=new List<VrSkin>();
    public List<string> Phrases=new List<string>();
    public static VrKeyboardSettings Defaults(){
        var s=new VrKeyboardSettings();s.Skins.Add(new VrSkin());s.Phrases.AddRange(new[]{"FOUR SEASONS","DARK TANGO","Dark Gothic TANGO","HLD"});return s;
    }
    public static VrKeyboardSettings Load(string path){
        try{using(var f=File.OpenRead(path)){var s=(VrKeyboardSettings)new XmlSerializer(typeof(VrKeyboardSettings)).Deserialize(f);if(s.Skins.Count==0)s.Skins.Add(new VrSkin());s.SelectedSkin=Math.Max(0,Math.Min(s.Skins.Count-1,s.SelectedSkin));return s;}}
        catch{return Defaults();}
    }
    public void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";
        using(var f=File.Create(tmp))new XmlSerializer(typeof(VrKeyboardSettings)).Serialize(f,this);
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
}
internal sealed class VrModifiers {
    internal readonly int[] State=new int[4];
    internal void Click(int i,bool twice){State[i]=twice?2:(State[i]==0?1:0);}
    internal void Consume(){for(int i=0;i<4;i++)if(State[i]==1)State[i]=0;}
    internal void Clear(){Array.Clear(State,0,State.Length);}
}
internal static class VrInput {
    [StructLayout(LayoutKind.Sequential)] internal struct Keyboard {public ushort vk,scan; public uint flags,time; public UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)] internal struct Mouse {public int x,y;public uint data,flags,time;public UIntPtr extra;}
    [StructLayout(LayoutKind.Explicit)] internal struct InputUnion {
        [FieldOffset(0)] public Keyboard key;
        [FieldOffset(0)] public Mouse mouse;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Input {public uint type;public InputUnion data;}
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] input,int size);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern short VkKeyScanEx(char c,IntPtr layout);
    static readonly int[] ModKeys={0x10,0x11,0x12,0x5B};
    static bool Extended(int key){return key==0x21||key==0x22||key==0x23||key==0x24||(key>=0x25&&key<=0x28)||key==0x2C||key==0x2D||key==0x2E||key==0x6F||key==0x5B||key==0x5D;}
    internal static Input Event(int vk,int scan,uint flags){return new Input{type=1,data=new InputUnion{key=new Keyboard{vk=(ushort)vk,scan=(ushort)scan,flags=flags}}};}
    static void Pair(List<Input> list,int vk,int scan,uint flags){list.Add(Event(vk,scan,flags));list.Add(Event(vk,scan,flags|2));}
    internal static Input[] TextEvents(string s){var list=new List<Input>();foreach(char c in s)Pair(list,0,c,4);return list.ToArray();}
    internal static bool Send(IntPtr target,int vk,string literal,VrModifiers mods,bool phrase,bool keypadEnter=false){
        if(target==IntPtr.Zero||target!=GetForegroundWindow())return false;
        var list=new List<Input>();var pressed=new List<int>();int required=0;
        // Dedicated symbols are literal, but Ctrl/Alt combinations use the active layout.
        if(!phrase&&literal!=null&&literal.Length==1&&(mods.State[1]!=0||mods.State[2]!=0)){
            uint pid;short m=VkKeyScanEx(literal[0],GetKeyboardLayout(GetWindowThreadProcessId(target,out pid)));
            if(m!=-1){vk=m&255;required=(m>>8)&7;literal=null;}
        }
        if(!phrase&&literal==null){
            for(int i=0;i<4;i++)if((mods.State[i]!=0||(required&(1<<i))!=0)&&(GetAsyncKeyState(ModKeys[i])&0x8000)==0){pressed.Add(ModKeys[i]);list.Add(Event(ModKeys[i],0,Extended(ModKeys[i])?1u:0u));}
            Pair(list,vk,0,Extended(vk)||keypadEnter?1u:0u);
            for(int i=pressed.Count-1;i>=0;i--)list.Add(Event(pressed[i],0,Extended(pressed[i])?3u:2u));
        }else list.AddRange(TextEvents(literal??""));
        if(list.Count==0)return true;
        if(target!=GetForegroundWindow())return false;
        var arr=list.ToArray();uint sent=SendInput((uint)arr.Length,arr,Marshal.SizeOf(typeof(Input)));
        if(sent!=(uint)arr.Length&&sent>0){
            // Do not leave injected modifiers down after an interrupted batch.
            var release=pressed.Select(k=>Event(k,0,Extended(k)?3u:2u)).ToArray();
            if(release.Length>0)SendInput((uint)release.Length,release,Marshal.SizeOf(typeof(Input)));
        }
        return sent==(uint)arr.Length;
    }
}
internal sealed class VrKey {
    internal Rectangle Bounds;internal string Label;internal int Vk;internal string Literal;internal Action Action;internal int Modifier=-1;internal bool IsPad,PadEnter;
}
internal sealed class VrKeyboard:IDisposable {
    readonly string path;
    internal VrKeyboardSettings S;
    internal readonly VrModifiers Mods=new VrModifiers();
    VrPanel panel;
    internal bool PhrasePanel;
    internal int PhrasePage;
    internal string Status="";
    internal VrKeyboard(string configDir){path=Path.Combine(configDir,"vr-keyboard.xml");S=VrKeyboardSettings.Load(path);PhrasePanel=S.ShowPhrases;}
    internal void Toggle(){if(panel!=null&&panel.Visible)Hide();else{if(panel==null)panel=new VrPanel(this);Status="入力先をクリックしてから入力";RefreshLayout();panel.Show();}}
    internal void Hide(){if(panel!=null)panel.Hide();Mods.Clear();Save();}
    void Save(){try{S.Save(path);}catch(Exception e){Status="設定保存失敗: "+e.Message;RefreshSkin();}}
    internal void RefreshSkin(){if(panel!=null)panel.Invalidate();}
    internal void Send(VrKey key){
        IntPtr target=VrInput.GetForegroundWindow();
        if(panel==null||target==panel.Handle)return;
        bool ok=VrInput.Send(target,key.Vk,key.Literal,Mods,false,key.PadEnter);
        Mods.Consume();Status=ok?"":"入力できません（入力先・管理者権限を確認）";RefreshSkin();
    }
    internal void Insert(string value){
        IntPtr target=VrInput.GetForegroundWindow();if(panel==null||target==panel.Handle)return;
        bool ok=VrInput.Send(target,0,value,Mods,true);Mods.Consume();Status=ok?"":"定型文を入力できません";RefreshSkin();
    }
    internal void ChangeSize(int delta){S.KeySize=Math.Max(36,Math.Min(110,S.KeySize+delta));RefreshLayout();Save();}
    internal void TogglePhrases(){PhrasePanel=!PhrasePanel;S.ShowPhrases=PhrasePanel;PhrasePage=0;RefreshLayout();Save();}
    internal void PagePhrases(int delta){int n=Math.Max(1,(S.Phrases.Count+5)/6);PhrasePage=(PhrasePage+delta+n)%n;RefreshLayout();}
    Rectangle Area(){return S.X==int.MinValue?Screen.FromPoint(Cursor.Position).WorkingArea:Screen.FromPoint(new Point(S.X,S.Y)).WorkingArea;}
    internal static int FitUnit(Size area,int size,bool phrases){
        int n=Math.Min(Math.Max(36,Math.Min(110,size)),(area.Width-16)/23);
        return Math.Max(12,Math.Min(n,(area.Height-70)/(phrases?11:8)));
    }
    internal void RefreshLayout(){
        if(panel==null)return;Rectangle a=Area();panel.Build(FitUnit(a.Size,S.KeySize,PhrasePanel));
        if(S.X==int.MinValue){S.X=a.Left+(a.Width-panel.Width)/2;S.Y=a.Bottom-panel.Height-12;}Position(true);
    }
    void Position(bool clamp){
        if(panel==null)return;
        if(clamp){Rectangle a=Area();S.X=Math.Max(a.Left,Math.Min(a.Right-panel.Width,S.X));S.Y=Math.Max(a.Top,Math.Min(a.Bottom-panel.Height,S.Y));}
        panel.Location=new Point(S.X,S.Y);
    }
    internal void Drag(int dx,int dy){S.X+=dx;S.Y+=dy;Position(false);}
    internal void DragDone(){Position(true);Save();}
    internal void Configure(){
        using(var d=new VrKeyboardDialog(S)){if(d.ShowDialog()==DialogResult.OK){S.KeySize=d.KeySize;S.Phrases=d.Phrases;PhrasePage=0;RefreshLayout();Save();}}
        Status="入力先を再選択";RefreshSkin();
    }
    public void Dispose(){Save();Mods.Clear();if(panel!=null)panel.Dispose();}
}
internal sealed class VrPanel:Form {
    readonly VrKeyboard owner;readonly List<VrKey> keys=new List<VrKey>();
    int unit;Point dragStart;bool dragging;
    VrKey down,lastModifier;int lastTick;
    internal VrPanel(VrKeyboard o){
        owner=o;Text="VR Keyboard";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
    }
    protected override bool ShowWithoutActivation{get{return true;}}
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;owner.Hide();}base.OnFormClosing(e);}
    static VrKey K(string label,int vk){return new VrKey{Label=label,Vk=vk};}
    static VrKey L(string label){return new VrKey{Label=label,Literal=label};}
    static VrKey A(string label,Action a){return new VrKey{Label=label,Action=a};}
    static VrKey M(string label,int i){return new VrKey{Label=label,Modifier=i};}
    internal string[] KeyLabels{get{return keys.Select(x=>x.Label).ToArray();}}
    internal Rectangle[] PadKeyBounds{get{return keys.Where(x=>x.IsPad).Select(x=>x.Bounds).ToArray();}}
    internal Rectangle KeyBounds(string label){return keys.First(x=>x.Label==label).Bounds;}
    internal bool NonActivating{get{return ShowWithoutActivation&&(CreateParams.ExStyle&0x08000000)!=0;}}
    void Key(float x,float y,float w,float h,VrKey k,bool pad=false){
        int l=8+(int)Math.Round(x*unit),t=30+(int)Math.Round(y*unit),r=8+(int)Math.Round((x+w)*unit),b=30+(int)Math.Round((y+h)*unit);
        int gap=Math.Max(2,unit/13);k.Bounds=new Rectangle(l+gap/2,t+gap/2,Math.Max(1,r-l-gap),Math.Max(1,b-t-gap));k.IsPad=pad;keys.Add(k);
    }
    void Row(float y,VrKey[] row,float[] widths){float x=0;for(int i=0;i<row.Length;i++){Key(x,y,widths[i],1,row[i]);x+=widths[i];}}
    static VrKey[] Letters(string s){return s.Select(c=>K(c.ToString(),c)).ToArray();}
    static float[] Widths(int middle,float start,float end){return new[]{start}.Concat(Enumerable.Repeat(1f,middle)).Concat(new[]{end}).ToArray();}
    internal void Build(int u){
        unit=u;keys.Clear();
        // Full-size JIS, standard main block, 3-column navigation block and 4-column keypad.
        Key(0,0,1,.8f,K("Esc",27));
        for(int i=0;i<12;i++)Key(2+i+(i/4)*.5f,0,1,.8f,K("F"+(i+1),112+i));
        Key(15.35f,0,1,.8f,K("Print\nScreen",44));Key(16.35f,0,1,.8f,K("Scroll\nLock",145));Key(17.35f,0,1,.8f,K("Pause\nBreak",19));
        var numbers=new[]{K("半角\n全角",0xF3),K("!\n1",49),K("\"\n2",50),K("#\n3",51),K("$\n4",52),K("%\n5",53),K("&\n6",54),K("'\n7",55),K("(\n8",56),K(")\n9",57),K("0",48),K("=\n-",0xBD),K("~\n^",0xDE),K("|\n¥",0xDC),K("Back\nSpace",8)};
        Row(1,numbers,Enumerable.Repeat(1f,15).ToArray());
        Row(2,new[]{K("Tab",9)}.Concat(Letters("QWERTYUIOP")).Concat(new[]{K("`\n@",0xC0),K("{\n[",0xDB),K("}\n]",0xDD)}).ToArray(),Widths(12,1.5f,1.5f));
        Row(3,new[]{K("英数\nCaps Lock",20)}.Concat(Letters("ASDFGHJKL")).Concat(new[]{K("+\n;",0xBB),K("*\n:",0xBA),K("Enter",13)}).ToArray(),Widths(11,1.75f,2.25f));
        Row(4,new[]{M("Shift",0)}.Concat(Letters("ZXCVBNM")).Concat(new[]{K("<\n,",0xBC),K(">\n.",0xBE),K("?\n/",0xBF),K("_\n\\",0xE2),M("Shift",0)}).ToArray(),Widths(11,2.25f,1.75f));
        Row(5,new[]{M("Ctrl",1),M("Win",3),M("Alt",2),K("無変換",0x1D),K("Space",32),K("変換",0x1C),K("かな\nローマ字",0x15),M("Alt",2),K("Menu",0x5D),M("Ctrl",1)},new[]{1.2f,1.2f,1.2f,1f,4.2f,1f,1.2f,1.2f,1.2f,1.6f});
        var nav=new[]{K("Insert",45),K("Home",36),K("Page\nUp",33),K("Delete",46),K("End",35),K("Page\nDown",34)};
        for(int i=0;i<nav.Length;i++)Key(15.35f+i%3,1+i/3,1,1,nav[i]);
        Key(16.35f,4,1,1,K("↑",38));Key(15.35f,5,1,1,K("←",37));Key(16.35f,5,1,1,K("↓",40));Key(17.35f,5,1,1,K("→",39));
        float px=18.65f;
        var top=new[]{K("Num\nLock",144),K("/",111),K("*",106),K("-",109)};
        for(int i=0;i<4;i++)Key(px+i,1,1,1,top[i],true);
        for(int r=0;r<3;r++)for(int c=0;c<3;c++){int n=7-r*3+c;Key(px+c,2+r,1,1,K(n.ToString(),96+n),true);}
        Key(px+3,2,1,2,K("+",107),true);var pe=K("Enter",13);pe.PadEnter=true;Key(px+3,4,1,2,pe,true);
        Key(px,5,2,1,K("0",96),true);Key(px+2,5,1,1,K(".",110),true);
        // Preserve the curated literal symbols rather than depending on the OS layout.
        var symbols="()[]-+_:;".Select(c=>L(c.ToString())).ToArray();for(int i=0;i<symbols.Length;i++)Key(i*1.15f,6.12f,1.15f,.85f,symbols[i]);
        Key(10.5f,6.12f,2.4f,.85f,A("定型文",owner.TogglePhrases));Key(13,6.12f,2.2f,.85f,A("キー−",()=>owner.ChangeSize(-5)));Key(15.25f,6.12f,2.2f,.85f,A("キー＋",()=>owner.ChangeSize(5)));Key(17.5f,6.12f,2.5f,.85f,A("設定",owner.Configure));Key(20.05f,6.12f,2.6f,.85f,A("閉じる",owner.Hide));
        float h=7.1f;
        if(owner.PhrasePanel){
            var phrases=owner.S.Phrases.Skip(owner.PhrasePage*6).Take(6).ToArray();
            for(int i=0;i<phrases.Length;i++){string value=phrases[i];Key((i%3)*7.55f,h+i/3,7.55f,1,A(value,()=>owner.Insert(value)));}
            h+=2;
            if(owner.S.Phrases.Count>6){Key(0,h,3,0.7f,A("前へ",()=>owner.PagePhrases(-1)));Key(3.1f,h,3,0.7f,A("次へ",()=>owner.PagePhrases(1)));h+=.75f;}
        }
        ClientSize=new Size((int)Math.Ceiling(22.65f*u)+16,(int)Math.Ceiling(h*u)+58);Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var p=LauncherSkin.Palette;var a=LauncherSkin.Current;g.Clear(p.Background);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var titleFont=new Font(Font.FontFamily,12,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var keyFont=new Font(LauncherSkin.FontFor(10,FontStyle.Regular).FontFamily,Math.Max(10,unit*.32f),FontStyle.Regular,GraphicsUnit.Pixel))
        using(var smallFont=new Font(keyFont.FontFamily,Math.Max(8,unit*.23f),FontStyle.Regular,GraphicsUnit.Pixel)){
            TextRenderer.DrawText(g,"VR キーボード  /  JIS　（ドラッグで移動）",titleFont,new Rectangle(8,0,Width-16,28),p.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            var surfaces=new Dictionary<string,Bitmap>();
            try{foreach(var k in keys){
                int state=k.Modifier<0?0:owner.Mods.State[k.Modifier];Color fill=state>0?p.Accent:p.Panel;
                if(k==down)fill=LauncherSkin.Mix(fill,Color.Black,.2f);
                var r=k.Bounds;string id=r.Width+"x"+r.Height+":"+fill.ToArgb();Bitmap surface;
                if(!surfaces.TryGetValue(id,out surface)){surface=new Bitmap(r.Width,r.Height);surfaces.Add(id,surface);using(var sg=Graphics.FromImage(surface))SkinButton.PaintSurface(sg,new Rectangle(0,0,r.Width,r.Height),fill,a,false,false,true,p.Background);}
                g.DrawImageUnscaled(surface,r.Location);
                TextRenderer.DrawText(g,k.Label+(state==2?" ●":state==1?" ↑":""),k.Label.Length>3?smallFont:keyFont,r,LauncherSkin.Ink(fill,p.Text),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            }}finally{foreach(var surface in surfaces.Values)surface.Dispose();}
            string[] indicator={"Num","Caps","Scroll"};Keys[] locks={Keys.NumLock,Keys.CapsLock,Keys.Scroll};
            for(int i=0;i<3;i++){
                int x=8+(int)((18.7+i*1.25)*unit),y=33,diam=Math.Max(4,unit/8);bool on=Control.IsKeyLocked(locks[i]);
                using(var b=new SolidBrush(on?p.Green:p.Muted))g.FillEllipse(b,x,y,diam,diam);
                TextRenderer.DrawText(g,indicator[i],smallFont,new Rectangle(x,y+diam,(int)(unit*1.2),Math.Max(10,unit/2)),p.Text,TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(g,owner.Status,smallFont,new Rectangle(8,Height-27,Width-16,24),p.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;if(e.Y<28){dragging=true;dragStart=Cursor.Position;Capture=true;return;}down=keys.FirstOrDefault(k=>k.Bounds.Contains(e.Location));if(down!=null){Capture=true;Invalidate();}}
    protected override void OnMouseMove(MouseEventArgs e){if(dragging){Point p=Cursor.Position;owner.Drag(p.X-dragStart.X,p.Y-dragStart.Y);dragStart=p;}}
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;if(dragging){dragging=false;Capture=false;owner.DragDone();return;}
        var k=down;down=null;Capture=false;Invalidate();if(k==null||!k.Bounds.Contains(e.Location))return;
        if(k.Modifier>=0){int now=Environment.TickCount;bool twice=lastModifier==k&&unchecked((uint)(now-lastTick))<=(uint)SystemInformation.DoubleClickTime;owner.Mods.Click(k.Modifier,twice);lastModifier=twice?null:k;lastTick=now;Invalidate();}
        else{lastModifier=null;if(k.Action!=null)k.Action();else owner.Send(k);}
    }
}
internal sealed class VrKeyboardDialog:Form {
    readonly NumericUpDown size=new NumericUpDown{Minimum=36,Maximum=110,Increment=2,Dock=DockStyle.Top};
    readonly TextBox phrases=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,AcceptsReturn=true};
    internal int KeySize{get{return (int)size.Value;}}
    internal List<string> Phrases{get{return phrases.Lines.Where(s=>!String.IsNullOrWhiteSpace(s)).Select(s=>s.Trim()).ToList();}}
    internal VrKeyboardDialog(VrKeyboardSettings settings){
        Text="VR キーボード設定";TopMost=true;StartPosition=FormStartPosition.CenterScreen;Size=new Size(550,440);
        size.Value=Math.Max(36,Math.Min(110,settings.KeySize));phrases.Lines=settings.Phrases.ToArray();
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,28));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,28));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        layout.Controls.Add(new Label{Text="キーサイズ (px) — スキンはLauncher本体と共通",Dock=DockStyle.Fill},0,0);layout.Controls.Add(size,0,1);
        layout.Controls.Add(new Label{Text="定型文（1行につき1件）",Dock=DockStyle.Fill},0,2);layout.Controls.Add(phrases,0,3);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var ok=new SkinButton{Text="保存",DialogResult=DialogResult.OK,AutoSize=true};var cancel=new SkinButton{Text="キャンセル",DialogResult=DialogResult.Cancel,AutoSize=true};bar.Controls.Add(ok);bar.Controls.Add(cancel);layout.Controls.Add(bar,0,4);Controls.Add(layout);AcceptButton=ok;CancelButton=cancel;
    }
}
