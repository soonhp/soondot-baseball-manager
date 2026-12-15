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

        // Closed JSON subset: unescaped ID alphabet, nonnegative Int32,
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

            void Skip(int depth)
            {
                Space();
                if (Current == '{' || Current == '[')
                {
                    if (depth == 64) throw new TooLarge();
                    bool obj = text[pos++] == '{';
                    char end = obj ? '}' : ']';
                    if (Take(end)) return;
                    do
                    {
                        if (obj) { Str(); Require(Take(':')); }
                        Skip(depth+1);
                    } while (Take(','));
                    Require(Take(end));
                }
                else if (Current == '"') Str();
                else if (!Word("null") && !Word("true") && !Word("false")) Num();
            }
            internal Dictionary<string,Json> Fields(bool root = false)
            {
                var fields = new Dictionary<string,Json>(StringComparer.Ordinal);
                Require(Take('{'));
                if (!Take('}'))
                {
                    do
                    {
                        string key = Str();
                        Require(fields.Count < 64 && Take(':'));
                        fields.Add(key,this); // duplicate key is an error
                        Skip(1);
                    } while (Take(','));
                    Require(Take('}'));
                }
                Space();
                Require(!root || pos == text.Length);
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
