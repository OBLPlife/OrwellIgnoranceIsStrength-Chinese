using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Format-aware fallback for a compatible installation that differs from the
// reference build. Only the objects and texture regions we translate are edited.
internal static partial class OrwellZh {
    static void Require(bool ok, string reason) {
        if (!ok) throw new InvalidDataException(reason);
    }
    static int Big(byte[] b, int p) {
        return b[p] << 24 | b[p+1] << 16 | b[p+2] << 8 | b[p+3];
    }
    static void SetBig(byte[] b, int p, int v) {
        b[p]=(byte)(v>>24); b[p+1]=(byte)(v>>16); b[p+2]=(byte)(v>>8); b[p+3]=(byte)v;
    }
    static int Little(byte[] b,int p) { return BitConverter.ToInt32(b,p); }
    static int Zero(byte[] b, int p, int limit) {
        int end=Array.IndexOf(b,(byte)0,p,Math.Min(limit,b.Length-p));
        Require(end>=p,"缺少字符串结束符。");
        return end;
    }
    static bool Region(byte[] b, int start, int count) {
        return start>=0 && count>=0 && start<=b.Length-count;
    }
    static bool Equal(byte[] data, int start, byte[] key) {
        if (!Region(data,start,key.Length)) return false;
        for (int i=0;i<key.Length;++i) if (data[start+i]!=key[i]) return false;
        return true;
    }
    static byte[] Digest(byte[] data) {
        using (var s=SHA256.Create()) return s.ComputeHash(data);
    }
    static string Hex(byte[] data) {
        return BitConverter.ToString(Digest(data)).Replace("-","").ToLowerInvariant();
    }
    static byte[] Header(string file) {
        using (var s=File.OpenRead(file))
        using (var r=new BinaryReader(s)) return r.ReadBytes(65536);
    }
    static bool WindowsImage(byte[] h) {
        if (h.Length<64 || h[0]!='M' || h[1]!='Z') return false;
        int pe=Little(h,60);
        return pe>=64 && Region(h,pe,26) && Little(h,pe)==0x4550 &&
               BitConverter.ToUInt16(h,pe+6)>0 &&
               (BitConverter.ToUInt16(h,pe+24)==0x10b || BitConverter.ToUInt16(h,pe+24)==0x20b);
    }
    static bool Identity(byte[] header) {
        string names=Encoding.ASCII.GetString(header);
        return names.IndexOf("Orwell Ignorance",StringComparison.OrdinalIgnoreCase)>=0 ||
               names.IndexOf("Orwell: Ignorance",StringComparison.OrdinalIgnoreCase)>=0;
    }
    internal static bool Plain(string root, string name) {
        string path=root;
        foreach(string part in name.Replace('\\','/').Split('/')) {
            path=Path.Combine(path,part);
            try {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0) return false;
            } catch (FileNotFoundException) { return true; }
              catch (DirectoryNotFoundException) { return true; }
        }
        return true;
    }
    internal static bool GameFolder(string root) {
        try {
            const string player="Ignorance.exe", manager="Ignorance_Data/globalgamemanagers";
            const string info="Ignorance_Data/app.info";
            if(!Plain(root,player) || !Plain(root,manager) || !Plain(root,info)) return false;
            byte[] executable=Header(Within(root,player));
            byte[] global=File.Exists(Within(root,manager))?Header(Within(root,manager)):new byte[0];
            bool title=Identity(global);
            if(WindowsImage(executable) && title) return true;
            // Some editions use a different launcher or a localized product name.
            // Accept the game's own second identity record in those cases.
            string app=Within(root,info);
            return executable.Length>0 && (title || WindowsImage(executable)) &&
                   File.Exists(app) && Identity(Header(app));
        } catch (IOException) { return false; }
          catch (UnauthorizedAccessException) { return false; }
    }
    static void CheckPaths(string root, List<Entry> list) {
        foreach (var e in list) {
            string bak=BackupDir+"/"+e.Path;
            Require(Plain(root,e.Path) && Plain(root,bak) && Plain(root,bak+ReceiptSuffix),
                "目标或备份路径包含重定向链接，已停止："+e.Path);
        }
        foreach(string path in new[]{RecordName,"Ignorance_Data/Managed/UnityEngine.dll",".OrwellZh-17763934.lock"})
            Require(Plain(root,path),"不能通过链接处理游戏文件："+path);
    }
    // Keep independent image bundles separate. Scene text references the font in
    // sharedassets0. Its attribution and the files of a single module stay together.
    static bool IsBundle(Entry e) { return e.Path.StartsWith("Ignorance_Data/AssetBundles/PCIGN/",StringComparison.Ordinal); }
    static string Group(Entry e) {
        string name=Path.GetFileName(e.Path);
        if(IsBundle(e))return e.Path;
        if(name=="Font-LICENSE.txt" || name=="sharedassets0.assets")return "字体与授权声明";
        if(name=="captions.tsv" || name.EndsWith(".dll",StringComparison.Ordinal))return "程序汉化与字幕";
        return name.EndsWith(".resS",StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(name) : name;
    }
    static string Content(Entry e) {
        if(IsBundle(e))return "独立图片包 "+Path.GetFileName(e.Path);
        string group=Group(e);
        if(group=="程序汉化与字幕" || group=="字体与授权声明")return group;
        if(group.StartsWith("level",StringComparison.Ordinal))return "场景文字 "+group.Substring(5);
        if(e.Path.EndsWith(".resS",StringComparison.Ordinal))return "外部图片数据";
        return "界面文字与资源";
    }
    static void Dependencies(List<Entry> entries,Dictionary<Entry,string> blocked,bool restore) {
        foreach(var group in entries.GroupBy(Group)) {
            var bad=group.FirstOrDefault(e=>blocked.ContainsKey(e));
            if(bad==null)continue;
            foreach(var e in group)if(!blocked.ContainsKey(e))blocked[e]="依赖同组文件 "+bad.Path;
        }
        var fonts=entries.Where(e=>Group(e)=="字体与授权声明").ToList();
        var text=entries.Where(e=>!IsBundle(e) && !fonts.Contains(e)).ToList();
        if(!restore && fonts.Any(blocked.ContainsKey))
            foreach(var e in text)if(!blocked.ContainsKey(e))blocked[e]="中文字体不可用，保留原文件以免缺字";
        if(restore && text.Any(blocked.ContainsKey))
            foreach(var e in fonts)if(!blocked.ContainsKey(e))blocked[e]="保留仍被未还原文字引用的中文字体";
    }

    static List<string> InspectGame(string root,string referencePlayer,WorkMeter meter,out string missing) {
        var differences=new List<string>();
        missing=null;
        string[] paths={"Ignorance.exe","Ignorance_Data/globalgamemanagers","Ignorance_Data/Managed/UnityEngine.dll"};
        string[] references={referencePlayer,"70284abcceace3b98d7bd08f65c9eceea67bb303a844dde5f1592457fb1fc2a8",
                             "e280d32cc3e798e977ca60dd14d89bbb8629da0236a3831ffb9c7339a4308460"};
        for(int i=0;i<paths.Length;i++) {
            string stamp=Fingerprint(Within(root,paths[i]),meter);
            if(stamp=="-")missing=(missing==null?"":missing+"、")+paths[i];
            else if(stamp!=references[i])differences.Add(paths[i]+"（版本或内容有差异，此文件不会被替换）");
        }
        return differences;
    }

    // Only claim files actually changed by this installer, including newly created
    // ones. A partial restore leaves ownership of its untouched entries intact.
    const string RecordName=BackupDir+"/installed-v1.tsv";
    static string StateRow(Entry e) { return String.Join("\t",e.Path,e.Old,e.New); }
    static Dictionary<string,string> ReadState(string name,List<Entry> entries) {
        var state=new Dictionary<string,string>(StringComparer.Ordinal);
        if(!File.Exists(name))return state;
        Require(Size(name)>0 && Size(name)<=32768,"安装清单损坏");
        var lines=File.ReadAllLines(name,Encoding.UTF8);
        Require(lines.Length>0 && lines[0]=="ORW1","安装清单无法识别");
        foreach(string line in lines.Skip(1)) {
            string[] f=line.Split('\t');
            Require(f.Length==3 && entries.Any(e=>e.Path==f[0]) && !state.ContainsKey(f[0]) &&
                    (f[1]=="-" || f[1].Length==64) && f[2].Length==64,"安装清单条目无效");
            state.Add(f[0],line);
        }
        return state;
    }
    static void SaveState(string name,Dictionary<string,string> state,string work) {
        string tmp=Within(work,"installed.tmp"),previous=Within(work,"installed.before");
        string text="ORW1\n"+String.Join("\n",state.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Value).ToArray());
        EnsureParent(name);
        File.WriteAllText(tmp,text,new UTF8Encoding(false));
        Require(File.ReadAllText(tmp,Encoding.UTF8)==text,"安装记录写入失败。");
        bool existed=File.Exists(name);
        if(existed)File.Replace(tmp,name,previous);else File.Move(tmp,name);
        try { Require(File.ReadAllText(name,Encoding.UTF8)==text,"安装记录复核失败。"); }
        catch {
            if(existed)File.Replace(previous,name,null);else File.Delete(name);
            throw;
        }
    }
    static string BlockedRows(Dictionary<Entry,string> blocked) {
        return String.Join("\r\n",blocked.Select(x=>x.Key.Path+"（"+Content(x.Key)+"）— "+x.Value).ToArray());
    }
    static string PartialReport(bool restore,int count,int unchanged,Dictionary<Entry,string> blocked) {
        string verb=restore?"还原":"安装";
        return (count==0?"未执行":"部分")+verb+"。"+verb+" "+count+" 项，已符合 "+unchanged+" 项，跳过 "+
            blocked.Count+" 项，写入失败 0 项。\r\n以下内容保留现状，"+(restore?"尚未全部还原。":"相关汉化可能缺失。")+
            "\r\n"+BlockedRows(blocked)+"\r\n原件备份目录："+BackupDir+"（仅在有备份时存在）。";
    }

    sealed class UnityObject {
        public long Id;
        public int Index, Class, Start, Size;
        public byte[] Replacement;
    }
    sealed class UnityFile {
        public byte[] Data;
        public Dictionary<long,UnityObject> Objects = new Dictionary<long,UnityObject>();
        readonly int[] classes;
        readonly int countAt, firstObject, afterObjects, metaEnd;
        public UnityFile(byte[] data, int length) {
            Data=data;
            Require(length>=48 && Big(data,8)==17 && data[16]==0 && Big(data,4)==length,
                    "Unity 资源头或长度不兼容。");
            int start=Big(data,12);
            int p=Zero(data,20,64)+5;
            metaEnd=checked(20+Big(data,0));
            Require(metaEnd>p && metaEnd<=start && start<=length && data[p]<=1,
                    "不支持的 Unity 类型表。");
            bool hasTree=data[p++]!=0;
            int types=Little(data,p);p+=4;
            Require(types>0 && types<65536,"Unity 类型表无效。");
            classes=new int[types];
            for(int i=0;i<types;i++) {
                Require(p<=metaEnd-23,"Unity 类型表不完整。");
                int cls=classes[i]=Little(data,p);
                p+=cls==114?39:23;
                if(hasTree) {
                    // SerializedFile v17 stores 24 bytes per type-tree node.
                    Require(p<=metaEnd-8,"Unity 类型树不完整。");
                    int nodes=Little(data,p), chars=Little(data,p+4);
                    Require(nodes>=0 && chars>=0 && 24L*nodes+chars<=metaEnd-p-8,
                            "Unity 类型树长度无效。");
                    p+=8+24*nodes+chars;
                }
            }
            Require(p<=metaEnd-4,"缺少 Unity 对象表。");
            countAt=p;
            int count=Little(data,p);
            p=firstObject=(p+7)&~3;
            Require(count>0 && count<=1000000 && count<=(metaEnd-p)/20 && metaEnd<=data.Length,
                    "Unity 对象表不完整。");
            for(int j=0;j<count;j++,p+=20) {
                long id=BitConverter.ToInt64(data,p);
                int pos=checked(start+Little(data,p+8)), size=Little(data,p+12), index=Little(data,p+16);
                Require(pos>=start && size>=0 && pos<=length-size && index>=0 && index<types &&
                        !Objects.ContainsKey(id),"Unity 对象范围或编号无效。");
                Objects.Add(id,new UnityObject{Id=id,Start=pos,Size=size,Class=classes[index],Index=index});
            }
            afterObjects=p;
            int last=start;
            foreach(var obj in Objects.Values.OrderBy(o=>o.Start).ThenBy(o=>o.Size)) {
                Require(obj.Start>=last,"Unity 数据段重叠。");
                last=obj.Start+obj.Size;
            }
        }
        public UnityObject Lookup(long id,int cls) {
            UnityObject obj;
            Require(Objects.TryGetValue(id,out obj) && obj.Class==cls,"缺少必要对象或类型已改变："+id);
            return obj;
        }
        public byte[] Apply(BinaryReader edits, int count) {
            for(int j=0;j<count;j++) {
                long id=edits.ReadInt64();
                int index=edits.ReadInt32(),cls=edits.ReadInt32();
                int before=edits.ReadInt32();
                UnityObject obj;
                if (before==0) {
                    Require(!Objects.ContainsKey(id) && index>=0 && index<classes.Length && classes[index]==cls,
                            "汉化字体对象的编号或类型发生冲突："+id);
                    obj=new UnityObject{Id=id,Index=index,Class=cls};
                    Objects.Add(id,obj);
                } else obj=Lookup(id,cls);
                Require(obj.Size==before && obj.Replacement==null,"需要汉化的对象结构已变化："+id);
                obj.Replacement=Translated(edits,Data,obj.Start,before,id);
            }
            int newMeta=checked(metaEnd+Objects.Count*20-(afterObjects-firstObject));
            int start=Math.Max(4096,(newMeta+15)&~15);
            using(var outStream=new MemoryStream())
            using(var writer=new BinaryWriter(outStream)) {
                writer.Write(Data,0,firstObject);
                writer.Seek(countAt,SeekOrigin.Begin); writer.Write(Objects.Count);
                writer.Seek(firstObject+Objects.Count*20,SeekOrigin.Begin);
                writer.Write(Data,afterObjects,metaEnd-afterObjects);
                int p=firstObject, dest=start;
                foreach(UnityObject obj in Objects.Values.OrderBy(o=>o.Id)) {
                    var replacement=obj.Replacement;
                    writer.Seek(p,SeekOrigin.Begin);
                    writer.Write(obj.Id);writer.Write(dest-start);
                    writer.Write(replacement==null?obj.Size:replacement.Length);writer.Write(obj.Index);
                    writer.Seek(dest,SeekOrigin.Begin);
                    if(replacement==null) writer.Write(Data,obj.Start,obj.Size);
                    else writer.Write(replacement);
                    p+=20;
                    dest=checked(((int)outStream.Position+7)&~7);
                }
                while(outStream.Length%4!=0)writer.Write((byte)0);
                byte[] result=outStream.ToArray();
                SetBig(result,0,newMeta-20);SetBig(result,4,result.Length);SetBig(result,12,start);
                // Read every emitted object back, including objects without translations.
                UnityFile test=new UnityFile(result,result.Length);
                foreach(var obj in Objects.Values) {
                    var actual=test.Lookup(obj.Id,obj.Class);
                    int length=obj.Replacement==null ? obj.Size:obj.Replacement.Length;
                    Require(actual.Size==length && actual.Index==obj.Index,"对象写回长度无效："+obj.Id);
                    byte[] bytes=obj.Replacement??Data;
                    int offset=obj.Replacement==null ? obj.Start:0;
                    for(int i=0;i<length;i++)
                        if(result[actual.Start+i]!=bytes[offset+i])
                            throw new InvalidDataException("对象回读不符："+obj.Id);
                }
                return result;
            }
        }
    }
    static byte[] Translated(BinaryReader r, byte[] data,int start,int size,long id) {
        int length=r.ReadInt32(), prefix=r.ReadInt32(), tail=r.ReadInt32();
        Require(Region(data,start,size) && length>0 && length<=128*1024*1024 && prefix>=0 && tail>=0 &&
                prefix<=Math.Min(size,length)-tail,"无效的翻译对象边界："+id);
        var wanted=ReadBytes(r,32);
        byte[] value=new byte[length];
        Buffer.BlockCopy(data,start,value,0,prefix);
        Buffer.BlockCopy(data,start+size-tail,value,length-tail,tail);
        int n=length-prefix-tail;
        if(r.Read(value,prefix,n)!=n)throw new EndOfStreamException();
        for(int j=0;j<Math.Min(n,size-prefix-tail);j++) value[prefix+j]^=data[start+prefix+j];
        Require(Digest(value).SequenceEqual(wanted),"必要文字或图片已变化，无法确认译文位置："+id);
        return value;
    }
    static string Key(BinaryReader r) {
        return Encoding.UTF8.GetString(ReadBytes(r,r.ReadUInt16()));
    }
    static List<Tuple<int,int>> TextureEdits(BinaryReader r,int count,UnityFile file,byte[] contents,string streamName) {
        var touched=new List<Tuple<int,int>>();
        for (int i=0;i<count;i++) {
            long id=r.ReadInt64();
            int inline=r.ReadInt32();
            string key=Key(r);
            int size=r.ReadInt32();
            UnityObject obj=file.Lookup(id,28);
            byte[] bytes=file.Data;
            byte[] name=Encoding.UTF8.GetBytes(key);
            Require(obj.Size>=4+name.Length && Little(bytes,obj.Start)==name.Length &&
                    Equal(bytes,obj.Start+4,name),"图片名称与对象不匹配："+key);
            int pos;
            if (inline<0) {
                byte[] owner=Encoding.UTF8.GetBytes(streamName);
                int p=obj.Start+obj.Size-((owner.Length+3)&~3)-12;
                Require(p>=obj.Start && Little(bytes,p+4)==size && Little(bytes,p+8)==owner.Length &&
                        Equal(bytes,p+12,owner),"图片所属数据文件已改变："+key);
                pos=Little(bytes,p);
            } else {
                Require(inline>=4 && inline<=obj.Size-size && Little(bytes,obj.Start+inline-4)==size,
                        "图片数据段无法定位："+key);
                pos=obj.Start+inline;
            }
            Require(Region(contents,pos,size) && !touched.Any(x=>x.Item1<pos+size && x.Item2>pos),
                    "图片数据段无效或重叠："+key);
            touched.Add(Tuple.Create(pos,pos+size));
            var translated=Translated(r,contents,pos,size,id);
            Require(translated.Length==size,"图片尺寸已改变："+key);
            Buffer.BlockCopy(translated,0,contents,pos,size);
        }
        return touched;
    }

    // UnityFS v6, with independent raw/LZ4 blocks. Keep untouched blocks in
    // their original representation, even when the source used a different packer.
    static int LzCount(byte[] input, ref int p, int end,int value) {
        if (value<15) return value;
        int ext;
        do {
            Require(p<end,"LZ4 长度不完整。");
            ext=input[p++];value=checked(value+ext);
        } while (ext==255);
        return value;
    }
    static void Block(byte[] src,int start,int packed,byte[] dst,int offset,int raw,int method) {
        Require(Region(src,start,packed) && Region(dst,offset,raw),"资源包区块边界无效。");
        if(method==0) {
            Require(raw==packed,"未压缩区块长度无效。");
            Buffer.BlockCopy(src,start,dst,offset,raw);
            return;
        }
        Require(method==2 || method==3,"无法处理该资源包压缩格式。");
        int end=start+packed, limit=offset+raw, p=start, q=offset;
        while(p<end) {
            int code=src[p++];
            int len=LzCount(src,ref p,end,code>>4);
            Require(len<=end-p && len<=limit-q,"资源包数据不完整。");
            Buffer.BlockCopy(src,p,dst,q,len);
            p+=len;q+=len;
            if (p==end) break;
            Require(end-p>=2,"资源包引用不完整。");
            int distance=src[p]+(src[p+1]<<8);
            p+=2;
            int n=checked(4+LzCount(src,ref p,end,code&15));
            Require(distance>0 && distance<=q-offset && n<=limit-q,"资源包引用错误。");
            if (distance>=n) Buffer.BlockCopy(dst,q-distance,dst,q,n);
            else for(int j=0;j<n;j++) dst[q+j]=dst[q-distance+j];
            q+=n;
        }
        Require(q==limit,"资源包区块不完整。");
    }
    static byte[] UnityBundle(byte[] original, BinaryReader edits,int count,WorkMeter meter) {
        Require(Equal(original,0,Encoding.ASCII.GetBytes("UnityFS\0")) && Big(original,8)==6,
                "资源包结构不受支持。");
        int header=Zero(original,Zero(original,12,96)+1,96)+1;
        int packed=Big(original,header+8),raw=Big(original,header+12),flags=Big(original,header+16);
        int body=header+20;
        Require(Big(original,header)==0 && Big(original,header+4)==original.Length &&
                (flags & ~0xbf)==0x40 && raw>=32 && raw<=8*1024*1024,
                "资源包目录不受支持。");
        bool tail=(flags&0x80)!=0;
        byte[] index=new byte[raw];
        Block(original,tail?original.Length-packed:body,packed,index,0,raw,flags&63);
        int blocks=Big(index,16),total=0;
        Require(blocks>0 && blocks<=(index.Length-20)/10,"资源包区块表无效。");
        int directory=20+10*blocks;
        for(int i=0;i<blocks;i++) {
            int size=Big(index,20+i*10);
            Require(size>0 && size<=384*1024*1024-total,"资源包展开长度无效。");
            total+=size;
        }
        Require(Big(index,directory)==1 && Big(index,directory+4)==0 && Big(index,directory+8)==0 &&
                Big(index,directory+12)==0 && Big(index,directory+16)==total,
                "资源包内的目标文件无法唯一定位。");
        int at=tail?body:body+packed;
        byte[] data=new byte[total];
        int pos=0;
        meter.Extend(total);
        meter.Stage("展开并定位资源包图片");
        for(int i=0;i<blocks;i++) {
            int p=20+i*10;
            int n=Big(index,p),stored=Big(index,p+4);
            Block(original,at,stored,data,pos,n,index[p+9]&63);
            pos+=n;at+=stored;meter.Add(n);
        }
        Require(at==(tail ? original.Length-packed:original.Length),"资源包大小与目录不匹配。");
        var file=new UnityFile(data,total);
        var ranges=TextureEdits(edits,count,file,data,null);
        meter.Stage("写回资源包图片");
        meter.Extend(total);
        using(var output=new MemoryStream(original.Length)) {
            output.Write(original,0,body);
            output.Write(index,0,index.Length);
            at=tail?body:body+packed;
            pos=0;
            for(int i=0;i<blocks;i++) {
                int p=20+i*10;
                int n=Big(index,p),stored=Big(index,p+4);
                if (ranges.Any(x=>x.Item1<pos+n && x.Item2>pos)) {
                    output.Write(data,pos,n);
                    SetBig(index,p+4,n);
                    index[p+9]&=0xc0;
                } else output.Write(original,at,stored);
                pos+=n;at+=stored;meter.Add(n);
            }
            byte[] result=output.ToArray();
            Array.Clear(index,0,16);
            Buffer.BlockCopy(index,0,result,body,index.Length);
            SetBig(result,header+4,result.Length);
            SetBig(result,header+8,index.Length);
            SetBig(result,header+16,0x40);
            return result;
        }
    }

    static byte[] ConvertManaged(byte[] data, BinaryReader r, Entry entry, WorkMeter meter) {
        // Work on a private copy only. Never touch the player executable.
        // Different build dates and CLR module identifiers are not API changes.
        Require(WindowsImage(data),"程序资源不是有效的 Windows 程序集。");
        int pe=Little(data,60);
        Buffer.BlockCopy(ReadBytes(r,4),0,data,pe+8,4);
        byte[] guid=ReadBytes(r,16);
        for (int i=0;i<data.Length-20;i+=4) {
            if (Little(data,i)!=0x424a5342 || data[i+4]!=1) continue;
            int p=checked(i+16+Little(data,i+12));
            int count=BitConverter.ToUInt16(data,p+2);
            p+=4;
            for (int j=0;j<count;j++) {
                int pos=checked(i+Little(data,p)), size=Little(data,p+4);
                int end=Zero(data,p+8,64);
                if(size==16 && Encoding.ASCII.GetString(data,p+8,end-p-8)=="#GUID") {
                    Buffer.BlockCopy(guid,0,data,pos,16);
                    meter.Extend(DeltaWork(entry.Blob));
                    byte[] result=DecodeData(entry,meter,1,1,data);
                    Require(Hex(result)==entry.New,"程序中的翻译位置或接口已改变，不能安全合并。");
                    return result;
                }
                p=(end+4)&~3;
            }
            break;
        }
        throw new InvalidDataException("程序接口无法定位。");
    }

    static byte[] AdaptiveEdit(Entry e, WorkMeter meter,string sourceHash) {
        meter.Stage("匹配汉化资源 · "+Path.GetFileName(e.Path));
        using(var file=OpenResource("layout.bin"))
        using(var catalog=new BinaryReader(file)) {
            Require(Encoding.ASCII.GetString(ReadBytes(catalog,4))=="OZC1","兼容数据无效。");
            while(file.Position<file.Length) {
                string key=Key(catalog);
                int packed=catalog.ReadInt32(), size=catalog.ReadInt32();
                byte[] stamp=ReadBytes(catalog,32);
                Require(packed>0 && packed<=file.Length-file.Position && size>0 && size<=128*1024*1024,
                        "兼容数据长度无效。");
                if (key!=e.Path) {file.Position+=packed;continue;}
                meter.Extend(packed+(long)size+e.CurrentSize*2);
                byte[] compressed=ReadBytes(catalog,packed);
                Require(Digest(compressed).SequenceEqual(stamp),"内嵌汉化数据损坏。");
                meter.Add(packed);
                byte[] instructions=new byte[size];
                using(var input=new GZipStream(new MemoryStream(compressed),CompressionMode.Decompress)) {
                    for(int at=0;at<size;) {
                        int n=input.Read(instructions,at,Math.Min(meter.Buffer.Length,size-at));
                        if(n==0)throw new EndOfStreamException();
                        meter.Add(n);at+=n;
                    }
                    Require(input.ReadByte()==-1,"兼容数据长度不符。");
                }
                byte[] data=ReadOriginal(e.Destination,meter);
                Require(Hex(data)==sourceHash,"适配期间文件发生变化。");
                meter.Add(data.Length);
                using(var r=new BinaryReader(new MemoryStream(instructions))) {
                    int kind=r.ReadByte();
                    byte[] result;
                    if(kind=='M') result=ConvertManaged(data,r,e,meter);
                    else {
                        int count=r.ReadInt32();
                        Require(count>0 && count<1000000,"翻译对象数量无效。");
                        if (kind=='A') {
                            meter.Stage("核对并翻译 Unity 对象");
                            result=new UnityFile(data,data.Length).Apply(r,count);
                        } else if (kind=='B') {
                            result=UnityBundle(data,r,count,meter);
                        } else if (kind=='S') {
                            string owner=Path.ChangeExtension(e.Destination,null);
                            meter.Extend(Size(owner));
                            byte[] asset=ReadOriginal(owner,meter);
                            TextureEdits(r,count,new UnityFile(asset,asset.Length),data,Path.GetFileName(e.Destination));
                            result=data;
                        } else throw new InvalidDataException("无法识别资源类型。");
                    }
                    Require(r.BaseStream.Position==r.BaseStream.Length,"有未应用的翻译对象。");
                    return result;
                }
            }
        }
        throw new InvalidDataException("未找到适用的汉化数据。");
    }

    const string ReceiptSuffix=".orwell-state";
    static string Receipt(Entry e) {
        return String.Join("\t","OZ1",e.Path,e.Old,e.New,
                           e.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
    static string LoadReceipt(Entry e) {
        string name=e.Backup+ReceiptSuffix;
        Require(Size(name)>0 && Size(name)<2048,"安装记录缺失或损坏："+e.Path);
        return File.ReadAllText(name,Encoding.UTF8);
    }
    static void CheckReceipt(Entry e) {
        if(e.Adapted && LoadReceipt(e)!=Receipt(e)) throw new IOException("安装记录复核失败："+e.Path);
    }
    static void SaveReceipt(Entry e) {
        if(!e.Adapted) return;
        string file=e.Backup+ReceiptSuffix;
        if (!File.Exists(file)) {
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(tmp,Receipt(e),new UTF8Encoding(false));
                File.Move(tmp,file);
            } finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
        CheckReceipt(e);
    }
    // A known file can use the compact reference delta. Other originals are
    // matched by object/texture identity. Persist *this copy's* before and
    // after hashes, so later restore cannot overwrite unrelated local changes.
    static void PrepareVariant(Entry e,string present,string mode,WorkMeter meter) {
        if(e.Old=="-") return; // New files must be absent or owned by this patch.
        string receipt=e.Backup+ReceiptSuffix;
        string oldLocal=null, newLocal=null;
        if(File.Exists(receipt)) {
            string[] fields=LoadReceipt(e).Split('\t');
            int length;
            if(fields.Length!=5 || fields[0]!="OZ1" || fields[1]!=e.Path || fields[2].Length!=64 ||
               fields[3].Length!=64 || fields[2]==fields[3] || !Int32.TryParse(fields[4],out length) || length<=0)
                throw new InvalidDataException("安装记录无效："+e.Path);
            oldLocal=fields[2];newLocal=fields[3];
            Require(File.Exists(e.Backup),"还原所需的原件备份无效："+e.Path);
            if(present==newLocal)
                Require(e.CurrentSize==length,"安装记录中的文件长度与当前汉化文件不符："+e.Path);
            if(present==newLocal || (present==oldLocal && mode=="restore")) {
                e.Old=oldLocal;e.New=newLocal;e.Length=length;e.Adapted=true;
                CheckReceipt(e);
                return;
            }
            Require(present==oldLocal,"文件在安装后发生变化，已保留现场："+e.Path);
        } else if(present==e.Old || present==e.New) return;
        Require(present!="-","缺少必要的游戏文件："+e.Path);
        if(File.Exists(e.Backup) && oldLocal==null) {
            Require(Fingerprint(e.Backup,meter)==present,"已有备份属于另一份原件，不能覆盖该备份："+e.Path);
        }
        try {
            byte[] result=AdaptiveEdit(e,meter,present);
            meter.Extend(result.Length);
            string output=Hex(result);
            meter.Add(result.Length);
            Require(output!=present,"必要的翻译内容没有写入。");
            Require(newLocal==null || newLocal==output,"原件与上次安装记录不匹配。");
            e.Old=present; e.New=output; e.Length=result.Length;
            e.Adapted=true;
            if(oldLocal!=null)CheckReceipt(e);
            if(mode=="install") e.Ready=result;
        } catch (Exception ex) {
            throw new InvalidDataException("无法完整匹配汉化资源："+e.Path+"。"+ex.Message,ex);
        }
    }
}
