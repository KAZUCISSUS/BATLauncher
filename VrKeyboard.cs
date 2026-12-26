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
public class VrHotkey {
    public string Name="";
    public bool Ctrl,Shift,Alt;
    public int Key=65;
    internal static readonly int[] Allowed=Enumerable.Range(65,26).Concat(Enumerable.Range(48,10)).Concat(Enumerable.Range(112,24)).Concat(Enumerable.Range(96,16)).Concat(new[]{8,9,13,19,20,27,32,33,34,35,36,37,38,39,40,44,45,46,144,145,186,187,188,189,190,191,192,219,220,221,222,226}).ToArray();
    internal bool Valid{get{return !String.IsNullOrWhiteSpace(Name)&&Allowed.Contains(Key);}}
    internal string ShortcutText{get{return String.Join("+",new[]{Ctrl?"Ctrl":null,Shift?"Shift":null,Alt?"Alt":null,((Keys)Key).ToString()}.Where(x=>x!=null));}}
    internal VrModifiers Modifiers(){var m=new VrModifiers();m.State[0]=Shift?1:0;m.State[1]=Ctrl?1:0;m.State[2]=Alt?1:0;return m;}
}
public class VrKeyboardSettings {
    public int X=int.MinValue,Y=int.MinValue,Gap=280,KeySize=54,SelectedSkin=0;
    public bool Mirror=false, ShowNumpad=false, ShowPhrases=true;
    public List<VrSkin> Skins=new List<VrSkin>();
    public List<string> Phrases=new List<string>();
    public List<VrHotkey> Hotkeys=new List<VrHotkey>();
    public int HotkeyRevision;
    public bool ClickSound=true;
    public string SoundPath="";
    public int Anchor=-1; // free drag position, 0 top, 1 middle, 2 bottom
    public static VrKeyboardSettings Defaults(){
        var s=new VrKeyboardSettings();s.Skins.Add(new VrSkin());s.Phrases.AddRange(new[]{"FOUR SEASONS","DARK TANGO","Dark Gothic TANGO","HLD"});s.UpgradeHotkeys();return s;
    }
    internal void UpgradeHotkeys(){
        if(Hotkeys==null)Hotkeys=new List<VrHotkey>();
        if(HotkeyRevision>=1)return;
        if(Hotkeys.Count==0)Hotkeys.AddRange(new[]{
            new VrHotkey{Name="保存",Ctrl=true,Key=83},new VrHotkey{Name="コピー",Ctrl=true,Key=67},
            new VrHotkey{Name="貼り付け",Ctrl=true,Key=86},new VrHotkey{Name="元に戻す",Ctrl=true,Key=90},
            new VrHotkey{Name="全選択",Ctrl=true,Key=65},new VrHotkey{Name="切り取り",Ctrl=true,Key=88}});
        HotkeyRevision=1;
    }
    public static VrKeyboardSettings Load(string path){
        try{using(var f=File.OpenRead(path)){var s=(VrKeyboardSettings)new XmlSerializer(typeof(VrKeyboardSettings)).Deserialize(f);if(s.Skins.Count==0)s.Skins.Add(new VrSkin());s.SelectedSkin=Math.Max(0,Math.Min(s.Skins.Count-1,s.SelectedSkin));s.UpgradeHotkeys();return s;}}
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
    [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint code,uint mapType,IntPtr layout);
    // Explicit left keys, not the generic modifier virtual keys. Use the real
    // make/break scan codes so remote desktop and raw-input consumers see them.
    static readonly int[] ModKeys={0xA0,0xA2,0xA4,0x5B};
    static readonly int[] ModScans={0x2A,0x1D,0x38,0xE05B};
    static readonly int[] GenericMods={0x10,0x11,0x12,0x5B};
    internal static uint CorrectScan(int vk,uint scan,bool keypadEnter=false){
        if(keypadEnter)return 0xE01C;
        switch(vk){
            case 0x21:return 0xE049;case 0x22:return 0xE051;case 0x23:return 0xE04F;case 0x24:return 0xE047;
            case 0x25:return 0xE04B;case 0x26:return 0xE048;case 0x27:return 0xE04D;case 0x28:return 0xE050;
            case 0x2D:return 0xE052;case 0x2E:return 0xE053;case 0x2C:return 0xE037;
            case 0x6F:return 0xE035;case 0x5B:return 0xE05B;case 0x5D:return 0xE05D;
            case 0x60:return 0x52;case 0x61:return 0x4F;case 0x62:return 0x50;case 0x63:return 0x51;
            case 0x64:return 0x4B;case 0x65:return 0x4C;case 0x66:return 0x4D;case 0x67:return 0x47;
            case 0x68:return 0x48;case 0x69:return 0x49;case 0x6A:return 0x37;case 0x6B:return 0x4E;
            case 0x6D:return 0x4A;case 0x6E:return 0x53;
            case 0x90:return 0xE045;
        }
        return scan;
    }
    internal static int PadNavigation(int vk,bool numLock){
        if(numLock)return vk;
        switch(vk){case 0x60:return 0x2D;case 0x61:return 0x23;case 0x62:return 0x28;case 0x63:return 0x22;
            case 0x64:return 0x25;case 0x65:return 0x0C;case 0x66:return 0x27;case 0x67:return 0x24;
            case 0x68:return 0x26;case 0x69:return 0x21;case 0x6E:return 0x2E;}
        return vk;
    }
    internal static Input PhysicalEvent(int vk,uint scan,bool up,bool extraExtended=false){
        scan=CorrectScan(vk,scan,extraExtended&&vk==13);
        // E1 (Pause) and IME virtual keys are better handled by VK injection.
        if(scan==0||(scan&0xFF00)==0xE100||vk==0x0C||vk==0x13||vk==0x15||vk==0x1C||vk==0x1D||vk==0xF3)
            return Event(vk,0,(Extended(vk)||extraExtended?1u:0u)|(up?2u:0u));
        return Event(0,(int)(scan&255),8u|((scan&0xFF00)==0xE000||Extended(vk)||extraExtended?1u:0u)|(up?2u:0u));
    }
    internal static Input[] ChordEvents(int vk,uint scan,VrModifiers mods,int required,int physicallyHeld,bool keypadEnter=false){
        var list=new List<Input>();var pressed=new List<int>();
        for(int i=0;i<4;i++){
            if((mods.State[i]!=0||(required&(1<<i))!=0)&&(physicallyHeld&(1<<i))==0){
                pressed.Add(i);list.Add(PhysicalEvent(ModKeys[i],(uint)ModScans[i],false));
            }
        }
        list.Add(PhysicalEvent(vk,scan,false,keypadEnter));
        list.Add(PhysicalEvent(vk,scan,true,keypadEnter));
        for(int i=pressed.Count-1;i>=0;i--){int k=pressed[i];list.Add(PhysicalEvent(ModKeys[k],(uint)ModScans[k],true));}
        return list.ToArray();
    }
    static bool Extended(int key){return key==0x21||key==0x22||key==0x23||key==0x24||(key>=0x25&&key<=0x28)||key==0x2C||key==0x2D||key==0x2E||key==0x6F||key==0x5B||key==0x5D;}
    internal static Input Event(int vk,int scan,uint flags){return new Input{type=1,data=new InputUnion{key=new Keyboard{vk=(ushort)vk,scan=(ushort)scan,flags=flags}}};}
    static void Pair(List<Input> list,int vk,int scan,uint flags){list.Add(Event(vk,scan,flags));list.Add(Event(vk,scan,flags|2));}
    internal static Input[] TextEvents(string s){var list=new List<Input>();foreach(char c in s)Pair(list,0,c,4);return list.ToArray();}
    internal static bool Send(IntPtr target,int vk,string literal,VrModifiers mods,bool phrase,bool keypadEnter=false,bool isPad=false){
        if(target==IntPtr.Zero||target!=GetForegroundWindow())return false;
        int required=0;uint pid;
        IntPtr layout=GetKeyboardLayout(GetWindowThreadProcessId(target,out pid));
        // Literal symbols alone are Unicode text. With a modifier selected they
        // become layout-specific physical keys rather than swallowing the chord.
        if(!phrase&&literal!=null&&literal.Length==1&&mods.State.Any(x=>x!=0)){
            short m=VkKeyScanEx(literal[0],layout);
            if(m==-1)return false;
            vk=m&255;required=(m>>8)&7;literal=null;
        }
        int held=0;
        for(int i=0;i<4;i++)if((GetAsyncKeyState(GenericMods[i])&0x8000)!=0)held|=1<<i;
        Input[] arr;
        if(!phrase&&literal==null){
            if(isPad)vk=PadNavigation(vk,Control.IsKeyLocked(Keys.NumLock));
            uint scan=CorrectScan(vk,MapVirtualKeyEx((uint)vk,4,layout),keypadEnter);
            arr=ChordEvents(vk,scan,mods,required,held,keypadEnter);
        }else arr=TextEvents(literal??"");
        if(arr.Length==0)return true;
        if(target!=GetForegroundWindow())return false;
        uint sent=SendInput((uint)arr.Length,arr,Marshal.SizeOf(typeof(Input)));
        if(sent!=(uint)arr.Length&&sent>0){
            // Release only key-downs actually injected by the partial batch.
            var pending=new List<Input>();
            for(int i=0;i<(int)sent;i++){
                var ev=arr[i];var key=ev.data.key;
                if((key.flags&2)==0)pending.Add(ev);
                else{int which=pending.FindLastIndex(x=>x.data.key.vk==key.vk&&x.data.key.scan==key.scan&&(x.data.key.flags&~2u)==(key.flags&~2u));if(which>=0)pending.RemoveAt(which);}
            }
            pending.Reverse();
            var release=pending.Select(x=>Event(x.data.key.vk,x.data.key.scan,x.data.key.flags|2)).ToArray();
            if(release.Length>0)SendInput((uint)release.Length,release,Marshal.SizeOf(typeof(Input)));
        }
        return sent==(uint)arr.Length;
    }
}
internal sealed class VrKey {
    internal Rectangle Bounds;internal string Label;internal int Vk;internal string Literal;internal Action Action;internal int Modifier=-1;internal bool IsPad,PadEnter;internal VrHotkey Hotkey;
}
internal sealed class VrKeyboard:IDisposable {
    readonly string path;
    internal VrKeyboardSettings S;
    internal readonly VrModifiers Mods=new VrModifiers();
    VrPanel panel;
    readonly VrClickSound clickSound=new VrClickSound();
    internal int HotkeyPage;
    internal bool PhrasePanel;
    internal int PhrasePage;
    internal string Status="";
    internal VrKeyboard(string configDir){path=Path.Combine(configDir,"vr-keyboard.xml");S=VrKeyboardSettings.Load(path);PhrasePanel=S.ShowPhrases;clickSound.Prepare(S.SoundPath);}
    internal void Toggle(){if(panel!=null&&panel.Visible)Hide();else{if(panel==null)panel=new VrPanel(this);Status="入力先をクリックしてから入力";RefreshLayout();panel.Show();}}
    internal void Hide(){if(panel!=null)panel.Hide();Mods.Clear();Save();}
    void Save(){try{S.Save(path);}catch(Exception e){Status="設定保存失敗: "+e.Message;RefreshSkin();}}
    internal void RefreshSkin(){if(panel!=null)panel.ResetSurfaces();}
    internal void PlayClick(){if(S.ClickSound)clickSound.Play(S.SoundPath);}
    internal void SendHotkey(VrHotkey hotkey){
        IntPtr target=VrInput.GetForegroundWindow();if(panel==null||target==panel.Handle||!hotkey.Valid)return;
        bool ok=VrInput.Send(target,hotkey.Key,null,hotkey.Modifiers(),false,false,hotkey.Key>=96&&hotkey.Key<=111);
        if(ok)Mods.Consume();Status=ok?hotkey.Name+" ("+hotkey.ShortcutText+")":"ホットキーを送信できません（入力先を確認）";panel.InvalidateInput();
    }
    internal void EditHotkey(VrHotkey existing){
        using(var dialog=new VrSingleHotkeyDialog(existing)){
            var result=dialog.ShowDialog();
            if(result==DialogResult.OK){
                if(existing==null){S.Hotkeys.Add(dialog.Result);HotkeyPage=(S.Hotkeys.Count-1)/6;}
                else {int i=S.Hotkeys.IndexOf(existing);if(i>=0)S.Hotkeys[i]=dialog.Result;}
            }else if(result==DialogResult.Abort&&existing!=null)S.Hotkeys.Remove(existing);
            else return;
            S.HotkeyRevision=1;HotkeyPage=Math.Min(HotkeyPage,Math.Max(0,(S.Hotkeys.Count-1)/6));
            Status="入力先を再選択";RefreshLayout();Save();
        }
    }
    internal void PageHotkeys(int delta){int n=Math.Max(1,(S.Hotkeys.Count+5)/6);HotkeyPage=(HotkeyPage+delta+n)%n;RefreshLayout();}
    internal void Send(VrKey key){
        IntPtr target=VrInput.GetForegroundWindow();
        if(panel==null||target==panel.Handle)return;
        bool ok=VrInput.Send(target,key.Vk,key.Literal,Mods,false,key.PadEnter,key.IsPad);
        if(ok)Mods.Consume();Status=ok?"":"入力できません（入力先・管理者権限を確認）";panel.InvalidateInput();
    }
    internal void Insert(string value){
        IntPtr target=VrInput.GetForegroundWindow();if(panel==null||target==panel.Handle)return;
        bool ok=VrInput.Send(target,0,value,Mods,true);if(ok)Mods.Consume();Status=ok?"":"定型文を入力できません";panel.InvalidateInput();
    }
    internal void ChangeSize(int delta){S.KeySize=Math.Max(36,Math.Min(110,S.KeySize+delta));RefreshLayout();Save();}
    internal void TogglePhrases(){PhrasePanel=!PhrasePanel;S.ShowPhrases=PhrasePanel;PhrasePage=0;RefreshLayout();Save();}
    internal void PagePhrases(int delta){int n=Math.Max(1,(S.Phrases.Count+5)/6);PhrasePage=(PhrasePage+delta+n)%n;RefreshLayout();}
    Rectangle Area(){return S.X==int.MinValue?Screen.FromPoint(Cursor.Position).WorkingArea:Screen.FromPoint(new Point(S.X,S.Y)).WorkingArea;}
    internal static int FitUnit(Size area,int size,bool phrases){
        int n=Math.Min(Math.Max(36,Math.Min(110,size)),(int)((area.Width-16)/VrPanel.TotalKeyWidth));
        return Math.Max(12,Math.Min(n,(area.Height-70)/(8+(phrases?2:0))));
    }
    internal void RefreshLayout(){
        if(panel==null)return;Rectangle a=Area();panel.Build(FitUnit(a.Size,S.KeySize,PhrasePanel));
        if(S.X==int.MinValue){S.X=a.Left+(a.Width-panel.Width)/2;S.Y=a.Bottom-panel.Height-12;S.Anchor=2;}Position(true);
    }
    void Position(bool clamp){
        if(panel==null)return;
        Rectangle a=Area();int x=S.X,y=S.Y;
        if(S.Anchor>=0&&S.Anchor<=2){x=a.Left+(a.Width-panel.Width)/2;y=a.Top+(a.Height-panel.Height)*S.Anchor/2;}
        if(clamp){x=Math.Max(a.Left,Math.Min(a.Right-panel.Width,x));y=Math.Max(a.Top,Math.Min(a.Bottom-panel.Height,y));}
        panel.Location=new Point(x,y);
    }
    internal void Jump(int anchor){S.Anchor=anchor;S.X=panel.Left;S.Y=panel.Top;Position(true);S.X=panel.Left;S.Y=panel.Top;Save();}
    internal void Drag(int dx,int dy){S.Anchor=-1;S.X=panel.Left+dx;S.Y=panel.Top+dy;Position(false);}
    internal void DragDone(){Position(true);S.X=panel.Left;S.Y=panel.Top;Save();}
    internal void Configure(){Configure(false);}
    internal void Configure(bool hotkeys){
        using(var d=new VrKeyboardDialog(S,hotkeys)){if(d.ShowDialog()==DialogResult.OK){S.KeySize=d.KeySize;S.Phrases=d.Phrases;S.Hotkeys=d.Hotkeys;S.HotkeyRevision=1;S.ClickSound=d.ClickSound;S.SoundPath=d.SoundPath;clickSound.Prepare(S.SoundPath);PhrasePage=0;HotkeyPage=0;RefreshLayout();Save();}}
        Status="入力先を再選択";RefreshSkin();
    }
    public void Dispose(){Save();Mods.Clear();clickSound.Dispose();if(panel!=null)panel.Dispose();}
}
internal sealed class VrClickSound:IDisposable {
    System.Media.SoundPlayer standard;
    MemoryStream wave;
    System.Windows.Media.MediaPlayer custom;
    string source="";
    bool ready, pending, failed;
    internal void Prepare(string path){
        path=path??"";if(path==source&&(custom!=null||path==""))return;
        if(custom!=null){custom.Close();custom=null;}source=path;ready=false;pending=false;failed=false;
        if(path==""||!File.Exists(path))return;
        try{custom=new System.Windows.Media.MediaPlayer();custom.Volume=.6;
            custom.MediaOpened+=delegate{ready=true;if(pending){pending=false;custom.Position=TimeSpan.Zero;custom.Play();}};
            custom.MediaFailed+=delegate{ready=false;failed=true;pending=false;};
            custom.Open(new Uri(Path.GetFullPath(path)));
        }catch{ready=false;failed=true;}
    }
    internal void Play(string path){
        try{
            Prepare(path);
            if(custom!=null&&!failed){if(ready){custom.Position=TimeSpan.Zero;custom.Play();}else pending=true;return;}
            if(standard==null){
                // Original short synthetic click, no external assets or VD dependencies.
                wave=new MemoryStream();using(var w=new BinaryWriter(wave,System.Text.Encoding.ASCII,true)){
                    int count=1000;w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+count*2);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(22050);w.Write(44100);w.Write((short)2);w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(count*2);
                    for(int i=0;i<count;i++)w.Write((short)(9000*Math.Exp(-i/135.0)*(Math.Sin(i*.58)+.35*Math.Sin(i*1.17))));
                }wave.Position=0;standard=new System.Media.SoundPlayer(wave);standard.Load();
            }
            standard.Play();
        }catch{}
    }
    public void Dispose(){if(custom!=null)custom.Close();if(standard!=null){standard.Stop();standard.Dispose();}if(wave!=null)wave.Dispose();}
}
internal sealed class VrPanel:Form {
    readonly VrKeyboard owner;readonly List<VrKey> keys=new List<VrKey>();
    int unit;Point dragStart;bool dragging;
    // Two letter-key pitches plus a narrow separator at the left.
    const float ShortcutWidth=2f, BodyX=2.35f, BodyWidth=22.65f;
    internal const float TotalKeyWidth=BodyX+BodyWidth;
    float keyOffset,keyXOffset;
    readonly Dictionary<string,Bitmap> surfaces=new Dictionary<string,Bitmap>();
    VrKey hover;
    readonly Timer lockTimer=new Timer{Interval=200};
    int lockState=-1;
    internal void InvalidateInput(){
        foreach(var key in keys)if(key.Modifier>=0||key.Vk==144)Invalidate(key.Bounds);
        Invalidate(new Rectangle(8+(int)((BodyX+18.65f)*unit),30+(int)(keyOffset*unit),Math.Max(1,4*unit),unit));
        Invalidate(new Rectangle(0,Height-28,Width,28));
    }
    internal void ResetSurfaces(){foreach(var b in surfaces.Values)b.Dispose();surfaces.Clear();Invalidate();}
    protected override void Dispose(bool disposing){if(disposing){lockTimer.Dispose();foreach(var b in surfaces.Values)b.Dispose();surfaces.Clear();}base.Dispose(disposing);}
    VrKey down,lastModifier;int lastTick;
    internal VrPanel(VrKeyboard o){
        owner=o;Text="VR Keyboard";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        lockTimer.Tick+=delegate{int state=(Control.IsKeyLocked(Keys.NumLock)?1:0)|(Control.IsKeyLocked(Keys.CapsLock)?2:0)|(Control.IsKeyLocked(Keys.Scroll)?4:0);if(state!=lockState){lockState=state;InvalidateInput();}};
        VisibleChanged+=delegate{if(Visible)lockTimer.Start();else lockTimer.Stop();};
    }
    protected override bool ShowWithoutActivation{get{return true;}}
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;owner.Hide();}base.OnFormClosing(e);}
    static VrKey K(string label,int vk){return new VrKey{Label=label,Vk=vk};}
    static VrKey L(string label){return new VrKey{Label=label,Literal=label};}
    static VrKey A(string label,Action a){return new VrKey{Label=label,Action=a};}
    static VrKey M(string label,int i){return new VrKey{Label=label,Modifier=i};}
    internal VrKey[] InputKeys{get{return keys.Where(x=>x.Action==null).ToArray();}}
    internal Rectangle[] AllKeyBounds{get{return keys.Select(x=>x.Bounds).ToArray();}}
    internal string[] KeyLabels{get{return keys.Select(x=>x.Label).ToArray();}}
    internal Rectangle[] PadKeyBounds{get{return keys.Where(x=>x.IsPad).Select(x=>x.Bounds).ToArray();}}
    internal Rectangle KeyBounds(string label){return keys.First(x=>x.Label==label).Bounds;}
    internal bool NonActivating{get{return ShowWithoutActivation&&(CreateParams.ExStyle&0x08000000)!=0;}}
    void Key(float x,float y,float w,float h,VrKey k,bool pad=false){
        int l=8+(int)Math.Round((x+keyXOffset)*unit),t=30+(int)Math.Round((y+keyOffset)*unit),r=8+(int)Math.Round((x+w+keyXOffset)*unit),b=30+(int)Math.Round((y+h+keyOffset)*unit);
        int gap=Math.Max(2,unit/13);k.Bounds=new Rectangle(l+gap/2,t+gap/2,Math.Max(1,r-l-gap),Math.Max(1,b-t-gap));k.IsPad=pad;keys.Add(k);
    }
    void Row(float y,VrKey[] row,float[] widths){float x=0;for(int i=0;i<row.Length;i++){Key(x,y,widths[i],1,row[i]);x+=widths[i];}}
    static VrKey[] Letters(string s){return s.Select(c=>K(c.ToString(),c)).ToArray();}
    static float[] Widths(int middle,float start,float end){return new[]{start}.Concat(Enumerable.Repeat(1f,middle)).Concat(new[]{end}).ToArray();}
    internal void Build(int u){
        unit=u;keys.Clear();hover=down=lastModifier=null;keyOffset=0;keyXOffset=BodyX;ResetSurfaces();
        // Phrases remain above the JIS block, not above the shortcuts.
        if(owner.PhrasePanel){
            var phrases=owner.S.Phrases.Skip(owner.PhrasePage*6).Take(6).ToArray();
            if(owner.S.Phrases.Count>6){Key(0,0,3,.6f,A("前へ",()=>owner.PagePhrases(-1)));Key(3.1f,0,3,.6f,A("次へ",()=>owner.PagePhrases(1)));keyOffset+=.65f;}
            float width=BodyWidth/Math.Max(1,phrases.Length);
            for(int i=0;i<phrases.Length;i++){string value=phrases[i];Key(i*width,0,width,.8f,A(value,()=>owner.Insert(value)));}
            if(phrases.Length>0)keyOffset+=.88f;
        }
        // Shortcuts occupy the left column, aligned vertically with the
        // physical keyboard, so they never add a row above it.
        keyXOffset=0;
        var hotkeys=owner.S.Hotkeys.Skip(owner.HotkeyPage*6).Take(6).ToArray();
        for(int i=0;i<hotkeys.Length;i++){var hkey=hotkeys[i];var key=A(hkey.Name,()=>owner.SendHotkey(hkey));key.Hotkey=hkey;Key(0,i,ShortcutWidth,1,key);}
        Key(0,6.12f,1,.85f,A("＋追加",()=>owner.EditHotkey(null)));
        Key(1,6.12f,1,.85f,A("編集",()=>owner.Configure(true)));
        if(owner.S.Hotkeys.Count>6){Key(0,7.05f,1,.72f,A("‹",()=>owner.PageHotkeys(-1)));Key(1,7.05f,1,.72f,A("›",()=>owner.PageHotkeys(1)));}
        keyXOffset=BodyX;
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
        Key(0,7.05f,3.5f,.72f,A("中央・上",()=>owner.Jump(0)));
        Key(3.6f,7.05f,3.5f,.72f,A("中央・中段",()=>owner.Jump(1)));
        Key(7.2f,7.05f,3.5f,.72f,A("中央・下",()=>owner.Jump(2)));
        float h=7.9f+keyOffset;
        ClientSize=new Size((int)Math.Ceiling(TotalKeyWidth*u)+16,(int)Math.Ceiling(h*u)+58);Invalidate();
    }
    internal static Color HotkeyColor(Color accent,Color panel){
        // Separate shortcut column from the main keys on both light and dark skins.
        var color=LauncherSkin.Mix(accent,Color.FromArgb(14,36,70),.65f);
        if(Math.Abs(color.GetBrightness()-panel.GetBrightness())<.11f)
            color=panel.GetBrightness()<.22f?Color.FromArgb(39,74,119):Color.FromArgb(12,29,58);
        return color;
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;var p=LauncherSkin.Palette;var a=LauncherSkin.Current;using(var bg=new SolidBrush(p.Background))g.FillRectangle(bg,e.ClipRectangle);g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var titleFont=new Font(Font.FontFamily,12,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var keyFont=new Font(LauncherSkin.FontFor(10,FontStyle.Regular).FontFamily,Math.Max(10,unit*.32f),FontStyle.Regular,GraphicsUnit.Pixel))
        using(var smallFont=new Font(keyFont.FontFamily,Math.Max(8,unit*.23f),FontStyle.Regular,GraphicsUnit.Pixel)){
            TextRenderer.DrawText(g,"VR キーボード  /  JIS　（ドラッグで移動）",titleFont,new Rectangle(8,0,Width-16,28),p.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            foreach(var k in keys){
                if(!e.ClipRectangle.IntersectsWith(k.Bounds))continue;
                int state=k.Modifier<0?0:owner.Mods.State[k.Modifier];Color fill=state>0||(k.Vk==144&&Control.IsKeyLocked(Keys.NumLock))?p.Accent:p.Panel;
                if(k.Hotkey!=null)fill=HotkeyColor(p.Accent,p.Panel);
                if(k==hover)fill=k.Hotkey!=null?LauncherSkin.Mix(fill,Color.Black,.30f):LauncherSkin.Mix(p.Accent,Color.FromArgb(10,30,70),.45f);
                if(k==down)fill=LauncherSkin.Mix(fill,Color.Black,.28f);
                var r=k.Bounds;string id=r.Width+"x"+r.Height+":"+fill.ToArgb();Bitmap surface;
                if(!surfaces.TryGetValue(id,out surface)){surface=new Bitmap(r.Width,r.Height);surfaces.Add(id,surface);using(var sg=Graphics.FromImage(surface))SkinButton.PaintSurface(sg,new Rectangle(0,0,r.Width,r.Height),fill,a,false,false,true,p.Background);}
                g.DrawImageUnscaled(surface,r.Location);
                string display=k.Hotkey==null?k.Label:k.Label+"\n"+k.Hotkey.ShortcutText;
                if(k.IsPad&&k.Vk>=96&&k.Vk<=105)display+="\n"+new[]{"Ins","End","↓","PgDn","←","Clear","→","Home","↑","PgUp"}[k.Vk-96];
                if(k.IsPad&&k.Vk==110)display+="\nDel";
                TextRenderer.DrawText(g,display+(state==2?" ●":state==1?" ↑":""),display.Length>3?smallFont:keyFont,r,LauncherSkin.Ink(fill,p.Text),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            }
            string[] indicator={"Num","Caps","Scroll"};Keys[] locks={Keys.NumLock,Keys.CapsLock,Keys.Scroll};
            for(int i=0;i<3;i++){
                int x=8+(int)((BodyX+18.7+i*1.25)*unit),y=33+(int)Math.Round(keyOffset*unit),diam=Math.Max(4,unit/8);bool on=Control.IsKeyLocked(locks[i]);
                using(var b=new SolidBrush(on?p.Green:p.Muted))g.FillEllipse(b,x,y,diam,diam);
                TextRenderer.DrawText(g,indicator[i],smallFont,new Rectangle(x,y+diam,(int)(unit*1.2),Math.Max(10,unit/2)),p.Text,TextFormatFlags.NoPrefix);
            }
            string mode=Control.IsKeyLocked(Keys.NumLock)?"Num Lock ON  /  テンキー：数字":"Num Lock OFF  /  テンキー：カーソル移動";
            TextRenderer.DrawText(g,mode+"  ｜  独立矢印キー：常にカーソル移動  ｜  "+owner.Status,smallFont,new Rectangle(8,Height-27,Width-16,24),p.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;if(e.Y<28){dragging=true;dragStart=Cursor.Position;Capture=true;return;}down=keys.FirstOrDefault(k=>k.Bounds.Contains(e.Location));if(down!=null){Capture=true;Invalidate(down.Bounds);}}
    protected override void OnMouseMove(MouseEventArgs e){if(dragging){Point p=Cursor.Position;owner.Drag(p.X-dragStart.X,p.Y-dragStart.Y);dragStart=p;return;}
        var next=keys.FirstOrDefault(k=>k.Bounds.Contains(e.Location));
        if(next!=hover){var previous=hover;hover=next;if(previous!=null)Invalidate(previous.Bounds);if(hover!=null)Invalidate(hover.Bounds);}
    }
    protected override void OnMouseLeave(EventArgs e){var previous=hover;hover=null;if(previous!=null)Invalidate(previous.Bounds);base.OnMouseLeave(e);}
    protected override void OnMouseUp(MouseEventArgs e){
        if(e.Button==MouseButtons.Right){var shortcut=keys.FirstOrDefault(candidate=>candidate.Bounds.Contains(e.Location)&&candidate.Hotkey!=null);if(shortcut!=null)owner.EditHotkey(shortcut.Hotkey);return;}
        if(e.Button!=MouseButtons.Left)return;if(dragging){dragging=false;Capture=false;owner.DragDone();return;}
        var k=down;down=null;Capture=false;if(k!=null)Invalidate(k.Bounds);if(k==null||!k.Bounds.Contains(e.Location))return;owner.PlayClick();
        if(k.Modifier>=0){int now=Environment.TickCount;bool twice=lastModifier==k&&unchecked((uint)(now-lastTick))<=(uint)SystemInformation.DoubleClickTime;owner.Mods.Click(k.Modifier,twice);lastModifier=twice?null:k;lastTick=now;owner.Status=String.Join(" + ",new[]{"Shift","Ctrl","Alt","Win"}.Where((name,i)=>owner.Mods.State[i]!=0).ToArray());InvalidateInput();}
        else{lastModifier=null;if(k.Action!=null)k.Action();else owner.Send(k);}
    }
}
internal sealed class VrSingleHotkeyDialog:Form {
    readonly TextBox name=new TextBox{Dock=DockStyle.Fill};
    readonly CheckBox ctrl=new CheckBox{Text="Ctrl",Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
    readonly CheckBox shift=new CheckBox{Text="Shift",Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
    readonly CheckBox alt=new CheckBox{Text="Alt",Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,Dock=DockStyle.Fill};
    readonly ComboBox main=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
    readonly Label explanation=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly SkinButton visual=new SkinButton{Dock=DockStyle.Fill,TabStop=false};
    internal VrHotkey Result{get;private set;}
    internal VrSingleHotkeyDialog(VrHotkey original){
        Text=original==null?"ホットキーを追加":"ホットキーを編集";StartPosition=FormStartPosition.CenterScreen;TopMost=true;
        AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(580,410);MinimumSize=new Size(480,435);MaximizeBox=false;MinimizeBox=false;
        var palette=LauncherSkin.Palette;BackColor=palette.Background;ForeColor=palette.Text;Font=LauncherSkin.FontFor(11,FontStyle.Regular);
        name.Text=original==null?"":original.Name;ctrl.Checked=original!=null&&original.Ctrl;shift.Checked=original!=null&&original.Shift;alt.Checked=original!=null&&original.Alt;
        main.DataSource=VrHotkey.Allowed.Select(k=>new VrKeyboardDialog.KeyOption{Code=k,Name=((Keys)k).ToString()}).ToList();
        main.DisplayMember="Name";main.ValueMember="Code";main.SelectedValue=original==null?83:original.Key;
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=9,Padding=new Padding(14)};
        foreach(int height in new[]{24,38,25,50,25,38,10})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
        grid.Controls.Add(new Label{Text="ボタン名称",Dock=DockStyle.Fill},0,0);grid.Controls.Add(name,0,1);
        grid.Controls.Add(new Label{Text="修飾キー（最大3つ、同時選択可）",Dock=DockStyle.Fill},0,2);
        var modifiers=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0)};
        for(int i=0;i<3;i++)modifiers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
        modifiers.Controls.Add(ctrl,0,0);modifiers.Controls.Add(shift,1,0);modifiers.Controls.Add(alt,2,0);grid.Controls.Add(modifiers,0,3);
        grid.Controls.Add(new Label{Text="主キー（1つ）",Dock=DockStyle.Fill},0,4);grid.Controls.Add(main,0,5);
        var sample=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=palette.Panel};
        sample.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,58));sample.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,42));sample.Controls.Add(explanation,0,0);sample.Controls.Add(visual,1,0);grid.Controls.Add(sample,0,7);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var ok=new SkinButton{Text=original==null?"追加する":"保存",AutoSize=true,Height=34,BackColor=palette.Accent,ForeColor=LauncherSkin.Ink(palette.Accent,palette.Text)};
        var cancel=new SkinButton{Text="キャンセル",DialogResult=DialogResult.Cancel,AutoSize=true,Height=34};
        bar.Controls.Add(ok);bar.Controls.Add(cancel);
        if(original!=null){var delete=new SkinButton{Text="削除",AutoSize=true,Height=34};delete.Click+=delegate{if(MessageBox.Show(this,"このホットキーを削除しますか？","削除",MessageBoxButtons.YesNo)==DialogResult.Yes){DialogResult=DialogResult.Abort;Close();}};bar.Controls.Add(delete);}
        grid.Controls.Add(bar,0,8);Controls.Add(grid);AcceptButton=ok;CancelButton=cancel;
        name.BackColor=main.BackColor=palette.Panel;name.ForeColor=main.ForeColor=palette.Text;
        foreach(var b in new[]{ctrl,shift,alt}){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=palette.Border;}
        Action update=delegate{
            var k=Read(); explanation.Text="キーボード上のボタン\n1回押す → "+k.ShortcutText;visual.Text=(k.Name==""?"ボタン名称":k.Name)+"\n"+k.ShortcutText;
            visual.BackColor=palette.Accent;visual.ForeColor=LauncherSkin.Ink(palette.Accent,palette.Text);
            foreach(var b in new[]{ctrl,shift,alt}){b.BackColor=b.Checked?palette.Accent:palette.Panel;b.ForeColor=LauncherSkin.Ink(b.BackColor,palette.Text);}ok.Enabled=k.Valid;
        };
        name.TextChanged+=delegate{update();};ctrl.CheckedChanged+=delegate{update();};shift.CheckedChanged+=delegate{update();};alt.CheckedChanged+=delegate{update();};main.SelectedValueChanged+=delegate{update();};
        ok.Click+=delegate{var k=Read();if(!k.Valid)return;Result=k;DialogResult=DialogResult.OK;Close();};update();
    }
    VrHotkey Read(){return new VrHotkey{Name=name.Text.Trim(),Ctrl=ctrl.Checked,Shift=shift.Checked,Alt=alt.Checked,Key=main.SelectedValue is int?(int)main.SelectedValue:0};}
}
internal sealed class VrKeyboardDialog:Form {
    readonly NumericUpDown size=new NumericUpDown{Minimum=36,Maximum=110,Increment=2,Dock=DockStyle.Top};
    readonly TextBox phrases=new TextBox{Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,AcceptsReturn=true};
    readonly DataGridView hotkeys=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=true,AllowUserToDeleteRows=true,RowHeadersVisible=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    readonly CheckBox sound=new CheckBox{Text="クリック音を鳴らす",AutoSize=true};
    readonly TextBox soundPath=new TextBox{Dock=DockStyle.Fill};
    readonly VrClickSound preview=new VrClickSound();
    internal int KeySize{get{return (int)size.Value;}}
    internal List<string> Phrases{get{return phrases.Lines.Where(s=>!String.IsNullOrWhiteSpace(s)).Select(s=>s.Trim()).ToList();}}
    internal bool ClickSound{get{return sound.Checked;}}
    internal string SoundPath{get{return soundPath.Text.Trim();}}
    internal List<VrHotkey> Hotkeys{get;private set;}
    internal VrKeyboardDialog(VrKeyboardSettings settings,bool openHotkeys=false){
        Text="VR キーボード設定";TopMost=true;StartPosition=FormStartPosition.CenterScreen;Size=new Size(710,530);MinimumSize=new Size(540,380);
        size.Value=Math.Max(36,Math.Min(110,settings.KeySize));phrases.Lines=settings.Phrases.ToArray();sound.Checked=settings.ClickSound;soundPath.Text=settings.SoundPath;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,28));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,86));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
        layout.Controls.Add(new Label{Text="キーサイズ (px) — スキンはLauncher本体と共通",Dock=DockStyle.Fill},0,0);layout.Controls.Add(size,0,1);
        var tabs=new TabControl{Dock=DockStyle.Fill};
        var phraseTab=new TabPage("定型文（1行に1件）");phraseTab.Controls.Add(phrases);tabs.TabPages.Add(phraseTab);
        var hkTab=new TabPage("ホットキー");var hkLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};hkLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));hkLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var hkBar=new FlowLayoutPanel{Dock=DockStyle.Fill};hkBar.Controls.Add(new Label{Text="1クリックで実行：名称 ＋ Ctrl/Shift/Alt ＋ 主キー1つ",AutoSize=true,Margin=new Padding(3,7,10,0)});
        var add=new Button{Text="追加",AutoSize=true};add.Click+=delegate{hotkeys.Rows.Add("",false,false,false,65);};hkBar.Controls.Add(add);
        var remove=new Button{Text="選択行を削除",AutoSize=true};remove.Click+=delegate{if(hotkeys.CurrentRow!=null&&!hotkeys.CurrentRow.IsNewRow)hotkeys.Rows.Remove(hotkeys.CurrentRow);};hkBar.Controls.Add(remove);
        hotkeys.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="ボタン名称",FillWeight=200});
        foreach(string name in new[]{"CTRL","SHIFT","ALT"})hotkeys.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText=name,FillWeight=58});
        var keyCol=new DataGridViewComboBoxColumn{HeaderText="主キー",FillWeight=110,DisplayStyle=DataGridViewComboBoxDisplayStyle.ComboBox,ValueType=typeof(int)};
        keyCol.DataSource=VrHotkey.Allowed.Select(k=>new KeyOption{Code=k,Name=((Keys)k).ToString()}).ToList();keyCol.DisplayMember="Name";keyCol.ValueMember="Code";hotkeys.Columns.Add(keyCol);
        foreach(var k in settings.Hotkeys.Where(k=>k.Valid))hotkeys.Rows.Add(k.Name,k.Ctrl,k.Shift,k.Alt,k.Key);
        hkLayout.Controls.Add(hkBar,0,0);hkLayout.Controls.Add(hotkeys,0,1);hkTab.Controls.Add(hkLayout);tabs.TabPages.Add(hkTab);if(openHotkeys)tabs.SelectedTab=hkTab;layout.Controls.Add(tabs,0,2);
        var audioLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=2};
        audioLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<3;i++)audioLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,72));
        audioLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));audioLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        audioLayout.Controls.Add(sound,0,0);audioLayout.SetColumnSpan(sound,4);
        audioLayout.Controls.Add(soundPath,0,1);var browse=new Button{Text="参照",Dock=DockStyle.Fill};browse.Click+=delegate{using(var d=new OpenFileDialog{Filter="効果音 (MP3/M4A/WAV)|*.mp3;*.m4a;*.wav"})if(d.ShowDialog(this)==DialogResult.OK){soundPath.Text=d.FileName;preview.Prepare(SoundPath);}};audioLayout.Controls.Add(browse,1,1);
        var reset=new Button{Text="標準音",Dock=DockStyle.Fill};reset.Click+=delegate{soundPath.Clear();preview.Prepare("");};audioLayout.Controls.Add(reset,2,1);
        var play=new Button{Text="試聴",Dock=DockStyle.Fill};play.Click+=delegate{preview.Play(SoundPath);};audioLayout.Controls.Add(play,3,1);layout.Controls.Add(audioLayout,0,3);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var ok=new SkinButton{Text="保存",AutoSize=true};var cancel=new SkinButton{Text="キャンセル",DialogResult=DialogResult.Cancel,AutoSize=true};bar.Controls.Add(ok);bar.Controls.Add(cancel);layout.Controls.Add(bar,0,4);Controls.Add(layout);AcceptButton=ok;CancelButton=cancel;
        hotkeys.CurrentCellDirtyStateChanged+=delegate{if(hotkeys.IsCurrentCellDirty)hotkeys.CommitEdit(DataGridViewDataErrorContexts.Commit);};
        ok.Click+=delegate{
            hotkeys.EndEdit();var items=new List<VrHotkey>();
            foreach(DataGridViewRow row in hotkeys.Rows){if(row.IsNewRow)continue;var k=new VrHotkey{Name=Convert.ToString(row.Cells[0].Value).Trim(),Ctrl=Object.Equals(row.Cells[1].Value,true),Shift=Object.Equals(row.Cells[2].Value,true),Alt=Object.Equals(row.Cells[3].Value,true),Key=row.Cells[4].Value is int?(int)row.Cells[4].Value:0};
                if(!k.Valid){MessageBox.Show(this,"ホットキーの名称と主キーを指定してください。");tabs.SelectedTab=hkTab;return;}items.Add(k);}
            if(SoundPath!=""&&(!File.Exists(SoundPath)||!new[]{".mp3",".m4a",".wav"}.Contains(Path.GetExtension(SoundPath).ToLowerInvariant()))){MessageBox.Show(this,"存在する MP3 / M4A / WAV を選択してください。");return;}
            Hotkeys=items;DialogResult=DialogResult.OK;Close();
        };
        FormClosed+=delegate{preview.Dispose();};
    }
    public class KeyOption {public int Code{get;set;}public string Name{get;set;}}
}
