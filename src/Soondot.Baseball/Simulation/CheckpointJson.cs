using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Soondot.Baseball.Simulation
{
    public static partial class MatchCheckpoint
    {
        const int Limit = 16 * 1024 * 1024;
        sealed class TooLarge : Exception { }
        static void Require(bool valid) { if (!valid) throw new FormatException(); }

        // Only v1 uses the closed subset: unescaped ID alphabet, nonnegative Int32,
        // boolean and null. No allocation based on a saved count or sequence.
        // Keep offsets, not a DOM of boxed values for long fatigue series.
        struct Json
        {
            readonly string text;
            int pos;
            internal Json(string source) { text = source; pos = 0; }
            char Current => pos < text.Length ? text[pos] : '\0';
            void Space()
            {
                while (Current == ' ' || Current == '\t' || Current == '\r' || Current == '\n') pos++;
            }
            bool Take(char c)
            {
                Space();
                if (Current != c) return false;
                pos++;
                return true;
            }
            internal string Str()
            {
                Require(Take('"'));
                int start = pos;
                while (Current != '"')
                {
                    char c = Current;
                    Require(pos-start < 64 && (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' ||
                        c >= '0' && c <= '9' || c == '-' || c == '_'));
                    pos++;
                }
                return text.Substring(start,pos++-start);
            }
            internal int Num()
            {
                Space();
                Require(Current >= '0' && Current <= '9');
                if (Current == '0') { pos++; return 0; }
                int n = 0;
                while (Current >= '0' && Current <= '9') n = checked(n*10 + (text[pos++]-'0'));
                return n;
            }
            bool Word(string word)
            {
                Space();
                if (text.Length-pos < word.Length || string.CompareOrdinal(text,pos,word,0,word.Length) != 0) return false;
                pos += word.Length;
                return true;
            }
            internal bool Bool() { if (Word("true")) return true; Require(Word("false")); return false; }
            internal string Optional() => Word("null") ? null : Str();
            internal int? OptionalNumber() => Word("null") ? (int?)null : Num();

            // Validate the entire envelope before dispatch. Decode keys for
            // duplicate detection, but don't materialize unknown value strings.
            internal string JsonString(bool capture = true)
            {
                Require(Take('"'));
                int start = pos;
                StringBuilder decoded = null;
                while (Current != '"')
                {
                    Require(Current >= ' ');
                    if (text[pos++] != '\\') continue;
                    if (capture)
                    {
                        if (decoded == null) decoded = new StringBuilder();
                        decoded.Append(text,start,pos-start-1);
                    }
                    char c = Current;
                    pos++;
                    if (c == 'u')
                    {
                        int value = 0;
                        for (int i=0; i<4; i++)
                        {
                            int digit = "0123456789abcdefABCDEF".IndexOf(Current);
                            Require(digit >= 0);
                            value = value*16 + (digit >= 16 ? digit-6 : digit);
                            pos++;
                        }
                        c = (char)value;
                    }
                    else
                    {
                        int escape = "\"\\/bfnrt".IndexOf(c);
                        Require(escape >= 0);
                        c = "\"\\/\b\f\n\r\t"[escape];
                    }
                    if (capture) decoded.Append(c);
                    start = pos;
                }
                int length = pos++ - start;
                if (!capture) return null;
                return decoded == null ? text.Substring(start,length) : decoded.Append(text,start,length).ToString();
            }

            void Digits()
            {
                int start = pos;
                while (Current >= '0' && Current <= '9') pos++;
                Require(pos > start);
            }
            void SkipNumber()
            {
                if (Current == '-') pos++;
                if (Current == '0') pos++; else Digits();
                if (Current == '.') { pos++; Digits(); }
                if (Current == 'e' || Current == 'E')
                {
                    pos++;
                    if (Current == '-' || Current == '+') pos++;
                    Digits();
                }
            }
            internal int Version()
            {
                int version = Num();
                Space();
                Require(Current == ',' || Current == '}');
                return version;
            }

            // Width is not depth. Sort decoded names per open object rather than
            // keeping value offsets for every extension or relying on hash distribution.
            static void CheckUnique(List<string> keys)
            {
                keys.Sort(StringComparer.Ordinal);
                for (int i=1; i<keys.Count; i++) Require(keys[i-1] != keys[i]);
            }

            void Skip(int depth, bool envelope = false)
            {
                Space();
                if (Current == '{' || Current == '[')
                {
                    if (depth == 64) throw new TooLarge();
                    bool obj = text[pos++] == '{';
                    char end = obj ? '}' : ']';
                    if (Take(end)) return;
                    var keys = obj && envelope ? new List<string>() : null;
                    do
                    {
                        if (obj)
                        {
                            if (envelope) keys.Add(JsonString());
                            else Str();
                            Require(Take(':'));
                        }
                        Skip(depth+1,envelope);
                    } while (Take(','));
                    Require(Take(end));
                    if (keys != null) CheckUnique(keys);
                }
                else if (Current == '"') { if (envelope) JsonString(false); else Str(); }
                else if (!Word("null") && !Word("true") && !Word("false"))
                {
                    if (envelope) SkipNumber(); else Num();
                }
            }
            internal Dictionary<string,Json> Fields(bool root = false)
            {
                var fields = new Dictionary<string,Json>(StringComparer.Ordinal);
                var keys = root ? new List<string>() : null;
                Require(Take('{'));
                if (!Take('}'))
                {
                    do
                    {
                        string key = root ? JsonString() : Str();
                        Require(Take(':'));
                        if (root)
                        {
                            keys.Add(key);
                            if (key == "saveVersion" || key == "format" || key == "formatVersion" ||
                                key == "engineVersion" || key == "rulesVersion") fields.Add(key,this);
                        }
                        else
                        {
                            Require(fields.Count < 64); // v1 only
                            fields.Add(key,this);
                        }
                        Skip(1,root);
                    } while (Take(','));
                    Require(Take('}'));
                }
                Space();
                Require(!root || pos == text.Length);
                if (root) CheckUnique(keys);
                return fields;
            }
            internal IEnumerable<Json> Items()
            {
                Require(Take('['));
                if (Take(']')) yield break;
                do
                {
                    yield return this;
                    Skip(1);
                } while (Take(','));
                Require(Take(']'));
            }
            // Match the complete export schema, including nulls, ordered arrays,
            // and every redundant field. Object member order is immaterial.
            internal void Check(object expected)
            {
                var obj = expected as Members;
                if (obj != null)
                {
                    var fields = Fields();
                    Require(fields.Count == obj.Pairs.Length/2);
                    for (int i=0; i<obj.Pairs.Length; i+=2)
                        fields[(string)obj.Pairs[i]].Check(obj.Pairs[i+1]);
                }
                else if (expected == null) Require(Word("null"));
                else if (expected is string) Require(Str() == (string)expected);
                else if (expected is bool) Require(Bool() == (bool)expected);
                else if (expected is int) Require(Num() == (int)expected);
                else using (var it = Items().GetEnumerator())
                {
                    foreach (object item in (IEnumerable)expected)
                    {
                        Require(it.MoveNext());
                        it.Current.Check(item);
                    }
                    Require(!it.MoveNext());
                }
            }
        }

        sealed class Members
        {
            internal readonly object[] Pairs;
            internal Members(params object[] pairs) { Pairs = pairs; }
        }

        static void Write(StringBuilder b, object value)
        {
            var obj = value as Members;
            if (obj != null)
            {
                b.Append('{');
                for (int i=0; i<obj.Pairs.Length; i+=2)
                {
                    if (i != 0) b.Append(',');
                    b.Append('"').Append((string)obj.Pairs[i]).Append("\":");
                    Write(b,obj.Pairs[i+1]);
                }
                b.Append('}');
            }
            else if (value == null) b.Append("null");
            else if (value is string) b.Append('"').Append((string)value).Append('"');
            else if (value is bool) b.Append((bool)value ? "true" : "false");
            else if (value is int) b.Append(((int)value).ToString(CultureInfo.InvariantCulture));
            else
            {
                b.Append('[');
                bool comma = false;
                foreach (object item in (IEnumerable)value)
                {
                    if (comma) b.Append(',');
                    Write(b,item);
                    comma = true;
                }
                b.Append(']');
            }
            if (b.Length > Limit) throw new ArgumentException("Checkpoint exceeds 16 MiB");
        }
    }
}
