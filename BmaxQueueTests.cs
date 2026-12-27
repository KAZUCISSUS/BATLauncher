using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Diagnostics;
internal static class BmaxQueueTests {
    [STAThread] static int Main() {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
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
            TestSunoSharedQueue(root);
            TestMapAppearance(root);
            TestMapColorPalettes();
            TestBasInitial(root);
            TestBasInitialParity(root);
            TestBasExpert(root);
            TestVrKeyboard(root);
            TestCompactWindow(root);
            TestOperationProgress();
            TestJobCards();
            TestImageLighting(root);
            TestLocalBatLease(root);
            TestNativeWavMigration(root);
            TestLauncherSkin();
            TestEraSkinFiles(root);
            TestRemoteControl(root);
            TestTargets(root);
            TestScheduling(root);
            TestManualFallback();
            TestExplorer(root);
            TestFilterProfiles(root);
            Console.WriteLine("Testing folder name filters...");
            TestFolderNameFilters(root);
            TestRenameHistory(root);
            TestDownloadIds(root);
            TestScriptWorkingDirectory(root);
            TestMp3Status(root);
            TestAudio(root);
            TestJunction(root);
            return 0;
        } catch(Exception ex){Console.Error.WriteLine(ex);return 1;} finally {Directory.Delete(root,true);}
    }


    static void TestSunoSharedQueue(string root){
        Check(SunoGenerate.SharedQueue(@"\\host\share\queue")==@"\\host\share\queue\suno-generation","Suno queue derives from BeatSage UNC");
        bool rejected=false;try{SunoGenerate.SharedQueue(@"C:\local");}catch(IOException){rejected=true;}Check(rejected,"Suno does not fall back to local queue");
        string queue=Path.Combine(root,"suno-shared"),folder=Path.Combine(queue,"春");Directory.CreateDirectory(folder);
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        Func<string,Dictionary<string,object>,Dictionary<string,object>> call=(op,fields)=>{
            fields["op"]=op;fields["account"]="春";
            return json.Deserialize<Dictionary<string,object>>(json.Serialize(SunoGenerate.DispatchAt(queue,fields)));
        };
        File.WriteAllText(Path.Combine(folder,"points-request.json"),json.Serialize(new{id="probe",handle="fixture"}));
        var data=call("probe",new Dictionary<string,object>());
        var probe=(Dictionary<string,object>)data["probe"];
        Check((string)probe["handle"]=="fixture"&&(string)probe["id"]=="probe","BMAX probe reads HOME handle without local OAuth config");
        Check(!(bool)call("points",new Dictionary<string,object>{{"id","old"},{"status","ok"},{"credits",50}})["ok"],"Stale points rejected");
        Check((bool)call("points",new Dictionary<string,object>{{"id","probe"},{"status","ok"},{"credits",50}})["ok"],"Points return to shared queue");
        Check(data.ContainsKey("probe")&&File.Exists(Path.Combine(folder,"points-result.json"))&&!File.Exists(Path.Combine(folder,"request.json")),"Read-only probe does not generate");
        Check(call("probe",new Dictionary<string,object>())["probe"]==null,"Same request not repeated");
        Check(call("poll",new Dictionary<string,object>())["job"]==null&&File.Exists(Path.Combine(folder,"heartbeat.json")),"Read-only heartbeat");
        Console.WriteLine("Suno shared queue / points: PASS");
    }

    static void TestBasInitial(string root){
        string folder=Path.Combine(root,"bas-initial");Directory.CreateDirectory(folder);
        string info=Path.Combine(folder,"Info.dat"),expert=Path.Combine(folder,"Expert.dat");
        File.WriteAllText(info,"{\"_version\":\"2.0.0\",\"_beatsPerMinute\":120,\"_environmentName\":\"OriginsEnvironment\",\"_difficultyBeatmapSets\":[{\"_beatmapCharacteristicName\":\"Standard\",\"_difficultyBeatmaps\":[{\"_difficulty\":\"Expert\",\"_beatmapFilename\":\"Expert.dat\",\"_noteJumpMovementSpeed\":18}]}]}");
        File.WriteAllText(expert,"{\"_version\":\"2.0.0\",\"_notes\":[],\"_events\":[],\"_obstacles\":[]}");
        BasInitial.Run(folder,1,Console.WriteLine);
        var m=MapAppearance.Open(expert);
        Check(m!=null&&m.Njs==12&&m.Stage=="BillieEnvironment","Embedded BAS1 run: NJS/env");
        Check(Directory.GetFiles(folder,"Info.dat.backup-*").Length==1,"BAS1 saved backup");
        Console.WriteLine("BAS1 native C# execution: PASS");
    }

    static Dictionary<string,object> TestNote(double t,int type,int lane,int layer,int dir){
        return new Dictionary<string,object>{{"_time",t},{"_type",type},{"_lineIndex",lane},{"_lineLayer",layer},{"_cutDirection",dir}};
    }
    static string Canonical(object v){
        var d=v as Dictionary<string,object>;if(d!=null)return "{"+String.Join(",",d.Keys.OrderBy(x=>x,StringComparer.Ordinal).Select(k=>BasInitial.Json().Serialize(k)+":"+Canonical(d[k])))+"}";
        var a=v as object[];if(a!=null)return "["+String.Join(",",a.Select(Canonical))+"]";
        if(v==null||v is string||v is bool)return BasInitial.Json().Serialize(v);
        return Convert.ToDecimal(v,System.Globalization.CultureInfo.InvariantCulture).ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
    }
    static void TestBasInitialParity(string root){
        var parent=Path.Combine(root,"bas-native-eight");var legacy=Path.Combine(root,"bas-reference-eight");Directory.CreateDirectory(parent);Directory.CreateDirectory(legacy);
        var notes=new List<object>();
        for(int i=0;i<160;i++){
            double t=i*.5;notes.Add(TestNote(t,i%2,i%4,i%3,i%9));
            if(i%11==0)notes.Add(TestNote(t,1-i%2,(i+1)%4,0,1));
            if(i%17==0)notes.Add(TestNote(t+.125,i%2,i%2==0?0:3,0,5));
            if(i%23==0)notes.Add(TestNote(t, i%2,(i+2)%4,1,4));
        }
        string map=BasInitial.Json().Serialize(new Dictionary<string,object>{{"_version","2.0.0"},{"_notes",notes.ToArray()},{"_obstacles",new object[0]},{"_events",new[]{new Dictionary<string,object>{{"_time",0},{"_type",0},{"_value",1}}}},{"_customData",new Dictionary<string,object>{{"_bookmarks",new[]{new Dictionary<string,object>{{"_time",1},{"_name","keep"}}}},{"test","保存"}}}});
        string info="{\"_version\":\"2.0.0\",\"_beatsPerMinute\":120,\"_environmentName\":\"OriginsEnvironment\",\"_difficultyBeatmapSets\":[{\"_beatmapCharacteristicName\":\"Standard\",\"_difficultyBeatmaps\":[{\"_difficulty\":\"Expert\",\"_beatmapFilename\":\"Expert.dat\",\"_noteJumpMovementSpeed\":18},{\"_difficulty\":\"Normal\",\"_beatmapFilename\":\"Normal.dat\",\"_noteJumpMovementSpeed\":16}]}]}";
        for(int i=0;i<8;i++)foreach(var p in new[]{parent,legacy}){string dir=Path.Combine(p,"map "+i);Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"Info.dat"),info);File.WriteAllText(Path.Combine(dir,"Expert.dat"),map);File.WriteAllText(Path.Combine(dir,"Normal.dat"),map);}
        var watch=Stopwatch.StartNew();BasInitial.RunLegacy(legacy,2,delegate{});double old=watch.Elapsed.TotalMilliseconds;
        watch.Restart();int count=BasInitial.RunBatch(new[]{parent,Path.Combine(parent,"map 0")},2,delegate{},()=>false,null);double fast=watch.Elapsed.TotalMilliseconds;
        Check(count==8,"C# BAS1 de-duplicates parent + selected folder");
        for(int i=0;i<8;i++){
            string a=Path.Combine(parent,"map "+i),b=Path.Combine(legacy,"map "+i);
            foreach(string file in new[]{"Info.dat","Expert.dat"}){string actual=Canonical(BasInitial.Json().DeserializeObject(File.ReadAllText(Path.Combine(a,file)))),expected=Canonical(BasInitial.Json().DeserializeObject(File.ReadAllText(Path.Combine(b,file))));if(actual!=expected){int k=0;while(k<actual.Length&&k<expected.Length&&actual[k]==expected[k])k++;Console.WriteLine("Mismatch "+file+" at "+k+": actual="+actual.Substring(Math.Max(0,k-50),Math.Min(150,actual.Length-Math.Max(0,k-50)))+" expected="+expected.Substring(Math.Max(0,k-50),Math.Min(150,expected.Length-Math.Max(0,k-50))));}Check(actual==expected,"BAS1 full semantic parity "+file);}
            Check(File.ReadAllText(Path.Combine(a,"Normal.dat"))==map,"Normal backup unmodified");
        }
        Console.WriteLine("BAS1 PARITY 8 maps PASS: legacy="+old.ToString("F0")+" ms C#="+fast.ToString("F0")+" ms");
    }
    static void TestBasExpert(string root){
        string home=Path.Combine(root,"bas-ai");Directory.CreateDirectory(home);
        string model=Path.Combine(home,BasExpert.ModelName),modelText="{\"version\":1,\"approvedPairs\":3,\"kept\":1,\"dropped\":1,\"pairs\":{},\"features\":{}}";
        File.WriteAllText(model,modelText);
        string folder=Path.Combine(root,"bas-expert-fixture");Directory.CreateDirectory(folder);
        string info="{\"_version\":\"2.0.0\",\"_songName\":\"Test\",\"_songSubName\":\"\",\"_songAuthorName\":\"Artist\",\"_levelAuthorName\":\"Mapper\",\"_beatsPerMinute\":120,\"_songFilename\":\"song.ogg\",\"_environmentName\":\"OriginsEnvironment\",\"_difficultyBeatmapSets\":[{\"_beatmapCharacteristicName\":\"Standard\",\"_difficultyBeatmaps\":[{\"_difficulty\":\"ExpertPlus\",\"_difficultyRank\":9,\"_beatmapFilename\":\"ExpertPlus.dat\",\"_noteJumpMovementSpeed\":12,\"_noteJumpStartBeatOffset\":0}]}]}";
        File.WriteAllText(Path.Combine(folder,"Info.dat"),info);
        var notes=Enumerable.Range(0,32).Select(i=>(object)TestNote(i*.5,i%2,i%2==0?1:2,0,(i/2)%2)).ToArray();
        string data=BasInitial.Json().Serialize(new Dictionary<string,object>{{"_version","2.0.0"},{"_notes",notes},{"_events",new object[0]},{"_obstacles",new object[0]},{"_customData",new Dictionary<string,object>()}});
        File.WriteAllText(Path.Combine(folder,"ExpertPlus.dat"),data);
        string source=Path.Combine(home,"fixture.bat");
        File.WriteAllText(source,@"# === BAS_DIRECTION_PS_BEGIN ===
function Select-BASGlobalAction {
    if ($env:BAS_INTERNAL_STABILIZE -eq '1') { $global:backupAction='Keep'; return }
    if ($env:BAS_MODE -eq 'RESTORE_FROM_BACKUPS') { $global:backupAction='Restore'; return }
    throw 'Interactive prompt must be bypassed'
}
Select-BASGlobalAction
if ($env:BAS_THIN_MODE -eq 'AI') {
    $model=Get-Content -LiteralPath (Join-Path $env:BAS_HOME 'BAS_LearnedModel_v1.json') -Raw | ConvertFrom-Json
    if ($model.approvedPairs -ne 3) { exit 31 }
    Write-Host 'FIXTURE AI read'
}
if ($global:backupAction -eq 'Score') { exit 20 }
if ($env:BAS_STABLE_PASS -eq '1') { Add-Type -TypeDefinition 'public class BASFixtureType {}'; exit 12 }
if ($null -eq ('BASFixtureType' -as [type])) { throw 'restarted process' }
if ($env:BAS_STABLE_PASS -eq '2') { exit 10 }
Write-Host 'FIXTURE stable'
exit 0
# === BAS_DIRECTION_PS_END ===
# === BAS_LIGHTING_PS_BEGIN ===
Write-Host 'FIXTURE lighting'
exit 0
# === BAS_LIGHTING_PS_END ===
",new System.Text.UTF8Encoding(true));
        var p=new Preset{NativeExpert=true,Bat=source,ExpertHome=home,ExpertMode="MIN",ExpertAction="Keep",ExpertTheme="SKIP"};
        var output=new List<string>();Action<string> log=x=>{lock(output){output.Add(x);Console.WriteLine(x);}};
        int rc=BasExpert.Run(p,new[]{folder},log,()=>false);
        Check(rc==0,"BAS2 FullStable runner returned "+rc);
        Check(output.Any(x=>x.Contains("FullStable Pass 3"))&&output.Contains("FIXTURE stable"),"BAS2 reused host for additional pass");
        p.ExpertMode="AI";p.ExpertAction="Score";rc=BasExpert.Run(p,new[]{folder},log,()=>false);
        Check(rc==0&&output.Contains("FIXTURE AI read"),"BAS2 existing AI model accepted for score mode "+rc);
        Check(File.ReadAllText(model)==modelText,"Existing AI model preserved");
        p.ExpertAction="LightingOnly";p.ExpertTheme="RESTORE";rc=BasExpert.Run(p,new[]{folder},log,()=>false);
        Check(rc==0&&output.Contains("FIXTURE lighting"),"BAS2 lighting restore path");
        Console.WriteLine("BAS2 same-process FullStable / existing AI model / lighting restoration: PASS");
    }
    static void TestMapColorPalettes(){
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        Settings settings;
        using(var reader=new StringReader("<Settings><MapColorPresets><MapColorPreset><Name>Pair</Name><Left>#123456</Left><Right>#654321</Right></MapColorPreset></MapColorPresets></Settings>"))settings=(Settings)serializer.Deserialize(reader);
        Check(MapPaletteCatalog.Initialize(settings),"Migrate old settings");
        Check(settings.MapColorPalettes.Select(x=>x.Name).SequenceEqual(new[]{"基本","Arcaea","BABYMONSTER","Cytus"}),"Four screenshot palette groups");
        Check(settings.MapColorPalettes.Select(x=>x.Colors.Count).SequenceEqual(new[]{24,12,7,5}),"All sampled swatches preserved");
        Check(settings.MapColorPalettes[1].Colors[5]=="#000000","Black preset is selectable");
        Check(settings.MapColorPresets.Single().Left=="#123456"&&settings.MapColorPresets.Single().Right=="#654321","Pair presets retained");
        var custom=MapPaletteCatalog.AddGroup(settings,"赤系");
        Check(MapPaletteCatalog.AddColor(custom,"a1b2c3")&&custom.Colors.Single()=="#A1B2C3","Add canonical hex");
        Check(!MapPaletteCatalog.AddColor(custom,"#a1b2c3"),"Duplicate color not added");
        bool invalid=false;try{MapPaletteCatalog.AddColor(custom,"invalid");}catch(ArgumentException){invalid=true;}
        Check(invalid&&custom.Colors.Count==1,"Invalid hex rejected");
        MapPaletteCatalog.AddColor(custom,"#112233");MapPaletteCatalog.RemoveColor(custom,0);
        MapPaletteCatalog.RenameGroup(settings,custom,"My colors");
        Check(settings.MapPaletteSelected=="My colors"&&custom.Colors.Single()=="#112233","Rename and independent deletion");
        string xml;using(var w=new StringWriter()){serializer.Serialize(w,settings);xml=w.ToString();}
        using(var r=new StringReader(xml))settings=(Settings)serializer.Deserialize(r);
        Check(!MapPaletteCatalog.Initialize(settings)&&settings.MapPaletteSelected=="My colors"&&settings.MapColorPalettes.Last().Colors.Single()=="#112233","Palette settings survive restart");
        using(var picker=new MapColorPickerDialog(settings,delegate{},"#654321","Palette test")){
            picker.Show();Application.DoEvents();
            var combo=Descendants(picker).OfType<ComboBox>().Single(x=>x.Name=="PaletteGroups");
            Check(combo.SelectedItem.ToString()=="My colors","Restore selected group");
            combo.SelectedItem=settings.MapColorPalettes[1];Application.DoEvents();
            var tile=Descendants(picker).OfType<Button>().First(x=>x.Name=="PaletteColor0");
            tile.PerformClick();Application.DoEvents();
            Check(picker.SelectedColor=="#FA6A8A"&&settings.MapPaletteSelected=="Arcaea","Choose individual color from changed group");
        }
        foreach(var p in settings.MapColorPalettes.ToArray())MapPaletteCatalog.RemoveGroup(settings,p);
        using(var w=new StringWriter()){serializer.Serialize(w,settings);xml=w.ToString();}
        using(var r=new StringReader(xml))settings=(Settings)serializer.Deserialize(r);
        Check(!MapPaletteCatalog.Initialize(settings)&&settings.MapColorPalettes.Count==0,"Deleted groups are not restored on restart");
        Console.WriteLine("Single color presets: migration, screenshot groups, persistence, picker selection: PASS");
    }

    static void TestMapAppearance(string root){
        string folder=Path.Combine(root,"map-appearance");Directory.CreateDirectory(folder);
        string expert=Path.Combine(folder,"Standard_Expert_chromapper.dat"),plus=Path.Combine(folder,"ExpertPlus.dat"),info=Path.Combine(folder,"Info.dat");
        File.WriteAllText(expert,"expert content");File.WriteAllText(plus,"plus content");
        File.WriteAllText(info,"{\"_version\":\"2.0.0\",\"_environmentName\":\"OriginsEnvironment\",\"_difficultyBeatmapSets\":[{\"_beatmapCharacteristicName\":\"Standard\",\"_difficultyBeatmaps\":[{\"_difficulty\":\"Expert\",\"_beatmapFilename\":\"Standard_Expert_chromapper.dat\",\"_noteJumpMovementSpeed\":12,\"_customData\":{\"_warnings\":[\"keep\"]}},{\"_difficulty\":\"ExpertPlus\",\"_beatmapFilename\":\"ExpertPlus.dat\",\"_noteJumpMovementSpeed\":18}]}]}");
        string original=File.ReadAllText(info);
        var m=MapAppearance.Open(expert);Check(m!=null&&m.Stage=="OriginsEnvironment"&&m.Njs==12,"Expert by metadata");
        Check(MapAppearance.TryOpen(plus)==null&&MapAppearance.TryOpen(info)==null,"Only Expert file");
        Check(MapAppearance.OpenFolder(folder).Length==0,"Incomplete folder without song.ogg");
        string song=Path.Combine(folder,"song.ogg");File.WriteAllText(song,"audio fixture");
        Check(MapAppearance.ForExplorer(root,new[]{folder}).Single().MapPath==expert,"Selected map folder resolves Expert");
        Check(MapAppearance.ForExplorer(folder,new string[0]).Single().MapPath==expert,"Opened map folder without selection resolves Expert");
        Check(MapAppearance.ForExplorer(folder,new[]{plus}).Single().MapPath==expert,"Selecting ExpertPlus still targets only Expert");
        Check(!MapAppearance.CanEditInExplorer(root,new string[0])&&MapAppearance.ForExplorer(root,new[]{folder,root}).Single().MapPath==expert,"Unrelated folder hidden, valid multi selection retained");
        File.Move(expert,expert+".missing");Check(!MapAppearance.CanEditInExplorer(root,new[]{folder}),"Missing registered Expert is hidden");File.Move(expert+".missing",expert);
        m=MapAppearance.ForExplorer(root,new[]{folder}).Single();
        m.Apply("#FF0000","#00FF00","BillieEnvironment",15.5m);
        var after=MapAppearance.Open(expert);
        Check(after.Stage=="BillieEnvironment"&&after.Njs==15.5m&&after.Saber(true)=="#FF0000"&&after.Saber(false)=="#00FF00","Expert appearance round trip");
        var json=new System.Web.Script.Serialization.JavaScriptSerializer();
        var data=(Dictionary<string,object>)json.DeserializeObject(File.ReadAllText(info));
        var set=(Dictionary<string,object>)((object[])data["_difficultyBeatmapSets"])[0];
        var rows=(object[])set["_difficultyBeatmaps"];var other=(Dictionary<string,object>)rows[1];
        Check(Convert.ToInt32(other["_noteJumpMovementSpeed"])==18&&((object[])data["_environmentNames"])[Convert.ToInt32(other["_environmentNameIdx"])].Equals("OriginsEnvironment"),"ExpertPlus unchanged");
        Check(File.ReadAllText(song)=="audio fixture"&&File.ReadAllText(expert)=="expert content"&&File.ReadAllText(plus)=="plus content"&&File.ReadAllText(Directory.GetFiles(folder,"Info.dat.backup-*").Single())==original,"Map bytes preserved and backup");
        File.AppendAllText(info," ");bool rejected=false;try{after.Apply(null,null,null,14);}catch(IOException){rejected=true;}Check(rejected,"Concurrent edit protected");
        // Distinct Expert characteristics are explicit choices; no duplicate or
        // ExpertPlus reference is ever silently updated by the folder shortcut.
        string one=Path.Combine(folder,"OneSaber_Expert.dat");File.WriteAllText(one,"other expert");
        var sets=(object[])data["_difficultyBeatmapSets"];
        var second=new Dictionary<string,object>{{"_beatmapCharacteristicName","OneSaber"},{"_difficultyBeatmaps",new object[]{new Dictionary<string,object>{{"_difficulty","Expert"},{"_beatmapFilename","OneSaber_Expert.dat"}}}}};
        data["_difficultyBeatmapSets"]=sets.Concat(new object[]{second}).ToArray();File.WriteAllText(info,json.Serialize(data));
        var maps=MapAppearance.ForExplorer(folder,new string[0]);
        Check(maps.Length==2&&maps[0].CharacteristicName=="Standard"&&maps[1].MapPath==one,"Multiple Expert characteristics explicitly distinguished");
        Check(MapAppearance.ForExplorer(folder,new[]{one}).Single().MapPath==one,"Exact Expert file disambiguates");
        var otherInfo=Path.Combine(root,"incomplete-map");Directory.CreateDirectory(otherInfo);File.WriteAllText(Path.Combine(otherInfo,"Info.dat"),original);File.WriteAllText(Path.Combine(otherInfo,"song.ogg"),"fixture");File.WriteAllText(Path.Combine(otherInfo,"unregistered.dat"),"fixture");
        Check(!MapAppearance.CanEditInExplorer(root,new[]{otherInfo}),"Arbitrary DAT is not sufficient");
        // Batch from two folder selections, including an incomplete folder.
        string secondFolder=Path.Combine(root,"map-appearance-batch");Directory.CreateDirectory(secondFolder);
        string secondInfo=Path.Combine(secondFolder,"Info.dat"),secondExpert=Path.Combine(secondFolder,Path.GetFileName(expert));
        File.WriteAllText(secondInfo,original);File.WriteAllText(secondExpert,"second expert");File.WriteAllText(Path.Combine(secondFolder,"ExpertPlus.dat"),"second plus");File.WriteAllText(Path.Combine(secondFolder,"song.ogg"),"second audio");
        var options=MapAppearance.ForExplorer(root,new[]{folder,secondFolder,otherInfo});
        Check(options.Select(x=>x.InfoPath).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2,"Two eligible folder groups, incomplete excluded");
        var batch=options.GroupBy(x=>x.InfoPath,StringComparer.OrdinalIgnoreCase).Select(g=>g.First(x=>x.CharacteristicName=="Standard")).ToArray();
        string firstBefore=File.ReadAllText(info),secondBefore=File.ReadAllText(secondInfo);
        bool invalid=false;try{MapAppearance.ApplyBatch(batch,"not-color","#FFFFFF",null,null);}catch(ArgumentException){invalid=true;}
        Check(invalid&&File.ReadAllText(info)==firstBefore&&File.ReadAllText(secondInfo)==secondBefore,"Batch validates input before any write");
        File.AppendAllText(secondInfo," ");bool stale=false;try{MapAppearance.ApplyBatch(batch,null,null,null,14);}catch(IOException){stale=true;}
        Check(stale&&File.ReadAllText(info)==firstBefore,"Batch stale preflight prevents partial change");File.WriteAllText(secondInfo,secondBefore);
        Check(MapAppearance.ApplyBatch(batch,"#119933","#CC5522","QueenEnvironment",16m).Length==0,"Batch succeeds");
        foreach(string path in new[]{expert,secondExpert}){
            var edited=MapAppearance.Open(path);
            Check(edited.Stage=="QueenEnvironment"&&edited.Njs==16&&edited.Saber(true)=="#119933"&&edited.Saber(false)=="#CC5522","Batch target changed");
            string folderInfo=Path.Combine(Path.GetDirectoryName(path),"Info.dat");
            var doc=(Dictionary<string,object>)json.DeserializeObject(File.ReadAllText(folderInfo));
            var standard=(Dictionary<string,object>)((object[])doc["_difficultyBeatmapSets"])[0];
            var unchanged=(Dictionary<string,object>)((object[])standard["_difficultyBeatmaps"])[1];
            Check(Convert.ToInt32(unchanged["_noteJumpMovementSpeed"])==18&&((object[])doc["_environmentNames"])[Convert.ToInt32(unchanged["_environmentNameIdx"])].Equals("OriginsEnvironment")&&!unchanged.ContainsKey("_customData"),"Batch ExpertPlus unchanged");
        }
        Check(MapAppearance.Open(one).Njs==12&&MapAppearance.Open(one).Saber(true)=="","Unselected Expert characteristic unchanged");
        Check(File.ReadAllText(secondExpert)=="second expert"&&File.ReadAllText(Path.Combine(secondFolder,"song.ogg"))=="second audio"&&File.ReadAllText(Path.Combine(secondFolder,"ExpertPlus.dat"))=="second plus"&&Directory.GetFiles(secondFolder,"Info.dat.backup-*").Length==1,"Batch leaves map and audio files intact and creates backup");
        Console.WriteLine("Expert appearance folder batch, metadata, scope, backup: PASS");
    }
    static void TestVrKeyboard(string root){
        Check(VrPanel.HotkeyColor(System.Drawing.Color.SteelBlue,System.Drawing.Color.DimGray)!=System.Drawing.Color.DimGray,"Dedicated shortcut color");
        var m=new VrModifiers();m.Click(0,false);m.Click(1,false);m.Click(1,true);m.Consume();
        Check(m.State[0]==0&&m.State[1]==2,"VR keyboard one-shot and fixed modifiers");
        m.Click(1,false);Check(m.State[1]==0,"VR keyboard locked modifier release");
        m.Click(2,true);m.Clear();Check(m.State.All(x=>x==0),"VR keyboard clear");
        int expected=IntPtr.Size==8?40:28;
        Check(System.Runtime.InteropServices.Marshal.SizeOf(typeof(VrInput.Input))==expected,"VR native INPUT structure size");
        var events=VrInput.TextEvents("A_日");Check(events.Length==6&&events[0].data.key.scan==65&&events[1].data.key.flags==6&&events[4].data.key.scan=='日',"VR Unicode text events");
        // Scan-code sequence is tested without injecting global shortcuts into CI.
        var combo=new VrModifiers();combo.State[0]=combo.State[1]=combo.State[2]=1;
        var chord=VrInput.ChordEvents(65,0x1E,combo,0,0);
        Check(chord.Select(e=>(int)e.data.key.scan).SequenceEqual(new[]{0x2A,0x1D,0x38,0x1E,0x1E,0x38,0x1D,0x2A}),"Physical Shift/Ctrl/Alt chord order");
        Check(chord.Take(4).All(e=>e.data.key.vk==0&&e.data.key.flags==8)&&chord.Skip(4).All(e=>e.data.key.flags==10),"Physical make and break flags");
        foreach(int i in Enumerable.Range(0,4)){
            var modifier=new VrModifiers();modifier.State[i]=1;
            var keys=VrInput.ChordEvents(67,0x2E,modifier,0,0);
            Check(keys.Length==4&&keys[0].data.key.scan==new[]{0x2A,0x1D,0x38,0x5B}[i]&&keys[3].data.key.scan==keys[0].data.key.scan,"Single modifier chord "+i);
            Check(VrInput.ChordEvents(67,0x2E,modifier,0,1<<i).Length==2,"Already-held modifier not released "+i);
        }
        Check(VrInput.ChordEvents(13,0x1C,new VrModifiers(),0,0,true)[0].data.key.flags==9,"Numpad Enter extended");
        Check(VrInput.PhysicalEvent(37,0xE04B,false).data.key.flags==9,"Navigation extended");
        Check(VrInput.PhysicalEvent(0x1C,0x79,false).data.key.vk==0x1C,"IME preserves virtual key");
        Check(VrInput.PhysicalEvent(19,0xE11D,false).data.key.vk==19,"Pause preserves virtual key");
        string path=Path.Combine(root,"vr","keyboard.xml");var settings=VrKeyboardSettings.Defaults();settings.Gap=444;settings.Mirror=true;settings.Phrases.Add("試験");settings.ClickSound=false;settings.SoundPath="click.m4a";settings.Anchor=1;settings.Hotkeys.Add(new VrHotkey{Name="操作",Ctrl=true,Shift=true,Alt=true,Key=65});settings.Skins.Add(new VrSkin{Name="test"});settings.SelectedSkin=1;settings.Skins[1].Vowels.KeyOpacity=30;settings.Save(path);
        settings=VrKeyboardSettings.Load(path);Check(settings.Gap==444&&settings.Mirror&&settings.SelectedSkin==1&&settings.Skins[1].Vowels.KeyOpacity==30&&settings.Phrases.Contains("試験"),"VR keyboard settings round-trip");
        Check(!settings.ClickSound&&settings.SoundPath=="click.m4a"&&settings.Anchor==1&&settings.Hotkeys.Count==7&&settings.Hotkeys[6].Valid&&settings.Hotkeys[6].Modifiers().State.SequenceEqual(new[]{1,1,1,0}),"VR sound, anchor and hotkey persistence");
        Check(!new VrHotkey{Name="bad",Key=17}.Valid,"No modifier-only hotkey");
        Check(settings.Hotkeys[0].Name=="保存"&&settings.Hotkeys[0].ShortcutText=="Ctrl+S","Default save hotkey");
        var saveChord=VrInput.ChordEvents(83,0x1F,settings.Hotkeys[0].Modifiers(),0,0);
        Check(saveChord.Select(x=>(int)x.data.key.scan).SequenceEqual(new[]{0x1D,0x1F,0x1F,0x1D})&&saveChord.Select(x=>x.data.key.flags).SequenceEqual(new uint[]{8,8,10,10}),"One click Ctrl+S make and break");
        var legacy=new VrKeyboardSettings();legacy.UpgradeHotkeys();Check(legacy.Hotkeys.Count==6,"Legacy gets shortcut defaults");
        legacy.Hotkeys.Clear();legacy.UpgradeHotkeys();Check(legacy.Hotkeys.Count==0,"Deliberately deleted shortcuts stay deleted");
        var arrows=new[]{37,38,39,40};var scans=new[]{0x4B,0x48,0x4D,0x50};
        for(int i=0;i<4;i++){
            var arrow=VrInput.PhysicalEvent(arrows[i],(uint)scans[i],false);
            Check(arrow.data.key.scan==scans[i]&&arrow.data.key.flags==9,"Arrow cannot be numeric keypad "+arrows[i]);
        }
        var padOff=new[]{45,35,40,34,37,12,39,36,38,33};
        for(int i=0;i<10;i++){
            Check(VrInput.PadNavigation(96+i,true)==96+i,"NumLock on "+i);
            Check(VrInput.PadNavigation(96+i,false)==padOff[i],"NumLock off "+i);
            var pad=VrInput.PhysicalEvent(96+i,0,false);
            Check(pad.data.key.flags==8&&pad.data.key.scan>0,"Numeric pad scan without E0 "+i);
        }
        Check(VrInput.PadNavigation(110,false)==46&&VrInput.PadNavigation(110,true)==110,"Keypad decimal / Delete");
        Check(VrInput.PhysicalEvent(144,0,false).data.key.flags==9,"NumLock extended");
        Check(VrInput.PhysicalEvent(12,0x4c,false).data.key.vk==12,"Keypad 5 navigation Clear");
        settings.Gap=200;settings.Save(path);Check(VrKeyboardSettings.Load(path).Gap==200,"VR keyboard settings overwrite");
        using(var keyboard=new VrKeyboard(Path.Combine(root,"vrui")))
        using(var panel=new VrPanel(keyboard)){
            panel.Build(45);Check(panel.NonActivating,"VR keyboard retains foreground focus");
            foreach(var key in panel.InputKeys){
                if(key.Modifier>=0){Check(key.Modifier<4,"Valid modifier "+key.Label);continue;}
                if(key.Literal!=null){Check(VrInput.TextEvents(key.Literal).Length==2*key.Literal.Length,"Literal key "+key.Label);continue;}
                Check(key.Vk>0&&key.Vk<=255,"Mapped virtual key "+key.Label);
                foreach(int mask in Enumerable.Range(0,8)){
                    var modifiers=new VrModifiers();for(int bit=0;bit<3;bit++)modifiers.State[bit]=(mask>>bit)&1;
                    var batch=VrInput.ChordEvents(key.Vk,0,modifiers,0,0,key.PadEnter);
                    Check(batch.Length==2+2*modifiers.State.Sum(),"All key chord generation "+key.Label);
                    Check(batch.Take(batch.Length/2).All(e=>(e.data.key.flags&2)==0)&&batch.Skip(batch.Length/2).All(e=>(e.data.key.flags&2)!=0),"All key release balance "+key.Label);
                }
            }
            var bounds=panel.AllKeyBounds;
            for(int i=0;i<bounds.Length;i++)for(int j=i+1;j<bounds.Length;j++)Check(!bounds[i].IntersectsWith(bounds[j]),"No overlapping key hitboxes");

            Check(String.Concat(panel.KeyLabels.Where(x=>x.Length==1&&x[0]>='A'&&x[0]<='Z').OrderBy(x=>x))=="ABCDEFGHIJKLMNOPQRSTUVWXYZ","Complete QWERTY alphabet");
            Check("()[]-+_:;".All(c=>panel.KeyLabels.Contains(c.ToString())),"Curated direct symbols retained");
            Check(Enumerable.Range(1,12).All(i=>panel.KeyLabels.Contains("F"+i)),"F1-F12 present");
            Check(panel.PadKeyBounds.Length==17&&panel.PadKeyBounds.Min(x=>x.Left)>panel.KeyBounds("Page\nDown").Right,"Standard keypad at right");
            Check(panel.KeyBounds("Q").Left<panel.KeyBounds("W").Left&&panel.KeyBounds("Q").Top<panel.KeyBounds("A").Top&&panel.KeyBounds("A").Top<panel.KeyBounds("Z").Top,"JIS row order");
            Check(panel.KeyBounds("↑").Top<panel.KeyBounds("↓").Top&&panel.KeyBounds("←").Left<panel.KeyBounds("↓").Left,"Inverted T navigation");
            Check(panel.KeyBounds("Space").Width>panel.KeyBounds("Q").Width*3,"Wide spacebar");
            int fitted=VrKeyboard.FitUnit(new System.Drawing.Size(1280,720),110,false);panel.Build(fitted);Check(panel.Width<=1280&&panel.Height<=720,"Fits display");
            keyboard.S.Phrases.AddRange(new[]{"test5","test6","test7"});keyboard.PhrasePanel=true;keyboard.PhrasePage=1;panel.Build(45);Check(panel.KeyLabels.Contains("test7")&&panel.KeyBounds("test7").Bottom<panel.KeyBounds("Space").Top,"Phrase panel above keyboard");
            keyboard.S.Hotkeys.Add(new VrHotkey{Name="保存2",Ctrl=true,Key=83});panel.Build(45);
            var names=new[]{"保存","コピー","貼り付け","元に戻す","全選択","切り取り"};
            var shortcuts=names.Select(n=>panel.KeyBounds(n)).ToArray();
            var letter=panel.KeyBounds("Q");int gutter=panel.KeyBounds("W").Left-letter.Right;
            Check(shortcuts.All(b=>b.Left==shortcuts[0].Left&&b.Right<panel.KeyBounds("Esc").Left&&Math.Abs(b.Width-(2*letter.Width+gutter))<=1&&b.Height==letter.Height),"Hotkeys are two letter-key pitches wide at the left");
            Check(shortcuts.Zip(shortcuts.Skip(1),(a,b)=>a.Bottom<=b.Top).All(x=>x)&&shortcuts[0].Top==panel.KeyBounds("Esc").Top,"Vertical shortcut column");
            Check(panel.KeyBounds("＋追加").Right<panel.KeyBounds("Esc").Left&&panel.KeyBounds("編集").Right<panel.KeyBounds("Esc").Left&&panel.KeyBounds("‹").Right<panel.KeyBounds("Esc").Left&&panel.KeyBounds("›").Right<panel.KeyBounds("Esc").Left,"All shortcut controls at left");
            Check(panel.KeyLabels.Contains("中央・上")&&panel.KeyLabels.Contains("中央・中段")&&panel.KeyLabels.Contains("中央・下"),"Instant move buttons retained");
            foreach(var screen in new[]{new System.Drawing.Size(800,600),new System.Drawing.Size(1280,720),new System.Drawing.Size(1920,1080)}){
                fitted=VrKeyboard.FitUnit(screen,110,true);panel.Build(fitted);Check(panel.Height<=screen.Height&&panel.Width<=screen.Width,"Side column and phrases fit "+screen);
                var all=panel.AllKeyBounds;
                for(int i=0;i<all.Length;i++)for(int j=i+1;j<all.Length;j++)Check(!all[i].IntersectsWith(all[j]),"Side column keys do not overlap");
            }
            keyboard.HotkeyPage=1;panel.Build(45);Check(panel.KeyLabels.Contains("保存2")&&!panel.KeyLabels.Contains("保存"),"Additional hotkey page");
            using(var dialog=new VrSingleHotkeyDialog(keyboard.S.Hotkeys[0])){Check(dialog.Result==null,"Editor does not modify before save");}
            using(var bitmap=new System.Drawing.Bitmap(panel.Width,panel.Height))panel.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,panel.Width,panel.Height));
        }
        var windowSettings=new Settings{Width=580,Height=950,CompactWidth=440,CompactHeight=130,ExplorerWidth=880,ExplorerHover=true};
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var stream=new MemoryStream()){serializer.Serialize(stream,windowSettings);stream.Position=0;var saved=(Settings)serializer.Deserialize(stream);Check(saved.Width==580&&saved.Height==950&&saved.CompactWidth==440&&saved.CompactHeight==130&&saved.ExplorerWidth==880&&saved.ExplorerHover,"Window sizes and explorer hover persisted");}
        Console.WriteLine("VR keyboard modifiers, native input format and settings: PASS");
    }
    static void TestCompactWindow(string root){
        string folder=Path.Combine(root,"layout");Directory.CreateDirectory(folder);
        var settings=new Settings{Width=540,Height=770,ExplorerWidth=480,ExplorerHover=false,Appearance=new LauncherAppearance{Material="Matte"}};
        settings.ExplorerLocations.Add(new ExplorerLocation{Name="test",Path=root});
        using(var f=File.Create(Path.Combine(folder,"settings.xml")))new System.Xml.Serialization.XmlSerializer(typeof(Settings)).Serialize(f,settings);
        var constrained=Launcher.FitExplorerColumns(580,900,900,340);
        var normalColumns=Launcher.FitExplorerColumns(580,900,1600,340);
        Check(constrained.Width+constrained.Height<=900&&normalColumns.Width==580&&normalColumns.Height==900,"Screen fit does not change preferences");
        System.Drawing.Size closedBefore=System.Drawing.Size.Empty,openBefore=System.Drawing.Size.Empty;
        using(var launcher=new Launcher(new string[0],folder,true)){
            launcher.Show();Application.DoEvents();
            var modes=new[]{"explorerManualMode","explorerPinnedMode"}.Select(n=>(Button)launcher.Controls.Find(n,true).Single()).ToArray();
            var fold=(Button)launcher.Controls.Find("explorerFold",true).Single();
            Check(modes.All(b=>b.Visible&&b.Enabled&&b.Width>=24&&b.Height>=35&&b.Parent==fold.Parent),"Two visible explorer mode buttons in Matte skin");
            Check(modes[1].Bottom<=modes[0].Top&&modes[0].Bottom<=fold.Top,"Mode buttons above boundary fold, no overlap");
            Check(modes[0].AccessibleDescription=="選択中"&&modes.Skip(1).All(b=>b.AccessibleDescription=="未選択"),"Manual selected initially");
            foreach(var button in modes)using(var bitmap=new System.Drawing.Bitmap(button.Width,button.Height))button.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,button.Width,button.Height));
            System.Drawing.Size lastFolded=System.Drawing.Size.Empty;
            for(int expanded=0;expanded<2;expanded++){
                launcher.SetExplorer(expanded!=0);Application.DoEvents();
                var normal=launcher.Size;
                for(int i=0;i<3;i++){
                    launcher.SetCompact(true);Application.DoEvents();
                    if(!lastFolded.IsEmpty)Check(launcher.Size==lastFolded,"Compact resize remembered");
                    launcher.Size=new System.Drawing.Size(420+i*20,110+i*10);
                    var folded=launcher.Size;lastFolded=folded;
                    var delay=Stopwatch.StartNew();while(delay.ElapsedMilliseconds<650){Application.DoEvents();System.Threading.Thread.Sleep(20);}
                    Check(launcher.Size==folded,"Folded size stable");
                    launcher.SetCompact(false);Application.DoEvents();
                    Check(launcher.Size==normal,"Expanded size exactly restored, explorer="+expanded+", cycle="+i);
                }
            }
            launcher.SetExplorer(false);Application.DoEvents();
            closedBefore=launcher.Size;
            // Explicit width changes in both modes, rather than simply testing
            // the whole Launcher fold/unfold while explorer state stays fixed.
            launcher.Width+=37;Application.DoEvents();closedBefore=launcher.Size;
            launcher.SetExplorer(true);Application.DoEvents();openBefore=launcher.Size;
            var area=Screen.FromControl(launcher).WorkingArea;
            if(launcher.Width>launcher.MinimumSize.Width+30)launcher.Width-=23;
            else if(launcher.Width+23<=area.Width)launcher.Width+=23;
            Application.DoEvents();openBefore=launcher.Size;
            for(int i=0;i<30;i++){
                launcher.SetExplorer(false,i%2==0);Application.DoEvents();
                Check(launcher.Size==closedBefore,"Explorer close must preserve exact Launcher width, cycle "+i);
                launcher.SetExplorer(true,i%2==0);Application.DoEvents();
                Check(launcher.Size==openBefore,"Explorer open must preserve exact total width, cycle "+i);
                if(i%6==0){launcher.SetCompact(true);Application.DoEvents();launcher.SetCompact(false);Application.DoEvents();Check(launcher.Size==openBefore,"Whole window fold does not overwrite either column");}
            }
            launcher.SetExplorer(false);Application.DoEvents();Check(launcher.Size==closedBefore,"Closed size after thirty cycles");
            modes[1].PerformClick();Application.DoEvents();
            Check(modes[1].AccessibleDescription=="選択中"&&!fold.Enabled,"Always-open button selected and fold disabled");
            Check(launcher.Size==openBefore,"Pinned mode opens explorer");
            launcher.SetExplorer(false);Application.DoEvents();Check(launcher.Size==openBefore,"Pinned cannot close");
            modes[0].PerformClick();Check(fold.Enabled,"Manual mode enables fold");fold.PerformClick();Application.DoEvents();Check(launcher.Size==closedBefore,"Manual mode closes");
            modes[0].PerformClick();Check(modes.All(b=>b.AccessibleDescription=="未選択"),"Both buttons off restores hover auto mode");launcher.SetExplorer(true,true);Application.DoEvents();Check(launcher.Size==openBefore,"Automatic mode opens");
            modes[0].PerformClick();fold.PerformClick();Application.DoEvents();Check(launcher.Size==closedBefore,"Manual mode restored");
            launcher.Close();
        }
        using(var reopened=new Launcher(new string[0],folder,true)){
            reopened.Show();Application.DoEvents();Check(reopened.Size==closedBefore,"Closed width after process restart");
            reopened.SetExplorer(true);Application.DoEvents();Check(reopened.Size==openBefore,"Explorer width after process restart");
            reopened.Close();
        }
        using(var reopened=new Launcher(new string[0],folder,true)){
            reopened.Show();Application.DoEvents();Check(reopened.Size==openBefore,"Expanded mode and width after restart");
            reopened.SetExplorer(false);Application.DoEvents();Check(reopened.Size==closedBefore,"Closed width restored after expanded startup");
            reopened.Close();
        }
        Console.WriteLine("Compact Launcher + explorer 30 open/close cycles, manual resizing, persistence: PASS");
    }
    static void Check(bool value,string name){if(!value)throw new Exception(name);}
    static void TestOperationProgress(){
        var a=new Preset{Name="A",Bmax=true};var b=new Preset{Name="B"};
        var x=new LauncherJob{OwnerPreset=a,Running=true,Progress=new WorkProgress(WorkPhase.Working,5,8,"生成中")};
        var y=new LauncherJob{OwnerPreset=b,Running=true,Progress=new WorkProgress(WorkPhase.Working,2,6,"調整")};
        var q=new LauncherJob{OwnerPreset=a,Waiting=true};
        var jobs=new[]{x,y,q};
        var p=WorkProgress.ForPreset(a,jobs);Check(p.Done==5&&p.Total==8&&p.Label.Contains("待ち 1")&&!p.Animated,"BMAX real progress plus queued");
        Check(WorkProgress.ForPreset(b,jobs).Done==2,"Independent preset progress");
        q.Waiting=false;q.Running=true;q.Progress=new WorkProgress(WorkPhase.Working,1,8,"生成中");
        p=WorkProgress.ForPreset(a,jobs);Check(p.Done==6&&p.Total==16,"Aggregate concurrent same-preset jobs");
        q.Progress=new WorkProgress(WorkPhase.Attention,1,8,"再試行");Check(WorkProgress.ForPreset(a,jobs).Phase==WorkPhase.Attention,"Retry attention");
        q.Running=false;q.Waiting=true;x.Running=false;x.Progress=new WorkProgress(WorkPhase.Complete,8,8,"完了");
        Check(WorkProgress.ForPreset(a,jobs).Phase==WorkPhase.Waiting,"Queued after previous completion");
        q.Waiting=false;q.Progress=new WorkProgress(WorkPhase.Error,2,8,"エラー");Check(WorkProgress.ForPreset(a,jobs).Phase==WorkPhase.Error,"Latest terminal error preserved");
        q.Running=true;q.Progress=new WorkProgress(WorkPhase.Working,0,0,"処理中");Check(WorkProgress.ForPreset(a,jobs).Animated,"Unknown progress animated, no invented percent");
        using(var button=new OperationButton{Width=320,Height=43,Text="工程テスト",FlatStyle=FlatStyle.Flat}){
            button.Display(WorkProgress.ForPreset(a,jobs),10);
            using(var bitmap=new System.Drawing.Bitmap(button.Width,button.Height))button.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,button.Width,button.Height));
            button.Display(new WorkProgress(WorkPhase.Complete,8,8,"完了 8/8"),11);
            using(var bitmap=new System.Drawing.Bitmap(button.Width,button.Height)){button.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,button.Width,button.Height));Check(bitmap.GetPixel(20,button.Height-4).ToArgb()==System.Drawing.Color.FromArgb(54,213,139).ToArgb(),"Green bar painted at lower edge");}
        }
        Console.WriteLine("Operation progress: independent / aggregate / retry / queued / terminal / visual paint PASS");
    }
    static void TestImageLighting(string root){
        string old=ImageLighting.DirectoryPath;
        string dir=Path.Combine(root,"image-light");Directory.CreateDirectory(dir);
        ImageLighting.DirectoryPath=dir;
        try{
            string image=Path.Combine(dir,"Winter Snow.png");
            using(var bmp=new System.Drawing.Bitmap(120,60)){
                using(var g=System.Drawing.Graphics.FromImage(bmp)){
                    g.Clear(System.Drawing.Color.SkyBlue);g.FillRectangle(System.Drawing.Brushes.White,0,30,120,30);
                }bmp.Save(image,System.Drawing.Imaging.ImageFormat.Png);
            }
            ImageLighting.Register(image,Console.WriteLine);
            var p=ImageLighting.List().Single();
            Check(p.Name=="Winter Snow.png"&&p.Scene=="WINTER"&&p.Layout=="snow"&&ImageLighting.Valid(p)&&BasExpert.ValidTheme(p.Id),"Image palette and named scene registration");
            ImageLighting.Register(image,Console.WriteLine);Check(ImageLighting.List().Length==1,"Same image name updates registered theme");
            var fixture=@"function Get-BASThemeSpec {
    param([string]$Key)
    throw 'Unknown theme'
}
function Add-BASProperty {
    param($Object,$Name,$Value)
    $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}
function Get-BASWinterStageOffset { return [pscustomobject]@{X=0;Y=0;Z=0} }
function ConvertTo-BASWinterV2Geometry { param($g) return $g }
function ConvertTo-BASWinterV2Material { param($m) return $m }
function Add-BASTangoScene { return 0 }
# BAS_OBJ_ BAS_Material_
function Process-BASLightingFolder {
    $data=[pscustomobject]@{_customData=[pscustomobject]@{}}
    $targetIsV2=$true
    $analysis=[pscustomobject]@{Count=300;Energy=@(0..299 | ForEach-Object {.5})}
    $environmentName='GagaEnvironment'
    $activeTheme=Get-BASThemeSpec $env:BAS_LIGHT_THEME
    $objectCount=0
    $objectCount += Add-BASTangoScene $data $targetIsV2 $analysis $environmentName $activeTheme
    if ($objectCount -ne 20) { throw 'Image objects missing' }
    if (@($data._customData._environment | Where-Object {$_.geometry.collision -or [math]::Abs($_.position[0]) -lt 6}).Count -ne 0){throw 'Unsafe placement'}
    if (@($data._customData._customEvents).Count -eq 0){throw 'Animation missing'}
    Write-Host 'IMAGE SCENE PASS'
}
$ErrorActionPreference='Stop'
Process-BASLightingFolder
";
            string script=Path.Combine(dir,"test.ps1"),preset=ImageLighting.Snapshot(p,dir);
            File.WriteAllText(script,BasExpert.PatchImageLighting(fixture.Replace("\r\n","\n")),new System.Text.UTF8Encoding(true));
            string oldPath=Environment.GetEnvironmentVariable("BAS_IMAGE_THEME_PATH"),oldTheme=Environment.GetEnvironmentVariable("BAS_LIGHT_THEME");
            try{
                Environment.SetEnvironmentVariable("BAS_IMAGE_THEME_PATH",preset);Environment.SetEnvironmentVariable("BAS_LIGHT_THEME",p.Id);
                string ps=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
                string result=AudioNormalizer.RunTool(ps,new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",script},System.Threading.CancellationToken.None);
                Check(result.Contains("IMAGE SCENE PASS"),"Image scene generates bounded non-colliding animated objects");
            }finally{Environment.SetEnvironmentVariable("BAS_IMAGE_THEME_PATH",oldPath);Environment.SetEnvironmentVariable("BAS_LIGHT_THEME",oldTheme);}
        }finally{ImageLighting.DirectoryPath=old;}
        Console.WriteLine("Image lighting: palette, named scene, safe animated props and registration: PASS");
    }
    static void TestJobCards(){
        var p=new Preset{Name="カードテスト"};
        var a=new LauncherJob{Id=1,Preset=p,Inputs=new[]{"a"},Running=true,Status="処理中",Progress=new WorkProgress(WorkPhase.Working,3,8,"生成中")};
        var b=new LauncherJob{Id=2,Preset=p,Inputs=new[]{"b"},Waiting=true,Status="順番待ち"};
        var rows=new List<LauncherJob>{a,b};
        a.ObserveLog("[ERROR] ジャケット未取得 / 元WAV保持");
        a.ObserveLog("SUCCESS 0 SKIPPED 0 FAILED 1");
        a.ObserveLog("終了コード 1");
        Check(a.ErrorPreview.Contains("ジャケット未取得")&&a.ErrorDetail.Contains("終了コード")&&!a.ErrorDetail.Contains("SUCCESS"),"Card error reason retained rather than generic summary");
        Check(JobCardList.FillWidth(a.Progress,WorkPhase.Working,80)==30,"Card uses actual completed count");
        Check(JobCardList.FillWidth(new WorkProgress(WorkPhase.Working),WorkPhase.Working,80)==0,"Unknown card has no invented percent");
        Check(JobCardList.FillWidth(new WorkProgress(WorkPhase.Complete),WorkPhase.Complete,80)==80,"Completion fills card");
        Check(JobCardList.FillWidth(new WorkProgress(WorkPhase.Error,2,8),WorkPhase.Error,80)==20,"Error retains partial progress");
        Check(JobCardList.PhaseOf(b,b.Progress)==WorkPhase.Waiting,"Queued card phase");
        a.Stop=true;Check(JobCardList.PhaseOf(a,a.Progress)==WorkPhase.Attention&&JobCardList.PhaseName(a,WorkPhase.Attention)=="停止要求","Stop request is not falsely reported stopped");a.Stop=false;
        using(var form=new Form{ClientSize=new System.Drawing.Size(350,240)})
        using(var list=new JobCardList()){
            form.Controls.Add(list);form.CreateControl();list.CreateControl();
            list.RefreshJobs(rows,0);Check(list.Items.Count==2&&list.SelectedJob==b,"Card rows follow new jobs");
            list.SelectJob(a);
            b.Waiting=false;b.Running=true;b.Progress=new WorkProgress(WorkPhase.Working);
            rows.Add(new LauncherJob{Id=3,Preset=p,Inputs=new[]{"c"},Progress=new WorkProgress(WorkPhase.Complete)});
            list.RefreshJobs(rows,1);Check(list.Items.Count==3&&list.SelectedJob==a,"Selection survives progress and append");
            a.Running=false;a.Progress=new WorkProgress(WorkPhase.Error,3,8,"エラー");
            using(var bitmap=new System.Drawing.Bitmap(list.Width,list.Height))list.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,list.Width,list.Height));
        }
        Console.WriteLine("Job cards: real progress / unknown / completion / error / stop / stable selection PASS");
    }
    static void TestLocalBatLease(string root){
        string folder=Path.Combine(root,"bat-cache"),path=Path.Combine(folder,"元の名前.bat");Directory.CreateDirectory(folder);
        byte[] script=System.Text.Encoding.UTF8.GetBytes("@echo off\r\necho %~dp0 %~nx0\r\n");
        File.WriteAllBytes(path,script);
        var p=new Preset{Name="test",Bat=path};
        Check(LocalBatLease.Capture(p)&&LocalBatLease.HasCopy(p),"BAT snapshot captured locally");
        var snap=p.Snapshot();
        using(LocalBatLease.Acquire(snap))Check(File.ReadAllBytes(path).SequenceEqual(script),"Original BAT remains unchanged");
        Check(File.Exists(path),"Existing original retained");
        File.Delete(path);
        using(LocalBatLease.Acquire(snap))Check(File.ReadAllBytes(path).SequenceEqual(script),"Missing BAT restored with exact original filename and content");
        Check(!File.Exists(path),"Temporary restored source removed");
        File.WriteAllText(path,"changed");bool rejected=false;
        try{using(LocalBatLease.Acquire(snap)){} }catch(IOException){rejected=true;}
        Check(rejected&&File.ReadAllText(path)=="changed","Changed source never overwritten");
        Check(LocalBatLease.Capture(p),"Explicit local recapture accepted");
        var m4a=new LauncherJob{Preset=new Preset{ConvertM4a=true},Inputs=new[]{Path.Combine(folder,"sample.m4a")},Running=true};
        Check(m4a.CanSafeStop&&JobScheduling.LockedPaths(m4a).Contains(Path.Combine(folder,"sample.mp3")),"M4A stop and output lock");
        string hybrid="@echo off\nrem = r\"\"\"\npy -3 -u -x \"%~f0\" %*\npython.exe -u -x \"%~f0\" %*\nrem \"\"\"\ndef project_profile(x): pass\ndef project_bytes(x): pass\ndef run_logged(): pass\n";
        Check(DirectPythonBatch.Kind(hybrid)=="mp3"&&DirectPythonBatch.Kind("@echo off\necho Test")=="","Recognized hybrid vs arbitrary BAT");
        string variant=hybrid.Replace("py -3 -u -x","py.exe  -3 -u -x").Replace("python.exe -u -x","python -u -x");
        Check(DirectPythonBatch.Kind(variant)=="mp3","Legacy bootstrap command variants");
        string mp3bat=Path.Combine(folder,"MP3化.bat");File.WriteAllText(mp3bat,variant,System.Text.Encoding.UTF8);
        var unsnap=new Preset{Name="WAV → MP3変換",Bat=mp3bat};
        Check(DirectPythonBatch.StoredKind(unsnap)=="mp3","Recognize local source without snapshot");
        File.WriteAllText(mp3bat,"@echo off\necho unrecognized");bool blocked=false;
        try{using(DirectPythonBatch.Prepare(unsnap,folder,new[]{Path.Combine(folder,"2708 Dark Gothic TANGO (9).wav")})){} }catch(IOException){blocked=true;}
        Check(blocked,"Prevent silent stale managed converter fallback");
        string full=hybrid.Replace("py -3 -u -x \"%~f0\" %*","rem alternate bootstrap").Replace("python.exe -u -x \"%~f0\" %*","rem alternate fallback")
            +"def profile(path): pass\ndef convert(source,fields,output,test_mode): pass\ndef update_tag(old, fields, source, output, item=None): pass\ndef verify_id3(tag, fields, picture): pass\ndef trailing_tags(tag, fields, picture): pass\ndef main(): pass\n# 日本語\n";
        Check(DirectPythonBatch.ManagedPayload(full),"Managed payload independent of bootstrap spelling");
        string sharedPath=Path.Combine(folder,"common.bat");
        File.WriteAllText(sharedPath,full,System.Text.Encoding.GetEncoding(932));
        var shared=new Preset{Name="AviUtl2 プロジェクト生成",Bat=sharedPath,Extensions=".mp3"};
        Check(DirectPythonBatch.StoredKind(shared)=="mp3","CP932 managed payload recognized");
        Check(DirectPythonBatch.SharedWavSource(unsnap,new[]{unsnap,shared})==shared,"Reuse existing registered compatible AviUtl2 source");
        Check(DirectPythonBatch.SharedWavSource(unsnap,new[]{unsnap})==null,"No unrelated fallback");
        string secondPath=Path.Combine(folder,"other.bat");File.WriteAllText(secondPath,full);
        var second=new Preset{Name="AviUtl2 プロジェクト生成 2",Bat=secondPath};
        Check(DirectPythonBatch.SharedWavSource(unsnap,new[]{unsnap,shared,second})==null,"Ambiguous compatible sources not chosen");
        File.WriteAllText(mp3bat,full,System.Text.Encoding.Unicode);
        Check(DirectPythonBatch.StoredKind(unsnap)=="mp3"&&DirectPythonBatch.SharedWavSource(unsnap,new[]{unsnap,shared})==null,"Own UTF16 source takes priority");


        foreach(string account in new[]{"A","B","C"}){
            string[] wrapper={"@echo off","setlocal","cd /d \"%~dp0\"","set \"YT_UPLOAD_ACCOUNT="+account+"\"","if \"%~1\"==\"\" (","echo Drag one or more video files onto this BAT.","pause","exit /b 1",")",
                "where py >nul 2>nul","if not errorlevel 1 (","set \"PYTHON_CMD=py -3\"","goto run",")","where python >nul 2>nul","if not errorlevel 1 (","set \"PYTHON_CMD=python\"","goto run",")","echo Python was not found.","pause","exit /b 1",
                ":run","echo ==========================================","echo YouTube Upload - Account "+account,"echo ==========================================","%PYTHON_CMD% -c \""+DirectPythonBatch.UploadCode+"\" %*","set \"UPLOAD_RC=%ERRORLEVEL%\"","echo.","if \"%UPLOAD_RC%\"==\"0\" (","echo Upload complete - Account "+account,") else (","echo Upload finished with errors.","echo Exit code: %UPLOAD_RC%",")","pause","exit /b %UPLOAD_RC%"};
            string raw=String.Join("\r\n",wrapper);
            Check(DirectPythonBatch.Kind(raw)=="youtube:"+account,"Upload account preserved "+account);
            Check(DirectPythonBatch.Kind(raw+"\r\necho custom")=="","Unknown wrapper kept as BAT");
        }
        Console.WriteLine("Local BAT snapshot / original path / source change protection / M4A output lock: PASS");
    }

    static void TestNativeWavMigration(string root){
        var dir=Path.Combine(root,"native-wav");Directory.CreateDirectory(dir);
        var missing=Path.Combine(dir,"MP3化(旧版).bat");
        foreach(string name in new[]{"WAV → MP3変換","WAV→MP3変換 [内蔵]","ＷＡＶ　→　ＭＰ３変換","WAV -> MP3","MP3化"}){
            var p=new Preset{Name=name,Bat=missing,Extensions=".wav",BatPayload=Convert.ToBase64String(new byte[]{1,2,3}),BatPayloadPath=missing};
            Check(WavMp3Converter.Migrate(p)&&p.ConvertWav&&p.Bat==""&&p.WavLegacyBat==missing&&p.Extensions==".wav,folder","Native migration "+name);
            Check(!LocalBatLease.Supported(p),"Native WAV never captured");
            using(LocalBatLease.Acquire(p))Check(!File.Exists(missing),"Native WAV never restores BAT");
            Check(!WavMp3Converter.Migrate(p),"Native migration idempotent");
        }
        var avi=new Preset{Name="AviUtl2 プロジェクト生成",Bat=missing,Extensions=".mp3"};
        Check(!WavMp3Converter.Migrate(avi)&&avi.Bat==missing,"Do not migrate video preset");
        var normal=new Preset{Name="任意処理",Bat=missing,Extensions="*"};
        Check(!WavMp3Converter.Migrate(normal),"Do not migrate arbitrary BAT");
        Check(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("WavMp3.py")!=null,"Native WAV script embedded");
        string ffmpeg,ffprobe;
        try{WavMp3Converter.CheckTools();ffmpeg=AudioNormalizer.FindTool("ffmpeg");ffprobe=AudioNormalizer.FindTool("ffprobe");}
        catch(FileNotFoundException){Console.WriteLine("Native WAV codec integration: tools missing, skipping");return;}
        string source=Path.Combine(dir,"2708 Dark Gothic TANGO (9).wav"),mp3=Path.Combine(dir,"Dark Gothic TANGO [2708] 10.mp3");
        AudioNormalizer.RunTool(ffmpeg,new[]{"-v","error","-f","lavfi","-i","sine=frequency=1000:sample_rate=44100","-ac","2","-t","3",source},System.Threading.CancellationToken.None);
        using(var image=new System.Drawing.Bitmap(32,32)){using(var g=System.Drawing.Graphics.FromImage(image))g.Clear(System.Drawing.Color.Orange);image.Save(Path.ChangeExtension(source,".jpg"),System.Drawing.Imaging.ImageFormat.Jpeg);}
        int done=0;
        int rc=WavMp3Converter.Run(new[]{source},Console.WriteLine,()=>false,(n,total)=>done=n,dir);
        Check(rc==0&&done==1&&File.Exists(mp3)&&File.Exists(source)&&!File.Exists(missing),"Run real embedded WAV without BAT");
        Check(M4aConverter.ReadNumber(ffprobe,mp3)=="[2708]","Native MP3 NUMBER");
    }

    static void TestLauncherSkin(){
        var original=LauncherSkin.Current;
        using(var form=new Form{BackColor=LauncherSkin.Palette.Background,ForeColor=LauncherSkin.Palette.Text,Font=new System.Drawing.Font("Yu Gothic UI",10)})
        using(var button=new OperationButton{Width=320,Height=43,Text="工程テスト",FlatStyle=FlatStyle.Flat,BackColor=LauncherSkin.Palette.Panel})
        using(var list=new ListBox{Top=70,Width=320,BackColor=LauncherSkin.Palette.Panel}){
            try{
                form.Controls.Add(button);form.Controls.Add(list);list.Items.AddRange(new object[]{"a","b"});list.SelectedIndex=1;
                int clicks=0;button.Click+=delegate{clicks++;};
                foreach(string material in LauncherSkin.Ids){
                    var a=new LauncherAppearance{Material=material,Radius=12,Depth=75,FontSize=12};
                    LauncherSkin.Apply(form,a,false);
                    Check(LauncherSkin.Current.Material==material&&form.BackColor==LauncherSkin.Palette.Background,"Skin applied: "+material);
                    Check(Math.Abs(button.Font.SizeInPoints-12)<.1&&list.SelectedIndex==1,"Font and selection: "+material);
                    button.Display(new WorkProgress(WorkPhase.Complete,8,8,"完了"),1);
                    using(var bmp=new System.Drawing.Bitmap(button.Width,button.Height)){
                        button.DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
                        Check(bmp.GetPixel(bmp.Width/2,bmp.Height-4).ToArgb()==System.Drawing.Color.FromArgb(54,213,139).ToArgb(),"Themed progress: "+material);
                    }
                }
                var config=new Settings{Appearance=new LauncherAppearance{Material="Wood",FontSize=11.5f,Radius=14,Depth=80,AccentArgb=123,Acrylic=false}};
                var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
                using(var stream=new MemoryStream()){
                    serializer.Serialize(stream,config);stream.Position=0;
                    var restored=((Settings)serializer.Deserialize(stream)).Appearance;
                    Check(restored.Material=="Wood"&&restored.FontSize==11.5f&&restored.Radius==14&&restored.Depth==80&&restored.AccentArgb==123&&!restored.Acrylic,"Skin settings round trip");
                }
                var installed=LauncherSkin.InstalledFonts();
                Check(installed.Length>0&&installed.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==installed.Length,"Installed font discovery");
                var jp=installed.Where(x=>x.Japanese).Select(x=>x.Name).ToArray();
                using(var d=new AppearanceDialog(config.Appearance)){
                    Check(d.Result==null&&config.Appearance.Material=="Wood","Dialog does not mutate persisted settings");
                    d.ShowAllFonts(true);Check(d.FontChoices.SequenceEqual(installed.Select(f=>f.Name)),"All installed fonts selectable");
                    d.ShowAllFonts(false);
                    if(jp.Length>0)Check(d.FontChoices.SequenceEqual(jp),"Japanese glyph filter");
                }
                using(var f=LauncherSkin.CreateFont(installed[0].Name,12,System.Drawing.FontStyle.Regular))Check(f.FontFamily.Name==installed[0].Name,"Installed face usable in preview");
                Console.WriteLine("Installed font discovery and Japanese glyph filter: PASS ("+installed.Length+" installed, "+jp.Length+" Japanese)");
                var invalid=LauncherSkin.Safe(new LauncherAppearance{Material="unknown",FontSize=99,Radius=100,Depth=-1});
                Check(invalid.Material=="Classic"&&invalid.FontSize==13&&invalid.Radius==18&&invalid.Depth==0,"Validate appearance settings");
            }finally{LauncherSkin.Apply(form,original,false);}
        }
        Console.WriteLine("Launcher skin "+LauncherSkin.Ids.Length+" themes, progress paint, font, selection, settings: PASS");
    }
    static void TestEraSkinFiles(string root){
        string folder=Path.Combine(root,"skins");
        var warnings=new List<string>();
        var reserved=new[]{"Classic","Glossy","Matte","Glass","Obsidian","Wood","Sapphire"};
        var expected=new[]{"Win95","Win98","WinME","WinXP","Win7","Win10","Win11"};
        Check(expected.All(x=>LauncherSkin.Ids.Contains(x)),"All Windows-era skins registered");
        var era=EraSkin.Load(folder,reserved,warnings);
        Check(era.Select(x=>x.Id).SequenceEqual(expected)&&Directory.GetFiles(folder,"*.xml").Length==7&&warnings.Count==0,"External defaults created");
        foreach(var d in era){
            var a=LauncherSkin.EraDefaults(d.Id);
            Check(a!=null&&a.Radius==d.Radius&&a.Depth==d.Depth,"Era preset geometry "+d.Id);
            var palette=LauncherSkin.Get(a);
            Check(LauncherSkin.Contrast(palette.Panel,LauncherSkin.Ink(palette.Panel,palette.Text))>=4.5,"Panel contrast "+d.Id);
            Check(LauncherSkin.Contrast(palette.Accent,LauncherSkin.Ink(palette.Accent,palette.Text))>=4.5,"Accent contrast "+d.Id);
            using(var bitmap=new System.Drawing.Bitmap(220,46))
            using(var g=System.Drawing.Graphics.FromImage(bitmap)){
                SkinButton.PaintSurface(g,new System.Drawing.Rectangle(0,0,220,46),palette.Accent,a,false,false,true,palette.Background);
                Check(bitmap.GetPixel(110,23).ToArgb()!=palette.Background.ToArgb(),"Era paint "+d.Id);
            }
        }
        string file=Path.Combine(folder,"Win95.xml");
        string custom=File.ReadAllText(file).Replace("Win95","CustomTest").Replace("Windows 95風","Test theme");
        File.WriteAllText(Path.Combine(folder,"custom.xml"),custom);
        string edited=File.ReadAllText(file).Replace("#C7C7C7","#D7D7D7");
        File.WriteAllText(file,edited);
        File.WriteAllText(Path.Combine(folder,"Win98.xml"),"<invalid />");
        File.WriteAllText(Path.Combine(folder,"evil.xml"),"<!DOCTYPE skin [<!ENTITY x SYSTEM 'file:///not-read'>]><skin id='&x;'/>");
        File.WriteAllText(Path.Combine(folder,"reserved.xml"),custom.Replace("CustomTest","Classic"));
        era=EraSkin.Load(folder,reserved,warnings);
        Check(era.Count==8&&era.Any(x=>x.Id=="CustomTest")&&era[0].Colors[0]==0xd7d7d7,"Custom skin loaded, modified standard preserved");
        Check(File.ReadAllText(file)==edited&&era[1].Id=="Win98"&&era[1].Colors[0]==0xc4cacd&&warnings.Count>=3,"Malformed, duplicate and DTD files safely rejected");
        // Appearance is persisted by the existing settings serializer, with no job or preset migration.
        var settings=new Settings{Appearance=LauncherSkin.EraDefaults("WinXP")};
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var stream=new MemoryStream()){
            serializer.Serialize(stream,settings);stream.Position=0;
            var restored=((Settings)serializer.Deserialize(stream)).Appearance;
            Check(restored.Material=="WinXP"&&restored.Radius==6&&restored.Depth==82,"Windows skin persists across startup");
        }
        Console.WriteLine("Windows-era skins, external XML, contrast, paint and persistence: PASS");
    }
    static string RemoteHttp(int port,string method,string route,string token,string body=null,string login="test@example.invalid"){
        using(var client=new System.Net.Sockets.TcpClient()){
            client.Connect(System.Net.IPAddress.Loopback,port);client.ReceiveTimeout=10000;
            using(var stream=client.GetStream()){
                byte[] bytes=System.Text.Encoding.UTF8.GetBytes(body??"");
                string head=method+" "+route+" HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n"+(token==null?"":"Authorization: Bearer "+token+"\r\n")+(login==null?"":"Tailscale-User-Login: "+login+"\r\n")+(body==null?"":"Content-Type: application/json\r\nContent-Length: "+bytes.Length+"\r\n")+"\r\n";
                byte[] header=System.Text.Encoding.ASCII.GetBytes(head);stream.Write(header,0,header.Length);stream.Write(bytes,0,bytes.Length);
                using(var reader=new StreamReader(stream,System.Text.Encoding.UTF8)){string result=reader.ReadToEnd();Console.WriteLine("Remote HTTP "+method+" "+route+": "+result.Split('\n')[0].Trim());return result;}
            }
        }
    }
    static void TestRemoteControl(string root){
        string allowed=Path.Combine(root,"allowed"),outside=Path.Combine(root,"allowed-other");
        Directory.CreateDirectory(allowed);Directory.CreateDirectory(outside);
        string song=Path.Combine(allowed,"song.mp3"),secret=Path.Combine(outside,"secret.mp3");
        File.WriteAllText(song,"song");File.WriteAllText(secret,"private");
        Check(RemoteGuard.Inside(song,new[]{allowed})==song,"Remote authorized file");
        try{RemoteGuard.Inside(secret,new[]{allowed});throw new Exception("Outside accepted");}catch(RemoteFault e){Check(e.Code==403,"Remote sibling rejected");}
        try{RemoteGuard.Inside(Path.Combine(allowed,"..","allowed-other","secret.mp3"),new[]{allowed});throw new Exception("Traversal accepted");}catch(RemoteFault e){Check(e.Code==403,"Remote traversal rejected");}
        try{RemoteGuard.Existing(@"\\?\C:\Windows");throw new Exception("Device accepted");}catch(RemoteFault e){Check(e.Code==403,"Remote device path rejected");}
        var preset=new Preset{Name="test",Extensions=".mp3"};
        var permission=new RemotePreset(preset);preset.Name="changed";Check(!permission.Unchanged(),"Remote preset changes require reapproval");
        int dispatched=0;
        using(var server=new RemoteServer(new[]{allowed},new[]{permission},(s,r,d)=>{System.Threading.Interlocked.Increment(ref dispatched);return new{ok=true};},0)){
            int port=server.BoundPort;string token=server.PairingToken;
            Check(token.Length==64&&RemoteGuard.EqualToken(token,token)&&!RemoteGuard.EqualToken(token,"0"+token.Substring(1)+"x"),"Remote random pairing");
            Check(RemoteHttp(port,"GET","/v1/state",null).StartsWith("HTTP/1.1 401"),"Unauthenticated rejected");
            Check(RemoteHttp(port,"GET","/v1/state",token,null,null).StartsWith("HTTP/1.1 403"),"Missing Serve identity rejected");
            Check(RemoteHttp(port,"POST","/v1/exec",token,"{}").StartsWith("HTTP/1.1 404"),"No arbitrary execution endpoint");
            Check(RemoteHttp(port,"GET","/v1/state",token).StartsWith("HTTP/1.1 200")&&dispatched==1,"Authorized request");
            Check(RemoteHttp(port,"GET","/v1/state",token,null,"other@example.invalid").StartsWith("HTTP/1.1 403"),"Different paired identity rejected");
            var json=new System.Web.Script.Serialization.JavaScriptSerializer();
            string browse=json.Serialize(new{path=allowed,query="",offset=0});
            string response=RemoteHttp(port,"POST","/v1/browse",token,browse);
            Check(response.StartsWith("HTTP/1.1 200")&&response.Contains("song.mp3")&&!response.Contains("secret.mp3"),"Remote browse scoped");
            Check(RemoteHttp(port,"POST","/v1/browse",token,json.Serialize(new{path=outside,query="",offset=0})).StartsWith("HTTP/1.1 403"),"Remote browse outside rejected");
            Check(RemoteHttp(port,"POST","/v1/start",token,json.Serialize(new{paths=new[]{secret}})).StartsWith("HTTP/1.1 403")&&dispatched==1,"Remote launch outside rejected before dispatch");
            Check(RemoteHttp(port,"POST","/v1/start",token,json.Serialize(new{paths=new[]{song}})).StartsWith("HTTP/1.1 200")&&dispatched==2,"Remote launch authorized input dispatch");
        }
        Console.WriteLine("Remote loopback HTTP, authentication, input scope, preset reapproval: PASS");
    }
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
        Check(PresetTargets.Visible(presets,new[]{wav}).SequenceEqual(new[]{w,b}),"WAV also BMAX");
        Check(PresetTargets.Visible(presets,new[]{wav,mp3,Path.Combine(root,"track.m4a")}).SequenceEqual(new[]{b}),"Mixed BMAX audio formats");
        Check(PresetTargets.Visible(presets,new[]{mp3,mp4}).Length==0,"Mixed types have no common tool");
        Check(PresetTargets.Visible(presets,new string[0]).SequenceEqual(presets),"Empty list shows all for configuration");
        var multi=new Preset{Extensions="folder; .mp3"};
        Check(PresetTargets.Visible(new[]{multi},new[]{folder,mp3}).Length==1,"Custom mixed-type preset");
        string image=Path.Combine(root,"theme.png"),otherImage=Path.Combine(root,"theme.jpg");
        File.WriteAllText(image,"");File.WriteAllText(otherImage,"");
        var avi=new Preset{Name="AviUtl2 プロジェクト生成",Extensions=".mp3"};
        var cinema=new Preset{Name="Cinema 背景動画プロジェクト生成",Extensions=".mp3",Cinema=true};
        var portrait=new Preset{Name=CinemaProject.PortraitName,ArtworkKind=1};
        var wide=new Preset{Name=CinemaProject.WideName,ArtworkKind=2};
        var artworkPresets=new[]{avi,cinema,m,b,portrait,wide};
        Check(PresetTargets.Visible(artworkPresets,new[]{image}).SequenceEqual(new[]{portrait,wide}),"Only dedicated artwork updates accept image");
        Check(PresetTargets.Visible(artworkPresets,new[]{image,mp3}).SequenceEqual(new[]{portrait,wide}),"Image with MP3 identifies theme for either update");
        Check(PresetTargets.Visible(artworkPresets,new[]{mp3}).SequenceEqual(new[]{avi,cinema,m,b}),"MP3-only does not show artwork updates");
        Check(PresetTargets.Visible(artworkPresets,new[]{image,otherImage,mp3}).Length==0,"Multiple images with MP3 rejected");
        Check(PresetTargets.Visible(artworkPresets,new[]{image,otherImage}).SequenceEqual(new[]{portrait,wide}),"Multiple theme images accepted");
        Check(PresetTargets.Visible(artworkPresets,new[]{image,mp4}).Length==0,"Image mixed with video rejected");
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
        string mp3=Path.Combine(root,"song.mp3"),mp4=Path.Combine(root,"song.mp4"),other=Path.Combine(root,"other","song.mp3");
        var videoJob=new LauncherJob{Preset=new Preset{Bat=third},Inputs=new[]{mp4},WorkingDirectory=root};
        Check(!JobScheduling.MapStatusConflicts(videoJob,mp3),"Same stem MP4 and shared working folder allow MP3 tag edit");
        videoJob.Inputs=new[]{other};
        Check(!JobScheduling.MapStatusConflicts(videoJob,mp3),"Same filename in different folder allows MP3 tag edit");
        videoJob.Inputs=new[]{mp3};
        Check(JobScheduling.MapStatusConflicts(videoJob,mp3),"Actual active MP3 remains protected");
        var bmax=new LauncherJob{Preset=new Preset{Bmax=true},Inputs=new[]{mp3},QueueFolder=Path.Combine(root,"queue-job")};
        Check(JobScheduling.MapStatusConflicts(bmax,mp3),"BMAX source protected during copy");
        bmax.SourcesStaged=true;
        Check(!JobScheduling.MapStatusConflicts(bmax,mp3),"BMAX original MP3 editable after copy");
        Check(JobScheduling.MapStatusConflicts(bmax,Path.Combine(bmax.QueueFolder,"sources","song.mp3")),"BMAX staged source remains protected");
        string maps=Path.Combine(root,"maps");Directory.CreateDirectory(maps);
        var expert=new LauncherJob{Id=20,Preset=new Preset{Name="Expert",Bat=Path.Combine(root,"2. Expert 生成・方向修正・採点・ライティング.bat")},Inputs=new[]{maps}};
        var secondBmax=new LauncherJob{Id=21,Preset=new Preset{Name="BMAX",Bmax=true},Inputs=new[]{mp3}};
        Check(!JobScheduling.Conflicts(expert,secondBmax),"Expert and BMAX independent source run together");
        secondBmax.Inputs=new[]{Path.Combine(maps,"loose.mp3")};
        Check(!JobScheduling.Conflicts(expert,secondBmax),"Expert parent ignores loose audio file");
        File.WriteAllText(Path.Combine(maps,"Info.dat"),"map");
        Check(JobScheduling.Conflicts(expert,secondBmax),"Actual map folder protected before copy");
        secondBmax.Inputs=new[]{mp3};
        bmax.SourcesStaged=false;
        Check(JobScheduling.Conflicts(secondBmax,bmax),"Serialize queue publication only");
        bmax.SourcesStaged=true;
        Check(!JobScheduling.Conflicts(secondBmax,bmax),"Prior BMAX generating does not delay new queue submission");
        Check(JobScheduling.NextReady(new[]{secondBmax},new[]{expert,bmax})==secondBmax,"BMAX can submit while Expert and earlier BMAX generation run");
        secondBmax.Inputs=new[]{Path.Combine(maps,"loose.mp3")};
        Check(JobScheduling.WaitingReason(secondBmax,new[]{secondBmax},new[]{expert}).Contains("音源転送前の対象重複"),"Waiting explains actual overlap");
        secondBmax.SourcesStaged=true;
        Check(!JobScheduling.Conflicts(expert,secondBmax),"Staged audio no longer conflicts with its original path");
        Console.WriteLine("Independent Expert/BMAX dispatch, FIFO staging, waiting reasons and MP3 tag edit locks: PASS");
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
    static void TestExplorer(string root){
        string dir=Path.Combine(root,"explorer");Directory.CreateDirectory(dir);
        string song=Path.Combine(dir,"27003 HLD FOUR Seasons.mp3"),video=Path.Combine(dir,"27009 FOUR Seasons.mp4"),lyrics=Path.Combine(dir,"歌詞.txt"),folder=Path.Combine(dir,"譜面");
        File.WriteAllText(song,"audio");File.WriteAllText(video,"video");File.WriteAllText(lyrics,"日本語歌詞");Directory.CreateDirectory(folder);
        var entries=ExplorerFiles.Read(dir);
        Check(entries.Length==4,"Explorer enumeration");
        Check(entries.Count(e=>ExplorerFiles.Matches(e,1,"2700x"))==1,"Numeric x wildcard and MP3 filter");
        Check(entries.Count(e=>ExplorerFiles.Matches(e,0,"four seasons"))==2,"Case-insensitive name search");
        Check(entries.Count(e=>ExplorerFiles.Matches(e,2,"2700?"))==1,"Question wildcard and MP4 filter");
        Check(entries.Count(e=>ExplorerFiles.Matches(e,ExplorerFiles.FolderFilter,""))==1,"Folder filter");
        Check(entries.Count(e=>ExplorerFiles.Matches(e,ExplorerFiles.TextFilter,"歌詞"))==1,"Text filter");
        Check(ExplorerPreview.ReadText(lyrics)=="日本語歌詞","UTF-8 preview");
        string legacy=Path.Combine(dir,"cp932.txt");File.WriteAllText(legacy,"春夏秋冬",System.Text.Encoding.GetEncoding(932));
        Check(ExplorerPreview.ReadText(legacy)=="春夏秋冬","CP932 preview");
        string renamed=ExplorerFiles.RenameTarget(song,"新しい名前");
        Check(renamed.EndsWith(".mp3"),"Extension stays");
        ExplorerFiles.ValidatePairs(new[]{song},new[]{renamed},true);ExplorerFiles.Move(song,renamed);
        Check(File.Exists(renamed)&&!File.Exists(song),"Rename");
        string copy=Path.Combine(dir,"copy.mp3");ExplorerFiles.Copy(renamed,copy);
        Check(File.ReadAllText(copy)=="audio","Copy");
        bool refused=false;try{ExplorerFiles.Copy(renamed,copy);}catch(IOException){refused=true;}Check(refused,"No overwrite");
        File.WriteAllText(Path.Combine(folder,"Info.dat"),"map");string destination=Path.Combine(dir,"譜面コピー");ExplorerFiles.Copy(folder,destination);
        Check(File.ReadAllText(Path.Combine(destination,"Info.dat"))=="map","Directory copy");
        refused=false;try{ExplorerFiles.ValidatePairs(new[]{folder},new[]{Path.Combine(folder,"child")},false);}catch(IOException){refused=true;}Check(refused,"Reject copy into itself");
        Check(ExplorerFiles.Remap(Path.Combine(folder,"Info.dat"),folder,destination)==Path.Combine(destination,"Info.dat"),"Registered descendant remaps");
        var settings=new Settings{ExplorerExpanded=true,ExplorerTab=0,ExplorerTextApp=@"C:\test.exe"};
        settings.ExplorerLocations.Add(new ExplorerLocation{Name="音源",Path=dir,Filter=1,NameFilter="HLD",SortColumn=1,SortDescending=true,ColumnWidths=new[]{315,110,140,90,75},CurrentFolder=dir,SelectedPaths=new[]{renamed},TopPath=renamed,TopIndex=3});
        settings.ExplorerLocations.Add(new ExplorerLocation{Name="歌詞",Path=dir,Filter=4,NameFilter="歌詞",SortColumn=2,ColumnWidths=new[]{190,80,170,70,90}});
        var ser=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var f=new MemoryStream()){ser.Serialize(f,settings);f.Position=0;var saved=(Settings)ser.Deserialize(f);Check(saved.ExplorerExpanded&&saved.ExplorerLocations[0].Path==dir&&saved.ExplorerTextApp==settings.ExplorerTextApp,"Settings round trip");
            var a=saved.ExplorerLocations[0];var b=saved.ExplorerLocations[1];
            Check(a.Filter==1&&a.NameFilter=="HLD"&&a.SortColumn==1&&a.SortDescending&&a.ColumnWidths[0]==315&&a.SelectedPaths.SequenceEqual(new[]{renamed})&&a.TopIndex==3&&a.TopPath==renamed,"First tab persisted");
            Check(b.Filter==4&&b.NameFilter=="歌詞"&&b.SortColumn==2&&!b.SortDescending&&b.ColumnWidths[0]==190,"Same folder, independent second tab");
        }
        var ordered=new[]{new ExplorerEntry{Name="B",MapStatus=2,Modified=new DateTime(2020,1,1)},new ExplorerEntry{Name="A",MapStatus=3,Modified=new DateTime(2022,1,1)},new ExplorerEntry{Name="C",MapStatus=0,Modified=new DateTime(2021,1,1)}};
        Check(ExplorerFiles.Sort(ordered,0,false).Select(e=>e.Name).SequenceEqual(new[]{"A","B","C"}),"Name ascending");
        Check(ExplorerFiles.Sort(ordered,0,true).Select(e=>e.Name).SequenceEqual(new[]{"C","B","A"}),"Name descending");
        Check(ExplorerFiles.Sort(ordered,1,false).Select(e=>e.Name).SequenceEqual(new[]{"C","B","A"})&&ExplorerFiles.Sort(ordered,1,true).Select(e=>e.Name).SequenceEqual(new[]{"A","B","C"}),"Status sorting");
        Check(ExplorerFiles.Sort(ordered,2,false).Select(e=>e.Name).SequenceEqual(new[]{"B","C","A"})&&ExplorerFiles.Sort(ordered,2,true).Select(e=>e.Name).SequenceEqual(new[]{"A","C","B"}),"Date sorting");
        using(var host=new Form{Width=850,Height=650,ShowInTaskbar=false})
        using(var audio=new AudioMiniPlayer())
        using(var panel=new ExplorerPane(settings,delegate{},delegate{},delegate{return true;},delegate{return true;},delegate{},delegate{},audio)){
            host.Controls.Add(panel);audio.Dock=DockStyle.Bottom;audio.Height=113;host.Controls.Add(audio);host.Show();Application.DoEvents();
            var list=Descendants(panel).OfType<ListView>().Single();
            WaitUntil(()=>list.Items.Count==0||list.Items.Count==1);
            var find=Descendants(panel).OfType<TextBox>().Single(x=>x.Text=="HLD");
            find.Text="2700x";panel.SaveCurrentView();
            Check(settings.ExplorerLocations[0].NameFilter=="2700x","Edited search persisted");
            Check(Descendants(panel).OfType<Button>().Any(x=>x.Text=="BAT編集"),"BAT edit action exists");
            Check(ExplorerPane.ScrollTarget(100,40,15,-2)==0&&ExplorerPane.ScrollTarget(100,40,15,-1)==25&&ExplorerPane.ScrollTarget(100,40,15,1)==55&&ExplorerPane.ScrollTarget(100,40,15,2)==85,"Explorer page navigation clamp");
            Check(ExplorerPane.ScrollTarget(5,0,15,2)==0&&ExplorerPane.ScrollTarget(100,80,15,1)==85,"Short and partial last page");
            var pageButtons=Descendants(panel).OfType<Button>().Where(x=>x.Name.StartsWith("ExplorerScroll")).OrderBy(x=>x.Name).ToArray();
            Check(pageButtons.Length==4&&pageButtons.All(x=>x.Visible)&&pageButtons.Select(x=>x.Top).Distinct().Count()==4,"Four vertical explorer page buttons");
            // Fill the actual ListView with harmless fixture entries. Scroll without selecting or unchecking.
            list.Items.Clear();for(int i=0;i<100;i++)list.Items.Add(new ListViewItem("row "+i){Tag="fixture-"+i});
            list.Items[6].Selected=true;list.Items[8].Selected=true;
            pageButtons[3].PerformClick();Application.DoEvents();Check(list.TopItem.Index>0&&list.Items[99].Bounds.Top<list.ClientSize.Height,"Scroll to final row");
            pageButtons[0].PerformClick();Application.DoEvents();Check(list.TopItem.Index==0,"Scroll to first row");
            pageButtons[2].PerformClick();Application.DoEvents();Check(list.TopItem.Index>0,"Page down");
            pageButtons[1].PerformClick();Application.DoEvents();Check(list.TopItem.Index==0,"Page up");
            Check(list.SelectedItems.Cast<ListViewItem>().Select(x=>x.Index).SequenceEqual(new[]{6,8}),"Scrolling preserves selection");
            find.Text="2700x ";find.Text="2700x";

            Check(Descendants(host).OfType<AudioMiniPlayer>().Count()==1&&!Descendants(panel).OfType<AudioMiniPlayer>().Any(),"Player lives outside folding explorer");
            var repeat=Descendants(audio).OfType<Button>().Single(x=>x.Text=="1回再生");repeat.PerformClick();Check(repeat.Text=="リピート","Repeat mode");repeat.PerformClick();Check(repeat.Text=="1回再生","Single mode");
            Check(list.Columns[0].Width==315&&list.Columns[1].Text.EndsWith("▼"),"First tab controls restored");
            Descendants(panel).OfType<Button>().Single(x=>x.Text=="歌詞").PerformClick();
            Check(list.Columns[0].Width==190&&list.Columns[2].Text.EndsWith("▲"),"Second tab controls restored");
            WaitUntil(()=>list.Items.Count==1&&list.Items[0].Text=="歌詞.txt");
            list.Columns[0].Width=245;
            list.Items[0].Selected=true;
            panel.SaveCurrentView();panel.Visible=false;Application.DoEvents();panel.Visible=true;panel.OpenCurrent();
            Check(list.Columns[0].Width==245&&list.SelectedItems.Count==1,"Fold preserves width and selection");
            var selected=list.SelectedItems[0].Tag;
            Descendants(panel).OfType<Button>().Single(x=>x.Text=="開く").PerformClick();
            Application.DoEvents();
            var textWindow=Application.OpenForms.OfType<ExplorerPreview>().Single();
            Check(textWindow.Owner==null&&textWindow.ShowInTaskbar,"Preview is independent");
            textWindow.Close();Application.DoEvents();
            Check(list.SelectedItems.Count==1&&Equals(list.SelectedItems[0].Tag,selected),"Preview leaves selection intact");
            Descendants(panel).OfType<Button>().Single(x=>x.Text=="音源").PerformClick();
            Check(list.Columns[0].Width==315&&list.Columns[1].Text.EndsWith("▼")&&find.Text=="2700x","Original tab width, sort and name filter retained");
            Descendants(panel).OfType<Button>().Single(x=>x.Text=="歌詞").PerformClick();
            WaitUntil(()=>list.Items.Count==1&&list.Items[0].Text=="歌詞.txt");
            Check(list.Columns[0].Width==245&&list.SelectedItems.Count==1,"Same-folder tab restores its width and selection");
            host.Close();
        }
        using(var preview=new ExplorerPreview(lyrics,settings,delegate{},true)){Check(preview.Controls.Count>0,"Text preview controls created");}
        Console.WriteLine("Explorer tab settings, sorting, fold, independent text preview and file operations: PASS");
    }

    static void TestRenameHistory(string root){
        var config=new Settings();var rules=RenameHistory.Rules(config);
        RenameHistory.Remember(config,"[旧] ","");
        RenameHistory.Remember(config,"Dark","DARK");
        RenameHistory.Remember(config,"[旧] ","");
        RenameHistory.Remember(config,"dark","DARK");
        RenameHistory.Remember(config,"","ignored");
        Check(rules.Count==3&&rules[0].Search=="dark"&&rules[1].Search=="[旧] "&&rules[1].Replacement=="","Rules dedup exact case, recent-first, empty replacement");
        int saves=0;RenameRule selected=null;
        using(var form=new Form{Width=500,Height=120,ShowInTaskbar=false})
        using(var picker=new RenameRulePicker(config,()=>saves++,rule=>selected=rule)){
            form.Controls.Add(picker);form.Show();
            var combo=Descendants(picker).OfType<ComboBox>().Single();
            var remove=Descendants(picker).OfType<Button>().Single();
            Check(combo.Items.Count==4&&!remove.Enabled,"History dropdown has prompt plus three rules");
            combo.SelectedIndex=2;
            Check(selected!=null&&selected.Search=="[旧] "&&selected.Replacement==""&&remove.Enabled,"Choosing a rule restores both exact fields");
            remove.PerformClick();
            Check(rules.Count==2&&saves==1&&combo.SelectedIndex==0&&!remove.Enabled,"X removes only selected history and saves");
            Check(rules.All(x=>x.Search!="[旧] "),"Deleted rule removed, other rules retained");
            form.Close();
        }
        var xml=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var stream=new MemoryStream()){
            xml.Serialize(stream,config);stream.Position=0;
            var restored=(Settings)xml.Deserialize(stream);
            Check(restored.ExplorerRenameHistory.Count==2&&restored.ExplorerRenameHistory[0].Search=="dark"&&restored.ExplorerRenameHistory[1].Replacement=="DARK","Rename history settings round trip");
        }
        // Same saved substitution targets both file stems and whole folder names.
        string dir=Path.Combine(root,"rename-history");Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"Dark song.mp3"),folder=Path.Combine(dir,"Dark map");File.WriteAllText(file,"audio");Directory.CreateDirectory(folder);
        var rule2=rules.Single(x=>x.Search=="Dark");
        Check(Path.GetFileName(ExplorerFiles.RenameTarget(file,Path.GetFileNameWithoutExtension(file).Replace(rule2.Search,rule2.Replacement)))=="DARK song.mp3","File extension untouched");
        Check(Path.GetFileName(ExplorerFiles.RenameTarget(folder,Path.GetFileName(folder).Replace(rule2.Search,rule2.Replacement)))=="DARK map","Folder replacement");
        Console.WriteLine("Rename history picker, deletion, deduplication, XML persistence, file/folder rules: PASS");
    }
    static void TestFolderNameFilters(string root){
        foreach(string query in new[]{"[27001] 06","27001 06"}){
            foreach(string n in new[]{"Beat Sage [27001] 06","Beat Sage 27001 06","27001 曲名 06","[27001]曲名06","2700106","27001-06.mp3"})
                Check(ExplorerFiles.Matches(new ExplorerEntry{Name=n},0,query),"Ordered song number match: "+n);
            foreach(string n in new[]{"[27002] 06","[27001] 07","127001 06","270010 06","27001 106","27001 060","06 [27001]"})
                Check(!ExplorerFiles.Matches(new ExplorerEntry{Name=n},0,query),"No wrong song number match: "+n);
        }
        foreach(string id in new[]{"2701","27001","20270101"}){
            foreach(string other in new[]{"2701","27001","20270101"}){
                var entry=new ExplorerEntry{Name="Dark Tango ["+other+"] 06.mp3"};
                Check(ExplorerFiles.Matches(entry,0,id)==(id==other),"Exact bare series "+id+" vs "+other);
                Check(ExplorerFiles.Matches(entry,0,"["+id+"] 06")==(id==other),"Exact series and track "+id+" vs "+other);
            }
        }
        Check(ExplorerFiles.Matches(new ExplorerEntry{Name="Dark Tango [2701] 06"},0,"270x"),"Four-digit wildcard");
        Check(!ExplorerFiles.Matches(new ExplorerEntry{Name="Dark Tango [27001] 06"},0,"270x"),"Four-digit wildcard excludes five digits");
        string dir=Path.Combine(root,"folder-search");Directory.CreateDirectory(dir);
        string child=Path.Combine(dir,"Beat Sage [27001] song 06");
        Directory.CreateDirectory(child);Directory.CreateDirectory(Path.Combine(dir,"27001 07"));
        File.WriteAllText(Path.Combine(child,"Info.dat"),"map");File.WriteAllText(Path.Combine(child,"song.ogg"),"audio");
        var config=new Settings();var tab=new ExplorerLocation{Name="譜面",Path=dir,CurrentFolder=dir,NameFilter="[27001] 06"};
        config.ExplorerLocations.Add(tab);config.ExplorerLocations.Add(new ExplorerLocation{Name="別",Path=dir,NameFilter="27001 07"});
        using(var host=new Form{Width=850,Height=650,ShowInTaskbar=false})
        using(var audio=new AudioMiniPlayer())
        using(var panel=new ExplorerPane(config,delegate{},delegate{},delegate{return true;},delegate{return true;},delegate{},delegate{},audio)){
            host.Controls.Add(panel);host.Show();panel.OpenCurrent();
            var list=Descendants(panel).OfType<ListView>().Single();
            var find=Descendants(panel).OfType<TextBox>().Single(x=>x.Name=="NameFilter");
            Func<string,Button> button=name=>Descendants(panel).OfType<Button>().Single(x=>x.Text==name);
            Func<string,bool> oneRow=expected=>{if(!list.Enabled||list.Items.Count!=1)return false;var item=list.Items[0];return item!=null&&Equals(item.Tag,expected);};
            WaitUntil(()=>oneRow(child),"initial parent filter");
            Check(find.Text=="[27001] 06","Migrated parent name search");
            list.Items[0].Selected=true;button("開く").PerformClick();
            WaitUntil(()=>list.Enabled&&list.Items.Count==2&&find.Text=="","open child without filter");
            Console.WriteLine("Child filter clear: PASS");
            find.Text="Info";Check(list.Items.Count==1&&list.Items[0].Text=="Info.dat","Independent child search");
            button("↑").PerformClick();
            WaitUntil(()=>oneRow(child)&&find.Text=="[27001] 06","parent filter restored: up");
            button("↻").PerformClick();
            WaitUntil(()=>oneRow(child)&&find.Text=="[27001] 06","parent filter restored: refresh");
            list.Items[0].Selected=true;button("開く").PerformClick();
            WaitUntil(()=>list.Enabled&&list.Items.Count==1&&find.Text=="Info","child filter restored");
            button("←").PerformClick();
            WaitUntil(()=>oneRow(child)&&find.Text=="[27001] 06","parent filter restored: back");
            button("別").PerformClick();WaitUntil(()=>oneRow(Path.Combine(dir,"27001 07"))&&find.Text=="27001 07","other tab filter");
            button("譜面").PerformClick();WaitUntil(()=>oneRow(child)&&find.Text=="[27001] 06","parent filter restored: tab switch");
            panel.SaveCurrentView();host.Close();
        }
        tab.RememberName(dir,ExplorerFiles.Mp3Filter,"MP3 search");tab.RememberName(dir,ExplorerFiles.FolderFilter,"Folder search");
        Check(tab.NameFor(dir,0)=="[27001] 06"&&tab.NameFor(dir,1)=="MP3 search"&&tab.NameFor(dir,4)=="Folder search","Independent name queries per type");
        tab.RememberName(dir,1,"");Check(tab.NameFor(dir,1)==""&&tab.NameFor(dir,4)=="Folder search","Delete only current search");
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var stream=new MemoryStream()){
            serializer.Serialize(stream,config);stream.Position=0;
            var restored=(Settings)serializer.Deserialize(stream);
            Check(restored.ExplorerLocations[0].NameFor(dir)=="[27001] 06"&&restored.ExplorerLocations[0].NameFor(child)=="Info","Parent and child name filter persistence");
            Check(restored.ExplorerLocations[1].NameFor(dir)=="27001 07","Same folder different tab persistence");
        }
        Console.WriteLine("Folder name filters: ordered song numbers, descent clearing, up/back restoration, tab persistence: PASS");
    }

    static void TestFilterProfiles(string root){
        string folder=Path.Combine(root,"filter-profiles");Directory.CreateDirectory(folder);
        var sample=new byte[]{255,251,144,100}.Concat(new byte[800]).ToArray();
        string a=Path.Combine(folder,"a.mp3"),b=Path.Combine(folder,"b.mp3");
        File.WriteAllBytes(a,sample);File.WriteAllBytes(b,sample);
        foreach(string file in new[]{"movie.mp4","picture.PNG","picture.webp","notes.txt","other.bin"})File.WriteAllText(Path.Combine(folder,file),"");
        Directory.CreateDirectory(Path.Combine(folder,"maps"));
        var entries=ExplorerFiles.Read(folder);
        Check(entries.Count(e=>ExplorerFiles.Matches(e,0,""))==8,"No filters means all files, including uncategorized");
        Check(ExplorerFiles.FileType(new ExplorerEntry{Name="track.m4a"})==32&&ExplorerFiles.FileType(new ExplorerEntry{Name="track.wav"})==64,"Separate M4A/WAV filters");
        Check(ExplorerFiles.ToggleFilter(1,16)==16&&ExplorerFiles.ToggleFilter(16,16)==0,"Exclusive toggle switches and clears");
        var oldMulti=new ExplorerLocation{FilterMask=17};
        oldMulti.SortPreferences.Add(new ExplorerSortPreference{FilterMask=1,Column=2,Descending=true});
        Check(oldMulti.LoadFilter()==1&&oldMulti.SortFor(1).Column==2&&oldMulti.SortFor(1).Descending,"Old multiple-choice settings migrate to first category without losing sort");
        var config=new Settings();var tab=new ExplorerLocation{Name="音源",Path=folder,Filter=1,SortColumn=1,SortDescending=true};
        config.ExplorerLocations.Add(tab);config.ExplorerLocations.Add(new ExplorerLocation{Name="別タブ",Path=folder});
        Check(tab.LoadFilter()==ExplorerFiles.Mp3Filter&&tab.SortFor(1).Column==1&&tab.SortFor(1).Descending,"Legacy current sort migrated to MP3 profile");
        using(var host=new Form{Width=850,Height=650,ShowInTaskbar=false})
        using(var audio=new AudioMiniPlayer())
        using(var panel=new ExplorerPane(config,delegate{},delegate{},delegate{return true;},delegate{return true;},delegate{},delegate{},audio)){
            host.Controls.Add(panel);host.Show();panel.OpenCurrent();
            var list=Descendants(panel).OfType<ListView>().Single();
            WaitUntil(()=>list.Items.Count==2);
            Func<string,Button> button=name=>Descendants(panel).OfType<Button>().Single(x=>x.Text==name);
            Check(!Descendants(panel).OfType<Button>().Any(x=>x.Text=="全て"),"All button removed");
            Check(list.Items[0].Text=="a.mp3"&&list.Items[1].Text=="b.mp3","Initial tie order");
            // A status change would make b.mp3 jump to the first row on
            // descending status sort; keep it under the pointer instead.
            typeof(ExplorerPane).GetMethod("CycleMapStatus",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(panel,new object[]{b});
            WaitUntil(()=>panel.Enabled&&Mp3MapStatus.ReadState(b)==1);
            Check(list.Items[0].Text=="a.mp3"&&list.Items[1].Text=="b.mp3"&&list.Items[1].SubItems[1].Text==Mp3MapStatus.Label(1),"Map-status update leaves rows stable");
            button("画像のみ").PerformClick();
            Check(tab.FilterMask==16&&list.Items.Count==2&&list.Columns[0].Text.EndsWith("▲"),"Image-only profile switches from MP3");
            var click=typeof(ListView).GetMethod("OnColumnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            click.Invoke(list,new object[]{new ColumnClickEventArgs(2)});
            click.Invoke(list,new object[]{new ColumnClickEventArgs(2)});
            Check(tab.SortFor(16).Column==2&&tab.SortFor(16).Descending,"Image-only descending date sort");
            button("MP3のみ").PerformClick();
            Check(tab.FilterMask==1&&list.Items.Count==2&&list.Columns[1].Text.EndsWith("▼"),"Original MP3 profile restored");
            button("MP3のみ").PerformClick();
            Check(tab.FilterMask==0&&list.Items.Count==8,"Click active button to show all");
            button("MP4のみ").PerformClick();
            Check(tab.FilterMask==2&&list.Items.Count==1,"Video-only filter");
            button("フォルダのみ").PerformClick();
            Check(tab.FilterMask==4&&list.Items.Count==1,"Folder-only filter");
            button("テキストのみ").PerformClick();
            Check(tab.FilterMask==8&&list.Items.Count==1,"Text-only filter");
            button("画像のみ").PerformClick();
            Check(tab.FilterMask==16&&list.Items.Count==2&&list.Columns[2].Text.EndsWith("▼"),"Image-only profile restored");
            panel.SaveCurrentView();panel.Visible=false;panel.Visible=true;panel.OpenCurrent();
            Check(list.Columns[2].Text.EndsWith("▼")&&tab.FilterMask==16,"Collapse/expand preserves profile");
            host.Close();
        }
        var serializer=new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using(var stream=new MemoryStream()){
            serializer.Serialize(stream,config);stream.Position=0;
            var restored=((Settings)serializer.Deserialize(stream)).ExplorerLocations[0];
            Check(restored.LoadFilter()==16&&restored.SortFor(1).Column==1&&restored.SortFor(1).Descending&&restored.SortFor(16).Descending,"All filter profiles persisted across restart");
        }
        Check(config.ExplorerLocations[1].SortFor(16).Column==0,"Other tab retains independent sort");
        Console.WriteLine("Explorer exclusive filter toggle, per-type sort profiles and stable MP3 state update: PASS");
    }

    static void TestDownloadIds(string root){
        string original="@echo off\r\nset ID1=abc123\r\nSET \"ID2=\"\r\nset ID3=動画3のIDをここに入力\r\nset ID10=untouched\r\nrem set ID1=comment\r\nset ID=%ID1%\r\n";
        string result;System.Text.RegularExpressions.Group value;
        Check(DownloadIdFields.Applies("YT-DLP.BAT")&&!DownloadIdFields.Applies("another.bat"),"Only yt-dlp.bat quick controls");
        Check(DownloadIdFields.Find(original,1,out value)&&value.Value=="abc123","Initial ID value");
        Check(DownloadIdFields.Replace(original,2,"A0bC9",out result)&&result==original.Replace("SET \"ID2=\"","SET \"ID2=A0bC9\""),"Quoted ID only");
        Check(DownloadIdFields.Replace(original,3,"Z_12-3",out result)&&result==original.Replace("動画3のIDをここに入力","Z_12-3"),"Replace placeholder with YouTube ID including hyphen and underscore");
        Check(DownloadIdFields.Replace(original,1,"",out result)&&result==original.Replace("ID1=abc123","ID1="),"Clear ID");
        foreach(string invalid in new[]{"a b","あいう","a\r\nb","a!","Ａ１"})
            Check(!DownloadIdFields.Replace(original,1,invalid,out result)&&result==original,"Reject invalid YouTube ID character "+invalid);
        string pasted;
        foreach(string raw in new[]{"Ab_-12345XY","Ab_-12345XY\r\n","Ab_-12345XY\n","Ab_-12345XY\r","Ab_-12345XY\r\n\r\n"})
            Check(DownloadIdFields.TryPreparePaste(raw,out pasted)&&pasted=="Ab_-12345XY","Trailing copied line breaks ignored");
        foreach(string raw in new[]{"Ab\nCD","Ab CD","Ab!\r\n","\r\n"," https://youtu.be/Ab"})
            Check(!DownloadIdFields.TryPreparePaste(raw,out pasted),"Invalid or multi-line paste not inserted");
        Check(!DownloadIdFields.Replace(original+"set ID1=duplicate\r\n",1,"test",out result),"Duplicate assignment refused");
        Check(!DownloadIdFields.Replace("rem ID1=x\n",1,"test",out result),"Missing assignment refused");
        string path=Path.Combine(root,"yt-dlp.bat");
        File.WriteAllText(path,original,new System.Text.UTF8Encoding(false));
        Exception failure=null;
        using(var timer=new System.Windows.Forms.Timer{Interval=100}){
            timer.Tick+=delegate{
                var editor=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="yt-dlp.bat - BAT編集");
                if(editor==null)return;
                timer.Stop();
                var body=Descendants(editor).OfType<TextBox>().Single(x=>x.Multiline);
                try{
                    var boxes=Descendants(editor).OfType<DownloadIdBox>().OrderBy(x=>x.Name).ToArray();
                    Check(boxes.Length==3&&boxes[0].Text=="abc123"&&boxes[1].Text==""&&boxes[2].Text=="","Three initial quick controls");
                    Check(body.Text==original,"Opening preserves non-ASCII placeholder");
                    // Real WM_PASTE with the same CRLF that YouTube copies.
                    Clipboard.SetText("New_0-12\r\n");
                    boxes[0].SelectAll();boxes[0].Paste();
                    Check(boxes[0].Text=="New_0-12"&&Clipboard.GetText()=="New_0-12\r\n","Paste strips newline without changing clipboard");
                    Clipboard.SetText("a\r\nb");boxes[0].SelectAll();boxes[0].Paste();
                    Check(boxes[0].Text=="New_0-12","Multiple lines refused without modifying current ID");
                    Check(body.Text==original.Replace("ID1=abc123","ID1=New_0-12"),"Live body replacement");
                    boxes[1].Text="bad!";
                    Check(boxes[1].Text==""&&body.Text.Contains("SET \"ID2=\""),"Invalid edit never enters body");
                    boxes[2].Text="Last123";
                    body.Text=body.Text.Replace("New_0-12","Manual456");
                    Check(boxes[0].Text=="Manual456"&&boxes[2].Text=="Last123","Manual body edits reflected");
                    Descendants(editor).OfType<Button>().Single(x=>x.Text=="保存").PerformClick();
                    Check(File.ReadAllText(path)==original.Replace("abc123","Manual456").Replace("動画3のIDをここに入力","Last123"),"Saved IDs only");
                }catch(Exception ex){failure=ex;body.Text=File.ReadAllText(path);}
                editor.Close();
            };
            timer.Start();ExplorerPreview.EditScript(path,null,delegate{return true;});timer.Stop();
        }
        if(failure!=null)throw failure;
        Console.WriteLine("yt-dlp editor quick ID fields: PASS");
    }
    static void TestScriptWorkingDirectory(string root){
        string folder=Path.Combine(root,"BAT folder & 100% !");
        Directory.CreateDirectory(folder);
        string script=Path.Combine(folder,"test script.bat");
        File.WriteAllText(script,"@echo off\r\n> \"fixture.mp4\" echo video\r\n> \"cinema-video.json\" echo json\r\nexit /b 0\r\n",System.Text.Encoding.ASCII);
        var start=ExplorerFiles.ScriptStartInfo(script);
        Check(start.WorkingDirectory==folder,"Explorer BAT working directory");
        start.CreateNoWindow=true;
        using(var proc=Process.Start(start)){
            if(!proc.WaitForExit(15000)){proc.Kill();throw new Exception("BAT start timed out");}
            Check(proc.ExitCode==0,"BAT exit code "+proc.ExitCode);
        }
        Check(File.ReadAllText(Path.Combine(folder,"fixture.mp4")).Trim()=="video","Relative video created beside BAT");
        Check(File.ReadAllText(Path.Combine(folder,"cinema-video.json")).Trim()=="json","Relative JSON created beside BAT");
        Check(!File.Exists(Path.Combine(root,"fixture.mp4")),"No file in unrelated directory");
        Console.WriteLine("Explorer BAT relative outputs: PASS");
    }

    static void TestJunction(string root){
        string real=Path.Combine(root,"real-map"),alias=Path.Combine(root,"junction-map");
        Directory.CreateDirectory(real);
        using(var proc=Process.Start(new ProcessStartInfo{FileName="cmd.exe",Arguments="/d /c mklink /J "+AudioNormalizer.Quote(alias)+" "+AudioNormalizer.Quote(real),UseShellExecute=false,CreateNoWindow=true})){proc.WaitForExit();Check(proc.ExitCode==0,"Create junction test");}
        try{
            string file=Path.Combine(alias,"song.ogg"),moved=Path.Combine(alias,"new.ogg");
            File.WriteAllText(file,"audio");
            Check(JobPaths.Overlap(file,Path.Combine(real,"song.ogg")),"Resolve junction aliases for job locks");
            ExplorerFiles.ValidatePairs(new[]{file},new[]{moved},true);ExplorerFiles.Move(file,moved);
            Check(File.Exists(Path.Combine(real,"new.ogg")),"Rename inside junction");
            ExplorerFiles.RejectTreeLinks(moved);File.Delete(JobPaths.Resolve(moved));Check(!File.Exists(moved),"Delete inside junction");
            bool rejected=false;try{ExplorerFiles.RejectLink(alias);}catch(IOException){rejected=true;}Check(rejected,"Protect link itself");
        }finally{Directory.Delete(alias);}
    }
    static void TestAudio(string root){
        Check(AudioNormalizer.IsAudio("x.ogg")&&AudioNormalizer.IsAudio("X.FLAC")&&!AudioNormalizer.IsAudio("x.mp4"),"Audio formats");
        Check(AudioNormalizer.Field("{\"input_i\": \"-19.50\"}","input_i")=="-19.50","Loudnorm result parser");
        string ffmpeg,ffprobe;
        try{ffmpeg=AudioNormalizer.FindTool("ffmpeg");ffprobe=AudioNormalizer.FindTool("ffprobe");}
        catch(FileNotFoundException){Console.WriteLine("FFmpeg unavailable: skipping codec integration test");return;}
        TestM4a(root,ffmpeg,ffprobe);
        string folder=Path.Combine(root,"audio"),nested=Path.Combine(folder,"nested");Directory.CreateDirectory(nested);
        string wav=Path.Combine(folder,"音量.wav"),ogg=Path.Combine(nested,"音量.ogg"),bad=Path.Combine(nested,"invalid.mp3");
        var token=System.Threading.CancellationToken.None;
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-f","lavfi","-i","sine=frequency=440:duration=4","-c:a","pcm_s16le",wav},token);
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-i",wav,"-c:a","libvorbis","-metadata","comment=keepme",ogg},token);
        File.WriteAllText(bad,"invalid");
        Check(AudioNormalizer.Collect(folder).Count()==3,"Recursive audio collection");
        AudioNormalizer.NormalizeOne(wav,ffmpeg,ffprobe,Console.WriteLine);
        AudioNormalizer.NormalizeOne(ogg,ffmpeg,ffprobe,Console.WriteLine);
        string meta=AudioNormalizer.RunTool(ffprobe,new[]{"-v","error","-show_entries","stream_tags=comment","-of","csv=p=0",ogg},token);
        Check(meta.Contains("keepme"),"Ogg comment preserved");
        string numbered=Path.Combine(folder,"Numbered [2701] 01.mp3");
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-i",wav,"-af","volume=0.25","-c:a","libmp3lame","-metadata","NUMBER=[2701]",numbered},token);
        AudioNormalizer.NormalizeOne(numbered,ffmpeg,ffprobe,Console.WriteLine);
        Check(M4aConverter.ReadNumber(ffprobe,numbered)=="[2701]","MP3 normalization preserves NUMBER");

        bool rejected=false;try{AudioNormalizer.NormalizeOne(bad,ffmpeg,ffprobe,Console.WriteLine);}catch(IOException){rejected=true;}
        Check(rejected&&File.ReadAllText(bad)=="invalid","Invalid audio is not overwritten");
    }

    static void TestM4a(string root,string ffmpeg,string ffprobe){
        string folder=Path.Combine(root,"m4a");Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"変換 テスト.m4a"),art=Path.Combine(folder,"art.jpg");
        using(var img=new System.Drawing.Bitmap(32,32)){using(var g=System.Drawing.Graphics.FromImage(img))g.Clear(System.Drawing.Color.Orange);img.Save(art,System.Drawing.Imaging.ImageFormat.Jpeg);}
        var token=System.Threading.CancellationToken.None;
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-f","lavfi","-i","sine=frequency=440:duration=2","-i",art,"-map","0:a:0","-map","1:v:0","-c:a","aac","-c:v","copy","-disposition:v","attached_pic","-metadata","title=日本語","-metadata","artist=歌手","-metadata","album=アルバム","-metadata","album_artist=アルバム歌手","-metadata","composer=作曲","-metadata","track=01/10","-metadata","disc=1/2","-metadata","comment=⚠️ 確認","-metadata","lyrics=歌詞",path},token);
        byte[] original=File.ReadAllBytes(path);
        string target=M4aConverter.ConvertOne(path,ffmpeg,ffprobe,Console.WriteLine);
        Check(target==Path.ChangeExtension(path,".mp3")&&File.ReadAllBytes(path).SequenceEqual(original),"Same-folder MP3 and original retained");
        string meta=AudioNormalizer.RunTool(ffprobe,new[]{"-v","error","-show_entries","stream=bit_rate:stream_disposition=attached_pic:format_tags","-of","json",target},token);
        Check(meta.Contains("320000")&&meta.Contains("アルバム歌手")&&meta.Contains("歌詞")&&meta.Contains("⚠️ 確認"),"320 kbps with tags");
        byte[] saved=File.ReadAllBytes(target);bool rejected=false;try{M4aConverter.ConvertOne(path,ffmpeg,ffprobe,Console.WriteLine);}catch(IOException){rejected=true;}
        Check(rejected&&saved.SequenceEqual(File.ReadAllBytes(target)),"MP3 collision never overwrites");
        using(var cover=AudioMiniPlayer.ReadArtwork(path,token))Check(cover!=null&&cover.Width==32&&cover.Height==32,"M4A embedded artwork read");
        using(var cover=AudioMiniPlayer.ReadArtwork(target,token))Check(cover!=null&&cover.Width==32&&cover.Height==32,"MP3 embedded artwork read");
        string wav=Path.Combine(folder,"wave.wav");AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-i",path,"-map","0:a:0","-c:a","pcm_s16le",wav},token);
        byte[] wave=File.ReadAllBytes(wav);
        string queue=Path.Combine(folder,"queue");Directory.CreateDirectory(queue);
        Check(BmaxClient.StageItems(new LauncherJob{Inputs=new[]{path,wav,target}},queue).Count==24,"BMAX mixed inputs eight attempts each");
        Check(Directory.GetFiles(Path.Combine(queue,"sources"),"*.mp3",SearchOption.AllDirectories).Length==3&&File.ReadAllBytes(wav).SequenceEqual(wave)&&File.ReadAllBytes(path).SequenceEqual(original),"BMAX stages only MP3 and preserves source bytes");
        string custom=Path.Combine(folder,"Numbered [2702] 01.m4a");
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-f","lavfi","-i","sine=frequency=440:duration=2","-c:a","aac","-movflags","use_metadata_tags","-metadata","NUMBER=[2702]",custom},token);
        Check(M4aConverter.ReadNumber(ffprobe,custom)=="[2702]","M4A custom NUMBER source");
        string converted=M4aConverter.ConvertOne(custom,ffmpeg,ffprobe,Console.WriteLine);
        Check(M4aConverter.ReadNumber(ffprobe,converted)=="[2702]","M4A conversion preserves NUMBER");
        string bare=Path.Combine(folder,"bare.m4a");
        AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-f","lavfi","-i","sine=frequency=440:duration=2","-c:a","aac",bare},token);
        string bareMp3=M4aConverter.ConvertOne(bare,ffmpeg,ffprobe,Console.WriteLine);
        Check(File.Exists(bareMp3)&&M4aConverter.ReadNumber(ffprobe,bareMp3)==null,"M4A without artwork or NUMBER is allowed");
        Console.WriteLine("M4A 320kbps, Japanese tags, album art, BMAX staging and collision protection: PASS");
    }

    static IEnumerable<Control> Descendants(Control root){
        foreach(Control child in root.Controls){yield return child;foreach(Control nested in Descendants(child))yield return nested;}
    }
    static void WaitUntil(Func<bool> condition,string label="Explorer asynchronous load completed"){
        var timer=Stopwatch.StartNew();
        while(!condition()&&timer.ElapsedMilliseconds<10000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
        if(!condition())Console.Error.WriteLine("WaitUntil timed out: "+label);
        Check(condition(),label);
    }

    static byte[] EncodeSize(int n,bool sync){
        var b=new byte[4];for(int i=3;i>=0;i--){b[i]=(byte)(n&(sync?127:255));n>>=sync?7:8;}return b;
    }
    static byte[] RawFrame(string id,byte[] data,bool sync){
        return System.Text.Encoding.ASCII.GetBytes(id).Concat(EncodeSize(data.Length,sync)).Concat(new byte[2]).Concat(data).ToArray();
    }
    static byte[] AudioAndTail(string path){
        var bytes=File.ReadAllBytes(path);
        int offset=10+((bytes[6]<<21)|(bytes[7]<<14)|(bytes[8]<<7)|bytes[9]);
        return bytes.Skip(offset).ToArray();
    }
    static void TestMp3Status(string root){
        // Synthetic audio segment plus ID3v1 trailer: verify all byte ranges
        // outside the selected COMM are preserved, not an audio decode test.
        var audio=new byte[]{255,251,144,100}.Concat(Enumerable.Range(0,650).Select(x=>(byte)(x%256))).Concat(new byte[128]).ToArray();
        Check(Mp3MapStatus.Next("日本語メモ")=="; 日本語メモ","New planned marker");
        Check(Mp3MapStatus.Next("; 日本語メモ")==": 日本語メモ","Planned to created");
        Check(Mp3MapStatus.State(": 日本語メモ")==2&&Mp3MapStatus.State(":: 日本語メモ")==3&&Mp3MapStatus.State("☠ 日本語メモ")==5,"Legacy markers retain original meaning");
        Check(Mp3MapStatus.Next(": 日本語メモ")==":: 日本語メモ","Second marker");
        Check(Mp3MapStatus.Next(":: 日本語メモ")=="::: 日本語メモ","Completed marker");
        Check(Mp3MapStatus.Next("::: 日本語メモ")=="☠ 日本語メモ","Skull marker");
        Check(Mp3MapStatus.Next("☠ 日本語メモ")=="日本語メモ","Reset marker only");
        foreach(int version in new[]{3,4}){
            string path=Path.Combine(root,"status-v"+version+".mp3");
            var title=RawFrame("TIT2",new byte[]{0}.Concat(System.Text.Encoding.ASCII.GetBytes("Keep title")).ToArray(),version==4);
            var art=RawFrame("APIC",Enumerable.Range(0,500).Select(x=>(byte)(x%256)).ToArray(),version==4);
            var named=RawFrame("COMM",new byte[]{0,101,110,103}.Concat(System.Text.Encoding.ASCII.GetBytes("iTunNORM\0unchanged")).ToArray(),version==4);
            var comment=RawFrame("COMM",new byte[]{1,106,112,110,255,254,0,0,255,254}.Concat(System.Text.Encoding.Unicode.GetBytes("日本語メモ")).ToArray(),version==4);
            var data=title.Concat(art).Concat(named).Concat(comment).Concat(new byte[100]).ToArray();
            File.WriteAllBytes(path,new byte[]{73,68,51,(byte)version,0,0}.Concat(EncodeSize(data.Length,true)).Concat(data).Concat(audio).ToArray());
            var expected=new[]{"; 日本語メモ",": 日本語メモ",":: 日本語メモ","::: 日本語メモ","☠ 日本語メモ","日本語メモ"};
            for(int i=0;i<expected.Length;i++){
                Check(Mp3MapStatus.Cycle(path)==expected[i],"Cycle return v"+version);
                Check(Mp3MapStatus.ReadComment(path)==expected[i],"Cycle persistence v"+version);
                Check(Mp3MapStatus.ReadState(path)==(i+1)%6,"Saved state");
                Check(AudioAndTail(path).SequenceEqual(audio),"Audio bytes unchanged");
                Check(File.ReadAllBytes(path).Skip(10).Take(title.Length+art.Length+named.Length).SequenceEqual(title.Concat(art).Concat(named)),"Noncomment frames retained exactly");
            }
        }
        string untagged=Path.Combine(root,"untagged.mp3");File.WriteAllBytes(untagged,audio);
        Check(Mp3MapStatus.Cycle(untagged)=="; ","Create ID3 comment");
        Check(AudioAndTail(untagged).SequenceEqual(audio),"Tagless audio preserved");
        string unsupported=Path.Combine(root,"unsupported.mp3");
        var original=new byte[]{73,68,51,4,0,128,0,0,0,0}.Concat(audio).ToArray();
        File.WriteAllBytes(unsupported,original);bool rejected=false;
        try{Mp3MapStatus.Cycle(unsupported);}catch(IOException){rejected=true;}
        Check(rejected&&File.ReadAllBytes(unsupported).SequenceEqual(original),"Unsupported tag untouched");
        Console.WriteLine("MP3 map status cycle, ID3v2.3/v2.4, Japanese comment and lossless bytes: PASS");
    }

}
