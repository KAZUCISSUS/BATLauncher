using System;
using System.IO;
internal static class OnlineUpdateTests {
    static int Main() {
        string hash = new string('a',64);
        var current = new Version(OnlineUpdate.CurrentVersion);
        string newer = new Version(current.Major,current.Minor,current.Build+1).ToString();
        string manifest = "version="+newer+"\nlauncher="+hash+"\nagent="+hash+"\n";
        var release = OnlineUpdate.ParseManifest(manifest);
        if(!OnlineUpdate.IsNewer(release)||release.LauncherHash!=hash) return 1;
        if(OnlineUpdate.IsNewer(OnlineUpdate.ParseManifest(manifest.Replace(newer,OnlineUpdate.CurrentVersion))))return 2;
        try{OnlineUpdate.ParseManifest("version=1.4.1\nlauncher=invalid\nagent="+hash);return 3;}catch(InvalidDataException){}
        Console.WriteLine("Update manifest checks passed.");
        return 0;
    }
}
