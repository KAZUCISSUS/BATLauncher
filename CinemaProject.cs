using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Collections.Generic;
internal static class CinemaProject {
    internal static void Run(string bat,string mp3,Action<string> log){
        string python;bool launcher=true;
        try{python=AudioNormalizer.FindTool("py");}catch{python=AudioNormalizer.FindTool("python");launcher=false;}
        string script=Path.Combine(Path.GetTempPath(),"BATLauncher-cinema-"+Guid.NewGuid().ToString("N")+".py");
        try{
            using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("CinemaProject.py"))
            using(var target=new FileStream(script,FileMode.CreateNew)){if(source==null)throw new IOException("Cinema生成スクリプトがありません。");source.CopyTo(target);}
            var args=new List<string>();if(launcher)args.Add("-3");args.AddRange(new[]{"-X","utf8","-u",script,bat,mp3});
            log(AudioNormalizer.RunTool(python,args,CancellationToken.None).Trim());
        }finally{if(File.Exists(script))try{File.Delete(script);}catch{}}
    }
}
