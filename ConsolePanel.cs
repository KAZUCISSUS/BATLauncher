using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal static class ConsoleBridge {
    [StructLayout(LayoutKind.Sequential)] internal struct Coord { public short X,Y; public Coord(short x,short y){X=x;Y=y;} }
    [StructLayout(LayoutKind.Sequential)] struct Rect {public short Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] struct Info {public Coord Size,Cursor;public ushort Attributes;public Rect Window;public Coord MaxWindow;}
    [StructLayout(LayoutKind.Explicit,Size=20)] struct Record {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(4)] public int Down;
        [FieldOffset(8)] public ushort Repeat;
        [FieldOffset(10)] public ushort VirtualKey;
        [FieldOffset(12)] public ushort Scan;
        [FieldOffset(14)] public ushort Character;
        [FieldOffset(16)] public uint State;
    }
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool FreeConsole();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetConsoleScreenBufferInfo(SafeFileHandle h,out Info info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)] static extern bool ReadConsoleOutputCharacterW(SafeFileHandle h,StringBuilder text,uint length,Coord pos,out uint read);
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)] static extern bool WriteConsoleInputW(SafeFileHandle h,[In] Record[] records,uint length,out uint written);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code,uint kind);
    const uint Read=0x80000000, Write=0x40000000;
    static SafeFileHandle Open(string name,uint access){return CreateFile(name,access,3,IntPtr.Zero,3,0,IntPtr.Zero);}
    internal sealed class Snapshot {
        internal string Current,Preview,Signature;
    }
    static string Line(SafeFileHandle h,short y,int n){if(n<=0)return "";var s=new StringBuilder(n+1);uint got;if(!ReadConsoleOutputCharacterW(h,s,(uint)n,new Coord(0,y),out got))return "";return s.ToString().TrimEnd(' ','\0');}
    internal static Snapshot ReadScreen(int pid){
        if(!AttachConsole((uint)pid))return null;
        try{using(var h=Open("CONOUT$",Read)){
            Info info;
            if(h.IsInvalid||!GetConsoleScreenBufferInfo(h,out info)||info.Size.X<1||info.Cursor.Y<0)return null;
            int last=info.Cursor.Y;
            string current=Line(h,(short)last,info.Cursor.X);
            var rows=new List<string>();
            for(int y=Math.Max(0,last-8);y<=last;y++)rows.Add(y==last?current:Line(h,(short)y,info.Size.X));
            // Join up to two preceding lines for wrapped prompts, but never trailing stale characters.
            string combined=String.Join(" ",rows.Skip(Math.Max(0,rows.Count-3)).ToArray()).TrimEnd();
            return new Snapshot{Current=combined,Preview=String.Join(Environment.NewLine,rows.ToArray()),Signature=info.Cursor.X+","+info.Cursor.Y+":"+combined};
        }}finally{FreeConsole();}
    }
    internal static bool Send(int pid,char key){
        if(!AttachConsole((uint)pid))return false;
        try{using(var h=Open("CONIN$",Read|Write)){
            if(h.IsInvalid)return false;
            ushort vk=(ushort)(key=='\r'?13:Char.ToUpperInvariant(key));ushort scan=(ushort)MapVirtualKey(vk,0);
            var down=new Record{Type=1,Down=1,Repeat=1,VirtualKey=vk,Scan=scan,Character=(ushort)key,State=(uint)(key>='A'&&key<='Z'?0x10:0)};
            var up=down;up.Down=0;
            uint written;return WriteConsoleInputW(h,new[]{down,up},2,out written)&&written==2;
        }}finally{FreeConsole();}
    }
}

