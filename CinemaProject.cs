using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Collections.Generic;
internal static class CinemaProject {
    internal const string PortraitName="サムネイル画像更新（ショート・フル共通）", WideName="背景動画用画像更新（Cinema）";
    internal static void Run(string bat,string mp3,Action<string> log){RunScript(bat,new[]{mp3},log);}
    internal static void UpdateArtwork(string bat,int kind,string[] inputs,Action<string> log){
        if(kind!=1&&kind!=2)throw new ArgumentException("不明な画像更新工程");
        var args=new List<string>{kind==1?"--portrait":"--wide"};args.AddRange(inputs);RunScript(bat,args,log);
        if(kind==2)foreach(string image in inputs)if(PresetTargets.IsProjectImage(image))ImageLighting.Register(image,log);
    }
    internal static string ExtractRunner(){
        string script=Path.Combine(Path.GetTempPath(),"BATLauncher-cinema-"+Guid.NewGuid().ToString("N")+".py");
        try{using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("CinemaProject.py"))
            using(var target=new FileStream(script,FileMode.CreateNew)){if(source==null)throw new IOException("Cinema生成スクリプトがありません。");source.CopyTo(target);}
            return script;
        }catch{try{File.Delete(script);}catch{}throw;}
    }
    static void RunScript(string bat,IEnumerable<string> inputs,Action<string> log){
        string python;bool launcher=true;
        try{python=AudioNormalizer.FindTool("py");}catch{python=AudioNormalizer.FindTool("python");launcher=false;}
        string script=ExtractRunner();
        try{
            var args=new List<string>();if(launcher)args.Add("-3");args.AddRange(new[]{"-X","utf8","-u",script,bat});args.AddRange(inputs);
            log(AudioNormalizer.RunTool(python,args,CancellationToken.None).Trim());
        }finally{if(File.Exists(script))try{File.Delete(script);}catch{}}
    }
}
