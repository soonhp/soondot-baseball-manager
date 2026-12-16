using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("StorageTests")]
namespace Soondot.Baseball.Storage
{
    internal sealed class Failure : Exception
    {
        internal readonly string Stage, Reason;
        internal readonly int Errno;
        internal Failure(string stage, string reason, int errno = 0)
        { Stage = stage; Reason = reason; Errno = errno; }
    }

    internal sealed class Files
    {
        const string Lib = "slots";
        [DllImport(Lib)] static extern int directory(string path);
        [DllImport(Lib)] static extern int exclusive(int fd);
        [DllImport(Lib)] static extern int occupied(int dir);
        [DllImport(Lib)] static extern int slot_open(int dir,string name,int create);
        [DllImport(Lib)] static extern long slot_length(int fd);
        [DllImport(Lib)] static extern int transfer(int fd,[In,Out] byte[] bytes,int offset,int count,int writing);
        [DllImport(Lib)] static extern int sync_fd(int fd);
        [DllImport(Lib)] static extern int close_fd(int fd);
        [DllImport(Lib)] static extern int replace_slot(int dir,string from,string to);
        [DllImport(Lib)] static extern int error_kind(int errno);

        int dir = -1;
        internal Func<string,int> Probe { get; set; }
        internal bool Uncertain;
        internal Failure FirstMedia { get; private set; }

        int Check(string stage, int result)
        {
            if (result >= 0) return result;
            int e = -result;
            string reason = "io";
            switch (error_kind(e))
            {
                case 2: reason = "space"; break;
                case 3: reason = "access"; break;
                case 4: if (stage == "lock") reason = "busy"; break;
                case 5: reason = "placement"; break;
                case 6: if (stage.EndsWith("Sync")) reason = "syncUnsupported"; break;
                case 7: reason = "media"; break;
            }
            // A finally close or the other slot may fail before Run sees this exception.
            var failure = new Failure(stage,reason,e);
            if (reason == "media" && FirstMedia == null) FirstMedia = failure;
            throw failure;
        }

        internal void Point(string stage)
        {
            if (Probe != null) Check(stage,-Probe(stage));
        }

        internal void Acquire(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0) throw new Failure("directory","path");
            dir = Check("directory",directory(path));
            Check("lock",exclusive(dir));
            int marker = slot_open(dir,".media-error",0);
            if (marker >= 0)
            {
                Check("markerClose",close_fd(marker));
                throw new Failure("quarantine","media");
            }
            if (error_kind(-marker) != 1) Check("marker",marker);
        }

        // Best effort only: a failing volume may reject even the quarantine marker.
        internal void Quarantine()
        {
            if (FirstMedia == null || dir < 0) return;
            int fd = Check("markerCreate",slot_open(dir,".media-error",1));
            int file = sync_fd(fd), closed = close_fd(fd), parent = sync_fd(dir);
            Check("markerSync",file);
            Check("markerClose",closed);
            Check("markerDirSync",parent);
        }

        internal void Release()
        {
            int fd = dir;
            dir = -1;
            if (fd >= 0) Check("directoryClose",close_fd(fd));
        }

        void Sync(string stage, int fd)
        {
            Point(stage);
            Check(stage,sync_fd(fd));
        }

        internal void SyncParent() { Sync("dirSync",dir); }

        internal void RequireEmpty()
        {
            if (Check("enumerate",occupied(dir)) != 0) throw new Failure("recover","occupied");
        }

        long Length(int fd,string name)
        {
            long size = slot_length(fd);
            if (size < 0) Check(name+"Length",(int)size);
            return size;
        }

        internal Slot Read(string name, bool sync = false)
        { return new Slot(name,ReadRaw(name,sync)); }

        byte[] ReadRaw(string name,bool sync)
        {
            Point(name);
            int fd = slot_open(dir,name,0);
            if (fd < 0 && error_kind(-fd) == 1 && (name == "A" || name == "B")) return null;
            Check(name,fd);
            try
            {
                long size = Length(fd,name);
                if (size > Slot.Limit) throw new Failure(name,"tooLarge");
                var bytes = new byte[(int)size];
                Move(fd,bytes,0,bytes.Length,false);
                if (Length(fd,name) != size) throw new Failure(name,"changed");
                if (sync) Sync("resumeSync",fd);
                return bytes;
            }
            finally { Check("readClose",close_fd(fd)); }
        }

        void Move(int fd,byte[] bytes,int offset,int end,bool write)
        {
            string stage = write ? "write" : "read";
            while (offset < end)
            {
                Point(stage);
                int n = Check(stage,transfer(fd,bytes,offset,end-offset,write ? 1 : 0));
                if (n == 0) throw new Failure(stage,"shortTransfer");
                offset += n;
            }
        }

        void RequireUnchanged(string name,Slot expected)
        {
            var raw = ReadRaw(name,false);
            if (raw == null ? expected?.Raw != null : expected?.Raw == null || !System.Linq.Enumerable.SequenceEqual(raw,expected.Raw))
                throw new Failure(name,"changed");
        }

        internal void Install(string target,byte[] raw,Slot active,Slot previous)
        {
            string temp = ".tmp-"+Guid.NewGuid().ToString("N");
            Point("create");
            int fd = Check("create",slot_open(dir,temp,1));
            try
            {
                Point("beforeWrite");
                Move(fd,raw,0,raw.Length/2,true);
                Point("partial");
                Move(fd,raw,raw.Length/2,raw.Length,true);
                Point("written");
                Sync("fileSync",fd);
                Point("synced");
            }
            finally { Check("close",close_fd(fd)); }
            Point("close");
            Point("verify");
            var copy = Read(temp);
            if (copy.State == null || !System.Linq.Enumerable.SequenceEqual(copy.Raw,raw))
                throw new Failure("verify","mismatch");
            Point("verified");
            RequireUnchanged(target,previous);
            RequireUnchanged(target == "A" ? "B" : "A",active);
            int injected = Probe == null ? 0 : Probe("rename");
            int renamed = injected == 0 ? replace_slot(dir,temp,target) : -injected;
            // POSIX leaves the destination uncertain on EIO, not on EXDEV.
            Uncertain = renamed == 0 || error_kind(-renamed) == 7;
            Check("rename",renamed);
            Point("renamed");
            SyncParent();
            Point("durable");
        }
    }
}
