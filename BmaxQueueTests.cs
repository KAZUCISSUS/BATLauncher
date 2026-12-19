using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Diagnostics;
internal static class BmaxQueueTests {
    [STAThread] static int Main() {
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
            TestTargets(root);
            TestScheduling(root);
            TestManualFallback();
            return 0;
        } finally {Directory.Delete(root,true);}
    }
    static void Check(bool value,string name){if(!value)throw new Exception(name);}
    static void TestTargets(string root){
        string folder=Path.Combine(root,"map");
        Directory.CreateDirectory(folder);
        string wav=Path.Combine(root,"song.wav"),mp3=Path.Combine(root,"song.mp3"),mp4=Path.Combine(root,"video.mp4");
        File.WriteAllText(wav,"");File.WriteAllText(mp3,"");File.WriteAllText(mp4,"");
        Preset w=new Preset{Extensions=".wav"},m=new Preset{Extensions=".mp3"},v=new Preset{Extensions=".mp4,.mkv,.avi,.mov,.webm"},f=new Preset{Extensions="folder"},b=new Preset{Extensions=".mp3",Bmax=true};
        var presets=new[]{w,m,v,f,b};
        Check(PresetTargets.Visible(presets,new[]{folder}).SequenceEqual(new[]{f}),"Only map tools for folder");
        Check(PresetTargets.Visible(presets,new[]{mp3}).SequenceEqual(new[]{m,b}),"Only audio tools for MP3");
        Check(PresetTargets.Visible(presets,new[]{mp4}).SequenceEqual(new[]{v}),"Only video tools for MP4");
        Check(PresetTargets.Visible(presets,new[]{wav}).SequenceEqual(new[]{w}),"Only WAV tools");
        Check(PresetTargets.Visible(presets,new[]{mp3,mp4}).Length==0,"Mixed types have no common tool");
        Check(PresetTargets.Visible(presets,new string[0]).SequenceEqual(presets),"Empty list shows all for configuration");
        var multi=new Preset{Extensions="folder; .mp3"};
        Check(PresetTargets.Visible(new[]{multi},new[]{folder,mp3}).Length==1,"Custom mixed-type preset");
        Console.WriteLine("Context-sensitive processing buttons: PASS");
    }
    static void TestScheduling(string root){
        string bat=Path.Combine(root,"map.bat"),second=Path.Combine(root,"direction.bat"),third=Path.Combine(root,"video.bat");
        var p=new Preset{Bat=bat,Name="original"};
        var running=new List<LauncherJob>{new LauncherJob{Preset=p.Snapshot(),Inputs=new[]{Path.Combine(root,"map1")}}};
        var a=new LauncherJob{Preset=p.Snapshot(),Inputs=new[]{Path.Combine(root,"map2")}};
        p.Name="edited";
        Check(a.Preset.Name=="original","Queued settings snapshot");
        var b=new LauncherJob{Preset=new Preset{Bat=second},Inputs=new[]{Path.Combine(root,"map2","Info.dat")}};
        var c=new LauncherJob{Preset=new Preset{Bat=third},Inputs=new[]{Path.Combine(root,"movie.mp4")}};
        var waiting=new List<LauncherJob>{a,b,c};
        Check(JobScheduling.NextReady(waiting,running)==c,"Independent work bypasses waiting conflicts");
        waiting.Remove(c);running.Add(c);
        Check(JobScheduling.NextReady(waiting,running)==null,"Same BAT and overlapping parent/child wait");
        running.RemoveAt(0);
        Check(JobScheduling.NextReady(waiting,running)==a,"Same BAT resumes FIFO");
        waiting.Remove(a);running.Add(a);
        Check(JobScheduling.NextReady(waiting,running)==null,"Child waits for parent");
        running.Remove(a);
        Check(JobScheduling.NextReady(waiting,running)==b,"Child resumes after parent");
        b.Stop=true;
        Check(JobScheduling.NextReady(waiting,running)==null,"Canceled waiting job never launched");
        Console.WriteLine("Conflict queue, FIFO and cancellation: PASS");
    }
    static void TestManualFallback(){
        using(var process=Process.GetCurrentProcess())
        using(var panel=new ConsolePanel(process,"fixture")){
            var table=(TableLayoutPanel)panel.Controls[0];
            var choices=(FlowLayoutPanel)table.GetControlFromPosition(0,2);
            panel.ApplyScreen(new ConsoleBridge.Snapshot{Current="Unknown [7/9]:",Preview="Unknown [7/9]:",Signature="a"});
            Check(choices.Controls.Count==38,"Unknown prompt automatically displays manual keypad");
            Check(choices.Controls.Cast<Control>().All(c=>c.Enabled),"Connected manual keypad enabled");
            panel.ApplyScreen(new ConsoleBridge.Snapshot{Current="Select [1, 2, 3, or 0]:",Preview="Select [1, 2, 3, or 0]:",Signature="b"});
            Check(choices.Controls.Count==4,"Known prompt restores dedicated choices");
            panel.ApplyScreen(null);
            Check(choices.Controls.Count==38&&choices.Controls.Cast<Control>().All(c=>!c.Enabled),"Disconnected keypad disabled");
        }
        Console.WriteLine("Automatic manual keypad fallback and known menu restore: PASS");
    }
}
