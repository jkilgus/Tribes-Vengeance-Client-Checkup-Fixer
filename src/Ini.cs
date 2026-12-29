// Reads and edits the game's settings files without disturbing anything we don't touch.
// The files are single-byte text; Latin-1 maps every byte to one character and back,
// so untouched bytes survive exactly. UTF-16 files (with a BOM) are handled too.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TvCheckup
{
    public sealed class IniFile
    {
        public string Path;
        public Encoding Encoding;
        public string Eol = "\r\n";
        public List<string> Lines = new List<string>();
        public bool Changed;

        public static IniFile Load(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var ini = new IniFile { Path = path };
            int skip = 0;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) { ini.Encoding = new UnicodeEncoding(false, true); skip = 2; }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) { ini.Encoding = new UnicodeEncoding(true, true); skip = 2; }
            else ini.Encoding = Encoding.GetEncoding(28591);
            string text = ini.Encoding.GetString(bytes, skip, bytes.Length - skip);
            if (!text.Contains("\r\n") && text.Contains("\n")) ini.Eol = "\n";
            ini.Lines.AddRange(Regex.Split(text, "\r\n|\n"));
            return ini;
        }

        public void Save()
        {
            string text = string.Join(Eol, Lines);
            byte[] body = Encoding.GetBytes(text);
            byte[] pre = Encoding.GetPreamble();      // BOM for UTF-16, nothing for Latin-1
            using (var fs = File.Create(Path))
            {
                if (pre.Length > 0) fs.Write(pre, 0, pre.Length);
                fs.Write(body, 0, body.Length);
            }
        }

        static bool IsHeader(string line) { return Regex.IsMatch(line, @"^\s*\[.+\]\s*$"); }

        // Returns (first line after the header, one past the section's last line), or null.
        int[] FindSection(string section)
        {
            for (int i = 0; i < Lines.Count; i++)
            {
                if (string.Equals(Lines[i].Trim(), "[" + section + "]", StringComparison.OrdinalIgnoreCase))
                {
                    int end = i + 1;
                    while (end < Lines.Count && !IsHeader(Lines[end])) end++;
                    return new[] { i + 1, end };
                }
            }
            return null;
        }

        static Regex KeyRx(string key, bool capture)
        {
            return new Regex(@"^\s*" + Regex.Escape(key) + (capture ? @"\s*=(.*)$" : @"\s*="), RegexOptions.IgnoreCase);
        }

        public string Get(string section, string key)
        {
            int[] r = FindSection(section);
            if (r == null) return null;
            var rx = KeyRx(key, true);
            for (int i = r[0]; i < r[1]; i++)
            {
                Match m = rx.Match(Lines[i]);
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            return null;
        }

        // Index of the FIRST "key=" line in the section (for array keys that repeat), or -1.
        public int FirstKeyLine(string section, string key)
        {
            int[] r = FindSection(section);
            if (r == null) return -1;
            var rx = KeyRx(key, false);
            for (int i = r[0]; i < r[1]; i++) if (rx.IsMatch(Lines[i])) return i;
            return -1;
        }

        public void Set(string section, string key, string value)
        {
            string want = key + "=" + value;
            int[] r = FindSection(section);
            if (r == null)
            {
                while (Lines.Count > 0 && Lines[Lines.Count - 1].Trim() == "") Lines.RemoveAt(Lines.Count - 1);
                if (Lines.Count > 0) Lines.Add("");
                Lines.Add("[" + section + "]");
                Lines.Add(want);
                Lines.Add("");
                Changed = true;
                return;
            }
            bool found = false;
            var rx = KeyRx(key, false);
            for (int i = r[0]; i < r[1]; i++)
            {
                if (rx.IsMatch(Lines[i]))
                {
                    found = true;
                    if (!string.Equals(Lines[i], want, StringComparison.Ordinal)) { Lines[i] = want; Changed = true; }
                }
            }
            if (!found) { Lines.Insert(r[0], want); Changed = true; }
        }
    }
}
