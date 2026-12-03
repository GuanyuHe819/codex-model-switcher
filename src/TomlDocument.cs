using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexModelSwitcher
{
    // Retains raw spans so edits never serialize unrelated user settings.
    internal sealed class TomlDocument
    {
        internal sealed class Field
        {
            internal string Table, Key, Raw, Value;
            internal int Start, End;
        }

        internal readonly List<Field> Fields = new List<Field>();
        private readonly string text;
        private readonly HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> tables = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> arrays = new Dictionary<string, int>(StringComparer.Ordinal);
        private int pos;
        private string table = "", scope = "";
        private const string Separator = "\u001f";
        private static readonly Regex Scalar = new Regex(
            @"^(?:true|false|[+-]?(?:inf|nan|(?:0|[1-9](?:_?[0-9])*)(?:\.[0-9](?:_?[0-9])*)?(?:[eE][+-]?[0-9](?:_?[0-9])*)?)|0x[0-9a-fA-F](?:_?[0-9a-fA-F])*|0o[0-7](?:_?[0-7])*|0b[01](?:_?[01])*|[0-9]{4}-[0-9]{2}-[0-9]{2}(?:[Tt ][0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:[Zz]|[+-][0-9]{2}:[0-9]{2})?)?|[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?)$");

        internal TomlDocument(string input)
        {
            if (input.Length > 4 * 1024 * 1024) throw new UserError("The TOML file exceeds the 4 MiB safety limit.");
            text = input;
            while (true)
            {
                int start = pos;
                Space();
                if (AtEnd) break;
                if (Peek == '#' || Peek == '\r' || Peek == '\n')
                {
                    EndLine();
                    continue;
                }
                if (Take('['))
                {
                    bool array = Take('[');
                    string path = KeyPath();
                    Require(']');
                    if (array) Require(']');
                    table = path;
                    scope = ArrayScope(path, array);
                    if (!tables.Add(scope) || keys.Contains(scope)) Invalid();
                    EnsureNoScalarParent(scope);
                    EndLine();
                    continue;
                }
                string key = KeyPath();
                Require('=');
                Space();
                bool stringValue = Peek == '"' || Peek == '\'';
                int valueStart = pos;
                string decoded = Value(0);
                int valueEnd = pos;
                string full = scope.Length == 0 ? key : scope + Separator + key;
                EnsureNoScalarParent(full);
                if (!keys.Add(full) || tables.Contains(full) ||
                    keys.Any(k => k.StartsWith(full + Separator, StringComparison.Ordinal)) ||
                    tables.Any(k => k.StartsWith(full + Separator, StringComparison.Ordinal))) Invalid();
                EndLine();
                Fields.Add(new Field
                {
                    Table = table, Key = key, Start = start, End = pos, Raw = text.Substring(start, pos - start),
                    Value = stringValue ? decoded : text.Substring(valueStart, valueEnd - valueStart)
                });
            }
        }

        internal Field Find(string tablePath, string key)
        {
            string scopePath = tablePath.Replace(".", Separator);
            return Fields.FirstOrDefault(f => f.Table == scopePath && f.Key == key);
        }

        internal string Get(string tablePath, string key)
        {
            Field field = Find(tablePath, key);
            return field == null ? null : field.Value;
        }

        internal bool UsesDottedRoot(string family)
        {
            return Fields.Any(f => f.Table == "" && (f.Key == family || f.Key.StartsWith(family + Separator, StringComparison.Ordinal)));
        }

        private string ArrayScope(string path, bool newInstance)
        {
            string[] parts = path.Split('\u001f');
            string result = "";
            for (int i = 0; i < parts.Length; i++)
            {
                result += (i == 0 ? "" : Separator) + parts[i];
                int value;
                if (newInstance && i == parts.Length - 1)
                {
                    if (tables.Contains(result) || keys.Contains(result)) Invalid();
                    arrays.TryGetValue(result, out value);
                    arrays[result] = value + 1;
                }
                if (arrays.TryGetValue(result, out value))
                {
                    if (!newInstance && i == parts.Length - 1) Invalid();
                    result += "\u001e" + value;
                }
            }
            return result;
        }

        private void EnsureNoScalarParent(string full)
        {
            for (int index = full.IndexOf('\u001f'); index >= 0; index = full.IndexOf('\u001f', index + 1))
                if (keys.Contains(full.Substring(0, index))) Invalid();
        }

        private string KeyPath()
        {
            var parts = new List<string>();
            do
            {
                Space();
                string part;
                if (Peek == '"' || Peek == '\'') part = Quoted(false);
                else
                {
                    int start = pos;
                    while (Peek >= 'a' && Peek <= 'z' || Peek >= 'A' && Peek <= 'Z' ||
                        Peek >= '0' && Peek <= '9' || Peek == '_' || Peek == '-') pos++;
                    if (pos == start) Invalid();
                    part = text.Substring(start, pos - start);
                }
                if (part.Contains(Separator) || part.Contains("\u001e")) Invalid();
                parts.Add(part);
                Space();
            } while (Take('.'));
            return string.Join(Separator, parts);
        }

        private string Value(int depth)
        {
            if (depth > 40) Invalid();
            if (Peek == '"' || Peek == '\'') return Quoted(true);
            if (Take('['))
            {
                FlexibleSpace();
                while (!Take(']'))
                {
                    Value(depth + 1);
                    FlexibleSpace();
                    if (Take(']')) break;
                    Require(',');
                    FlexibleSpace();
                }
                return null;
            }
            if (Take('{'))
            {
                var fields = new HashSet<string>(StringComparer.Ordinal);
                Space();
                if (Take('}')) return null;
                do
                {
                    string name = KeyPath();
                    if (fields.Any(k => k == name || k.StartsWith(name + Separator, StringComparison.Ordinal) ||
                        name.StartsWith(k + Separator, StringComparison.Ordinal))) Invalid();
                    fields.Add(name);
                    Require('=');
                    Space();
                    Value(depth + 1);
                    Space();
                    if (Take('}')) return null;
                    Require(',');
                } while (!AtEnd);
                Invalid();
            }
            int start = pos;
            while (!AtEnd && Peek != '#' && Peek != '\r' && Peek != '\n' && Peek != ',' && Peek != ']' && Peek != '}') pos++;
            string scalar = text.Substring(start, pos - start).TrimEnd(' ', '\t');
            pos = start + scalar.Length;
            if (!Scalar.IsMatch(scalar)) Invalid();
            return null;
        }

        private string Quoted(bool allowMultiline)
        {
            char quote = text[pos++];
            bool multiline = allowMultiline && Peek == quote && pos + 1 < text.Length && text[pos + 1] == quote;
            if (multiline) { pos += 2; if (Take('\r')) Require('\n'); else Take('\n'); }
            var result = new StringBuilder();
            while (!AtEnd)
            {
                char c = text[pos++];
                if (c == quote)
                {
                    if (!multiline) return result.ToString();
                    int count = 1;
                    while (Take(quote)) count++;
                    if (count > 5) Invalid();
                    result.Append(quote, count >= 3 ? count - 3 : count);
                    if (count >= 3) return result.ToString();
                    continue;
                }
                if (c == '\\' && quote == '"')
                {
                    if (multiline && (Peek == ' ' || Peek == '\t' || Peek == '\r' || Peek == '\n'))
                    {
                        Space();
                        if (Take('\r')) Require('\n'); else Require('\n');
                        while (Peek == ' ' || Peek == '\t' || Peek == '\n' || Peek == '\r') pos++;
                        continue;
                    }
                    if (AtEnd) Invalid();
                    char escape = text[pos++];
                    switch (escape)
                    {
                        case 'b': result.Append('\b'); break;
                        case 't': result.Append('\t'); break;
                        case 'n': result.Append('\n'); break;
                        case 'f': result.Append('\f'); break;
                        case 'r': result.Append('\r'); break;
                        case '"': result.Append('"'); break;
                        case '\\': result.Append('\\'); break;
                        case 'u':
                        case 'U':
                            int size = escape == 'u' ? 4 : 8;
                            int code = 0;
                            if (pos + size > text.Length || !int.TryParse(text.Substring(pos, size),
                                NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code) ||
                                code < 0 || code > 0x10ffff || code >= 0xd800 && code <= 0xdfff) Invalid();
                            result.Append(char.ConvertFromUtf32(code));
                            pos += size;
                            break;
                        default: Invalid(); break;
                    }
                    continue;
                }
                if (c == '\r') { if (!multiline) Invalid(); Require('\n'); c = '\n'; }
                if (c == '\n' && !multiline || c < 32 && c != '\n' && c != '\t' || c == 127) Invalid();
                result.Append(c);
            }
            Invalid();
            return null;
        }

        private void FlexibleSpace()
        {
            Space();
            while (Peek == '#' || Peek == '\r' || Peek == '\n') { EndLine(); Space(); }
        }

        private void EndLine()
        {
            Space();
            if (Take('#'))
                while (!AtEnd && Peek != '\r' && Peek != '\n')
                {
                    if (Peek < 32 && Peek != '\t' || Peek == 127) Invalid();
                    pos++;
                }
            if (AtEnd) return;
            if (Take('\r')) Require('\n');
            else Require('\n');
        }

        private char Peek { get { return AtEnd ? '\0' : text[pos]; } }
        private bool AtEnd { get { return pos >= text.Length; } }
        private void Space() { while (Peek == ' ' || Peek == '\t') pos++; }
        private bool Take(char expected)
        {
            if (AtEnd || Peek != expected) return false;
            pos++;
            return true;
        }
        private void Require(char expected) { if (!Take(expected)) Invalid(); }
        private void Invalid()
        {
            int line = 1;
            for (int i = 0; i < pos && i < text.Length; i++) if (text[i] == '\n') line++;
            throw new UserError("Invalid or unsupported TOML near line " + line + ". No configuration was written.");
        }

        internal static string Quote(string value)
        {
            var escaped = new StringBuilder("\"");
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') escaped.Append('\\').Append(c);
                else if (c < 32 || c == 127) escaped.Append("\\u").Append(((int)c).ToString("x4"));
                else escaped.Append(c);
            }
            return escaped.Append('"').ToString();
        }
    }
}
