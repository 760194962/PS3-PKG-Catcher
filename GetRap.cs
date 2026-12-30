// Copies .rap files for the titles in PKG\links.txt from the user's own PS3 over FTP. Read-only on the PS3.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

static class GetRap
{
    static TcpClient ctl; static StreamReader rd; static Stream st; static string host;
    static readonly Encoding L1 = Encoding.GetEncoding(28591);

    static string Read()
    {
        string l = rd.ReadLine(); if (l == null) throw new IOException("PS3 断开了连接");
        if (l.Length > 3 && l[3] == '-') { string end = l.Substring(0, 3) + " "; do { l = rd.ReadLine(); if (l == null) throw new IOException("PS3 断开了连接"); } while (!l.StartsWith(end)); }
        return l;
    }
    static string Cmd(string c) { byte[] b = L1.GetBytes(c + "\r\n"); st.Write(b, 0, b.Length); return Read(); }

    static byte[] Data(string c)
    {
        Match m = Regex.Match(Cmd("PASV"), @"\d+,\d+,\d+,\d+,(\d+),(\d+)");
        if (!m.Success) throw new IOException("PASV 失败");
        using (TcpClient d = new TcpClient())
        {
            d.ReceiveTimeout = 15000;
            d.Connect(host, int.Parse(m.Groups[1].Value) * 256 + int.Parse(m.Groups[2].Value));
            string r = Cmd(c); if (r[0] != '1') return null;
            MemoryStream o = new MemoryStream(); d.GetStream().CopyTo(o); d.Close();
            Read(); return o.ToArray();
        }
    }

    static List<string> List(string dir)
    {
        List<string> r = new List<string>();
        if (Cmd("CWD " + dir)[0] != '2') return r;
        byte[] b = Data("LIST"); if (b == null) return r;
        foreach (string l in L1.GetString(b).Split('\n'))
        {
            Match m = Regex.Match(l.Trim(), @"^\S+\s+\S+\s+\S+\s+\S+\s+\d+\s+\S+\s+\S+\s+\S+\s+(.+)$");
            if (m.Success && m.Groups[1].Value != "." && m.Groups[1].Value != "..") r.Add(m.Groups[1].Value);
        }
        return r;
    }

