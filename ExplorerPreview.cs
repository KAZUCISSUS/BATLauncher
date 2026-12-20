using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Windows.Forms.Integration;
using MediaElement=System.Windows.Controls.MediaElement;
using MediaState=System.Windows.Controls.MediaState;

internal sealed class ExplorerPreview : Form {
    readonly string path;
    readonly Settings settings;
    readonly Action save;
    readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer{Interval=400};
    MediaElement media;
    ElementHost host;
    TrackBar seek;
    Label status;
    bool changing,ready;
    internal string SourcePath{get{return path;}}
    internal ExplorerPreview(string file,Settings config,Action persist,bool textFile){
        path=file;settings=config;save=persist;
        Text=Path.GetFileName(file)+" - BAT Launcher";Size=new Size(680,textFile?570:500);MinimumSize=new Size(420,300);
        StartPosition=FormStartPosition.CenterParent;BackColor=Color.FromArgb(21,26,35);ForeColor=Color.White;Font=new Font("Yu Gothic UI",11);
        if(textFile)BuildText();else BuildMedia();
        FormClosed+=delegate{tick.Stop();tick.Dispose();if(media!=null){try{media.Stop();media.Close();}catch{}if(host!=null)host.Child=null;}};
    }
    Button ButtonFor(string text,Action action){var b=new Button{Text=text,AutoSize=true,Height=42,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Margin=new Padding(3)};b.Click+=delegate{try{action();}catch(Exception e){MessageBox.Show(this,e.Message,"BAT Launcher");}};return b;}
    void External(bool textFile){
        if(textFile&&!String.IsNullOrWhiteSpace(settings.ExplorerTextApp)){
            if(!File.Exists(settings.ExplorerTextApp))throw new IOException("設定したテキストアプリが見つかりません。");
            Process.Start(new ProcessStartInfo{FileName=settings.ExplorerTextApp,Arguments="\""+path+"\"",UseShellExecute=true});
        }else Process.Start(path);
    }
    internal static void EditScript(string path,Form owner){
        Process.Start(new ProcessStartInfo{FileName="notepad.exe",Arguments=AudioNormalizer.Quote(path),UseShellExecute=false});
    }
    void SetTextApp(){using(var d=new OpenFileDialog{Title="テキスト閲覧に使用するアプリ（EXE）",Filter="アプリ (*.exe)|*.exe",CheckFileExists=true})if(d.ShowDialog(this)==DialogResult.OK){settings.ExplorerTextApp=d.FileName;save();}}
    internal static string ReadText(string path){
        const int max=4*1024*1024;
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            if(f.Length>max)throw new IOException("4 MBを超えるテキストです。外部アプリで開いてください。");
            using(var m=new MemoryStream()){var buffer=new byte[65536];int read;while((read=f.Read(buffer,0,buffer.Length))>0){if(m.Length+read>max)throw new IOException("テキストが4 MBを超えています。");m.Write(buffer,0,read);}
                byte[] b=m.ToArray();
                try{using(var r=new StreamReader(new MemoryStream(b),new UTF8Encoding(false,true),true))return r.ReadToEnd();}
                catch(DecoderFallbackException){return Encoding.GetEncoding(932).GetString(b);}
            }
        }
    }
    void BuildText(){
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8)};
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,100));
        var body=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White,Font=new Font("Yu Gothic UI",11)};
        bool loaded=true;try{body.Text=ReadText(path);}catch(Exception e){body.Text=e.Message;loaded=false;}
        grid.Controls.Add(body,0,0);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true};
        var copy=ButtonFor("選択範囲コピー",delegate{if(body.SelectionLength>0)Clipboard.SetText(body.SelectedText);});copy.Enabled=loaded;bar.Controls.Add(copy);
        var all=ButtonFor("全文コピー",delegate{if(body.TextLength>0)Clipboard.SetText(body.Text);});all.Enabled=loaded;bar.Controls.Add(all);
        bar.Controls.Add(ButtonFor("外部で開く",delegate{External(true);}));bar.Controls.Add(ButtonFor("アプリ設定",SetTextApp));
        bar.Controls.Add(ButtonFor("既定アプリに戻す",delegate{settings.ExplorerTextApp="";save();}));bar.Controls.Add(ButtonFor("← 戻る",Close));
        grid.Controls.Add(bar,0,1);Controls.Add(grid);
    }
    void BuildMedia(){
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(8)};
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,34));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,41));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,100));
        host=new ElementHost{Dock=DockStyle.Fill,BackColor=Color.Black};
        media=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Stop,Stretch=System.Windows.Media.Stretch.Uniform,Volume=.65};
        host.Child=media;grid.Controls.Add(host,0,0);
        status=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Text="読み込み中…"};grid.Controls.Add(status,0,1);
        seek=new TrackBar{Dock=DockStyle.Fill,Minimum=0,Maximum=1000,TickStyle=TickStyle.None,Enabled=false};
        seek.Scroll+=delegate{if(ready&&!changing&&media.NaturalDuration.HasTimeSpan)media.Position=TimeSpan.FromSeconds(media.NaturalDuration.TimeSpan.TotalSeconds*seek.Value/1000.0);};grid.Controls.Add(seek,0,2);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};bar.Controls.Add(ButtonFor("再生",delegate{media.Play();}));bar.Controls.Add(ButtonFor("一時停止",delegate{media.Pause();}));bar.Controls.Add(ButtonFor("停止",delegate{media.Stop();}));bar.Controls.Add(ButtonFor("外部再生",delegate{External(false);}));
        bar.Controls.Add(new Label{Text="音量",AutoSize=true,Margin=new Padding(6,14,3,0)});
        var volume=new TrackBar{Minimum=0,Maximum=100,Value=65,Width=105,TickStyle=TickStyle.None};volume.Scroll+=delegate{media.Volume=volume.Value/100.0;};bar.Controls.Add(volume);bar.Controls.Add(ButtonFor("← 戻る",Close));
        grid.Controls.Add(bar,0,3);Controls.Add(grid);
        media.MediaOpened+=delegate{ready=true;seek.Enabled=media.NaturalDuration.HasTimeSpan;status.Text=Path.GetFileName(path);};
        media.MediaFailed+=delegate{ready=false;seek.Enabled=false;status.Text="再生できません。Windowsの対応形式・コーデックを確認するか外部再生を使用してください。";};
        media.MediaEnded+=delegate{media.Stop();};
        tick.Tick+=delegate{if(!ready||!media.NaturalDuration.HasTimeSpan)return;try{var duration=media.NaturalDuration.TimeSpan.TotalSeconds;var pos=media.Position.TotalSeconds;changing=true;seek.Value=Math.Max(0,Math.Min(1000,(int)(pos/Math.Max(.001,duration)*1000)));status.Text=media.Position.ToString(@"mm\:ss")+" / "+media.NaturalDuration.TimeSpan.ToString(@"mm\:ss")+"   "+Path.GetFileName(path);}catch{}finally{changing=false;}};
        Shown+=delegate{try{media.Source=new Uri(path);media.Play();tick.Start();}catch(Exception e){status.Text="再生できません: "+e.Message;}};
    }
}

