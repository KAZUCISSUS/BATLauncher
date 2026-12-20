using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class BmaxEdgeSetup {
    const string Host="com.kazucissus.bmax";
    const string Id="gbmgkcnijgpgildmpbfmicgddnifaffn";
    static readonly string Root=Path.Combine((Environment.GetEnvironmentVariable("LOCALAPPDATA")??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),"BATLauncher","BMAX");
    static readonly string Install=Path.Combine(Root,"edge");
    static string Python { get { return Path.Combine(Root,"venv","Scripts","python.exe"); } }
    static string Escape(string s){return s.Replace("\\","\\\\").Replace("\"","\\\"");}
    static void Resource(string name,string target){
        using(Stream src=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
            if(src==null)throw new IOException("リソースなし: "+name);
            using(var dest=File.Create(target))src.CopyTo(dest);
        }
    }
    static void Pump(Stream source,Stream destination){
        var bytes=new byte[65536];int len;
        while((len=source.Read(bytes,0,bytes.Length))>0){destination.Write(bytes,0,len);destination.Flush();}
    }
    static int RunHost(){
        try{
            if(!File.Exists(Python))return 2;
            var p=new ProcessStartInfo(Python,"\""+Path.Combine(Install,"edge_host.py")+"\""){
                WorkingDirectory=Install,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            p.EnvironmentVariables["PYTHONUTF8"]="1";
            using(Process child=Process.Start(p)){
                // Native messaging is binary UTF-8 framed JSON, never use text readers.
                Stream input=Console.OpenStandardInput(),output=Console.OpenStandardOutput();
                var incoming=Task.Factory.StartNew(delegate {
                    try{Pump(input,child.StandardInput.BaseStream);}catch(IOException){}
                    finally{try{child.StandardInput.Close();}catch{}}
                },TaskCreationOptions.LongRunning);
                var outgoing=Task.Factory.StartNew(delegate {
                    try{Pump(child.StandardOutput.BaseStream,output);}catch(IOException){}
                },TaskCreationOptions.LongRunning);
                var errors=Task.Factory.StartNew(delegate {
                    try{Pump(child.StandardError.BaseStream,Console.OpenStandardError());}catch{}
                },TaskCreationOptions.LongRunning);
                child.WaitForExit();
                outgoing.Wait();errors.Wait();
                return child.ExitCode;
            }
        }catch{return 3;}
    }
    static void Setup(){
        if(!File.Exists(Path.Combine(Root,"config.json")))throw new IOException("既存BMAXのconfig.jsonがありません。以前のBMAX初期設定が必要です。");
        if(!File.Exists(Python))throw new IOException("既存BMAXのPython環境がありません。");
        Directory.CreateDirectory(Install);
        string extension=Path.Combine(Install,"extension");
        Directory.CreateDirectory(extension);
        // Same OS byte-range lock as the old worker prevents migration mid-job.
        using(var gate=new FileStream(Path.Combine(Root,"agent.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.ReadWrite)){
            if(gate.Length==0)gate.WriteByte(0);
            try{gate.Lock(0,1);}catch(IOException){throw new IOException("BMAXが動作中です。旧Agentを停止（更新時はBMAX拡張機能を無効化）して再実行してください。");}
            try{
                string exe=Path.Combine(Install,"BMAXEdgeHost.exe");
                string current=Assembly.GetExecutingAssembly().Location;
                if(!String.Equals(current,exe,StringComparison.OrdinalIgnoreCase))File.Copy(current,exe,true);
                Resource("agent.py",Path.Combine(Install,"agent.py"));
                Resource("edge_host.py",Path.Combine(Install,"edge_host.py"));
                Resource("version.txt",Path.Combine(Install,"version.txt"));
                Resource("manifest.json",Path.Combine(extension,"manifest.json"));
                Resource("worker.js",Path.Combine(extension,"worker.js"));
                string manifest=Path.Combine(Install,"native-host.json");
                File.WriteAllText(manifest,"{\"name\":\""+Host+"\",\"description\":\"BMAX private queue\",\"path\":\""+Escape(exe)+"\",\"type\":\"stdio\",\"allowed_origins\":[\"chrome-extension://"+Id+"/\"]}",new UTF8Encoding(false));
                using(var reg=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Edge\NativeMessagingHosts\"+Host))
                    reg.SetValue("",manifest,RegistryValueKind.String);
                File.WriteAllText(Path.Combine(Root,"edge-enabled"),"BMAX Edge");
                // Disable only the old BMAX-specific startup shortcut, preserving other startup entries.
                string oldLink=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"BATLauncher BMAX Agent.lnk");
                if(File.Exists(oldLink))File.Move(oldLink,oldLink+".disabled-"+DateTime.Now.ToString("yyyyMMddHHmmss"));
                Clipboard.SetText(extension);
                MessageBox.Show("Edgeで開発者モードを有効にし、［展開して読み込み］で以下のフォルダを選択してください。\n（パスはコピー済み）\n\n"+extension+"\n\n既存のBeatSage8画面は閉じず、旧StartAgent.batは使用しません。\n更新時は拡張機能を再読み込みしてください。","BMAX Edge 初回導入",MessageBoxButtons.OK,MessageBoxIcon.Information);
                try{Process.Start("msedge.exe","edge://extensions");}catch{}
            }finally{gate.Unlock(0,1);}
        }
    }
    [STAThread] static int Main(string[] args){
        if(args.Length>0){
            if(args[0]=="chrome-extension://"+Id+"/")return RunHost();
            return 4;
        }
        try{Setup();return 0;}
        catch(Exception e){MessageBox.Show(e.Message,"BMAX Edge セットアップ",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