    // Checks every .rap under PKG against the No-Intro DATs next to the program, matched by file name.
    static void Verify(string home, string pkg)
    {
        string[] raps = Directory.GetFiles(pkg, "*.rap", SearchOption.AllDirectories);
        if (raps.Length == 0) return;
        Dictionary<string, HashSet<string>> known = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string f in Directory.GetFiles(home, "*.dat"))
            try
            {
                XmlReaderSettings s = new XmlReaderSettings(); s.DtdProcessing = DtdProcessing.Ignore; s.XmlResolver = null;
                using (XmlReader r = XmlReader.Create(f, s))
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element || r.Name != "rom") continue;
                        string n = r.GetAttribute("name"), h = r.GetAttribute("sha1");
                        if (n == null || h == null || !n.EndsWith(".rap", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!known.ContainsKey(n)) known[n] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        known[n].Add(h);
                    }
            }
            catch (XmlException) { } // Organize.Run has already reported it

        Console.WriteLine();
        if (known.Count == 0) { Console.WriteLine("没有 DAT，无法校验 RAP（把 No-Intro 的 .dat 放到 get_rap.bat 旁边）"); return; }
        int ok = 0, bad = 0, unknown = 0;
        using (SHA1 sha = SHA1.Create())
            foreach (string f in raps)
            {
                string name = Path.GetFileName(f); HashSet<string> want;
                if (!known.TryGetValue(name, out want)) { unknown++; Console.WriteLine("DAT 未收录： " + name); continue; }
                if (want.Contains(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(f))).Replace("-", ""))) { ok++; Console.WriteLine("校验一致：   " + name); }
                else { bad++; Console.WriteLine("！！不一致： " + name); }
            }
        Console.WriteLine("RAP 校验：一致 " + ok + "，不一致 " + bad + "，DAT 未收录 " + unknown);
        if (bad > 0) Console.WriteLine("不一致的 RAP 不要用。在 PS3 上重新导出后，先把它挪出 PKG 文件夹，再运行 get_rap.bat。");
    }

    static int Main(string[] a)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        string ipFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ps3_ip.txt");
        if (a.Length > 0) host = a[0];
        else
        {
            string saved = File.Exists(ipFile) ? File.ReadAllText(ipFile).Trim() : "";
            Console.Write(saved == "" ? "PS3 的 IP 地址： " : "PS3 的 IP 地址（直接回车用 " + saved + "）： ");
            host = (Console.ReadLine() ?? "").Trim(); if (host == "") host = saved;
            if (host == "") { Console.WriteLine("没有输入 IP"); return 1; }
        }
        if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PKG", "links.txt"))) { Console.WriteLine("还没有 PKG\\links.txt，请先用 start.bat 抓一次"); return 1; }
        int port = a.Length > 1 ? int.Parse(a[1]) : 21;
        string pkg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PKG");
        SortedDictionary<string, int> ids = new SortedDictionary<string, int>();
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(pkg, "links.txt")), "/(NP[A-Z]{2}[0-9]{5})_")) ids[m.Groups[1].Value] = 0;
        try
        {
            ctl = new TcpClient(); ctl.ReceiveTimeout = 15000; ctl.Connect(host, port); st = ctl.GetStream(); rd = new StreamReader(st, L1);
            Read(); string r = Cmd("USER anonymous"); if (r[0] == '3') r = Cmd("PASS anonymous");
            if (r[0] != '2') { Console.WriteLine("登录被拒绝： " + r); return 1; }
            Cmd("TYPE I");
            try { File.WriteAllText(ipFile, host); } catch { }
            List<string> dirs = new List<string>();
            dirs.Add("/dev_hdd0/exdata"); dirs.Add("/dev_usb000/exdata"); dirs.Add("/dev_usb001/exdata");
            foreach (string u in List("/dev_hdd0/home")) if (Regex.IsMatch(u, "^[0-9]{8}$")) dirs.Add("/dev_hdd0/home/" + u + "/exdata");
            HashSet<string> rap = new HashSet<string>(), rif = new HashSet<string>();
            foreach (string d in dirs)
                foreach (string f in List(d))
                {
                    Match m = Regex.Match(f, @"^([A-Z]{2}[0-9]{4}-([A-Z]{4}[0-9]{5})_00-[A-Za-z0-9_]{16})\.(rap|rif)$", RegexOptions.IgnoreCase);
                    if (!m.Success || !ids.ContainsKey(m.Groups[2].Value)) continue;
                    string cid = m.Groups[1].Value;
                    if (m.Groups[3].Value.ToLowerInvariant() == "rif") { rif.Add(cid); continue; }
                    if (rap.Contains(cid)) continue;
                    string dst = Path.Combine(pkg, cid + ".rap");
                    if (Directory.GetFiles(pkg, cid + ".rap", SearchOption.AllDirectories).Length > 0) { Console.WriteLine("已经有了： " + cid + ".rap"); rap.Add(cid); ids[m.Groups[2].Value]++; continue; }
                    byte[] b = Data("RETR " + d + "/" + f);
                    if (b == null || b.Length != 16) { Console.WriteLine("读取失败或大小不对： " + d + "/" + f); continue; }
                    File.WriteAllBytes(dst, b); rap.Add(cid); ids[m.Groups[2].Value]++;
                    Console.WriteLine("已复制：   " + cid + ".rap   (" + d + ")");
                }
            Organize.Run(pkg);
            Verify(AppDomain.CurrentDomain.BaseDirectory, pkg);
            Console.WriteLine();
            foreach (string c in rif) if (!rap.Contains(c)) Console.WriteLine("只有 .rif，要在 PS3 上用 Apollo 导出： " + c);
            foreach (KeyValuePair<string, int> k in ids) Console.WriteLine(k.Key + "： 找到 RAP " + k.Value + " 个");
            try { Cmd("QUIT"); } catch { }
            return 0;
        }
        catch (Exception e) { Console.WriteLine("出错： " + e.Message + "\r\n请确认 PS3 已开机、FTP 已打开，且 IP 是 " + host); return 1; }
    }
}