internal sealed class AudioMiniPlayer:UserControl {
    readonly System.Windows.Media.MediaPlayer media=new System.Windows.Media.MediaPlayer();
    readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer{Interval=300};
    readonly Label title=new Label{Dock=DockStyle.Fill,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Text="音楽プレイヤー"};
    readonly TrackBar seek=new TrackBar{Dock=DockStyle.Fill,Minimum=0,Maximum=1000,TickStyle=TickStyle.None,Enabled=false,AutoSize=false};
    string source,temp;
    bool ready,closed;
    int generation;
    System.Threading.CancellationTokenSource pending;
    internal string SourcePath{get{return source;}}
    internal AudioMiniPlayer(){
        Dock=DockStyle.Fill;BackColor=Color.FromArgb(32,40,53);ForeColor=Color.White;
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Margin=new Padding(0)};
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,24));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,23));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.Controls.Add(title,0,0);grid.Controls.Add(seek,0,1);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0)};
        bar.Controls.Add(Button("▶",delegate{if(ready)media.Play();else if(source!=null)Open(source);}));
        bar.Controls.Add(Button("Ⅱ",delegate{if(ready)media.Pause();}));
        bar.Controls.Add(Button("■ 停止",Stop));
        var volume=new TrackBar{Minimum=0,Maximum=100,Value=65,Width=85,TickStyle=TickStyle.None,AutoSize=false,Height=30};
        volume.Scroll+=delegate{media.Volume=volume.Value/100.0;};media.Volume=.65;bar.Controls.Add(volume);
        grid.Controls.Add(bar,0,2);Controls.Add(grid);
        seek.Scroll+=delegate{if(ready&&media.NaturalDuration.HasTimeSpan)media.Position=TimeSpan.FromTicks(media.NaturalDuration.TimeSpan.Ticks*seek.Value/1000);};
        media.MediaOpened+=delegate{ready=true;seek.Enabled=media.NaturalDuration.HasTimeSpan;};
        media.MediaEnded+=delegate{try{media.Stop();}catch{}};
        media.MediaFailed+=delegate{ready=false;seek.Enabled=false;title.Text="再生不可: "+(source==null?"":Path.GetFileName(source));};
        tick.Tick+=delegate{if(!ready||source==null||!media.NaturalDuration.HasTimeSpan)return;try{var duration=media.NaturalDuration.TimeSpan;var pos=media.Position;seek.Value=Math.Max(0,Math.Min(1000,(int)(1000*pos.TotalSeconds/Math.Max(.001,duration.TotalSeconds))));title.Text=pos.ToString(@"mm\:ss")+" / "+duration.ToString(@"mm\:ss")+"   "+Path.GetFileName(source);}catch{}};
        tick.Start();Disposed+=delegate{closed=true;Stop();tick.Dispose();};
    }
    Button Button(string text,Action action){var b=new Button{Text=text,AutoSize=true,Height=31,Margin=new Padding(2),FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(32,40,53)};b.Click+=delegate{try{action();}catch(Exception ex){title.Text=ex.Message;}};return b;}
    internal void Stop(){
        generation++;if(pending!=null){pending.Cancel();pending=null;}
        ready=false;seek.Enabled=false;seek.Value=0;try{media.Stop();media.Close();}catch{}
        if(temp!=null){try{File.Delete(temp);}catch{}temp=null;}source=null;title.Text="音楽プレイヤー（停止）";
    }
    internal async void Open(string path){
        Stop();source=path;int id=generation;title.Text="読み込み中: "+Path.GetFileName(path);
        string decoded=null;
        var cts=new System.Threading.CancellationTokenSource();pending=cts;
        try{
            string ext=Path.GetExtension(path).ToLowerInvariant();
            // MP3/WAV are natively supported. Decode other formats to PCM to
            // avoid depending on the default association / Windows Ogg codecs.
            if(ext!=".mp3"&&ext!=".wav"){
                decoded=Path.Combine(Path.GetTempPath(),"BATLauncher-audio-"+Guid.NewGuid().ToString("N")+".wav");
                string ffmpeg=AudioNormalizer.FindTool("ffmpeg");
                string output=decoded;
                await System.Threading.Tasks.Task.Run(()=>AudioNormalizer.RunTool(ffmpeg,new[]{"-hide_banner","-loglevel","error","-nostdin","-n","-i",path,"-map","0:a:0","-vn","-c:a","pcm_s16le",output},cts.Token));
            }
            if(closed||id!=generation)return;
            temp=decoded;decoded=null;
            media.Open(new Uri(temp??path));media.Play();title.Text=Path.GetFileName(path);
        }catch(OperationCanceledException){}catch(Exception ex){if(!closed&&id==generation)title.Text="再生不可: "+ex.Message;}
        finally{
            if(decoded!=null)try{File.Delete(decoded);}catch{}
            if(pending==cts)pending=null;cts.Dispose();
        }
    }
}
