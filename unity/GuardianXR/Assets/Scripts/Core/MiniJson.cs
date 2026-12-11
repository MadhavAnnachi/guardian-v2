using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Guardian.Core
{
    /// <summary>
    /// Minimal strict JSON reader (objects, arrays, strings, numbers, true/false/null).
    /// JsonUtility cannot represent null fields, and null means "unknown" in the bridge
    /// schema, so we parse into Dictionary/List/double/string/bool/null instead.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("null input");
            var p = new Parser(text);
            p.SkipWs();
            var v = p.ReadValue(0);
            p.SkipWs();
            if (!p.End) throw new FormatException("trailing characters");
            return v;
        }

        public static bool TryParseObject(string text, out Dictionary<string, object> obj)
        {
            obj = null;
            try
            {
                obj = Parse(text) as Dictionary<string, object>;
                return obj != null;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private sealed class Parser
        {
            private const int MaxDepth = 16;
            private readonly string s;
            private int i;

            public Parser(string s) { this.s = s; }

            public bool End { get { return i >= s.Length; } }

            public void SkipWs()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
            }

            private char Peek()
            {
                if (i >= s.Length) throw new FormatException("unexpected end");
                return s[i];
            }

            private void Expect(string lit)
            {
                if (string.CompareOrdinal(s, i, lit, 0, lit.Length) != 0) throw new FormatException("expected " + lit);
                i += lit.Length;
            }

            public object ReadValue(int depth)
            {
                if (depth > MaxDepth) throw new FormatException("too deep");
                SkipWs();
                char c = Peek();
                switch (c)
                {
                    case '{': return ReadObject(depth);
                    case '[': return ReadArray(depth);
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw new FormatException("unexpected character");
                }
            }

            private Dictionary<string, object> ReadObject(int depth)
            {
                var d = new Dictionary<string, object>();
                i++; // {
                SkipWs();
                if (Peek() == '}') { i++; return d; }
                while (true)
                {
                    SkipWs();
                    if (Peek() != '"') throw new FormatException("expected key");
                    var key = ReadString();
                    SkipWs();
                    if (Peek() != ':') throw new FormatException("expected :");
                    i++;
                    d[key] = ReadValue(depth + 1);
                    SkipWs();
                    char c = Peek();
                    i++;
                    if (c == '}') return d;
                    if (c != ',') throw new FormatException("expected , or }");
                }
            }

            private List<object> ReadArray(int depth)
            {
                var l = new List<object>();
                i++; // [
                SkipWs();
                if (Peek() == ']') { i++; return l; }
                while (true)
                {
                    l.Add(ReadValue(depth + 1));
                    SkipWs();
                    char c = Peek();
                    i++;
                    if (c == ']') return l;
                    if (c != ',') throw new FormatException("expected , or ]");
                }
            }

            private string ReadString()
            {
                i++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek();
                    i++;
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw new FormatException("control char in string");
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = Peek();
                    i++;
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("bad escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw new FormatException("bad escape");
                    }
                }
            }

            private double ReadNumber()
            {
                int start = i;
                if (s[i] == '-') i++;
                while (i < s.Length && "0123456789.eE+-".IndexOf(s[i]) >= 0) i++;
                double v;
                if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                    || double.IsNaN(v) || double.IsInfinity(v))
                    throw new FormatException("bad number");
                return v;
            }
        }
    }
}
