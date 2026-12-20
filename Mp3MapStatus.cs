using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

// Only the default ID3v2 COMM frame is rewritten. All other frames and the
// entire audio/trailing-tag byte range are copied unchanged, without encoding.
internal static class Mp3MapStatus {
    const int Limit=32*1024*1024;
    static readonly Encoding Latin=Encoding.GetEncoding(28591);
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static readonly Encoding LE=new UnicodeEncoding(false,false,true), BE=new UnicodeEncoding(true,false,true);
    internal static int State(string text){
        if(text==null)return 0;
        if(text.StartsWith("::: ",StringComparison.Ordinal))return 4;
        if(text.StartsWith(":: ",StringComparison.Ordinal))return 3;
        if(text.StartsWith(": ",StringComparison.Ordinal))return 2;
        if(text.StartsWith("; ",StringComparison.Ordinal))return 1;
        if(text.StartsWith("☠ ",StringComparison.Ordinal)||text.StartsWith("☠️ ",StringComparison.Ordinal))return 5;
        return 0;
    }
    internal static string Next(string comment){
        string text=comment??"";int state=State(text);
        if(state==1||state==2)text=text.Substring(2);else if(state==3)text=text.Substring(3);else if(state==4)text=text.Substring(4);else if(state==5)text=text.Substring(text.StartsWith("☠️ ",StringComparison.Ordinal)?3:2);
        return (state==0?"; ":state==1?": ":state==2?":: ":state==3?"::: ":state==4?"☠ ":"")+text;
    }
    internal static string Label(int state){return state==0?"□ 未処理":state==1?"◷ 作成予定":state==2?"☑ 作成":state==3?"☑ 絞込":state==4?"✓ 完成":state==5?"☠ 没":"? 未対応";}
    sealed class Tag {
        internal int Version=3,Revision=0,Padding=0;
        internal long AudioOffset;
        internal List<byte[]> Frames=new List<byte[]>();
        internal int CommentIndex=-1;
        internal string Comment="";
        internal byte[] Language=Encoding.ASCII.GetBytes("eng");
    }
    static byte[] ReadExact(Stream s,int count){
        byte[] result=new byte[count];int offset=0;
        while(offset<count){int n=s.Read(result,offset,count-offset);if(n==0)throw new IOException("ID3タグが途中で切れています。");offset+=n;}
        return result;
    }
    static int Size(byte[] bytes,int at,bool sync){
        long n=0;for(int i=0;i<4;i++){byte b=bytes[at+i];if(sync&&b>=128)throw new IOException("ID3サイズが不正です。");n=(n<<(sync?7:8))|b;}
        if(n>Limit)throw new IOException("ID3タグが大きすぎます。");return (int)n;
    }
    static byte[] SizeBytes(int n,bool sync){
        var b=new byte[4];int shift=sync?7:8,mask=sync?127:255;
        for(int i=3;i>=0;i--){b[i]=(byte)(n&mask);n>>=shift;}return b;
    }
    static bool Id(byte[] bytes,int at,string value){for(int i=0;i<value.Length;i++)if(bytes[at+i]!=(byte)value[i])return false;return true;}
    static bool IsFrameId(byte[] b,int at){for(int i=0;i<4;i++)if(!((b[at+i]>='A'&&b[at+i]<='Z')||(b[at+i]>='0'&&b[at+i]<='9')))return false;return true;}
    static string Decode(byte[] data,int start,int count,int encoding,bool big){
        if(count==0)return "";
        if(encoding==0)return Latin.GetString(data,start,count);
        if(encoding==3)return Utf8.GetString(data,start,count);
        if(encoding==2)return BE.GetString(data,start,count);
        if(encoding!=1)throw new IOException("コメントの文字コードが不明です。");
        if(count>=2&&data[start]==255&&data[start+1]==254){big=false;start+=2;count-=2;}
        else if(count>=2&&data[start]==254&&data[start+1]==255){big=true;start+=2;count-=2;}
        return (big?BE:LE).GetString(data,start,count);
    }
    static void ParseComment(Tag tag,byte[] f,int index){
        // Refuse special COMM frame formats instead of interpreting encrypted,
        // compressed, grouped, unsynchronised or read-only data incorrectly.
        if(f[9]!=0)throw new IOException("特殊なコメントフレームには対応していません。");
        if(f.Length<15)throw new IOException("コメントフレームが不正です。");
        int enc=f[10],step=enc==1||enc==2?2:1;
        if(enc>3||(tag.Version==3&&enc>1))throw new IOException("コメントの文字コードが不明です。");
        int start=14,end=start;
        while(end+step<=f.Length){if(f[end]==0&&(step==1||f[end+1]==0))break;end+=step;}
        if(end+step>f.Length)throw new IOException("コメントの区切りが不正です。");
        bool big=end-start>=2&&f[start]==254&&f[start+1]==255;
        string desc=Decode(f,start,end-start,enc,big);
        if(desc.Length!=0)return; // retain named comments e.g. iTunNORM byte-for-byte
        if(tag.CommentIndex>=0)throw new IOException("説明なしコメントが複数あるため安全に特定できません。");
        if((tag.Version==3&&(f[8]&32)!=0)||(tag.Version==4&&(f[8]&16)!=0))throw new IOException("読み取り専用コメントです。");
        tag.CommentIndex=index;tag.Language=f.Skip(11).Take(3).ToArray();
        tag.Comment=Decode(f,end+step,f.Length-end-step,enc,big);
    }
    static Tag ReadTag(FileStream f){
        var tag=new Tag();
        if(f.Length<4)throw new IOException("MP3ファイルが短すぎます。");
        f.Position=0;byte[] header=ReadExact(f,(int)Math.Min(10,f.Length));
        if(header.Length>=3&&Id(header,0,"ID3")){
            if(header.Length!=10||header[3]<3||header[3]>4||header[5]!=0)throw new IOException("ID3v2.3/v2.4の通常タグ以外は安全のため変更できません。");
            tag.Version=header[3];tag.Revision=header[4];int count=Size(header,6,true);
            if(10L+count>f.Length)throw new IOException("ID3タグサイズが不正です。");
            byte[] body=ReadExact(f,count);tag.AudioOffset=10L+count;
            int pos=0;
            while(pos<body.Length){
                if(body[pos]==0){if(body.Skip(pos).Any(b=>b!=0))throw new IOException("ID3パディングが不正です。");tag.Padding=body.Length-pos;break;}
                if(body.Length-pos<10||!IsFrameId(body,pos))throw new IOException("ID3フレームが不正です。");
                int n=Size(body,pos+4,tag.Version==4);
                if(n==0||n>body.Length-pos-10)throw new IOException("ID3フレームサイズが不正です。");
                byte[] raw=new byte[n+10];Buffer.BlockCopy(body,pos,raw,0,raw.Length);
                if(Id(raw,0,"COMM"))ParseComment(tag,raw,tag.Frames.Count);
                tag.Frames.Add(raw);pos+=raw.Length;
            }
        }
        if(tag.CommentIndex<0&&f.Length>=128){
            f.Position=f.Length-128;var old=ReadExact(f,128);
            if(Id(old,0,"TAG")){
                int length=old[125]==0&&old[126]!=0?28:30;
                tag.Comment=Latin.GetString(old,97,length).TrimEnd('\0',' ');
            }
        }
        return tag;
    }
    internal static string ReadComment(string path){
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))return ReadTag(f).Comment;
    }
    internal static int ReadState(string path){try{return State(ReadComment(path));}catch{return -1;}}
    static byte[] CommentFrame(Tag tag,string value){
        // UTF-16 with BOM for both v2.3 and v2.4, including the skull.
        byte[] content=LE.GetBytes(value);
        byte[] body=new byte[8+content.Length+2];
        body[0]=1;Buffer.BlockCopy(tag.Language,0,body,1,3);
        body[4]=255;body[5]=254; // empty description BOM + zero terminator
        body[8]=255;body[9]=254;Buffer.BlockCopy(content,0,body,10,content.Length);
        byte[] frame=new byte[10+body.Length];
        Buffer.BlockCopy(Encoding.ASCII.GetBytes("COMM"),0,frame,0,4);
        Buffer.BlockCopy(SizeBytes(body.Length,tag.Version==4),0,frame,4,4);
        Buffer.BlockCopy(body,0,frame,10,body.Length);return frame;
    }
    internal static string Cycle(string path){
        if(!Path.GetExtension(path).Equals(".mp3",StringComparison.OrdinalIgnoreCase))throw new IOException("MP3のみ対象です。");
        string temp=Path.Combine(Path.GetDirectoryName(path),".BATLauncher-tag-"+Guid.NewGuid().ToString("N")+".tmp");
        string value;
        try{
            // Hold a read handle denying writes while copying. File.Replace is
            // the final atomic operation, and failure must not delete the source.
            using(var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                var tag=ReadTag(source);value=Next(tag.Comment);
                source.Position=tag.AudioOffset;
                var mpeg=ReadExact(source,4);
                if(mpeg[0]!=255||(mpeg[1]&224)!=224||(mpeg[1]&6)==0||(mpeg[1]&24)==8)
                    throw new IOException("MPEG音声の開始位置を確認できません。変更しません。");
                var frame=CommentFrame(tag,value);
                if(tag.CommentIndex>=0)tag.Frames[tag.CommentIndex]=frame;else tag.Frames.Add(frame);
                int length=tag.Frames.Sum(x=>x.Length);
                if(length>Limit-1024)throw new IOException("ID3タグが大きすぎます。");
                // Retain existing padding when reasonable; include modest padding
                // so repeated marker clicks need not change the audio offset.
                int padding=Math.Min(tag.Padding,4096);length+=padding;
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    output.Write(new byte[]{73,68,51,(byte)tag.Version,(byte)tag.Revision,0},0,6);
                    output.Write(SizeBytes(length,true),0,4);
                    foreach(var raw in tag.Frames)output.Write(raw,0,raw.Length);
                    if(padding>0)output.Write(new byte[padding],0,padding);
                    source.Position=tag.AudioOffset;source.CopyTo(output);output.Flush(true);
                }
                // Verify the written comment before atomic replacement.
                if(ReadComment(temp)!=value)throw new IOException("コメントの検証に失敗しました。");
                File.Replace(temp,path,null);
            }
            return value;
        }finally{if(File.Exists(temp))try{File.Delete(temp);}catch{}}
    }
}
