// Keeps one folder per package under PKG: the .pkg, the .rap with the same Content ID, and pkg_link.txt.
// Folder name: names.txt entry, else the No-Intro name (SHA-1 match in any *.dat placed next to the program), else the Content ID.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

static class Organize
{
    const string Orphans = "_RAP without PKG";
    static Dictionary<string, string> dat; // SHA-1 -> No-Intro name

    static string PkgId(string file)
    {
        byte[] h = new byte[0x54];
        using (FileStream f = File.OpenRead(file)) if (f.Read(h, 0, h.Length) < h.Length) return "";
        if (h[0] != 0x7F || h[1] != 'P' || h[2] != 'K' || h[3] != 'G') return "";
        string id = Encoding.ASCII.GetString(h, 0x30, 0x24).TrimEnd('\0');
        return Regex.IsMatch(id, "^[A-Za-z0-9_-]+$") ? id : "";
    }

    static string Clean(string n)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return n.Replace('/', '_').Replace('\\', '_').Trim().TrimEnd('.', ' ');
    }

    static void LoadDat(string dir)
    {
        if (dat != null) return;
        dat = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string f in Directory.GetFiles(dir, "*.dat"))
            try
            {
                XmlReaderSettings s = new XmlReaderSettings(); s.DtdProcessing = DtdProcessing.Ignore; s.XmlResolver = null;
                using (XmlReader r = XmlReader.Create(f, s))
                {
                    string game = "";
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (r.Name == "game" || r.Name == "machine") game = r.GetAttribute("name") ?? "";
                        else if (r.Name == "rom" && game != "" && r.GetAttribute("sha1") != null) dat[r.GetAttribute("sha1")] = game;
                    }
                }
                Console.WriteLine("已载入 DAT： " + Path.GetFileName(f));
            }
            catch (XmlException) { Console.WriteLine("DAT 读不了，已跳过： " + Path.GetFileName(f)); }
    }

    static Dictionary<string, string> LoadNames(string file)
    {
        Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(file)) foreach (string l in File.ReadAllLines(file))
        {
            int k = l.IndexOf('='); if (k < 0 || l.StartsWith("#")) continue;
            d[l.Substring(0, k).Trim()] = Clean(l.Substring(k + 1));
        }
        return d;
    }

    // File name -> { SHA-1, address } from records.csv.
    static Dictionary<string, string[]> LoadRecords(string csv)
    {
        Dictionary<string, string[]> d = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(csv)) return d;
        string all;
        using (StreamReader r = new StreamReader(new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8)) all = r.ReadToEnd();
        foreach (string line in all.Split('\n'))
        {
            MatchCollection c = Regex.Matches(line, "\"((?:[^\"]|\"\")*)\"");
            if (c.Count >= 11) d[c[3].Groups[1].Value] = new string[] { c[7].Groups[1].Value, c[10].Groups[1].Value };
        }
        return d;
    }

    static bool Move(string f, string dir)
    {
        string dst = Path.Combine(dir, Path.GetFileName(f));
        if (File.Exists(dst)) return false; // never overwrite
        try { Directory.CreateDirectory(dir); File.Move(f, dst); return true; }
        catch (IOException) { return false; } // in use; the next run picks it up
        catch (UnauthorizedAccessException) { return false; }
    }

    public static int Run(string root)
    {
        int moved = 0;
        string home = Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)), namesFile = Path.Combine(home, "names.txt");
        LoadDat(home);
        Dictionary<string, string> names = LoadNames(namesFile);
        Dictionary<string, string[]> rec = LoadRecords(Path.Combine(root, "records.csv"));
        Dictionary<string, string> where = new Dictionary<string, string>(); // Content ID -> folder
        StringBuilder blank = new StringBuilder();
        foreach (string f in Directory.GetFiles(root, "*.pkg", SearchOption.AllDirectories))
        {
            string id; try { id = PkgId(f); } catch (IOException) { continue; }
            if (id == "") continue;
            string cur = Path.GetDirectoryName(f), curName = Path.GetFileName(cur), name; string[] r;
            if (!names.TryGetValue(id, out name)) { blank.Append(id).Append(" = \r\n"); names[id] = name = ""; }
            if (name == "" && rec.TryGetValue(Path.GetFileName(f), out r) && dat.TryGetValue(r[0], out name)) name = Clean(name);
            if (string.IsNullOrEmpty(name)) name = id;
            bool auto = string.Equals(Path.GetFullPath(cur).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)) || curName == id;
            string dir = Path.Combine(root, name);
            if (auto && curName != name)
            {
                if (!Move(f, dir)) { where[id] = cur; continue; }
                moved++;
                if (curName == id) // the package got a real name: bring its license along
                {
                    foreach (string rap in Directory.GetFiles(cur, "*.rap")) Move(rap, dir);
                    try { File.Delete(Path.Combine(cur, "pkg_link.txt")); if (Directory.GetFileSystemEntries(cur).Length == 0) Directory.Delete(cur); } catch (IOException) { }
                }
                cur = dir;
            }
            where[id] = cur;
        }
        if (blank.Length > 0)
        {
            if (!File.Exists(namesFile)) File.WriteAllText(namesFile, "# Content ID = 文件夹名字，例如 Journey (Asia) (Unlock Key)。留空则用 DAT 里的名字，没有 DAT 就用 Content ID。\r\n", new UTF8Encoding(true));
            File.AppendAllText(namesFile, blank.ToString(), new UTF8Encoding(false));
        }
        List<string> raps = new List<string>(Directory.GetFiles(root, "*.rap"));
        string orphanDir = Path.Combine(root, Orphans);
        if (Directory.Exists(orphanDir)) raps.AddRange(Directory.GetFiles(orphanDir, "*.rap"));
        foreach (string f in raps)
        {
            string dir; if (!where.TryGetValue(Path.GetFileNameWithoutExtension(f), out dir)) dir = orphanDir;
            if (Path.GetDirectoryName(f) != dir && Move(f, dir)) moved++;
        }
        try { if (Directory.Exists(orphanDir) && Directory.GetFileSystemEntries(orphanDir).Length == 0) Directory.Delete(orphanDir); } catch (IOException) { }
        foreach (string dir in new HashSet<string>(where.Values))
        {
            StringBuilder b = new StringBuilder();
            foreach (string f in Directory.GetFiles(dir, "*.pkg"))
            {
                string[] r; if (rec.TryGetValue(Path.GetFileName(f), out r) && r[1] != "") b.Append(Path.GetFileName(f)).Append("\r\n").Append(r[1]).Append("\r\n\r\n");
            }
            string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            if (b.Length > 0 && Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) != rootFull)
                try { File.WriteAllText(Path.Combine(dir, "pkg_link.txt"), b.ToString(), new UTF8Encoding(false)); } catch (IOException) { }
        }
        return moved;
    }
}
