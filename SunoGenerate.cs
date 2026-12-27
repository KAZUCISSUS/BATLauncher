using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;
internal static class SunoGenerate {
    internal const string Origin="chrome-extension://dgnfiadhkobbgahpgigpmpcncljibapd/";
    const string Host="com.kazucissus.sunogenerate";
    internal static readonly string[] Accounts={"春","夏","秋","冬","補"};
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BATLauncher","SunoGenerate");
    static string Config {get{return Path.Combine(Root,"config.json");}}
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=1000000};}
    static void Write(string path,object value){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,Json().Serialize(value),new UTF8Encoding(false));
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
    static Dictionary<string,object> Read(string path){return Json().Deserialize<Dictionary<string,object>>(File.ReadAllText(path,Encoding.UTF8));}
    static string Txt(Dictionary<string,object> d,string key){object v;return d.TryGetValue(key,out v)?Convert.ToString(v):"";}
    static void Resource(string name,string path){
        using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("SunoGenerate."+name)){
            if(src==null)throw new IOException("Suno生成リソースなし: "+name);
            using(var dst=File.Create(path))src.CopyTo(dst);
        }
    }
    static void Install(){
        Directory.CreateDirectory(Root);
        string ext=Path.Combine(Root,"extension");Directory.CreateDirectory(ext);
        foreach(string file in new[]{"manifest.json","worker.js","popup.html","popup.js","page.js"})Resource(file,Path.Combine(ext,file));
        Resource("runner.py",Path.Combine(Root,"runner.py"));
        string manifest=Path.Combine(Root,"native-host.json");
        Write(manifest,new{name=Host,description="BATLauncher Suno private queue",path=Application.ExecutablePath,type="stdio",allowed_origins=new[]{Origin}});
        foreach(string key in new[]{@"Software\Google\Chrome\NativeMessagingHosts\",@"Software\Microsoft\Edge\NativeMessagingHosts\"}){
            using(var reg=Registry.CurrentUser.CreateSubKey(key+Host))reg.SetValue("",manifest,RegistryValueKind.String);
        }
    }
    static ProcessStartInfo Start(string mode,string request=null,bool console=false){
        string python=WavMp3Converter.Python();var args=new List<string>();
        if(Path.GetFileName(python).Equals("py.exe",StringComparison.OrdinalIgnoreCase))args.Add("-3");
        args.AddRange(new[]{"-X","utf8","-u",Path.Combine(Root,"runner.py"),mode,Root});if(request!=null)args.Add(request);
        return new ProcessStartInfo{FileName=python,Arguments=String.Join(" ",args.Select(AudioNormalizer.Quote)),UseShellExecute=false,CreateNoWindow=!console,RedirectStandardOutput=!console,RedirectStandardError=!console,StandardOutputEncoding=console?null:Encoding.UTF8,StandardErrorEncoding=console?null:Encoding.UTF8};
    }
    internal static void Configure(IWin32Window owner){
        using(var d=new Form{Text="Suno生成 初回設定",Width=610,Height=650,StartPosition=FormStartPosition.CenterParent,Font=new Font("Yu Gothic UI",10),AutoScroll=true}){
            var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};d.Controls.Add(body);
            var prior=File.Exists(Config)?Read(Config):new Dictionary<string,object>();
            object h;var handles=prior.TryGetValue("handles",out h)?h as Dictionary<string,object>:null;
            Func<string,string,TextBox> field=(name,value)=>{body.Controls.Add(new Label{Text=name,AutoSize=true});var box=new TextBox{Width=530,Text=value};body.Controls.Add(box);return box;};
            var sheet=field("Google スプレッドシート URL またはID",Txt(prior,"sheet"));
            var client=field("Google OAuth デスクトップ クライアント JSON（PC内）",Txt(prior,"clientFile"));
            var browse=new Button{Text="JSONを選択",AutoSize=true};browse.Click+=(s,e)=>{using(var f=new System.Windows.Forms.OpenFileDialog{Filter="JSON|*.json"})if(f.ShowDialog(d)==DialogResult.OK)client.Text=f.FileName;};body.Controls.Add(browse);
            var boxes=Accounts.ToDictionary(a=>a,a=>field(a+"：Suno @アカウント名",handles==null?"":Txt(handles,a)));
            body.Controls.Add(new Label{Text="初回のみGoogleの認可が必要。各Chromeプロファイルに専用拡張を読み込み、アカウント区分を選択。認証設定はPC内に保存し、GitHubには含めません。生成開始前に該当するSuno Createタブを開く。",AutoSize=true,MaximumSize=new Size(530,0)});
            Action save=()=>{if(!File.Exists(client.Text)||String.IsNullOrWhiteSpace(sheet.Text))throw new IOException("スプレッドシートとOAuth JSONを指定してください。");Install();Write(Config,new{sheet=sheet.Text.Trim(),clientFile=client.Text.Trim(),handles=boxes.ToDictionary(k=>k.Key,k=>k.Value.Text.Trim())});};
            var install=new Button{Text="保存・拡張機能のフォルダを開く",AutoSize=true};install.Click+=(s,e)=>{try{save();string ext=Path.Combine(Root,"extension");Clipboard.SetText(ext);Process.Start("explorer.exe",ext);MessageBox.Show(d,"Chrome の各プロファイルで展開して読み込むフォルダをコピーしました。");}catch(Exception ex){MessageBox.Show(d,ex.Message);}};body.Controls.Add(install);
            var auth=new Button{Text="Google認可を開始（初回のみ）",AutoSize=true};auth.Click+=(s,e)=>{try{save();Process.Start(Start("--authorize",null,true));}catch(Exception ex){MessageBox.Show(d,ex.Message);}};body.Controls.Add(auth);
            var close=new Button{Text="保存して閉じる",AutoSize=true};close.Click+=(s,e)=>{try{save();d.DialogResult=DialogResult.OK;}catch(Exception ex){MessageBox.Show(d,ex.Message);}};body.Controls.Add(close);
            d.ShowDialog(owner);
        }
    }
    internal static Preset Choose(IWin32Window owner,Preset preset){
        if(!File.Exists(Config)||!File.Exists(Path.Combine(Root,"token.json"))){MessageBox.Show(owner,"先に「設定」からGoogle認可とChrome拡張の導入をしてください。");return null;}
        using(var d=new Form{Text="Suno 楽曲生成（試験運用）",Width=520,Height=530,StartPosition=FormStartPosition.CenterParent,Font=new Font("Yu Gothic UI",10)}){
            var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};d.Controls.Add(body);
            var boxes=new Dictionary<string,CheckBox>();var serials=new Dictionary<string,TextBox>();
            body.Controls.Add(new Label{Text="アカウント（複数選択可）・今回の連番4桁",AutoSize=true});
            var all=new Button{Text="春〜冬 全4アカウント",AutoSize=true};body.Controls.Add(all);
            foreach(string account in Accounts){
                var row=new FlowLayoutPanel{Width=445,Height=35,WrapContents=false};
                var c=new CheckBox{Text=account,Width=80,Checked=preset.SunoAccounts.Split(',').Contains(account)};
                var serial=new TextBox{Width=110,MaxLength=4};
                boxes[account]=c;serials[account]=serial;row.Controls.Add(c);row.Controls.Add(serial);body.Controls.Add(row);
            }
            all.Click+=(s,e)=>{foreach(var a in Accounts)boxes[a].Checked=a!="補";};
            var cat=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250};cat.Items.AddRange(new object[]{"平日","休日","イベント","補完"});cat.SelectedItem=preset.SunoCategory;if(cat.SelectedIndex<0)cat.SelectedIndex=0;body.Controls.Add(cat);
            var eventFilter=new TextBox{Width=445,Text=preset.SunoEvent};body.Controls.Add(new Label{Text="イベントの曲名（複数候補時、カンマ区切り）",AutoSize=true});body.Controls.Add(eventFilter);
            var count=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250};count.Items.AddRange(new object[]{"5パターン（10曲）","1パターン（2曲）"});count.SelectedIndex=preset.SunoCount==1?1:0;body.Controls.Add(count);
            var start=new Button{Text="生成開始",Width=210,Height=40};body.Controls.Add(start);
            Preset result=null;start.Click+=(s,e)=>{
                var accounts=Accounts.Where(a=>boxes[a].Checked).ToArray();
                if(accounts.Length==0||accounts.Any(a=>!Regex.IsMatch(serials[a].Text,@"^[0-9]{4}$"))){MessageBox.Show(d,"アカウントと4桁連番を指定してください。");return;}
                result=preset.Snapshot();result.SunoAccounts=String.Join(",",accounts);result.SunoCategory=(string)cat.SelectedItem;result.SunoCount=count.SelectedIndex==1?1:5;result.SunoEvent=eventFilter.Text.Trim();
                result.SunoSerials=Json().Serialize(accounts.ToDictionary(a=>a,a=>serials[a].Text));d.DialogResult=DialogResult.OK;
            };
            return d.ShowDialog(owner)==DialogResult.OK?result:null;
        }
    }
    internal static int Run(Preset p,Action<string> log,Func<bool> stop,Action<int,int> progress){
        if(!File.Exists(Config))throw new IOException("Suno生成の初回設定が必要です。");
        Resource("runner.py",Path.Combine(Root,"runner.py"));
        string folder=Path.Combine(Root,"run-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string request=Path.Combine(folder,"request.json"),marker=Path.Combine(folder,"stop");
        Write(request,new{accounts=p.SunoAccounts.Split(','),category=p.SunoCategory,count=p.SunoCount,serials=Json().Deserialize<Dictionary<string,string>>(p.SunoSerials),@event=p.SunoEvent,stop=marker});
        using(var process=new Process{StartInfo=Start("--run",request)}){
            process.OutputDataReceived+=(s,e)=>{if(e.Data==null)return;var m=Regex.Match(e.Data,@"^\[S_PROGRESS\] (\d+) (\d+)$");if(m.Success)progress(Int32.Parse(m.Groups[1].Value),Int32.Parse(m.Groups[2].Value));else log(e.Data);};
            process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)log("[ERROR] "+e.Data);};
            process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();
            while(!process.WaitForExit(100))if(stop()&&!File.Exists(marker))File.WriteAllText(marker,"stop");
            process.WaitForExit();return process.ExitCode;
        }
    }
    static object Dispatch(Dictionary<string,object> msg){
        string account=Txt(msg,"account"),op=Txt(msg,"op");
        if(!Accounts.Contains(account))throw new IOException("invalid account");
        string dir=Path.Combine(Root,"queue",account);Directory.CreateDirectory(dir);
        using(var gate=new Mutex(false,"Local\\BATLauncher.Suno."+Array.IndexOf(Accounts,account))){
            bool acquired=false;
            try{
                try{acquired=gate.WaitOne(3000);}catch(AbandonedMutexException){acquired=true;}
                if(!acquired)throw new IOException("busy");
                string request=Path.Combine(dir,"request.json"),claim=Path.Combine(dir,"claim.json"),cancel=Path.Combine(dir,"cancel.json"),result=Path.Combine(dir,"result.json");
                if(op=="poll"){
                    Write(Path.Combine(dir,"heartbeat.json"),new{time=DateTime.UtcNow.ToString("o")});
                    if(!File.Exists(request)||File.Exists(claim)||File.Exists(result)||File.Exists(cancel))return new{ok=true,job=(object)null};
                    var job=Read(request);Write(claim,new{id=Txt(job,"id")});return new{ok=true,job=job};
                }
                if(!File.Exists(request)||!File.Exists(claim)||Txt(Read(request),"id")!=Txt(msg,"id"))return new{ok=false,message="job mismatch"};
                if(op=="validate")return new{ok=!File.Exists(cancel)&&!File.Exists(result)};
                if(op=="report"){
                    if(File.Exists(result))return new{ok=true};
                    string status=Txt(msg,"status");if(status!="done"&&status!="error")throw new IOException("invalid result");
                    object ids;msg.TryGetValue("ids",out ids);Write(result,new{id=Txt(msg,"id"),status=status,ids=ids,message=Txt(msg,"message")});return new{ok=true};
                }
                throw new IOException("invalid operation");
            }finally{if(acquired)gate.ReleaseMutex();}
        }
    }
    // Chrome native messages are length-prefixed JSON. No listener or arbitrary commands.
    internal static int Native(){
        try{
            using(var input=Console.OpenStandardInput())using(var output=Console.OpenStandardOutput())using(var reader=new BinaryReader(input))using(var writer=new BinaryWriter(output)){
                int len=reader.ReadInt32();if(len<=0||len>1000000)return 2;byte[] data=reader.ReadBytes(len);if(data.Length!=len)return 2;
                object answer;try{answer=Dispatch(Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(data)));}catch(Exception e){answer=new{ok=false,message=e.Message};}
                byte[] bytes=Encoding.UTF8.GetBytes(Json().Serialize(answer));writer.Write(bytes.Length);writer.Write(bytes);writer.Flush();return 0;
            }
        }catch{return 3;}
    }
}
