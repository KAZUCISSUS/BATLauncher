using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;
internal static class BasInitial {
    internal const string PresetName="Beat Saber 初期設定・位置水平修正";
    internal static int Choose(IWin32Window owner){
        using(var d=new Form{Text="初期設定・位置水平修正",Width=470,Height=320,StartPosition=FormStartPosition.CenterParent,TopMost=true,BackColor=Color.FromArgb(21,26,35),ForeColor=Color.White,Font=new Font("Yu Gothic UI",11)}){
            var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
            panel.Controls.Add(new Label{Text="ステージ設定 / NJS=12（既存処理と同じ）",Width=420,Height=36});
            int choice=-1;
            string[] items={"変更しない","Billie","Imagine Dragons","Lady Gaga"};
            for(int i=0;i<items.Length;i++){int n=i;var b=new Button{Text=items[i],Width=410,Height=43,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};b.Click+=delegate{choice=n;d.DialogResult=DialogResult.OK;d.Close();};panel.Controls.Add(b);}
            d.Controls.Add(panel);d.ShowDialog(owner);return choice;
        }
    }
    internal static void Run(string path,int envChoice,Action<string> log){
        if(!Directory.Exists(path))throw new IOException("譜面フォルダを指定してください。");
        string script=Path.Combine(Path.GetTempPath(),"BATLauncher-BAS1-"+Guid.NewGuid().ToString("N")+".ps1");
        try{
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("BasInitial.ps1"))
            using(var target=new FileStream(script,FileMode.CreateNew)){if(source==null)throw new IOException("初期設定スクリプトがありません。");source.CopyTo(target);}
            var start=new ProcessStartInfo{FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe"),Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "+AudioNormalizer.Quote(script),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            start.EnvironmentVariables["TARGET_DIR"]=Path.GetFullPath(path);start.EnvironmentVariables["ENV_CHOICE"]=envChoice.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using(var p=new Process{StartInfo=start}){
                p.OutputDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};
                p.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e){if(e.Data!=null)log(e.Data);};
                p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();p.WaitForExit();
                if(p.ExitCode!=0)throw new IOException("初期設定・位置水平修正 エラー: "+p.ExitCode);
            }
        }finally{if(File.Exists(script))try{File.Delete(script);}catch{}}
    }
}
