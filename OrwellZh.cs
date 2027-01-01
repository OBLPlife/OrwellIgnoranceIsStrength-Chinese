using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

internal static class OrwellZh {
    sealed class Entry {
        public string Path,Old,New,Blob,Stored,Destination,Backup,Prepared,Journal;
        public int Length;
        public bool HadFile;
        public long CurrentSize, BackupSize, DeltaWork;
    }
    const string BackupDir="Orwell-ZH-17763934-originals";
    static Stream OpenResource(string name) {
#if EMBEDDED
        var stream = typeof(OrwellZh).Assembly.GetManifestResourceStream(name);
        if (stream == null) throw new InvalidDataException("安装器缺少内嵌资源：" + name);
        return stream;
#else
        return File.OpenRead(Within(AppDomain.CurrentDomain.BaseDirectory, name));
#endif
    }
    static IEnumerable<string> ManifestLines() {
        using (var reader = new StreamReader(OpenResource("manifest.tsv"), Encoding.UTF8)) {
            string line;
            while ((line = reader.ReadLine()) != null) yield return line;
        }
    }
    // Count bytes actually processed on each pass. Until preflight identifies the
    // changed files, budget a full operation. Reconcile skipped work only once.
    sealed class WorkMeter {
        readonly Action<int,string> report;
        long completed, total;
        int last = -1;
        string label;
        public readonly byte[] Buffer = new byte[256 * 1024];
        public WorkMeter(Action<int,string> status, long bytes) {
            report = status;
            Remaining(bytes);
        }
        public void Remaining(long bytes) { total = Math.Max(1L, completed + bytes); }
        public void Stage(string name, int index = 0, int count = 0) {
            label = count == 0 ? name : name + "  " + index + "/" + count;
            Publish(true);
        }
        public void Add(long bytes) {
            completed += bytes;
            Publish(false);
        }
        void Publish(bool changed) {
            int value = (int)Math.Min(99L, 100L * completed / total);
            if (value < last) value = last;
            if (changed || value != last) report(value, label);
            last = value;
        }
        public void Rollback(int undone, int count) {
            if (count == 0) return;
            // Losing the UI must never interrupt recovery or discard its files.
            try { report(Math.Min(99, 100 * undone / count), "正在回滚  " + undone + "/" + count); }
            catch (Exception) { }
        }
    }
    static long Size(string path) {
        var file = new FileInfo(path);
        return file.Exists ? file.Length : 0;
    }
    static long DeltaWork(string blob) {
        // One SHA-256 pass over the compressed bytes, then exactly the gzip
        // member's uncompressed byte count (ISIZE). Each OZP1 blob is < 4 GiB.
        using (var s = OpenResource(blob))
        using (var r = new BinaryReader(s)) {
            s.Seek(-4, SeekOrigin.End);
            return s.Length + r.ReadUInt32();
        }
    }
    static long Pending(Entry e, bool restore) {
        // Restore: copy + hash the temporary original + final verification.
        // Install: read old + hash before replace, delta, write + two hashes.
        // Making the initial backup also costs a copy and a verification pass.
        if (restore) return e.CurrentSize + 3L * e.BackupSize;
        return 2L * e.CurrentSize + e.DeltaWork + 3L * e.Length
             + (e.BackupSize == 0 ? 2L * e.CurrentSize : 0L);
    }
    static string Hash(Stream stream, WorkMeter work) {
        using (var sha = SHA256.Create()) {
            byte[] b = work.Buffer;
            int read;
            while ((read = stream.Read(b, 0, b.Length)) > 0) {
                sha.TransformBlock(b, 0, read, b, 0);
                work.Add(read);
            }
            sha.TransformFinalBlock(b, 0, 0);
            return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
        }
    }
    static string Fingerprint(string path, WorkMeter work) {
        try { using (var stream = File.OpenRead(path)) return Hash(stream, work); }
        catch (FileNotFoundException) { return "-"; }
        catch (DirectoryNotFoundException) { return "-"; }
    }
    static byte[] ReadOriginal(string path, WorkMeter work) {
        using (var input = File.OpenRead(path)) {
            byte[] data = new byte[checked((int)input.Length)];
            for (int offset = 0; offset < data.Length;) {
                int n = input.Read(data, offset, Math.Min(data.Length - offset, work.Buffer.Length));
                if (n == 0) throw new EndOfStreamException();
                offset += n;
                work.Add(n);
            }
            return data;
        }
    }
    static void WritePrepared(string path, byte[] data, WorkMeter work) {
        EnsureParent(path);
        using (var output = File.Create(path)) {
            for (int offset = 0; offset < data.Length;) {
                int n = Math.Min(data.Length - offset, work.Buffer.Length);
                output.Write(data, offset, n);
                offset += n;
                work.Add(n);
            }
        }
    }
    // Keep Win32's file-copy metadata and fail-if-exists semantics.
    delegate uint CopyCallback(long size, long copied, long streamSize, long streamCopied,
                               uint number, uint reason, IntPtr src, IntPtr dst, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CopyFileEx(string src, string dst, CopyCallback callback,
                                  IntPtr data, IntPtr cancel, uint flags);
    static void Copy(string source, string destination, WorkMeter work) {
        long bytes = Size(source), credited = 0;
        CopyCallback callback = delegate(long size, long copied, long streamSize, long streamCopied,
                                         uint number, uint reason, IntPtr src, IntPtr dst, IntPtr data) {
            long position = Math.Min(bytes, copied);
            if (position > credited) work.Add(position - credited);
            credited = Math.Max(position, credited);
            return 0;
        };
        if (!CopyFileEx(source, destination, callback, IntPtr.Zero, IntPtr.Zero, 1))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        work.Add(bytes - credited);
    }
    static string Within(string root,string name) {
        if(Path.IsPathRooted(name)||name.Contains(":")||name.Split('/','\\').Any(x=>x==".."||x=="."||x==""))throw new InvalidDataException("清单路径无效。");
        string prefix=Path.GetFullPath(root).TrimEnd('\\')+"\\";
        string final=Path.GetFullPath(Path.Combine(root,name.Replace('/','\\')));
        if(!final.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("清单路径越界。");
        return final;
    }
    static void EnsureParent(string s){Directory.CreateDirectory(Path.GetDirectoryName(s));}
    static byte[] ReadBytes(BinaryReader r,int count) {
        if(count<0)throw new InvalidDataException("差分长度无效。");
        var b=r.ReadBytes(count);if(b.Length!=count)throw new EndOfStreamException();return b;
    }
    static void Decode(Entry e, WorkMeter work, int index, int count) {
        work.Stage("校验差分数据", index, count);
        using (var stream = OpenResource(e.Blob)) {
            if (Hash(stream, work) != e.Stored) throw new InvalidDataException("差分文件校验失败：" + e.Path);
        }
        if (e.Old != "-") work.Stage("读取原件", index, count);
        byte[] old=e.Old=="-"?new byte[0]:ReadOriginal(e.Destination, work);
        work.Stage("解压并重建汉化文件", index, count);
        using(var input=new GZipStream(OpenResource(e.Blob),CompressionMode.Decompress))
        using(var r=new BinaryReader(input)) {
            if(Encoding.ASCII.GetString(ReadBytes(r,4))!="OZP1")throw new InvalidDataException("差分格式无效。");
            byte mode=r.ReadByte();
            int size=r.ReadInt32();
            if(size!=e.Length||size<0)throw new InvalidDataException("差分目标大小不符。");
            byte[] data;
            work.Add(9);
            if(mode==0 && e.Old=="-") {data=ReadBytes(r,size);work.Add(size);}
            else if(mode==1 && old.Length==size) {
                data=old;
                int runs=r.ReadInt32(),last=0;
                work.Add(4);
                for(int i=0;i<runs;i++) {
                    int off=r.ReadInt32(),len=r.ReadInt32();
                    if(off<last||len<1||off>size-len)throw new InvalidDataException("异或差分超出范围。");
                    byte[] piece=ReadBytes(r,len);
                    for(int j=0;j<len;j++)data[off+j]^=piece[j];
                    last=off+len;
                    work.Add(8L+len);
                }
            } else if(mode==2 && e.Old!="-") {
                data=new byte[size];int output=0;long source=0;
                int commands=r.ReadInt32();
                work.Add(4);
                for(int i=0;i<commands;i++) {
                    int add=r.ReadInt32(),extra=r.ReadInt32();long jump=r.ReadInt64();
                    if(add<0||extra<0||add>size-output||extra>size-output-add)throw new InvalidDataException("差分指令越界。");
                    byte[] block=ReadBytes(r,add);
                    for(int j=0;j<add;j++) {
                        long at=source+j;
                        data[output+j]=unchecked((byte)(block[j]+(at>=0&&at<old.Length?old[(int)at]:0)));
                    }
                    output+=add;source+=add+jump;
                    byte[] extraData=ReadBytes(r,extra);Buffer.BlockCopy(extraData,0,data,output,extra);output+=extra;
                    work.Add(16L+add+extra);
                }
                if(output!=size)throw new InvalidDataException("差分未覆盖目标文件。");
            } else throw new InvalidDataException("差分类型和原件不符。");
            if(input.ReadByte()!=-1)throw new InvalidDataException("差分存在多余数据。");
            work.Stage("写入临时文件", index, count);
            WritePrepared(e.Prepared,data,work);
        }
        work.Stage("校验重建文件", index, count);
        if(Fingerprint(e.Prepared, work)!=e.New)throw new InvalidDataException("重建文件校验失败："+e.Path);
    }
    static void CleanFiles(string directory) {
        if(!Directory.Exists(directory))return;
        foreach(string file in Directory.GetFiles(directory,"*",SearchOption.AllDirectories))File.Delete(file);
        foreach(string dir in Directory.GetDirectories(directory,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))Directory.Delete(dir);
        Directory.Delete(directory);
    }
    internal static string Execute(string root, string mode, Action<int,string> progress, Func<bool> confirm, out bool changed) {
        if (mode != "install" && mode != "restore" && mode != "check")
            throw new ArgumentException("无法识别操作。");
        root=Path.GetFullPath(root);
        progress(0, "读取补丁清单");
        string[] lines=ManifestLines().ToArray();
        if (lines.Length != 30) throw new InvalidDataException("此版本须包含 29 个补丁文件，安装清单不完整。");
        string[] header=lines[0].Split('\t');
        if(header.Length!=3||header[0]!="OZ1"||header[1]!="17763934")
            throw new InvalidDataException("主程序与 Steam 构建 17763934 不匹配。\r\n"+root);
        var list=new List<Entry>();var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string line in lines.Skip(1)) {
            var s=line.Split('\t');if(s.Length!=6||!used.Add(s[0]))throw new InvalidDataException("清单文件无效。");
            list.Add(new Entry{Path=s[0],Old=s[1],New=s[2],Length=Int32.Parse(s[3]),Blob=s[4],Stored=s[5],
                Destination=Within(root,s[0]),Backup=Within(Path.Combine(root,BackupDir),s[0])});
        }
        string exe = Path.Combine(root, "Ignorance.exe");
        bool restore = mode == "restore";
        long budget = Size(exe);
        if (mode == "install" && confirm != null)
            budget += Size(Within(root,"Ignorance_Data/globalgamemanagers"))
                    + Size(Within(root,"Ignorance_Data/Managed/UnityEngine.dll"));
        foreach (Entry e in list) {
            e.CurrentSize = Size(e.Destination);
            e.BackupSize = e.Old == "-" ? 0 : Size(e.Backup);
            if (mode == "install") e.DeltaWork = DeltaWork(e.Blob);
            budget += e.CurrentSize + e.BackupSize + Pending(e, restore);
            if (mode == "install") budget += BackupVerificationBytes(e);
        }
        var meter = new WorkMeter(progress, budget);
        meter.Stage("校验游戏主程序");
        if (Fingerprint(exe, meter) != header[2])
            throw new InvalidDataException("主程序与 Steam 构建 17763934 不匹配。\r\n"+root);
        return Apply(root, mode, list, meter, confirm, out changed);
    }
#if !EMBEDDED
    static int Run(string[] args) {
        Console.OutputEncoding=new UTF8Encoding(false);
        string mode=args.Length>0?args[0].ToLowerInvariant():"";
        if(mode=="") {Console.WriteLine("《奥威尔：无知即力量》原创简中\n1 安装汉化    2 还原英文    3 检查文件");string ch=Console.ReadLine();mode=ch=="1"?"install":ch=="2"?"restore":ch=="3"?"check":"";}
        if(mode!="install"&&mode!="restore"&&mode!="check")throw new ArgumentException("用法：OrwellZh.exe install|restore|check [游戏目录]");
        string root=args.Length>1?args[1]:Path.GetDirectoryName(typeof(OrwellZh).Assembly.Location);
        Console.WriteLine("目标目录：" + Path.GetFullPath(root));
        bool changed;
        Console.WriteLine(Execute(root, mode, delegate {}, null, out changed));
        return 0;
    }
    public static int Main(string[] args){try{return Run(args);}catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}}
#endif
    static long BackupVerificationBytes(Entry e) {
        return e.Old == "-" ? 0L : (e.BackupSize == 0 ? e.CurrentSize : e.BackupSize);
    }
    static void VerifyResult(List<Entry> list, bool restore, WorkMeter meter) {
        int index = 0;
        foreach (Entry e in list) {
            meter.Stage(restore ? "校验还原结果" : "校验安装结果", ++index, list.Count);
            if (Fingerprint(e.Destination, meter) != (restore ? e.Old : e.New))
                throw new IOException("目标文件复核失败：" + e.Path);
        }
        if (restore) return;
        index = 0;
        foreach (Entry e in list) {
            ++index;
            if (e.Old == "-") continue;
            meter.Stage("复核原件备份", index, list.Count);
            if (Fingerprint(e.Backup, meter) != e.Old)
                throw new IOException("还原所需的原件备份无效：" + e.Path);
        }
    }
    const string WorkPrefix = ".orwell-zh-work-";
    static void CheckRecovery(string root) {
        foreach (string path in Directory.EnumerateDirectories(root, WorkPrefix + "*", SearchOption.TopDirectoryOnly)) {
            Guid id;
            string name = Path.GetFileName(path);
            if (name.StartsWith(WorkPrefix, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(name.Substring(WorkPrefix.Length), "N", out id) &&
                Directory.Exists(Path.Combine(path, "before")))
                throw new IOException("上次操作遗留恢复文件，本次未写入。请保留原件备份并先核对恢复目录：" + path);
        }
    }
    static string Apply(string root, string mode, List<Entry> list, WorkMeter meter, Func<bool> confirm, out bool changed) {
        changed = false;
        var lockPath=Path.Combine(root,".OrwellZh-17763934.lock");
        using(var patchLock=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose)) {
            CheckRecovery(root);
            bool restore=mode=="restore";var plan=new List<Entry>();int original=0,localized=0;
            foreach(var e in list) {
                meter.Stage("核对游戏文件", original + localized + 1, list.Count);
                string present=Fingerprint(e.Destination, meter);
                if(present==e.Old)original++;else if(present==e.New)localized++;else throw new InvalidDataException("检测到其他版本或改动，已停止："+e.Path);
                if(mode=="check")continue;
                if(e.Old!="-" && (present==e.New || (!restore && File.Exists(e.Backup)))) {
                    meter.Stage("核对原件备份", original + localized, list.Count);
                    if(Fingerprint(e.Backup, meter)!=e.Old)
                        throw new InvalidDataException((present==e.New ? "还原所需的原件备份无效：" : "已有备份与原件不符：")+e.Path);
                }
                if(present==(restore?e.Old:e.New))continue;
                plan.Add(e);
            }
            // These Unity files are not delta inputs. Changed versions need compatibility consent.
            if (mode == "install" && confirm != null) {
                meter.Stage("检查游戏兼容性");
                string managers = Within(root, "Ignorance_Data/globalgamemanagers");
                string engine = Within(root, "Ignorance_Data/Managed/UnityEngine.dll");
                string managersHash = Fingerprint(managers, meter), engineHash = Fingerprint(engine, meter);
                if (managersHash == "-" || engineHash == "-")
                    throw new InvalidDataException("游戏缺少必要文件：" + (managersHash == "-" ? managers : engine));
                if ((managersHash != "70284abcceace3b98d7bd08f65c9eceea67bb303a844dde5f1592457fb1fc2a8" ||
                     engineHash != "e280d32cc3e798e977ca60dd14d89bbb8629da0236a3831ffb9c7339a4308460") &&
                    !confirm()) throw new OperationCanceledException();
                if (!File.Exists(managers) || !File.Exists(engine))
                    throw new InvalidDataException("确认期间游戏必要文件已丢失，已停止。");
            }
            if (mode=="check") return "原版状态 "+original+" 项，汉化状态 "+localized+" 项。";
            long backups = restore ? 0L : list.Sum(e => BackupVerificationBytes(e));
            meter.Remaining(plan.Sum(e => Pending(e, restore)) + list.Except(plan).Sum(e => e.CurrentSize) + backups);
            if (plan.Count==0) {
                VerifyResult(list, restore, meter);
                return (restore ? "当前没有可还原的汉化安装。" : "当前版本已安装。") + "已核对，本次未改动。";
            }
#if !EMBEDDED
            foreach(var proc in Process.GetProcessesByName("Ignorance")) {using(proc) {
                string p=null;try{p=proc.MainModule.FileName;}catch(System.ComponentModel.Win32Exception){}
                if(p!=null&&String.Equals(p,Path.Combine(root,"Ignorance.exe"),StringComparison.OrdinalIgnoreCase))throw new IOException("请先退出这个目录中的游戏。");
            }}
#endif
            meter.Stage("准备临时目录");
            var work=Path.Combine(root,WorkPrefix+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var applied=new List<Entry>();bool keep=false;
            try {
                int prepared=0;
                foreach(var e in plan) {
                    ++prepared;
                    e.Prepared=Within(work,"next/"+e.Path);e.Journal=Within(work,"before/"+e.Path);
                    if(restore) {
                        if(e.Old!="-") {
                            meter.Stage("复制原件备份", prepared, plan.Count);
                            EnsureParent(e.Prepared);
                            Copy(e.Backup,e.Prepared,meter);
                            meter.Stage("校验还原文件", prepared, plan.Count);
                            if(Fingerprint(e.Prepared,meter)!=e.Old)throw new IOException("备份复核失败："+e.Path);
                        } else meter.Stage("准备移除补丁文件", prepared, plan.Count);
                    } else {
                        Decode(e,meter,prepared,plan.Count);
                        if(e.Old!="-"&&!File.Exists(e.Backup)) {
                            EnsureParent(e.Backup);var copy=e.Backup+"."+Guid.NewGuid().ToString("N")+".tmp";
                            try{
                                meter.Stage("备份原件", prepared, plan.Count);
                                Copy(e.Destination,copy,meter);
                                meter.Stage("校验新备份", prepared, plan.Count);
                                if(Fingerprint(copy,meter)!=e.Old)throw new IOException("原件备份校验失败："+e.Path);
                                File.Move(copy,e.Backup);
                            }
                            finally{if(File.Exists(copy))File.Delete(copy);}
                        }
                    }
                }
                foreach(var e in plan) {
                    meter.Stage(restore ? "核对并还原文件" : "核对并安装文件", applied.Count+1, plan.Count);
                    if(Fingerprint(e.Destination,meter)!=(restore?e.New:e.Old))throw new IOException("操作期间文件发生变化："+e.Path);
                    EnsureParent(e.Destination);EnsureParent(e.Journal);e.HadFile=File.Exists(e.Destination);
                    if(restore&&e.Old=="-")File.Move(e.Destination,e.Journal);
                    else if(e.HadFile)File.Replace(e.Prepared,e.Destination,e.Journal);
                    else File.Move(e.Prepared,e.Destination);
                    applied.Add(e);
                }
                VerifyResult(list, restore, meter);
                meter.Stage("清理临时文件");
                changed = true;
                return restore ? "已还原汉化。" : "简体中文补丁已安装。";
            } catch (Exception problem) {
                if (applied.Count == 0) throw new IOException(problem.Message + " 本次未替换游戏文件。", problem);
                keep = true;
                var failed = new List<string>();
                var silent = new WorkMeter(delegate {}, 1);
                int undone = 0;
                meter.Rollback(undone, applied.Count);
                foreach(var e in applied.AsEnumerable().Reverse()) {
                    try {
                        if(e.HadFile) {
                            if(File.Exists(e.Destination))File.Replace(e.Journal,e.Destination,null);
                            else File.Move(e.Journal,e.Destination);
                        } else if(File.Exists(e.Destination))File.Delete(e.Destination);
                        if (Fingerprint(e.Destination, silent) != (restore ? e.New : e.Old))
                            throw new IOException("回滚后的内容与原文件不符");
                        meter.Rollback(++undone, applied.Count);
                    } catch (Exception error) { failed.Add(e.Path + "（" + error.Message + "）"); }
                }
                if (failed.Count != 0)
                    throw new IOException("回退未能完成，已回滚 " + undone + "/" + applied.Count +
                        "。未恢复：" + String.Join("、", failed) + "。请保留原件备份及恢复目录：" + work +
                        "。原操作失败：" + problem.Message, problem);
                keep = false;
                throw new IOException(problem.Message + " 已回滚并核对 " + undone + "/" + applied.Count + " 项。", problem);
            } finally {if(!keep)CleanFiles(work);}
        }
    }
}

