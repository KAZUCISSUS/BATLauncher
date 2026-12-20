using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal sealed class ReleaseInfo {
    internal Version Version;
    internal string LauncherHash, AgentHash;
}

internal static class OnlineUpdate {
    internal const string CurrentVersion = "1.4.27";
    const string BaseUrl = "https://github.com/KAZUCISSUS/BATLauncher/releases/";
    internal static bool IsNewer(ReleaseInfo release) { return release.Version > new Version(CurrentVersion); }

    sealed class Client : WebClient {
        internal Client() {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            Headers[HttpRequestHeader.UserAgent] = "BATLauncher/" + CurrentVersion;
            Encoding = System.Text.Encoding.UTF8;
        }
        protected override WebRequest GetWebRequest(Uri address) {
            var request = base.GetWebRequest(address);
            request.Timeout = 20000;
            var http = request as HttpWebRequest;
            if(http != null) http.ReadWriteTimeout = 20000;
            return request;
        }
    }
    internal static ReleaseInfo Check() {
        string text;
        using(var client = new Client()) text = client.DownloadString(BaseUrl+"latest/download/update-manifest.txt");
        return ParseManifest(text);
    }
    internal static ReleaseInfo ParseManifest(string text) {
        var m=Regex.Match(text.Trim(), @"\Aversion=(\d+\.\d+\.\d+)\r?\nlauncher=([a-fA-F0-9]{64})\r?\nagent=([a-fA-F0-9]{64})\z");
        if(!m.Success) throw new InvalidDataException("更新情報の形式が不正です。");
        return new ReleaseInfo{Version=new Version(m.Groups[1].Value),LauncherHash=m.Groups[2].Value,AgentHash=m.Groups[3].Value};
    }
    static string Hash(string path) {
        using(var stream=File.OpenRead(path))
        using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    static void Verify(string path,string expected) {
        if(!Regex.IsMatch(expected,@"\A[a-fA-F0-9]{64}\z")||!String.Equals(Hash(path),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新ファイルのSHA-256が一致しません。");
    }
    internal static string Stage(ReleaseInfo release) {
        if(!IsNewer(release)) throw new InvalidOperationException("最新版ではありません。");
        string dir=Path.GetDirectoryName(Application.ExecutablePath);
        string path=Path.Combine(dir,".BATLauncher-update-"+Guid.NewGuid().ToString("N")+".exe");
        try {
            using(var client=new Client()) client.DownloadFile(BaseUrl+"download/v"+release.Version+"/BATLauncher.exe",path);
            Verify(path,release.LauncherHash);
            return path;
        } catch { TryDelete(path);throw; }
    }
    static string Q(string value) { return "\""+value+"\""; }
    internal static void StartHelper(string staged,string hash) {
        ReviewOtherInstances();
        string dir=Path.Combine(Path.GetTempPath(),"BATLauncher-update-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string helper=Path.Combine(dir,"BATLauncherUpdater.exe");
        File.Copy(Application.ExecutablePath,helper);
        var proc=Process.Start(new ProcessStartInfo {
            FileName=helper, UseShellExecute=false,
            Arguments="--apply-update "+Process.GetCurrentProcess().Id+" "+Q(Application.ExecutablePath)+" "+Q(staged)+" "+hash
        });
        if(proc==null) throw new IOException("更新プログラムを起動できません。");
        proc.Dispose();
    }
    static void ReviewOtherInstances() {
        int self=Process.GetCurrentProcess().Id;
        foreach(var p in Process.GetProcessesByName("BATLauncher")) {
            using(p) { if(p.Id!=self) throw new InvalidOperationException("別のBAT Launcherを閉じてから更新してください。"); }
        }
    }
    internal static void Apply(string[] args) {
        string target=null, staged=null, backup=null;
        bool replaced=false, restart=false, validStage=false;
        try {
            int pid;
            if(args.Length!=5||!Int32.TryParse(args[1],out pid)) throw new ArgumentException("更新引数が不正です。");
            target=Path.GetFullPath(args[2]);staged=Path.GetFullPath(args[3]);
            if(!String.Equals(Path.GetFileName(target),"BATLauncher.exe",StringComparison.OrdinalIgnoreCase)
                ||!String.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(staged),StringComparison.OrdinalIgnoreCase)
                ||!Regex.IsMatch(Path.GetFileName(staged),@"\A\.BATLauncher-update-[a-fA-F0-9]{32}\.exe\z"))
                throw new ArgumentException("更新先が不正です。");
            validStage=true;
            Verify(staged,args[4]);
            try { using(var parent=Process.GetProcessById(pid)) if(!parent.WaitForExit(30000)) throw new IOException("終了待機がタイムアウトしました。"); }
            catch(ArgumentException) { /* Already exited. */ }
            ReviewOtherInstances();
            restart=true;
            backup=target+".previous-"+DateTime.Now.ToString("yyyyMMddHHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            File.Replace(staged,target,backup,true);replaced=true;
            StartLauncher(target);
        } catch(Exception ex) {
            string msg=ex.Message;
            if(replaced) {
                try { File.Replace(backup,target,null,true);replaced=false; }
                catch(Exception rollback) { msg+="\n復元失敗: "+rollback.Message+"\nバックアップ: "+backup; }
            }
            MessageBox.Show("更新失敗: "+msg,"BAT Launcher",MessageBoxButtons.OK,MessageBoxIcon.Error);
            if(restart&&!replaced) try { StartLauncher(target); } catch {}
        } finally { if(validStage&&staged!=null)TryDelete(staged); }
    }
    static void StartLauncher(string path) {
        var p=Process.Start(new ProcessStartInfo{FileName=path,WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false});
        if(p==null) throw new IOException("BAT Launcherの再起動に失敗しました。");
        p.Dispose();
    }
    internal static void TryDelete(string path) { try { if(File.Exists(path)) File.Delete(path); } catch{} }
}
