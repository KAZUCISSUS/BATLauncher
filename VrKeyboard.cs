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
    internal readonly int[] State=new int[3];
    internal void Click(int i,bool twice){State[i]=twice?2:(State[i]==0?1:0);}
    internal void Consume(){for(int i=0;i<3;i++)if(State[i]==1)State[i]=0;}
    internal void Clear(){Array.Clear(State,0,3);}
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
    static readonly int[] ModKeys={0x10,0x11,0x12};
    static bool Extended(int key){return key==0x21||key==0x22||key==0x23||key==0x24||(key>=0x25&&key<=0x28)||key==0x2C||key==0x2D||key==0x2E||key==0x6F;}
    internal static Input Event(int vk,int scan,uint flags){return new Input{type=1,data=new InputUnion{key=new Keyboard{vk=(ushort)vk,scan=(ushort)scan,flags=flags}}};}
    static void Pair(List<Input> list,int vk,int scan,uint flags){list.Add(Event(vk,scan,flags));list.Add(Event(vk,scan,flags|2));}
    internal static Input[] TextEvents(string s){var list=new List<Input>();foreach(char c in s)Pair(list,0,c,4);return list.ToArray();}
    internal static bool Send(IntPtr target,int vk,string literal,VrModifiers mods,bool phrase){
        if(target==IntPtr.Zero||target!=GetForegroundWindow())return false;
        var list=new List<Input>();var pressed=new List<int>();int required=0;
        // Dedicated symbols are literal, but Ctrl/Alt combinations use the active layout.
        if(!phrase&&literal!=null&&literal.Length==1&&(mods.State[1]!=0||mods.State[2]!=0)){
            uint pid;short m=VkKeyScanEx(literal[0],GetKeyboardLayout(GetWindowThreadProcessId(target,out pid)));
            if(m!=-1){vk=m&255;required=(m>>8)&7;literal=null;}
        }
        if(!phrase&&literal==null){
            for(int i=0;i<3;i++)if((mods.State[i]!=0||(required&(1<<i))!=0)&&(GetAsyncKeyState(ModKeys[i])&0x8000)==0){pressed.Add(ModKeys[i]);list.Add(Event(ModKeys[i],0,0));}
            Pair(list,vk,0,Extended(vk)?1u:0u);
            for(int i=pressed.Count-1;i>=0;i--)list.Add(Event(pressed[i],0,2));
        }else list.AddRange(TextEvents(literal??""));
        if(list.Count==0)return true;
        if(target!=GetForegroundWindow())return false;
        var arr=list.ToArray();uint sent=SendInput((uint)arr.Length,arr,Marshal.SizeOf(typeof(Input)));
        if(sent!=(uint)arr.Length&&sent>0){
            // Do not leave injected modifiers down after an interrupted batch.
            var release=pressed.Select(k=>Event(k,0,2)).ToArray();
            if(release.Length>0)SendInput((uint)release.Length,release,Marshal.SizeOf(typeof(Input)));
        }
        return sent==(uint)arr.Length;
    }
}
internal sealed class VrKey {
    internal Rectangle Bounds;internal string Label;internal int Vk;internal string Literal;internal Action Action;internal int Modifier=-1;internal bool IsPad;
}
internal sealed class VrKeyboard : IDisposable {
    readonly string path;
    internal VrKeyboardSettings S;
    internal readonly VrModifiers Mods=new VrModifiers();
    VrPanel vowels,consonants;
    internal bool Numpad,PhrasePanel;
    internal int PhrasePage;
    internal string Status="";
    bool disposed;
    internal VrKeyboard(string configDir){path=Path.Combine(configDir,"vr-keyboard.xml");S=VrKeyboardSettings.Load(path);Numpad=S.ShowNumpad;PhrasePanel=S.ShowPhrases;}
    internal bool Visible {get{return vowels!=null&&vowels.Visible;}}
    internal void Toggle(){if(Visible)Hide();else Show();}
    void Show(){
        if(disposed)return;
        if(vowels==null){vowels=new VrPanel(this,true);consonants=new VrPanel(this,false);}
        Status="入力先をクリックしてから入力";RefreshLayout();
        vowels.Show();consonants.Show();
    }
    internal void Hide(){if(vowels!=null){vowels.Hide();consonants.Hide();}Mods.Clear();Save();}
    void Save(){try{S.Save(path);}catch(Exception e){Status="設定保存失敗: "+e.Message;RefreshKeys();}}
    internal void RefreshKeys(){if(vowels!=null){vowels.Invalidate();consonants.Invalidate();}}
    internal void Send(VrKey k){
        IntPtr target=VrInput.GetForegroundWindow();
        if(target==vowels.Handle||target==consonants.Handle)return;
        bool ok=VrInput.Send(target,k.Vk,k.Literal,Mods,false);
        Mods.Consume();Status=ok?"":"入力できません（入力先・管理者権限を確認）";RefreshKeys();
    }
    internal void Insert(string phrase){
        IntPtr target=VrInput.GetForegroundWindow();if(target==vowels.Handle||target==consonants.Handle)return;
        bool ok=VrInput.Send(target,0,phrase,Mods,true);Mods.Consume();
        Status=ok?"":"定型文を入力できません";RefreshKeys();
    }
    internal void ChangeGap(int delta){S.Gap=Math.Max(0,Math.Min(2000,S.Gap+delta));RefreshLayout();Save();}
    internal void ChangeSize(int delta){S.KeySize=Math.Max(36,Math.Min(110,S.KeySize+delta));RefreshLayout();Save();}
    internal void Mirror(){S.Mirror=!S.Mirror;RefreshLayout();Save();}
    internal void ToggleNum(){Numpad=!Numpad;S.ShowNumpad=Numpad;RefreshLayout();Save();}
    internal void TogglePhrases(){PhrasePanel=!PhrasePanel;S.ShowPhrases=PhrasePanel;PhrasePage=0;RefreshLayout();Save();}
    internal void PagePhrases(int delta){int n=Math.Max(1,(S.Phrases.Count+5)/6);PhrasePage=(PhrasePage+delta+n)%n;RefreshLayout();}
    internal void Drag(int dx,int dy){S.X+=dx;S.Y+=dy;Position(false);}
    internal void DragDone(){Position(true);Save();}
    internal void RefreshLayout(){
        if(vowels==null)return;
        Rectangle area=Area();
        int unit=FitUnit(area.Size,S.KeySize,S.Gap,Numpad,PhrasePanel);
        vowels.Build(unit);consonants.Build(unit);Position(true);
        RefreshKeys();
    }
    // Preserve the configured central gap where screen space allows. Only the
    // outside edges grow when the two number pads are opened.
    internal static int FitUnit(Size area,int keySize,int gap,bool numpad,bool phrases){
        int columns=numpad?25:17,margin=numpad?40:24;
        int reserved=Math.Max(0,Math.Min(gap,area.Width-margin-columns*20));
        int unit=Math.Max(20,Math.Min(Math.Max(36,Math.Min(110,keySize)),(area.Width-margin-reserved)/columns));
        while(unit>20&&unit*(phrases?12:8)+80>area.Height)unit--;
        return unit;
    }
    Rectangle Area(){return S.X==int.MinValue?Screen.FromPoint(Cursor.Position).WorkingArea:Screen.FromPoint(new Point(S.X,S.Y)).WorkingArea;}
    void Position(bool clamp){
        Rectangle a=Area();VrPanel left=S.Mirror?consonants:vowels,right=S.Mirror?vowels:consonants;
        int gap=Math.Max(0,Math.Min(S.Gap,a.Width-left.Width-right.Width));
        int height=Math.Max(left.Height,right.Height),width=left.Width+right.Width+gap;
        int outsideLeft=left.MainOffset;
        // X is the left edge of the main keyboard, not the optional keypad.
        // Existing settings use this same origin with no keypad.
        if(S.X==int.MinValue){S.X=a.Left+(a.Width-width)/2+outsideLeft;S.Y=a.Bottom-height-20;}
        if(clamp){S.X=Math.Max(a.Left+outsideLeft,Math.Min(a.Right-width+outsideLeft,S.X));S.Y=Math.Max(a.Top,Math.Min(a.Bottom-height,S.Y));}
        left.Location=new Point(S.X-outsideLeft,S.Y);
        right.Location=new Point(S.X+left.MainWidth+gap,S.Y);
    }
    internal VrSkinSide Skin(bool vowel){return vowel?S.Skins[S.SelectedSkin].Vowels:S.Skins[S.SelectedSkin].Consonants;}
    internal void Configure(){
        using(var dlg=new VrKeyboardDialog(S)){if(dlg.ShowDialog()==DialogResult.OK){S=dlg.Result;PhrasePage=0;vowels.ReloadSkin();consonants.ReloadSkin();RefreshLayout();Save();}}
        // A settings dialog is deliberately focusable. Selecting the target again is explicit.
        Status="入力先を再選択";RefreshKeys();
    }
    public void Dispose(){if(disposed)return;disposed=true;Mods.Clear();Save();if(vowels!=null){vowels.Dispose();consonants.Dispose();}}
}
internal sealed class VrPanel : Form {
    readonly VrKeyboard owner;readonly bool vowel;
    readonly List<VrKey> keys=new List<VrKey>();
    Image skinImage; string skinError="";
    Font keyFont,smallFont;
    Point dragStart;bool dragging;
    VrKey down,lastModifier;int lastTick;
    int unit;
    internal int MainOffset {get;private set;}
    internal int MainWidth {get;private set;}
    internal Rectangle[] PadKeyBounds {get{return keys.Where(k=>k.IsPad).Select(k=>k.Bounds).ToArray();}}
    internal Rectangle[] MainKeyBounds {get{return keys.Where(k=>!k.IsPad).Select(k=>k.Bounds).ToArray();}}
    internal Rectangle MainKeyBoundsFor(string label){return keys.First(k=>!k.IsPad&&k.Label==label).Bounds;}
    internal VrPanel(VrKeyboard o,bool v){
        owner=o;vowel=v;Text="VR Keyboard "+(v?"母音":"子音");
        SetStyle(ControlStyles.StandardClick|ControlStyles.StandardDoubleClick,true);
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(21,26,35);DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        ReloadSkin();
    }
    protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;owner.Hide();}base.OnFormClosing(e);}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    internal static Color ParseColor(string s,Color fallback){try{return ColorTranslator.FromHtml(s);}catch{return fallback;}}
    internal void ReloadSkin(){
        if(skinImage!=null){skinImage.Dispose();skinImage=null;}
        skinError="";string p=owner.Skin(vowel).ImagePath;
        if(String.IsNullOrWhiteSpace(p))return;
        try{skinImage=LoadImage(p);}catch(Exception e){skinError="画像: "+e.Message;}
    }
    internal static Image LoadImage(string p){
        try{using(var img=Image.FromFile(p))return new Bitmap(img);}
        catch{
            if(!String.Equals(Path.GetExtension(p),".webp",StringComparison.OrdinalIgnoreCase))throw;
            // Windows codec if available, otherwise existing FFmpeg installation.
            try{using(var f=File.OpenRead(p)){var decoder=System.Windows.Media.Imaging.BitmapDecoder.Create(f,System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(decoder.Frames[0]);using(var m=new MemoryStream()){enc.Save(m);m.Position=0;using(var img=Image.FromStream(m))return new Bitmap(img);}}}
            catch{
                string tmp=Path.Combine(Path.GetTempPath(),"vrskin-"+Guid.NewGuid().ToString("N")+".png");
                try{AudioNormalizer.RunTool(AudioNormalizer.FindTool("ffmpeg"),new[]{"-hide_banner","-loglevel","error","-nostdin","-i",p,"-frames:v","1",tmp},System.Threading.CancellationToken.None);using(var img=Image.FromFile(tmp))return new Bitmap(img);}
                finally{try{File.Delete(tmp);}catch{}}
            }
        }
    }
    void Row(int y,int h,params VrKey[] row){
        int span=MainWidth-12;
        for(int i=0;i<row.Length;i++){int l=MainOffset+6+i*span/row.Length,r=MainOffset+6+(i+1)*span/row.Length;row[i].Bounds=new Rectangle(l+2,y+2,r-l-4,h-4);keys.Add(row[i]);}
    }
    void PadKey(int origin,int top,int col,int row,int spanX,int spanY,VrKey k){
        k.IsPad=true;k.Bounds=new Rectangle(origin+4+col*unit+2,top+row*unit+2,spanX*unit-4,spanY*unit-4);keys.Add(k);
    }
    void BuildPad(int origin,int top){
        PadKey(origin,top,0,0,1,1,K("NumLock",0x90));PadKey(origin,top,1,0,1,1,K("/",0x6F));PadKey(origin,top,2,0,1,1,K("*",0x6A));PadKey(origin,top,3,0,1,1,K("-",0x6D));
        for(int r=0;r<3;r++)for(int c=0;c<3;c++){int n=7-r*3+c;PadKey(origin,top,c,r+1,1,1,K(n.ToString(),0x60+n));}
        PadKey(origin,top,3,1,1,2,K("+",0x6B));PadKey(origin,top,3,3,1,2,K("Enter",13));
        PadKey(origin,top,0,4,2,1,K("0",0x60));PadKey(origin,top,2,4,1,1,K(".",0x6E));
    }
    static VrKey K(string label,int vk){return new VrKey{Label=label,Vk=vk};}
    static VrKey L(string label){return new VrKey{Label=label,Literal=label};}
    static VrKey A(string label,Action a){return new VrKey{Label=label,Action=a};}
    static VrKey M(string label,int i){return new VrKey{Label=label,Modifier=i};}
    internal string[] KeyLabels {get{return keys.Select(k=>k.Label).ToArray();}}
    internal bool NonActivating {get{return ShowWithoutActivation&&(CreateParams.ExStyle&0x08000000)!=0;}}
    internal void Build(int u){
        unit=u;keys.Clear();if(keyFont!=null)keyFont.Dispose();if(smallFont!=null)smallFont.Dispose();
        keyFont=new Font("Segoe UI",Math.Max(11,u*.36f),FontStyle.Bold,GraphicsUnit.Pixel);
        smallFont=new Font("Yu Gothic UI",Math.Max(10,u*.22f),FontStyle.Bold,GraphicsUnit.Pixel);
        MainWidth=u*(vowel?8:9)+12;
        int padWidth=owner.Numpad?4*u+8:0;
        bool outsideLeft=vowel!=owner.S.Mirror;
        MainOffset=outsideLeft?padWidth:0;
        int width=MainWidth+padWidth, half=Math.Max(29,u*2/3),y=28;
        ClientSize=new Size(width,100);
        Row(y,half,A("定型文",owner.TogglePhrases),A("テンキー",owner.ToggleNum),A("間隔−",()=>owner.ChangeGap(-40)),A("間隔＋",()=>owner.ChangeGap(40)),A("設定",owner.Configure));y+=half;
        if(vowel&&owner.PhrasePanel){
            int start=owner.PhrasePage*6;int max=Math.Min(owner.S.Phrases.Count-start,6);
            for(int i=0;i<max;i+=2){var row=owner.S.Phrases.Skip(start+i).Take(Math.Min(2,max-i)).Select(s=>A(s,()=>owner.Insert(s))).ToArray();Row(y,u,row);y+=u;}
            if(owner.S.Phrases.Count>6){int pages=(owner.S.Phrases.Count+5)/6;Row(y,half,A("前へ",()=>owner.PagePhrases(-1)),A((owner.PhrasePage+1)+"/"+pages,()=>owner.PagePhrases(1)),A("次へ",()=>owner.PagePhrases(1)));y+=half;}
        }
        if(vowel){
            Row(y,u,"1234567890".Select(c=>K(c.ToString(),c)).ToArray());y+=u;
            Row(y,u*2,"AIUEO".Select(c=>K(c.ToString(),c)).ToArray());y+=u*2;
            Row(y,u,K("Esc",27),K("Tab",9),K("Backspace",8),K("Enter",13));y+=u;
            Row(y,u,K("半/全",0xF3),K("Delete",46),K("Space",32),K("←",37),K("↓",40),K("↑",38),K("→",39));y+=u;
        }else{
            Row(y,half,Enumerable.Range(1,6).Select(i=>K("F"+i,111+i)).Concat(new[]{K("PrtSc",44),K("Home",36),K("PgUp",33)}).ToArray());y+=half;
            Row(y,half,Enumerable.Range(7,6).Select(i=>K("F"+i,111+i)).Concat(new[]{K("Insert",45),K("End",35),K("PgDn",34)}).ToArray());y+=half;
            foreach(string letters in new[]{"BCDFGHJ","KLMNPQR","STVWXYZ"}){Row(y,u,letters.Select(c=>K(c.ToString(),c)).ToArray());y+=u;}
            Row(y,u,"()[]-+_:;".Select(c=>L(c.ToString())).ToArray());y+=u;
        }
        Row(y,u,M("Shift",0),M("Ctrl",1),M("Alt",2),K("Space",32));y+=u;
        Row(y,half,A("左右反転",owner.Mirror),A("キー−",()=>owner.ChangeSize(-5)),A("キー＋",()=>owner.ChangeSize(5)),A("閉じる",owner.Hide));y+=half;
        if(owner.Numpad)BuildPad(outsideLeft?0:MainWidth,28+half);
        ClientSize=new Size(width,y+28);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var style=owner.Skin(vowel);g.Clear(BackColor);
        if(skinImage!=null){
            float scale=Math.Max((float)Width/skinImage.Width,(float)Height/skinImage.Height)*Math.Max(25,Math.Min(400,style.Zoom))/100f;
            int w=(int)(skinImage.Width*scale),h=(int)(skinImage.Height*scale);
            using(var attr=new System.Drawing.Imaging.ImageAttributes()){
                var cm=new System.Drawing.Imaging.ColorMatrix();cm.Matrix33=Math.Max(0,Math.Min(100,style.ImageOpacity))/100f;attr.SetColorMatrix(cm);
                g.DrawImage(skinImage,new Rectangle((Width-w)/2+Width*Math.Max(-100,Math.Min(100,style.OffsetX))/100,(Height-h)/2+Height*Math.Max(-100,Math.Min(100,style.OffsetY))/100,w,h),0,0,skinImage.Width,skinImage.Height,GraphicsUnit.Pixel,attr);
            }
        }
        Color fg=ParseColor(style.TextColor,Color.White),border=ParseColor(style.BorderColor,Color.SlateGray);
        using(var b=new SolidBrush(Color.FromArgb(200,21,26,35)))g.FillRectangle(b,0,0,Width,28);
        TextRenderer.DrawText(g,"VR キーボード / "+(vowel?"母音":"子音")+"　↔ ドラッグ",smallFont,new Rectangle(7,0,Width-14,28),fg,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        foreach(var k in keys){
            int state=k.Modifier<0?0:owner.Mods.State[k.Modifier];
            Color fill=state==2?Color.FromArgb(170,112,16):state==1?Color.FromArgb(20,111,183):Color.FromArgb(32,40,53);
            if(k==down)fill=Color.FromArgb(70,119,160);
            using(var brush=new SolidBrush(Color.FromArgb(state>0?255:Math.Max(0,Math.Min(100,style.KeyOpacity))*255/100,fill)))g.FillRectangle(brush,k.Bounds);
            using(var pen=new Pen(border))g.DrawRectangle(pen,k.Bounds);
            string label=k.Label+(state==2?" 🔒":state==1?" ↑":"");
            TextRenderer.DrawText(g,label,label.Length>3?smallFont:keyFont,k.Bounds,fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        TextRenderer.DrawText(g,skinError.Length>0?skinError:owner.Status,smallFont,new Rectangle(6,Height-27,Width-12,24),Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(e.Y<28){dragging=true;dragStart=Cursor.Position;Capture=true;return;}
        down=keys.FirstOrDefault(k=>k.Bounds.Contains(e.Location));if(down!=null){Capture=true;Invalidate();}
    }
    protected override void OnMouseMove(MouseEventArgs e){if(dragging){Point p=Cursor.Position;owner.Drag(p.X-dragStart.X,p.Y-dragStart.Y);dragStart=p;}}
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left)return;
        if(dragging){dragging=false;Capture=false;owner.DragDone();return;}
        var k=down;down=null;Capture=false;Invalidate();
        if(k==null||!k.Bounds.Contains(e.Location))return;
        if(k.Modifier>=0){
            int now=Environment.TickCount;bool twice=lastModifier==k&&unchecked((uint)(now-lastTick))<=(uint)SystemInformation.DoubleClickTime;
            owner.Mods.Click(k.Modifier,twice);lastModifier=twice?null:k;lastTick=now;owner.RefreshKeys();
        }else{lastModifier=null;if(k.Action!=null)k.Action();else owner.Send(k);}
    }
    protected override void Dispose(bool disposing){if(disposing){if(skinImage!=null)skinImage.Dispose();if(keyFont!=null)keyFont.Dispose();if(smallFont!=null)smallFont.Dispose();}base.Dispose(disposing);}
}
internal sealed class VrKeyboardDialog : Form {
    internal VrKeyboardSettings Result;
    readonly ComboBox profiles=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
    readonly PropertyGrid left=new PropertyGrid{Dock=DockStyle.Fill,ToolbarVisible=false,HelpVisible=false},
        right=new PropertyGrid{Dock=DockStyle.Fill,ToolbarVisible=false,HelpVisible=false};
    readonly TextBox phrases=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,AcceptsReturn=true};
    readonly NumericUpDown gap=new NumericUpDown{Minimum=0,Maximum=2000,Increment=20,Width=90},size=new NumericUpDown{Minimum=36,Maximum=110,Increment=2,Width=70};
    readonly CheckBox mirror=new CheckBox{Text="左右反転",AutoSize=true};
    bool loading;
    internal VrKeyboardDialog(VrKeyboardSettings s){
        using(var m=new MemoryStream()){var ser=new XmlSerializer(typeof(VrKeyboardSettings));ser.Serialize(m,s);m.Position=0;Result=(VrKeyboardSettings)ser.Deserialize(m);}
        Text="VR キーボード設定";TopMost=true;StartPosition=FormStartPosition.CenterScreen;Size=new Size(800,650);MinimumSize=new Size(650,510);
        Font=new Font("Yu Gothic UI",10);
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(8)};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,38));root.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,65));root.RowStyles.Add(new RowStyle(SizeType.Absolute,27));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,35));root.RowStyles.Add(new RowStyle(SizeType.Absolute,40));root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        var bar=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4};bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<3;i++)bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
        bar.Controls.Add(profiles,0,0);bar.Controls.Add(B("新規スキン",Add),1,0);bar.Controls.Add(B("名前変更",Rename),2,0);bar.Controls.Add(B("削除",Remove),3,0);root.Controls.Add(bar);
        var layout=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        gap.Value=Math.Max(0,Math.Min(2000,s.Gap));size.Value=Math.Max(36,Math.Min(110,s.KeySize));mirror.Checked=s.Mirror;
        layout.Controls.Add(new Label{Text="左右間隔 (px)",AutoSize=true,Padding=new Padding(0,5,0,0)});layout.Controls.Add(gap);
        layout.Controls.Add(new Label{Text="キーサイズ (px)",AutoSize=true,Padding=new Padding(0,5,0,0)});layout.Controls.Add(size);layout.Controls.Add(mirror);root.Controls.Add(layout);
        var sides=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        for(int i=0;i<2;i++){bool v=i==0;var panel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3};
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,24));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,34));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            panel.Controls.Add(new Label{Text=v?"母音側":"子音側",Dock=DockStyle.Fill});var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
            buttons.Controls.Add(B("画像を選択",()=>Browse(v)));buttons.Controls.Add(B("画像なし",()=>{Side(v).ImagePath="";(v?left:right).Refresh();}));panel.Controls.Add(buttons);panel.Controls.Add(v?left:right);sides.Controls.Add(panel,i,0);}
        root.Controls.Add(sides);
        root.Controls.Add(new Label{Text="定型文（1行につき1件・上から順に表示）",Dock=DockStyle.Fill});
        phrases.Lines=Result.Phrases.ToArray();root.Controls.Add(phrases);
        root.Controls.Add(new Label{Text="文字・枠線色は #RRGGBB 形式。WebP は Windows コーデックまたは FFmpeg が必要です。",Dock=DockStyle.Fill});
        var bottom=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
        bottom.Controls.Add(B("保存",Save));bottom.Controls.Add(B("キャンセル",()=>{DialogResult=DialogResult.Cancel;Close();}));root.Controls.Add(bottom);Controls.Add(root);
        profiles.SelectedIndexChanged+=delegate{if(!loading&&profiles.SelectedIndex>=0){Result.SelectedSkin=profiles.SelectedIndex;Bind();}};
        Reload();
    }
    Button B(string label,Action action){var b=new Button{Text=label,AutoSize=true,Height=30};b.Click+=delegate{action();};return b;}
    VrSkinSide Side(bool v){return v?Result.Skins[Result.SelectedSkin].Vowels:Result.Skins[Result.SelectedSkin].Consonants;}
    void Bind(){left.SelectedObject=Side(true);right.SelectedObject=Side(false);}
    void Reload(){loading=true;profiles.Items.Clear();foreach(var s in Result.Skins)profiles.Items.Add(s.Name);profiles.SelectedIndex=Result.SelectedSkin;loading=false;Bind();}
    string NamePrompt(string current){return Microsoft.VisualBasic.Interaction.InputBox("スキン名","VR キーボード",current).Trim();}
    void Add(){string n=NamePrompt("新しいスキン");if(n.Length==0)return;if(Result.Skins.Any(x=>x.Name==n)){MessageBox.Show(this,"同名のスキンがあります");return;}Result.Skins.Add(new VrSkin{Name=n});Result.SelectedSkin=Result.Skins.Count-1;Reload();}
    void Rename(){string n=NamePrompt(Result.Skins[Result.SelectedSkin].Name);if(n.Length==0)return;if(Result.Skins.Where((x,i)=>i!=Result.SelectedSkin).Any(x=>x.Name==n)){MessageBox.Show(this,"同名のスキンがあります");return;}Result.Skins[Result.SelectedSkin].Name=n;Reload();}
    void Remove(){if(Result.Skins.Count<=1)return;if(MessageBox.Show(this,"選択中のスキンを削除しますか？","削除",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;Result.Skins.RemoveAt(Result.SelectedSkin);Result.SelectedSkin=Math.Max(0,Result.SelectedSkin-1);Reload();}
    void Browse(bool v){using(var d=new OpenFileDialog{Filter="画像|*.png;*.jpg;*.jpeg;*.webp;*.bmp",CheckFileExists=true})if(d.ShowDialog(this)==DialogResult.OK){try{using(var image=VrPanel.LoadImage(d.FileName)){}Side(v).ImagePath=d.FileName;(v?left:right).Refresh();}catch(Exception e){MessageBox.Show(this,e.Message,"画像を開けません");}}}
    void Save(){Result.Gap=(int)gap.Value;Result.KeySize=(int)size.Value;Result.Mirror=mirror.Checked;Result.Phrases=phrases.Lines.Where(x=>!String.IsNullOrWhiteSpace(x)).Select(x=>x.Trim()).ToList();DialogResult=DialogResult.OK;Close();}
}
