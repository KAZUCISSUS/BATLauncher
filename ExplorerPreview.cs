using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Forms.Integration;
using MediaElement=System.Windows.Controls.MediaElement;
using MediaState=System.Windows.Controls.MediaState;

// The quick editor only changes a unique SET assignment, not references such
// as %ID1%, comments, ID10, or unrelated variables. The original body remains
// authoritative, including placeholders which are not valid ASCII YouTube IDs.
internal static class DownloadIdFields {
    internal static bool Applies(string path){return Path.GetFileName(path).Equals("yt-dlp.bat",StringComparison.OrdinalIgnoreCase);}
    internal static bool IsValid(string value){return value!=null&&Regex.IsMatch(value,@"\A[A-Za-z0-9_-]*\z");}
    internal static bool TryPreparePaste(string clipboard,out string id){
        // YouTube Studio may append CRLF/LF to a copied ID. Drop only trailing
        // line terminators; never join multiple IDs or strip other characters.
        id=clipboard==null?null:clipboard.TrimEnd('\r','\n');
        return !String.IsNullOrEmpty(id)&&IsValid(id);
    }
    internal static bool Find(string body,int number,out Group value){
        if(number<1||number>3)throw new ArgumentOutOfRangeException("number");
        string key="ID"+number;
        var matches=Regex.Matches(body,@"(?im)^[ \t]*@?set[ \t]+(?:"""+key+@"=(?<v>[^\r\n""]*)""[ \t]*|"+key+@"=(?<v>[^\r\n]*))(?=\r?$)");
        value=matches.Count==1?matches[0].Groups["v"]:null;
        return value!=null;
    }
    internal static bool Replace(string body,int number,string input,out string result){
        result=body;Group value;
        if(!IsValid(input)||!Find(body,number,out value))return false;
        result=body.Substring(0,value.Index)+input+body.Substring(value.Index+value.Length);
        return true;
    }
}