internal sealed class ConsolePanel : Form {
    class Menu {
        internal string Prompt,Title;
        internal string[] Options;
        internal Menu(string p,string t,params string[] o){Prompt=p;Title=t;Options=o;}
    }
    static readonly Menu[] Menus={
        new Menu("Select [1, 2, 3, or 0]:","環境設定","1 BillieEnvironment","2 DragonsEnvironment","3 GagaEnvironment","0 変更しない"),
        new Menu("Select [1 or 2]:","初期設定 完了","1 もう一度実行","2 終了"),
        new Menu("Select [M/H/A/D/T]:","Expert生成モード","M MIN","H HYBRID","D Arcaea / DEEMO","A AI","T TRAIN（学習）"),
        new Menu("Select Theme [1-9/A-F/R/X]:","ライティングテーマ","1 春","2 夏","3 秋","4 冬","5 ゴスペル","6 レトロ","7 ボカロ","8 戦国","9 RPG","A Arcaea","B DEEMO","C DUAL","D CHASE","E FUSION","F ダークタンゴ","R ライティング生成前へ復元","X スキップ"),
        new Menu("Retro [M/T/S]:","レトロ時代","M 明治","T 大正","S 昭和"),
        new Menu("選択してください [1/3/5/6/4/2]:","Expert処理の方法","1 バックアップから復元して開始","3 全て復元せず開始","5 Expert削除・再生成＋方向修正","6 Expertのみ採点して終了","4 ライティングのみ","2 中止"),
        new Menu("Select [1, 2, or 3]:","Expert処理 完了","1 もう一度実行","2 終了","3 Easy/Normalバックアップから復元"),
        new Menu("Press any key to continue . . .","続行待ち","~ 続行 / 閉じる"),
        new Menu("続行するには何かキーを押してください . . .","続行待ち","~ 続行 / 閉じる")
    };
    readonly Process process;
    readonly Timer timer=new Timer{Interval=350};
    readonly Label title=new Label(), message=new Label();
    readonly TextBox preview=new TextBox();
    readonly FlowLayoutPanel choices=new FlowLayoutPanel();
    readonly Button manual=new Button();
    bool manualMode;
    bool usingManual;
    Menu current;
    string lastSent="",displayed="";
    bool allowClose;
    public ConsolePanel(Process p,string name){
        process=p;Text="BAT操作 - "+name;Size=new Size(480,690);MinimumSize=new Size(345,410);TopMost=true;
        StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(21,26,35);ForeColor=Color.White;Font=new Font("Yu Gothic UI",10F);
        var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        table.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute,118));
        table.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute,58));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute,52));
        Controls.Add(table);
        title.Dock=DockStyle.Fill;title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);title.Text="コンソール接続中";table.Controls.Add(title,0,0);
        preview.Dock=DockStyle.Fill;preview.Multiline=true;preview.ReadOnly=true;preview.ScrollBars=ScrollBars.Vertical;preview.BackColor=Color.FromArgb(33,42,55);preview.ForeColor=Color.Gainsboro;preview.Font=new Font("Consolas",9);table.Controls.Add(preview,0,1);
        choices.Dock=DockStyle.Fill;choices.FlowDirection=FlowDirection.LeftToRight;choices.WrapContents=true;choices.AutoScroll=true;table.Controls.Add(choices,0,2);
        choices.Resize+=delegate{ResizeButtons();};
        manual.Text="手動キー入力に切替";manual.Dock=DockStyle.Fill;manual.FlatStyle=FlatStyle.Flat;manual.ForeColor=Color.White;manual.BackColor=Color.FromArgb(38,80,125);manual.Font=new Font(Font.FontFamily,12,FontStyle.Bold);manual.Cursor=Cursors.Hand;
        manual.Click+=delegate{manualMode=!manualMode;displayed="";RefreshScreen();};table.Controls.Add(manual,0,3);
        message.Dock=DockStyle.Fill;message.Text="実行中のBATだけに直接キーを送信します。";table.Controls.Add(message,0,4);
        timer.Tick+=delegate{RefreshScreen();};timer.Start();
        FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!allowClose&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;WindowState=FormWindowState.Minimized;}};
        FormClosed+=delegate{timer.Stop();timer.Dispose();};
    }
    public void Finish(){allowClose=true;Close();}
    bool Alive(){try{return !process.HasExited;}catch{return false;}}
    static Menu Detect(ConsoleBridge.Snapshot s){if(s==null)return null;return Menus.FirstOrDefault(m=>s.Current.EndsWith(m.Prompt,StringComparison.OrdinalIgnoreCase));}
    void RefreshScreen(){
        if(!Alive()){Finish();return;}
        ApplyScreen(ConsoleBridge.ReadScreen(process.Id));
    }
    internal void ApplyScreen(ConsoleBridge.Snapshot snap){
        current=Detect(snap);
        if(snap!=null){
            if(preview.Text!=snap.Preview){preview.Text=snap.Preview;preview.SelectionStart=preview.TextLength;preview.ScrollToCaret();}
            if(lastSent!=snap.Signature)lastSent="";
        }else {preview.Text="コンソールに接続できません。元のCMDで操作できます。";lastSent="";}
        usingManual=manualMode||current==null;
        manual.Text=manualMode?"自動選択肢に戻す":current==null?"手入力（選択肢未検出）":"手動キー入力に切替";
        manual.BackColor=usingManual?Color.FromArgb(21,126,81):Color.FromArgb(38,80,125);
        manual.Enabled=manualMode||current!=null;
        string state=usingManual?"manual":current.Title;
        if(state!=displayed){displayed=state;Rebuild();}
        title.Text=usingManual?(manualMode?"手動キー入力":"手動キー入力（自動表示）"):current.Title;
        bool can=snap!=null&&(usingManual||lastSent!=snap.Signature);
        foreach(Control c in choices.Controls)c.Enabled=can;
        message.Text=snap==null?"コンソール未接続。元のCMDでも操作できます。":usingManual?"表示されたプロンプトを確認して、必要なキーのみ押してください。":"ボタンを押すと、BATに該当キーを直接入力します。";
    }
    static string RemotePromptHash(string signature){
        using(var hash=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(signature))).Replace("-","");
    }
    internal object RemotePrompt(){
        if(!Alive()||manualMode)return null;
        var snap=ConsoleBridge.ReadScreen(process.Id);var menu=Detect(snap);
        if(menu==null||snap.Signature==lastSent)return null;
        return new{title=menu.Title,prompt=RemotePromptHash(snap.Signature),options=menu.Options.Select(x=>new{label=x.TrimStart('~',' '),key=x[0].ToString()}).ToArray()};
    }
    internal bool RemoteChoose(string prompt,string key){
        if(!Alive()||manualMode)return false;
        var snap=ConsoleBridge.ReadScreen(process.Id);var menu=Detect(snap);
        if(menu==null||snap.Signature==lastSent||RemotePromptHash(snap.Signature)!=prompt||key.Length!=1||!menu.Options.Any(x=>x[0]==key[0]))return false;
        if(!ConsoleBridge.Send(process.Id,key[0]=='~'?'\r':key[0]))return false;
        lastSent=snap.Signature;foreach(Control c in choices.Controls)c.Enabled=false;message.Text="Androidから回答しました。";return true;
    }
    void Rebuild(){
        foreach(Control c in choices.Controls.Cast<Control>().ToArray())c.Dispose();choices.Controls.Clear();
        if(usingManual){
            foreach(char c in "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ")Add(c.ToString(),c,null);
            Add("Enter",'\r',null);
            Add("続行",' ',null);
        }else if(current!=null){
            Menu m=current;
            foreach(string option in m.Options)Add(option,option[0]=='~'?'\r':option[0],m);
        }
        ResizeButtons();
    }
    void ResizeButtons(){
        int width=Math.Max(80,choices.ClientSize.Width-22);
        foreach(Control c in choices.Controls)c.Width=usingManual?Math.Max(60,width/4-8):Math.Max(120,width/2-8);
    }
    void Add(string text,char key,Menu expected){
        var b=new Button{Text=text.TrimStart('~',' '),Height=usingManual?44:58,BackColor=Color.FromArgb(38,80,125),ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Margin=new Padding(3),Font=new Font("Yu Gothic UI",10F,FontStyle.Bold)};
        b.Click+=delegate{
            if(!Alive())return;
            if(expected!=null){
                var snap=ConsoleBridge.ReadScreen(process.Id);
                if(Detect(snap)!=expected||snap.Signature==lastSent){message.Text="選択肢が変わりました。再検出を待ってください。";return;}
                if(ConsoleBridge.Send(process.Id,key)){lastSent=snap.Signature;foreach(Control c in choices.Controls)c.Enabled=false;message.Text="キーを送信しました。";}else message.Text="送信できませんでした。元のCMDで操作してください。";
            }else{
                var snap=ConsoleBridge.ReadScreen(process.Id);
                if(snap==null||(!manualMode&&Detect(snap)!=null)){displayed="";RefreshScreen();return;}
                if(!ConsoleBridge.Send(process.Id,key))message.Text="送信できませんでした。元のCMDで操作してください。";
                else message.Text="キーを送信しました。";
            }
        };choices.Controls.Add(b);
    }
}
