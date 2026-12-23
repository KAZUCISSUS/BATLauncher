using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;
using D=System.Collections.Generic.Dictionary<string,object>;

internal sealed class RemoteFault:Exception {
    internal readonly int Code;
    internal RemoteFault(int code,string message):base(message){Code=code;}
}

internal static class RemoteGuard {
    internal static string Token(){
        byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
    }
    internal static bool EqualToken(string expected,string presented){
        if(presented==null||expected.Length!=presented.Length)return false;
        int diff=0;for(int i=0;i<expected.Length;i++)diff|=expected[i]^presented[i];return diff==0;
    }
    // Restrict to explicit local NTFS-style paths, never UNC, device, ADS or junction paths.
    internal static string Canonical(string input){
        if(String.IsNullOrWhiteSpace(input)||input.Length>1024||!System.Text.RegularExpressions.Regex.IsMatch(input,@"^[A-Za-z]:[\\/]")||input.Substring(2).IndexOfAny(new[]{':','"','\r','\n','\0','*','?'})>=0)
            throw new RemoteFault(403,"許可されたローカルパスではありません。");
        string full;
        try{full=Path.GetFullPath(input);if(full.Length>3)full=full.TrimEnd('\\','/');}
        catch{throw new RemoteFault(403,"パス形式が不正です。");}
        // Reject aliases, dot segments, trailing spaces/dots and every reparse-point ancestor.
        foreach(string part in input.Substring(3).Split(new[]{'\\','/'},StringSplitOptions.RemoveEmptyEntries))
            if(part=="."||part==".."||part.EndsWith(".")||part.EndsWith(" "))throw new RemoteFault(403,"パスの別名は使用できません。");
        return full;
    }
    internal static string Existing(string input){
        string full=Canonical(input),root=Path.GetPathRoot(full);
        if(!File.Exists(full)&&!Directory.Exists(full))throw new RemoteFault(404,"対象がありません。");
        try{
            string p=full;
            while(!String.IsNullOrEmpty(p)){
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new RemoteFault(403,"リンク・ジャンクションは使用できません。");
                if(String.Equals(p,root,StringComparison.OrdinalIgnoreCase))break;
                p=Path.GetDirectoryName(p);
            }
        }catch(RemoteFault){throw;}catch{throw new RemoteFault(403,"対象にアクセスできません。");}
        return full;
    }
    internal static string Inside(string input,string[] roots){
        string full=Canonical(input);
        if(!Contains(full,roots))throw new RemoteFault(403,"許可フォルダの外です。");
        return Existing(full);
    }
    internal static bool Contains(string full,string[] roots){
        return roots.Any(r=>String.Equals(full,r,StringComparison.OrdinalIgnoreCase)||full.StartsWith(r.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase));
    }
    internal static string Text(D d,string k,int max=1024){
        object v;if(!d.TryGetValue(k,out v)||!(v is string)||((string)v).Length>max)throw new RemoteFault(400,"項目が不正です: "+k);
        return (string)v;
    }
    internal static int Number(D d,string k,int min,int max){
        object v;int n;if(!d.TryGetValue(k,out v)||!(v is int)||!Int32.TryParse(v.ToString(),out n)||n<min||n>max)throw new RemoteFault(400,"数値が不正です: "+k);
        return n;
    }
    internal static string[] Paths(D d,string[] roots){
        object v;if(!d.TryGetValue("paths",out v))throw new RemoteFault(400,"対象がありません。");
        var a=v as object[];
        if(a==null||a.Length==0||a.Length>100||a.Any(x=>!(x is string)))throw new RemoteFault(400,"対象は1～100件を指定してください。");
        return a.Cast<string>().Select(x=>Inside(x,roots)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static object Browse(D d,string[] roots){
        string path=Text(d,"path"),query=Text(d,"query",120);int offset=Number(d,"offset",0,20000);
        if(path=="")return new{path="",parent="",items=roots.Select(r=>new{name=r,path=r,folder=true}).ToArray(),next=-1};
        path=Inside(path,roots);
        if(!Directory.Exists(path))throw new RemoteFault(400,"フォルダを指定してください。");
        var items=new List<RemoteEntry>();
        int scanned=0;
        foreach(string child in Directory.EnumerateFileSystemEntries(path)){
            if(++scanned>50000)throw new RemoteFault(400,"フォルダが大き過ぎます。PCで分割してください。");
            string name=Path.GetFileName(child);
            if(query.Length>0&&!ExplorerFiles.Matches(new ExplorerEntry{Name=name},0,query))continue;
            try{
                var attr=File.GetAttributes(child);
                if((attr&FileAttributes.ReparsePoint)!=0)continue;
                items.Add(new RemoteEntry{name=name,path=child,folder=(attr&FileAttributes.Directory)!=0});
                if(items.Count>20000)throw new RemoteFault(400,"検索条件で絞り込んでください。");
            }catch(RemoteFault){throw;}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        var page=items.OrderByDescending(x=>x.folder).ThenBy(x=>x.name,StringComparer.OrdinalIgnoreCase).Skip(offset).Take(200).ToArray();
        string parent=roots.Contains(path,StringComparer.OrdinalIgnoreCase)?"":Path.GetDirectoryName(path);
        return new{path=path,parent=parent,items=page,next=offset+page.Length<items.Count?offset+page.Length:-1};
    }
    internal sealed class RemoteEntry {public string name{get;set;} public string path{get;set;} public bool folder{get;set;}}
}
internal sealed class RemotePreset {
    internal readonly string Id=Guid.NewGuid().ToString("N");
    internal readonly Preset Owner,Value;
    internal RemotePreset(Preset p){Owner=p;Value=p.Snapshot();}
    internal bool Unchanged(){
        foreach(var field in typeof(Preset).GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))
            if(!Object.Equals(field.GetValue(Value),field.GetValue(Owner)))return false;
        return true;
    }
}
internal sealed class RemoteServer:IDisposable {
    internal const int Port=18765;
    internal readonly string PairingToken=RemoteGuard.Token();
    internal readonly string[] Roots;
    internal readonly RemotePreset[] Presets;
    readonly Func<RemoteServer,string,D,object> dispatch;
    readonly TcpListener listener;
    readonly Thread worker;
    volatile bool stopped;
    readonly object gate=new object();
    TcpClient current;
    string pairedLogin;
    internal RemoteServer(string[] roots,RemotePreset[] presets,Func<RemoteServer,string,D,object> handler,int port=Port){
        Roots=roots;Presets=presets;dispatch=handler;
        listener=new TcpListener(IPAddress.Loopback,port);listener.ExclusiveAddressUse=true;listener.Start(8);
        worker=new Thread(Loop){IsBackground=true,Name="BATLauncher Remote"};worker.Start();
    }
    internal int BoundPort{get{return ((IPEndPoint)listener.LocalEndpoint).Port;}}
    internal bool Stopped{get{return stopped;}}
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=1500000,RecursionLimit=16};}
    void Loop(){
        while(!stopped){
            TcpClient client=null;
            try{
                client=listener.AcceptTcpClient();
                lock(gate){if(stopped){client.Close();break;}current=client;}
                using(client){
                    client.ReceiveTimeout=5000;client.SendTimeout=5000;
                    using(var stream=client.GetStream()){
                        Handle(stream);try{client.Client.Shutdown(SocketShutdown.Send);}catch(SocketException){}
                    }
                }
            }catch{}finally{lock(gate){current=null;}if(client!=null)try{client.Close();}catch{}}
        }
    }
    static string Line(Stream stream,Stopwatch timeout,ref int budget){
        var bytes=new List<byte>();
        while(true){
            if(timeout.ElapsedMilliseconds>10000||--budget<0)throw new RemoteFault(400,"HTTPヘッダー上限");
            int b=stream.ReadByte();if(b<0)throw new EndOfStreamException();
            if(b==10){if(bytes.Count==0||bytes[bytes.Count-1]!=13)throw new RemoteFault(400,"HTTP形式");bytes.RemoveAt(bytes.Count-1);return Encoding.ASCII.GetString(bytes.ToArray());}
            if(b!=13&&(b<32||b>126))throw new RemoteFault(400,"HTTP形式");
            bytes.Add((byte)b);
        }
    }
    static void Reply(Stream stream,int code,object data){
        byte[] body=Encoding.UTF8.GetBytes(Json().Serialize(data));
        string reason=code==200?"OK":code==401?"Unauthorized":code==403?"Forbidden":code==404?"Not Found":code==409?"Conflict":code==503?"Unavailable":code==500?"Server Error":"Bad Request";
        byte[] head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" "+reason+"\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\nContent-Length: "+body.Length+"\r\n\r\n");
        stream.Write(head,0,head.Length);stream.Write(body,0,body.Length);
    }
    void Handle(Stream stream){
        try{
            var sw=Stopwatch.StartNew();int budget=16384;
            string[] request=Line(stream,sw,ref budget).Split(' ');
            if(request.Length!=3||request[2]!="HTTP/1.1"&&request[2]!="HTTP/1.0")throw new RemoteFault(400,"HTTP形式");
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            while(true){
                string line=Line(stream,sw,ref budget);if(line=="")break;int i=line.IndexOf(':');
                if(i<=0||headers.ContainsKey(line.Substring(0,i)))throw new RemoteFault(400,"HTTPヘッダー形式");
                headers.Add(line.Substring(0,i),line.Substring(i+1).Trim());
            }
            if(headers.ContainsKey("Transfer-Encoding"))throw new RemoteFault(400,"未対応の転送形式");
            string length;int count=0;if(headers.TryGetValue("Content-Length",out length)&&(!Int32.TryParse(length,out count)||count<0||count>65536))throw new RemoteFault(400,"本文サイズ上限");
            // Drain the declared bounded body before rejecting a request, so
            // Windows TCP doesn't reset the socket and discard the error reply.
            byte[] b=new byte[count];int pos=0;
            while(pos<count){if(sw.ElapsedMilliseconds>10000)throw new RemoteFault(400,"本文タイムアウト");int n=stream.Read(b,pos,count-pos);if(n==0)throw new EndOfStreamException();pos+=n;}
            string auth;if(!headers.TryGetValue("Authorization",out auth)||!RemoteGuard.EqualToken("Bearer "+PairingToken,auth))throw new RemoteFault(401,"ペアリングが必要です。");
            string login;
            if(!headers.TryGetValue("Tailscale-User-Login",out login)||String.IsNullOrWhiteSpace(login))throw new RemoteFault(403,"Tailscale Serve経由で接続してください（ユーザーデバイスのみ）。");
            if(pairedLogin==null)pairedLogin=login;
            else if(!String.Equals(pairedLogin,login,StringComparison.Ordinal))throw new RemoteFault(403,"別のTailscaleユーザーです。");
            string route=request[1];bool get=request[0]=="GET",post=request[0]=="POST";
            if(!(get&&route=="/v1/state"||post&&new[]{"/v1/browse","/v1/start","/v1/stop","/v1/console","/v1/skin"}.Contains(route)))throw new RemoteFault(404,"未対応の操作です。");
            D data=new D();
            if(post){
                string type;if(!headers.TryGetValue("Content-Type",out type)||!type.Split(';')[0].Trim().Equals("application/json",StringComparison.OrdinalIgnoreCase)||count==0)throw new RemoteFault(400,"JSONが必要です。");
                try{data=Json().DeserializeObject(new UTF8Encoding(false,true).GetString(b)) as D;}catch{throw new RemoteFault(400,"JSON形式が不正です。");}
                if(data==null)throw new RemoteFault(400,"JSON形式が不正です。");
            }else if(count!=0)throw new RemoteFault(400,"GET本文は禁止");
            if(stopped)throw new RemoteFault(503,"遠隔操作は停止しています。");
            if(route=="/v1/start"){
                // Revalidate selected paths off the UI thread before dispatch.
                RemoteGuard.Paths(data,Roots);
            }
            object result=route=="/v1/browse"?RemoteGuard.Browse(data,Roots):dispatch(this,route,data);
            Reply(stream,200,result);
        }catch(RemoteFault ex){try{Reply(stream,ex.Code,new{error=ex.Message});}catch{}}
        catch{try{Reply(stream,500,new{error="操作を完了できませんでした。PC側を確認してください。"});}catch{}}
    }
    public void Dispose(){
        lock(gate){stopped=true;listener.Stop();if(current!=null)try{current.Close();}catch{}}
    }
}
internal sealed class RemoteSetup:Form {
    readonly CheckedListBox folders=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true};
    readonly CheckedListBox presets=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true};
    readonly List<Preset> source;
    internal string[] Roots;
    internal RemotePreset[] Presets;
    internal RemoteSetup(IEnumerable<ExplorerLocation> locations,IEnumerable<Preset> registered){
        source=registered.ToList();Text="Android 遠隔操作・許可設定";Size=new Size(650,620);MinimumSize=new Size(500,480);StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(12)};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,70));layout.RowStyles.Add(new RowStyle(SizeType.Percent,42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,58));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        layout.Controls.Add(new Label{Text="スマホからアクセスを許可するローカルフォルダを選択。登録済みBATは通常通り動作します（元ファイル削除やアップロードもあり得ます）。許可はLauncherを閉じるまで有効。",Dock=DockStyle.Fill},0,0);
        foreach(var l in locations??Enumerable.Empty<ExplorerLocation>())try{string p=RemoteGuard.Existing(l.Path);if(Directory.Exists(p)&&!folders.Items.Contains(p))folders.Items.Add(p,false);}catch{}
        layout.Controls.Add(folders,0,1);
        var add=new Button{Text="許可フォルダを追加",Dock=DockStyle.Fill};add.Click+=delegate{using(var d=new FolderBrowserDialog{Description="許可するローカルフォルダを選択"})if(d.ShowDialog(this)==DialogResult.OK)try{string p=RemoteGuard.Existing(d.SelectedPath);if(!folders.Items.Contains(p))folders.Items.Add(p,true);else folders.SetItemChecked(folders.Items.IndexOf(p),true);}catch(Exception ex){MessageBox.Show(this,ex.Message);}};layout.Controls.Add(add,0,2);
        layout.Controls.Add(new Label{Text="遠隔実行を許可する登録済み処理",Dock=DockStyle.Fill},0,3);
        foreach(var p in source)presets.Items.Add(p.Name,false);layout.Controls.Add(presets,0,4);
        var go=new Button{Text="選択内容で遠隔操作を有効にする",Dock=DockStyle.Fill};
        go.Click+=delegate{
            if(folders.CheckedItems.Count==0||presets.CheckedIndices.Count==0){MessageBox.Show(this,"許可フォルダと処理を選んでください。");return;}
            try{Roots=folders.CheckedItems.Cast<string>().Select(RemoteGuard.Existing).ToArray();Presets=presets.CheckedIndices.Cast<int>().Select(i=>new RemotePreset(source[i])).ToArray();DialogResult=DialogResult.OK;Close();}catch(Exception ex){MessageBox.Show(this,ex.Message);}
        };layout.Controls.Add(go,0,5);Controls.Add(layout);
    }
    internal static void ShowPairing(IWin32Window owner,RemoteServer server){
        using(var d=new Form{Text="Android ペアリング",Size=new Size(650,300),StartPosition=FormStartPosition.CenterParent}){
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,66));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.Controls.Add(new Label{Text="Tailscale ServeでPCのlocalhost:18765をtailnet限定HTTPSへ公開してください。Funnelは使用しないでください。下のペアリングキーは他人と共有しないでください。",Dock=DockStyle.Fill},0,0);
            var command=new TextBox{Text="tailscale serve --bg http://127.0.0.1:18765",ReadOnly=true,Dock=DockStyle.Fill};layout.Controls.Add(command,0,1);
            var token=new TextBox{Text=server.PairingToken,ReadOnly=true,Dock=DockStyle.Fill};layout.Controls.Add(token,0,2);
            var copy=new Button{Text="ペアリングキーをコピー",Dock=DockStyle.Fill};copy.Click+=delegate{Clipboard.SetText(server.PairingToken);};layout.Controls.Add(copy,0,3);
            layout.Controls.Add(new Label{Text="AndroidでServeのHTTPS URLとキーを入力。停止・再起動するとキーは失効します。PC側の遠隔メニューでいつでも停止できます。",Dock=DockStyle.Fill},0,4);
            d.Controls.Add(layout);d.ShowDialog(owner);
        }
    }
}