internal sealed class DownloadIdBox:TextBox {
    internal DownloadIdBox(){
        Multiline=false;AcceptsReturn=false;AcceptsTab=false;ImeMode=ImeMode.Disable;
        Dock=DockStyle.Fill;BackColor=Color.FromArgb(32,40,53);ForeColor=Color.White;
        Font=new Font("Consolas",11);Margin=new Padding(0,6,8,3);
    }
    protected override void OnKeyPress(KeyPressEventArgs e){
        if(!Char.IsControl(e.KeyChar)&&!DownloadIdFields.IsValid(e.KeyChar.ToString()))e.Handled=true;
        base.OnKeyPress(e);
    }
    void PasteId(){
        try{
            string id;
            if(!Clipboard.ContainsText()||!DownloadIdFields.TryPreparePaste(Clipboard.GetText(),out id))return;
            // Insert only the validated value, never change the clipboard.
            SelectedText=id;
        }catch(System.Runtime.InteropServices.ExternalException){ }
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
        if(keyData==(Keys.Control|Keys.V)||keyData==(Keys.Shift|Keys.Insert)){
            PasteId();return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==0x0302){PasteId();return;} // WM_PASTE: context menu, Paste()
        base.WndProc(ref m);
    }
}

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
    internal static void EditScript(string path,Form owner,Func<string[],bool> approve){
        using(var editor=new Form{Text=Path.GetFileName(path)+" - BAT編集",Size=new Size(740,570),MinimumSize=new Size(420,300),StartPosition=FormStartPosition.CenterParent,BackColor=Color.FromArgb(21,26,35),ForeColor=Color.White,Font=new Font("Yu Gothic UI",11),TopMost=owner!=null&&owner.TopMost}){
            byte[] original=File.ReadAllBytes(path);
            if(original.Length>4*1024*1024)throw new IOException("4 MBを超えるBATは外部アプリで編集してください。");
            Encoding encoding=new UTF8Encoding(false,true);int bom=0;
            if(original.Length>=3&&original[0]==239&&original[1]==187&&original[2]==191){encoding=new UTF8Encoding(true,true);bom=3;}
            else if(original.Length>=2&&original[0]==255&&original[1]==254){encoding=new UnicodeEncoding(false,true,true);bom=2;}
            else if(original.Length>=2&&original[0]==254&&original[1]==255){encoding=new UnicodeEncoding(true,true,true);bom=2;}
            string decoded;
            try{decoded=encoding.GetString(original,bom,original.Length-bom);}
            catch(DecoderFallbackException){if(bom!=0)throw;encoding=Encoding.GetEncoding(932,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);decoded=encoding.GetString(original);}
            if(decoded.IndexOf('\0')>=0)throw new IOException("テキストとして読み込めません。");
            string newline=decoded.Contains("\r\n")?"\r\n":decoded.Contains("\n")?"\n":decoded.Contains("\r")?"\r":"\r\n";
            bool quickIds=DownloadIdFields.Applies(path);
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=quickIds?3:2,Padding=new Padding(8)};
            grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            if(quickIds)grid.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
            var body=new TextBox{Dock=DockStyle.Fill,Multiline=true,AcceptsTab=true,AcceptsReturn=true,WordWrap=false,ScrollBars=ScrollBars.Both,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White,Font=new Font("Consolas",11),MaxLength=4*1024*1024};
            body.Text=decoded.Replace("\r\n","\n").Replace("\r","\n").Replace("\n","\r\n");
            string baseline=body.Text;
            Func<bool> write=delegate{
                try{
                    if(body.Text==baseline)return true;
                    if(!approve(new[]{path}))return false;
                    ExplorerFiles.RejectLink(path);
                    if(!System.Linq.Enumerable.SequenceEqual(original,File.ReadAllBytes(path)))throw new IOException("外部で変更されています。再度開き直してください。");
                    var raw=encoding.GetBytes(body.Text.Replace("\r\n","\n").Replace("\r","\n").Replace("\n",newline));
                    var bytes=new byte[bom+raw.Length];if(bom>0)Array.Copy(original,bytes,bom);Array.Copy(raw,0,bytes,bom,raw.Length);
                    string tmp=Path.Combine(Path.GetDirectoryName(path),".BATLauncher-edit-"+Guid.NewGuid().ToString("N")+".tmp");
                    try{File.WriteAllBytes(tmp,bytes);if(!System.Linq.Enumerable.SequenceEqual(original,File.ReadAllBytes(path)))throw new IOException("保存直前に外部変更がありました。");File.Replace(tmp,path,null);}
                    finally{if(File.Exists(tmp))File.Delete(tmp);}
                    original=bytes;baseline=body.Text;return true;
                }catch(Exception e){MessageBox.Show(editor,e.Message,"BAT編集");return false;}
            };
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill};
            Action<string,Action> add=delegate(string label,Action cb){var b=new Button{Text=label,AutoSize=true,Height=38,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(32,40,53),ForeColor=Color.White};b.Click+=delegate{cb();};bar.Controls.Add(b);};
            add("保存",delegate{write();});add("選択範囲コピー",delegate{if(body.SelectionLength>0)Clipboard.SetText(body.SelectedText);});add("全文コピー",delegate{if(body.TextLength>0)Clipboard.SetText(body.Text);});add("← 戻る",editor.Close);
            editor.KeyPreview=true;editor.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.Control&&e.KeyCode==Keys.S){e.SuppressKeyPress=true;write();}};
            editor.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(body.Text==baseline)return;var answer=MessageBox.Show(editor,"変更内容を保存しますか？","BAT編集",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(answer==DialogResult.Cancel||(answer==DialogResult.Yes&&!write()))e.Cancel=true;};
            grid.Controls.Add(body,0,0);
            if(quickIds){
                var ids=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=6,RowCount=1,Margin=new Padding(0)};
                var boxes=new DownloadIdBox[3];var labels=new Label[3];
                bool syncing=false;
                Action refresh=delegate{
                    if(syncing)return;
                    syncing=true;
                    try{
                        for(int i=0;i<3;i++){
                            Group v;bool found=DownloadIdFields.Find(body.Text,i+1,out v);
                            bool valid=found&&DownloadIdFields.IsValid(v.Value);
                            string current=valid?v.Value:"";
                            boxes[i].Enabled=found;
                            labels[i].ForeColor=found&&valid?Color.White:Color.Gold;
                            if(boxes[i].Text!=current)boxes[i].Text=current;
                        }
                    }finally{syncing=false;}
                };
                for(int i=0;i<3;i++){
                    int number=i+1;
                    ids.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,43));
                    ids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                    var label=new Label{Text="ID"+number,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0)};
                    var box=new DownloadIdBox{ Name="ID"+number,AccessibleName="ID"+number };
                    labels[i]=label;boxes[i]=box;ids.Controls.Add(label,i*2,0);ids.Controls.Add(box,i*2+1,0);
                    box.TextChanged+=delegate{
                        if(syncing)return;
                        Group old;string next;
                        if(!DownloadIdFields.Find(body.Text,number,out old)||!DownloadIdFields.Replace(body.Text,number,box.Text,out next)){refresh();return;}
                        if(next==body.Text)return;
                        // Preserve the normal editor's undo history and other
                        // lines by replacing only the ID value selection.
                        syncing=true;
                        try{
                            int start=body.SelectionStart,length=body.SelectionLength;
                            int delta=box.Text.Length-old.Length;
                            body.Select(old.Index,old.Length);body.SelectedText=box.Text;
                            int adjusted=start>=old.Index+old.Length?start+delta:start;
                            body.Select(Math.Max(0,Math.Min(body.TextLength,adjusted)),Math.Min(length,Math.Max(0,body.TextLength-adjusted)));
                        }finally{syncing=false;}
                        refresh();
                    };
                    // Blank quick box can stand for a non-ASCII placeholder.
                    // Explicit Delete clears that assignment without altering
                    // it merely by opening the editor.
                    box.KeyDown+=delegate(object sender,KeyEventArgs e){
                        Group old;if((e.KeyCode==Keys.Delete||e.KeyCode==Keys.Back)&&box.TextLength==0&&DownloadIdFields.Find(body.Text,number,out old)&&old.Length>0){
                            body.Select(old.Index,old.Length);body.SelectedText="";e.SuppressKeyPress=true;refresh();
                        }
                    };
                }
                body.TextChanged+=delegate{refresh();};
                refresh();grid.Controls.Add(ids,0,1);
            }
            grid.Controls.Add(bar,0,quickIds?2:1);editor.Controls.Add(grid);editor.ShowDialog(owner);
        }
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
    readonly PictureBox artwork=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Margin=new Padding(3),BackColor=Color.Transparent,AccessibleName="アルバムアート"};
    readonly ToolTip artTip=new ToolTip();
    string source,temp;
    bool ready,closed,repeat;
    int generation;
    System.Threading.CancellationTokenSource pending;
    internal string SourcePath{get{return source;}}
    internal AudioMiniPlayer(){
        Dock=DockStyle.Fill;BackColor=LauncherSkin.Palette.Panel;ForeColor=LauncherSkin.Palette.Text;
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Margin=new Padding(0)};
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,24));grid.RowStyles.Add(new RowStyle(SizeType.Absolute,23));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.Controls.Add(title,0,0);grid.Controls.Add(seek,0,1);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,Margin=new Padding(0)};
        bar.Controls.Add(Button("▶",delegate{if(ready)media.Play();else if(source!=null)Open(source);}));
        bar.Controls.Add(Button("Ⅱ",delegate{if(ready)media.Pause();}));
        bar.Controls.Add(Button("■ 停止",Stop));
        var repeatButton=Button("1回再生",delegate{});repeatButton.Click+=delegate{repeat=!repeat;repeatButton.Text=repeat?"リピート":"1回再生";repeatButton.BackColor=repeat?LauncherSkin.Palette.Accent:LauncherSkin.Palette.Panel;};bar.Controls.Add(repeatButton);
        var volume=new TrackBar{Minimum=0,Maximum=100,Value=65,Width=85,TickStyle=TickStyle.None,AutoSize=false,Height=30};
        volume.Scroll+=delegate{media.Volume=volume.Value/100.0;};media.Volume=.65;bar.Controls.Add(volume);
        grid.Controls.Add(bar,0,2);
        var frame=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=new Padding(0)};
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,92));frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        frame.Controls.Add(artwork,0,0);frame.Controls.Add(grid,1,0);Controls.Add(frame);
        artTip.SetToolTip(artwork,"クリックでアルバムアートをクリップボードへコピー");
        artwork.Click+=delegate{CopyArtwork();};
        var artMenu=new ContextMenuStrip();var copy=artMenu.Items.Add("アルバムアートをコピー",null,delegate{CopyArtwork();});artMenu.Opening+=delegate{copy.Enabled=artwork.Image!=null;};artwork.ContextMenuStrip=artMenu;
        Disposed+=delegate{artMenu.Dispose();artTip.Dispose();};
        seek.Scroll+=delegate{if(ready&&media.NaturalDuration.HasTimeSpan)media.Position=TimeSpan.FromTicks(media.NaturalDuration.TimeSpan.Ticks*seek.Value/1000);};
        media.MediaOpened+=delegate{ready=true;seek.Enabled=media.NaturalDuration.HasTimeSpan;};
        media.MediaEnded+=delegate{try{if(repeat&&ready&&source!=null){media.Position=TimeSpan.Zero;media.Play();}else{media.Stop();seek.Value=0;}}catch{}};
        media.MediaFailed+=delegate{ready=false;seek.Enabled=false;title.Text="再生不可: "+(source==null?"":Path.GetFileName(source));};
        tick.Tick+=delegate{if(!ready||source==null||!media.NaturalDuration.HasTimeSpan)return;try{var duration=media.NaturalDuration.TimeSpan;var pos=media.Position;seek.Value=Math.Max(0,Math.Min(1000,(int)(1000*pos.TotalSeconds/Math.Max(.001,duration.TotalSeconds))));title.Text=pos.ToString(@"mm\:ss")+" / "+duration.ToString(@"mm\:ss")+"   "+Path.GetFileName(source);}catch{}};
        tick.Start();Disposed+=delegate{closed=true;Stop();tick.Dispose();};
    }
    Button Button(string text,Action action){var b=new SkinButton{Text=text,AutoSize=true,Height=LauncherSkin.Height(31),Margin=new Padding(2),FlatStyle=FlatStyle.Flat,ForeColor=LauncherSkin.Palette.Text,BackColor=LauncherSkin.Palette.Panel};b.Click+=delegate{try{action();}catch(Exception ex){title.Text=ex.Message;}};return b;}
    void CopyArtwork(){
        if(artwork.Image==null)return;
        try{using(var image=new Bitmap(artwork.Image))Clipboard.SetImage(image);}catch(Exception ex){title.Text="画像コピー失敗: "+ex.Message;}
    }
    void SetArtwork(Image image){var previous=artwork.Image;artwork.Image=image;artwork.Cursor=image==null?Cursors.Default:Cursors.Hand;if(previous!=null)previous.Dispose();}
    internal static Image ReadArtwork(string path,System.Threading.CancellationToken token){
        string tmp=Path.Combine(Path.GetTempPath(),"BATLauncher-cover-"+Guid.NewGuid().ToString("N")+".png");
        try{
            // Map only the attached image; ordinary video is not treated as artwork.
            string meta=AudioNormalizer.RunTool(AudioNormalizer.FindTool("ffprobe"),new[]{"-v","error","-select_streams","v","-show_entries","stream=index:stream_disposition=attached_pic","-of","json",path},token);
            var json=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(meta.Trim());
            var streams=json["streams"] as System.Collections.IEnumerable;
            if(streams==null)return null;string index=null;
            foreach(var row in streams){
                var stream=row as System.Collections.Generic.Dictionary<string,object>;object d,flag,i;
                if(stream!=null&&stream.TryGetValue("disposition",out d)&&d is System.Collections.Generic.Dictionary<string,object>&&((System.Collections.Generic.Dictionary<string,object>)d).TryGetValue("attached_pic",out flag)&&Convert.ToString(flag)=="1"&&stream.TryGetValue("index",out i)){index=Convert.ToString(i);break;}
            }
            if(index==null)return null;
            AudioNormalizer.RunTool(AudioNormalizer.FindTool("ffmpeg"),new[]{"-hide_banner","-loglevel","error","-nostdin","-n","-i",path,"-map","0:"+index,"-frames:v","1","-an",tmp},token);
            if(!File.Exists(tmp))return null;
            using(var img=Image.FromFile(tmp))return new Bitmap(img);
        }catch(OperationCanceledException){throw;}catch{return null;}
        finally{try{File.Delete(tmp);}catch{}}
    }
    internal void Stop(){
        generation++;SetArtwork(null);if(pending!=null){pending.Cancel();pending=null;}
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
            var art=await System.Threading.Tasks.Task.Run(()=>ReadArtwork(path,cts.Token));
            if(closed||id!=generation){if(art!=null)art.Dispose();}else SetArtwork(art);
        }catch(OperationCanceledException){}catch(Exception ex){if(!closed&&id==generation)title.Text="再生不可: "+ex.Message;}
        finally{
            if(decoded!=null)try{File.Delete(decoded);}catch{}
            if(pending==cts)pending=null;cts.Dispose();
        }
    }
}
