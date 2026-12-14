using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Soondot.Baseball.Simulation
{
    internal static class Id
    {
        internal static bool Valid(string value)
        {
            return value != null && Regex.IsMatch(value, @"\A[A-Za-z0-9_-]{1,64}\z");
        }
    }

    // Immutable cursor. Publish the returned cursor only with a successful transition.
    public sealed class RngV1
    {
        private readonly ulong state, position;
        public string State => state.ToString("x16", CultureInfo.InvariantCulture);
        public string Position => position.ToString("x16", CultureInfo.InvariantCulture);

        private RngV1(ulong state, ulong position)
        {
            this.state = state;
            this.position = position;
        }

        // scopeId is the season for growth, otherwise the game.
        public static RngV1 Create(string seed, string scopeId, string purpose)
        {
            if (!Id.Valid(seed) || !Id.Valid(scopeId) ||
                (purpose != "match" && purpose != "ai" && purpose != "visual" && purpose != "growth"))
                throw new ArgumentException("Invalid stream key");

            // The ID alphabet excludes all JSON escape characters.
            string key = "[\"" + seed + "\",\"" + scopeId + "\",\"" + purpose + "\"]";
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                ulong initial = 0;
                for (int i = 0; i < 8; i++) initial = (initial << 8) | digest[i];
                return new RngV1(initial, 0);
            }
        }

        public static RngV1 Restore(string state, string position)
        {
            return new RngV1(Parse(state), Parse(position));
        }

        private static ulong Parse(string hex)
        {
            if (hex == null || !Regex.IsMatch(hex, @"\A[0-9a-f]{16}\z")) throw new FormatException();
            return ulong.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }

        public RngV1 Raw(out ulong value)
        {
            ulong nextPosition = checked(position + 1);
            unchecked
            {
                ulong next = state + 0x9e3779b97f4a7c15UL;
                ulong z = (next ^ (next >> 30)) * 0xbf58476d1ce4e5b9UL;
                z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
                value = z ^ (z >> 31);
                return new RngV1(next, nextPosition);
            }
        }

        public RngV1 Next(ulong n, out ulong value)
        {
            if (n == 0) throw new ArgumentOutOfRangeException(nameof(n));
            ulong threshold = unchecked(0UL - n) % n; // 2^64 mod n
            RngV1 cursor = this;
            ulong raw;
            do { cursor = cursor.Raw(out raw); } while (raw < threshold);
            value = raw % n;
            return cursor;
        }
    }
}
