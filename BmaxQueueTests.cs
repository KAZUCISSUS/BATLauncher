using System;
using System.IO;
using System.Linq;
internal static class BmaxQueueTests {
    static int Main() {
        string root=Path.Combine(Path.GetTempPath(),"bmax-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            string a=Path.Combine(root,"song-a.mp3"),b=Path.Combine(root,"song-b.mp3");
            File.WriteAllText(a,"first audio");File.WriteAllText(b,"second audio");
            string jobPath=Path.Combine(root,"queue");
            Directory.CreateDirectory(jobPath);
            var job=new LauncherJob{Inputs=new[]{a,b}};
            var items=BmaxClient.StageItems(job,jobPath);
            if(items.Count!=16||BmaxClient.PatternCount(1)!=8||BmaxClient.PatternCount(2)!=16)return 1;
            if(File.ReadAllText(Path.Combine(jobPath,"ready"))!="BATLauncher/2")return 2;
            if(items.Where((p,i)=>Path.GetFileName(p)!=(i+1).ToString("D6")).Any())return 3;
            if(items.Any(p=>Directory.GetFileSystemEntries(p).Length!=0))return 4;
            var sources=Path.Combine(jobPath,"sources");
            if(Directory.GetFiles(sources,"*.mp3",SearchOption.AllDirectories).Length!=2)return 5;
            if(File.ReadAllText(Path.Combine(sources,"000001","song-a.mp3"))!="first audio")return 6;
            if(File.ReadAllText(Path.Combine(sources,"000002","song-b.mp3"))!="second audio")return 7;
            Console.WriteLine("BMAX queue: one MP3 copy per song, eight attempts per song: PASS");
            return 0;
        } finally {Directory.Delete(root,true);}
    }
}
