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
        try{
            for(int i=0;;i++){
                try{if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);break;}
                catch(IOException){if(i>=4)throw;Thread.Sleep(50);}
            }
        }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
    }
    static Dictionary<string,object> Read(string path){return Json().Deserialize<Dictionary<string,object>>(File.ReadAllText(path,Encoding.UTF8));}
    static string Txt(Dictionary<string,object> d,string key){object v;return d.TryGetValue(key,out v)?Convert.ToString(v):"";}
    static void Resource(string name,string path){
        using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("SunoGenerate."+name)){
            if(src==null)throw new IOException("Suno生成リソースなし: "+name);
            using(var dst=File.Create(path))src.CopyTo(dst);
        }
    }
    static void InstallHome(){
        Directory.CreateDirectory(Root);
        Resource("runner.py",Path.Combine(Root,"runner.py"));
    }
    internal static string SharedQueue(string parent){
        parent=(parent??"").Trim().Trim('"');
        if(!parent.StartsWith(@"\\")||parent.Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries).Length<2)throw new IOException("BeatSage BMAXの既存共有キュー（UNC）が未設定です。");
        return Path.Combine(parent,"suno-generation");
    }
    static string ReadyQueue(string parent){
        string queue=SharedQueue(parent);
        if(!Directory.Exists(Path.GetDirectoryName(queue)))throw new IOException("BMAX共有キューにアクセスできません。既存のBeatSage接続を確認してください。");
        Directory.CreateDirectory(queue);return queue;
    }
    static string AgentQueue(){
        string path=Path.Combine(Path.GetDirectoryName(Root),"BMAX","config.json");
        if(!File.Exists(path))throw new IOException("BMAXの既存config.jsonがありません。BMAX上で導入してください。");
        return ReadyQueue(Txt(Read(path),"queue"));
    }
    internal static int SetupBmax(){
        try{
            AgentQueue();
            if(Accounts.Any(a=>File.Exists(Path.Combine(Root,"queue",a,"request.json"))))throw new IOException("BMAXの旧ローカルキューに未解決ジョブがあります。重複生成防止のため確認が必要です。");
            InstallAgent();
            string ext=Path.Combine(Root,"extension");Clipboard.SetText(ext);
            MessageBox.Show("BMAX共有キュー接続済み。Chromeの各プロファイルで以下を展開して読み込み、アカウント区分を選択してください。既存の拡張機能は同じフォルダから再読み込みしてください。\n\n"+ext+"\n\n拡張機能フォルダをコピー済み。Google認可はHOMEのみ。","Suno BMAX セットアップ");
            return 0;
        }catch(Exception ex){MessageBox.Show(ex.Message,"Suno BMAX セットアップ",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
    static void InstallAgent(){
        Directory.CreateDirectory(Root);
        string ext=Path.Combine(Root,"extension");Directory.CreateDirectory(ext);
        foreach(string file in new[]{"manifest.json","worker.js","popup.html","popup.js","page.js"})Resource(file,Path.Combine(ext,file));
        string exe=Path.Combine(Root,"BMAXSunoHost.exe");
        if(!String.Equals(Application.ExecutablePath,exe,StringComparison.OrdinalIgnoreCase))File.Copy(Application.ExecutablePath,exe,true);
        string manifest=Path.Combine(Root,"native-host.json");
        Write(manifest,new{name=Host,description="BATLauncher Suno private queue",path=exe,type="stdio",allowed_origins=new[]{Origin}});
        foreach(string key in new[]{@"Software\Google\Chrome\NativeMessagingHosts\"}){
            using(var reg=Registry.CurrentUser.CreateSubKey(key+Host))reg.SetValue("",manifest,RegistryValueKind.String);
        }
    }
    static ProcessStartInfo Start(string mode,string request=null,bool console=false){
        string python=WavMp3Converter.Python();var args=new List<string>();
        args.AddRange(new[]{"-X","utf8","-u",Path.Combine(Root,"runner.py"),mode,Root});if(request!=null)args.Add(request);
        return new ProcessStartInfo{FileName=python,Arguments=String.Join(" ",args.Select(AudioNormalizer.Quote)),UseShellExecute=false,CreateNoWindow=!console,RedirectStandardOutput=!console,RedirectStandardError=!console,StandardOutputEncoding=console?null:Encoding.UTF8,StandardErrorEncoding=console?null:Encoding.UTF8};
    }
    internal static void Configure(IWin32Window owner,string bmaxQueue){
        using(var d=new Form{Text="Suno生成 初回設定",Width=610,Height=650,StartPosition=FormStartPosition.CenterParent,Font=new Font("Yu Gothic UI",10),AutoScroll=true}){
            var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};d.Controls.Add(body);
            var prior=File.Exists(Config)?Read(Config):new Dictionary<string,object>();
            object h;var handles=prior.TryGetValue("handles",out h)?h as Dictionary<string,object>:null;
            Func<string,string,TextBox> field=(name,value)=>{body.Controls.Add(new Label{Text=name,AutoSize=true});var box=new TextBox{Width=530,Text=value};body.Controls.Add(box);return box;};
            var sheet=field("Google スプレッドシート URL またはID",Txt(prior,"sheet"));
            var client=field("Google OAuth デスクトップ クライアント JSON（PC内）",Txt(prior,"clientFile"));
            var browse=new Button{Text="JSONを選択",AutoSize=true};browse.Click+=(s,e)=>{using(var f=new System.Windows.Forms.OpenFileDialog{Filter="JSON|*.json"})if(f.ShowDialog(d)==DialogResult.OK)client.Text=f.FileName;};body.Controls.Add(browse);
            var boxes=Accounts.ToDictionary(a=>a,a=>field(a+"：Suno @アカウント名",handles==null?"":Txt(handles,a)));
            body.Controls.Add(new Label{Text="HOME：Google認可。BMAX：専用Chrome拡張を各プロファイルに読み込み、区分を選択。既存BeatSage共有キューを使用します。認証情報はHOME内のみ。生成前にSuno Createタブを開く。",AutoSize=true,MaximumSize=new Size(530,0)});
            Action save=()=>{InstallHome();Write(Config,new{sheet=sheet.Text.Trim(),clientFile=client.Text.Trim(),handles=boxes.ToDictionary(k=>k.Key,k=>k.Value.Text.Trim())});};
            var install=new Button{Text="保存・BMAX導入ファイルを共有",AutoSize=true};install.Click+=(s,e)=>{try{
                save();string queue=ReadyQueue(bmaxQueue);string setup=Path.Combine(queue,"SunoBMAXSetup.exe");
                File.Copy(Application.ExecutablePath,setup,true);Clipboard.SetText(setup);
                MessageBox.Show(d,"BMAX上で次のファイルを実行してください（パスをコピー済み）。\n\n"+setup+"\n\nGoogle認可はHOMEだけで行います。");
            }catch(Exception ex){MessageBox.Show(d,ex.Message);}};body.Controls.Add(install);
            var auth=new Button{Text="Google認可を開始",AutoSize=true};body.Controls.Add(auth);
            var authStatus=new Label{Text=File.Exists(Path.Combine(Root,"token.json"))?"トークン保存済み（接続は未確認）":"未認可",AutoSize=true,MaximumSize=new Size(530,0)};body.Controls.Add(authStatus);
            d.FormClosing+=(s,e)=>{if(!auth.Enabled){e.Cancel=true;authStatus.Text="Google認可処理中。ブラウザで認可またはキャンセルしてください。";}};
            auth.Click+=async(s,e)=>{
                try{
                    if(!File.Exists(client.Text.Trim())||String.IsNullOrWhiteSpace(sheet.Text))throw new IOException("スプレッドシートとOAuth JSONを指定してください。");
                    save();auth.Enabled=false;install.Enabled=false;authStatus.Text="Google認可中… ブラウザで操作してください。";
                    using(var proc=Process.Start(Start("--authorize"))){
                        var output=proc.StandardOutput.ReadToEndAsync();var errors=proc.StandardError.ReadToEndAsync();
                        await System.Threading.Tasks.Task.Run(()=>proc.WaitForExit());
                        string details=(await output).Trim();string err=(await errors).Trim();
                        if(d.IsDisposed)return;
                        if(proc.ExitCode!=0||!File.Exists(Path.Combine(Root,"token.json")))throw new IOException(String.IsNullOrWhiteSpace(details)?(String.IsNullOrWhiteSpace(err)?"トークン保存を確認できません。":err):details);
                        authStatus.Text=details;MessageBox.Show(d,details,"Google Sheets 認可");
                    }
                }catch(Exception ex){if(!d.IsDisposed){authStatus.Text=ex.Message;MessageBox.Show(d,ex.Message,"Google認可エラー",MessageBoxButtons.OK,MessageBoxIcon.Error);}}
                finally{if(!d.IsDisposed){auth.Enabled=true;install.Enabled=true;}}
            };
            var close=new Button{Text="保存して閉じる",AutoSize=true};close.Click+=(s,e)=>{try{save();d.DialogResult=DialogResult.OK;}catch(Exception ex){MessageBox.Show(d,ex.Message);}};body.Controls.Add(close);
            d.ShowDialog(owner);
        }
    }
    internal static Preset Choose(IWin32Window owner,Preset preset,string bmaxQueue){
        if(!File.Exists(Config)){MessageBox.Show(owner,"先に「設定」からChrome拡張の導入・アカウント登録をしてください。");return null;}
        using(var d=new Form{Text="Suno 楽曲生成（試験運用）",Width=550,Height=690,StartPosition=FormStartPosition.CenterParent,Font=new Font("Yu Gothic UI",10)}){
            var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};d.Controls.Add(body);
            var points=new Button{Text="残ポイント更新（未確認）",Width=460,Height=68,TextAlign=ContentAlignment.MiddleCenter};
            body.Controls.Add(points);
            var pointDetails=new Label{Text="確認のみ・曲生成なし",AutoSize=true,MaximumSize=new Size(460,0)};body.Controls.Add(pointDetails);
            using(var timer=new System.Windows.Forms.Timer{Interval=1000}){
            string probeId="",queue="";DateTime deadline=DateTime.MinValue;
            var expected=new HashSet<string>();
            Func<string,string> resultText=a=>{
                if(!expected.Contains(a))return "未設定";
                string path=Path.Combine(queue,a,"points-result.json");
                try{
                    if(File.Exists(path)){var r=Read(path);if(Txt(r,"id")==probeId){
                        if(Txt(r,"status")=="ok")return Txt(r,"credits")+" pt";
                        return "確認不可";
                    }}
                }catch(IOException){}catch(ArgumentException){}
                return DateTime.UtcNow<deadline?"確認中":"未接続";
            };
            Action display=()=>{
                var values=Accounts.ToDictionary(a=>a,resultText);
                points.Text="残ポイント更新\n"+String.Join("  ",Accounts.Take(3).Select(a=>a+" "+values[a]))+"\n"+String.Join("  ",Accounts.Skip(3).Select(a=>a+" "+values[a]));
                bool waiting=values.Values.Contains("確認中");points.Enabled=!waiting;
                if(!waiting){
                    timer.Stop();var errors=new List<string>();
                    foreach(string a in Accounts.Where(x=>values[x]=="確認不可")){
                        try{var r=Read(Path.Combine(queue,a,"points-result.json"));if(Txt(r,"id")==probeId)errors.Add(a+"："+Txt(r,"message"));}catch{}
                    }
                    pointDetails.Text=errors.Count==0?"確認のみ・曲生成なし / 未接続はBMAX共有キュー・Chrome拡張を確認":String.Join(" / ",errors);
                }
            };
            points.Click+=(s,e)=>{
                try{
                    var config=Read(Config);object v;var handles=config.TryGetValue("handles",out v)?v as Dictionary<string,object>:null;
                    queue=ReadyQueue(bmaxQueue);expected.Clear();probeId=Guid.NewGuid().ToString("N");deadline=DateTime.UtcNow.AddSeconds(65);
                    foreach(string a in Accounts){
                        if(handles==null||String.IsNullOrWhiteSpace(Txt(handles,a)))continue;
                        string dir=Path.Combine(queue,a);Directory.CreateDirectory(dir);Write(Path.Combine(dir,"points-request.json"),new{id=probeId,handle=Txt(handles,a).Trim().TrimStart('@')});expected.Add(a);
                    }
                    display();if(expected.Count>0){pointDetails.Text="各Chromeプロファイルに確認を要求中（最大65秒）";timer.Start();}
                }catch(Exception ex){points.Enabled=true;timer.Stop();pointDetails.Text=ex.Message;}
            };
            timer.Tick+=(s,e)=>display();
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
            var start=new Button{Text="生成開始（試験運用）",Width=250,Height=40};body.Controls.Add(start);
            Preset result=null;start.Click+=(s,e)=>{
                if(!File.Exists(Path.Combine(Root,"token.json"))){MessageBox.Show(d,"先に設定からGoogle認可を済ませてください。残ポイント確認だけなら不要です。");return;}
                try{ReadyQueue(bmaxQueue);}catch(Exception ex){MessageBox.Show(d,ex.Message);return;}
                var accounts=Accounts.Where(a=>boxes[a].Checked).ToArray();
                if(accounts.Length==0||accounts.Any(a=>!Regex.IsMatch(serials[a].Text,@"^[0-9]{4}$"))){MessageBox.Show(d,"アカウントと4桁連番を指定してください。");return;}
                int requested=count.SelectedIndex==1?1:5;
                if(MessageBox.Show(d,"対象："+String.Join("・",accounts)+" / "+requested+"パターンずつ（計"+(accounts.Length*requested*2)+"曲）\n最大 "+(accounts.Length*requested*10)+" pt を使用します。\n実際のSuno画面との接続は試験運用です。開始しますか？","生成確認",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                result=preset.Snapshot();result.SunoAccounts=String.Join(",",accounts);result.SunoCategory=(string)cat.SelectedItem;result.SunoCount=count.SelectedIndex==1?1:5;result.SunoEvent=eventFilter.Text.Trim();
                result.SunoSerials=Json().Serialize(accounts.ToDictionary(a=>a,a=>serials[a].Text));d.DialogResult=DialogResult.OK;
            };
            return d.ShowDialog(owner)==DialogResult.OK?result:null;
            }
        }
    }
    internal static int Run(Preset p,string bmaxQueue,Action<string> log,Func<bool> stop,Action<int,int> progress){
        if(!File.Exists(Config))throw new IOException("Suno生成の初回設定が必要です。");
        string queue=ReadyQueue(bmaxQueue);
        if(Accounts.Any(a=>File.Exists(Path.Combine(Root,"queue",a,"request.json"))))throw new IOException("旧ローカルキューに未解決ジョブがあります。重複生成防止のため確認が必要です。");
        Resource("runner.py",Path.Combine(Root,"runner.py"));
        string folder=Path.Combine(Root,"run-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string request=Path.Combine(folder,"request.json"),marker=Path.Combine(folder,"stop");
        Write(request,new{accounts=p.SunoAccounts.Split(','),category=p.SunoCategory,count=p.SunoCount,serials=Json().Deserialize<Dictionary<string,string>>(p.SunoSerials),@event=p.SunoEvent,stop=marker,queue=queue});
        using(var process=new Process{StartInfo=Start("--run",request)}){
            process.OutputDataReceived+=(s,e)=>{if(e.Data==null)return;var m=Regex.Match(e.Data,@"^\[S_PROGRESS\] (\d+) (\d+)$");if(m.Success)progress(Int32.Parse(m.Groups[1].Value),Int32.Parse(m.Groups[2].Value));else log(e.Data);};
            process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)log("[ERROR] "+e.Data);};
            process.Start();process.BeginOutputReadLine();process.BeginErrorReadLine();
            while(!process.WaitForExit(100))if(stop()&&!File.Exists(marker))File.WriteAllText(marker,"stop");
            process.WaitForExit();return process.ExitCode;
        }
    }
    static object Dispatch(Dictionary<string,object> msg){return DispatchAt(AgentQueue(),msg);}
    internal static object DispatchAt(string queue,Dictionary<string,object> msg){
        string account=Txt(msg,"account"),op=Txt(msg,"op");
        if(!Accounts.Contains(account))throw new IOException("invalid account");
        string dir=Path.Combine(queue,account);Directory.CreateDirectory(dir);
        using(var gate=new Mutex(false,"Local\\BATLauncher.Suno."+Array.IndexOf(Accounts,account))){
            bool acquired=false;
            try{
                try{acquired=gate.WaitOne(3000);}catch(AbandonedMutexException){acquired=true;}
                if(!acquired)throw new IOException("busy");
                string request=Path.Combine(dir,"request.json"),claim=Path.Combine(dir,"claim.json"),cancel=Path.Combine(dir,"cancel.json"),result=Path.Combine(dir,"result.json");
                // Point probes are independent of generation requests; never enqueue or click Create.
                string pointRequest=Path.Combine(dir,"points-request.json"),pointResult=Path.Combine(dir,"points-result.json");
                if(op=="probe"){
                    if(!File.Exists(pointRequest))return new{ok=true,probe=(object)null};
                    var probe=Read(pointRequest);string id=Txt(probe,"id");
                    if(File.Exists(pointResult)&&Txt(Read(pointResult),"id")==id)return new{ok=true,probe=(object)null};
                    string handle=Txt(probe,"handle");
                    if(!Regex.IsMatch(handle,@"^[\w.-]{1,80}$"))return new{ok=true,probe=(object)null};
                    return new{ok=true,probe=new{id=id,handle=handle}};
                }
                if(op=="points"){
                    string id=Txt(msg,"id");if(!File.Exists(pointRequest)||Txt(Read(pointRequest),"id")!=id)return new{ok=false,message="stale point request"};
                    int credits;string status=Txt(msg,"status");
                    if(status=="ok"&&Int32.TryParse(Txt(msg,"credits"),out credits)&&credits>=0)
                        Write(pointResult,new{id=id,status="ok",credits=credits});
                    else Write(pointResult,new{id=id,status="error",message=Txt(msg,"message")});
                    return new{ok=true};
                }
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
