using System;
using System.Linq;
using System.Security.Cryptography;
using Soondot.Baseball.Simulation;

namespace Soondot.Baseball.Storage
{
    internal sealed class Slot
    {
        internal const int Limit = 16 * 1024 * 1024 + 40;
        internal readonly string Name;
        internal readonly byte[] Raw;
        internal readonly ulong Generation;
        internal readonly string Digest;
        internal readonly MatchState State;
        internal readonly string Reason;

        static byte[] Hash(byte[] raw)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(raw,0,raw.Length-32);
        }

        internal static byte[] Pack(ulong generation, byte[] body)
        {
            if (body.Length > Limit-40) throw new Failure("export","tooLarge");
            var raw = new byte[body.Length+40];
            for (int i=7; i>=0; i--, generation >>= 8) raw[i] = (byte)(generation & 255);
            body.CopyTo(raw,8);
            Hash(raw).CopyTo(raw,raw.Length-32);
            return raw;
        }

        internal Slot(string name, byte[] raw)
        {
            Name = name;
            Raw = raw;
            if (raw == null) { Reason = "missing"; return; }
            Reason = "corrupt";
            if (raw.Length < 40) return;
            var hash = Hash(raw);
            if (!hash.SequenceEqual(raw.Skip(raw.Length-32))) return;
            Digest = BitConverter.ToString(hash).Replace("-","").ToLowerInvariant();
            for (int i=0; i<8; i++) Generation = (Generation << 8) | raw[i];
            var body = new byte[raw.Length-40];
            Buffer.BlockCopy(raw,8,body,0,body.Length);
            var restored = MatchCheckpoint.Restore(body);
            if (restored.Reason == "unsupported" || restored.Reason == "tooLarge")
                throw new Failure(name,restored.Reason);
            if (Generation == 0) return;
            Reason = restored.Reason;
            State = restored.State;
        }
    }
}
