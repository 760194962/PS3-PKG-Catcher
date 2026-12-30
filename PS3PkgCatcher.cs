// PS3 PKG Catcher: small HTTP proxy that notices PSN .pkg downloads and saves a copy on this PC.
// Built by start.bat with the C# 5 compiler that ships with Windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Program
{
    const int Port = 8888;
    static readonly object LogLock = new object();
    static readonly HashSet<string> Seen = new HashSet<string>();
    static readonly HashSet<string> Clients = new HashSet<string>();
    static readonly Queue<string> Jobs = new Queue<string>();
    static readonly object FileLock = new object();
    static int Active;
    static bool KeepVita;
    static readonly HashSet<string> Done = new HashSet<string>(), Told = new HashSet<string>();
    static string OutDir;

    // PS Vita title IDs start with PCS; skipped unless started with --vita.
    static bool IsVita(string path) { return !KeepVita && Regex.IsMatch(path, "/PCS[A-Z][0-9]{5}_"); }

    // Re-queue every address in links.txt that has no finished row in records.csv.
    static void Resume()
    {
        string lf = Path.Combine(OutDir, "links.txt"), rf = Path.Combine(OutDir, "records.csv");
        if (!File.Exists(lf)) return;
        string done = "";
        if (File.Exists(rf))
            using (StreamReader sr = new StreamReader(new FileStream(rf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8)) done = sr.ReadToEnd();
        int n = 0, vita = 0;
        foreach (string line in File.ReadAllLines(lf))
        {
            string raw = line.Trim(); Uri u;
            if (raw == "" || !Uri.TryCreate(raw, UriKind.Absolute, out u)) continue;
            if (!Seen.Add(u.AbsolutePath)) continue;
            if (IsVita(u.AbsolutePath)) { vita++; continue; }
            if (done.IndexOf(u.AbsolutePath, StringComparison.Ordinal) >= 0) { Done.Add(u.AbsolutePath); continue; }
            Jobs.Enqueue(raw); n++;
        }
        if (vita > 0) Log("跳过 PS Vita 的包 " + vita + " 个");
        if (n > 0) Log("上次还有 " + n + " 个没下完，自动接着下");
    }

    static void Log(string s)
    {
        lock (LogLock) Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s);
    }

    static int Main(string[] args)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        KeepVita = Array.IndexOf(args, "--vita") >= 0;
        OutDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PKG");
        Directory.CreateDirectory(OutDir);
        ServicePointManager.DefaultConnectionLimit = 16;
        TcpListener l = new TcpListener(IPAddress.Any, Port);
        try { l.Start(); }
        catch (SocketException e)
        {
            Console.WriteLine("端口 " + Port + " 打不开（可能已经开着一个本工具或 Fiddler）：" + e.Message);
            return 1;
        }
        Console.WriteLine("=== PS3 PKG 抓取工具 已启动 ===");
        Console.WriteLine("PS3 代理服务器填下面的地址，端口 " + Port + "：");
        foreach (string ip in LocalIps()) Console.WriteLine("    " + ip);
        Console.WriteLine("保存位置： " + OutDir);
        Console.WriteLine("下载地址： links.txt（抓到就记） / records.csv（下完后连同哈希一起记）");
        Console.WriteLine("用完直接关掉本窗口，并把 PS3 的代理改回「不使用」。");
        Console.WriteLine();
        try { int moved = Organize.Run(OutDir); if (moved > 0) Log("已整理 " + moved + " 个文件"); } catch (IOException) { }
        Resume();
        for (int i = 0; i < 3; i++) { Thread d = new Thread(DownloadLoop); d.IsBackground = true; d.Start(); }
        while (true)
        {
            TcpClient c;
            try { c = l.AcceptTcpClient(); } catch (SocketException) { continue; }
            Thread t = new Thread(delegate() { Handle(c); }); t.IsBackground = true; t.Start();
        }
    }

    static List<string> LocalIps()
    {
        List<string> r = new List<string>();
        foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up) continue;
            IPInterfaceProperties p = n.GetIPProperties();
            bool gw = false;
            try { foreach (GatewayIPAddressInformation g in p.GatewayAddresses) if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) gw = true; } catch { }
            foreach (UnicastIPAddressInformation a in p.UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                {
                    if (gw) r.Insert(0, a.Address + "   <- 优先用这个 (" + n.Name + ")");
                    else r.Add(a.Address + "   (" + n.Name + ")");
                }
        }
        return r;
    }

    static bool IsPrivate(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        byte[] b = a.GetAddressBytes();
        if (b.Length != 4) return true; // IPv6 is not used here
        return b[0] == 0 || b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] < 32)
            || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    static TcpClient Dial(string host, int port)
    {
#if TEST
        if (host.EndsWith("playstation.net")) { TcpClient x = new TcpClient(); x.Connect(IPAddress.Loopback, 9099); return x; }
#endif
        Exception last = null;
        foreach (IPAddress a in Dns.GetHostAddresses(host))
        {
            if (a.AddressFamily != AddressFamily.InterNetwork || IsPrivate(a)) continue; // never relay into the LAN
            TcpClient s = new TcpClient();
            try { s.Connect(a, port); return s; } catch (Exception e) { last = e; s.Close(); }
        }
        throw last ?? new IOException("no usable address for " + host);
    }

    // Reads one byte at a time so nothing after the blank line is consumed.
    static string ReadHead(Stream s)
    {
        MemoryStream m = new MemoryStream(); int st = 0;
        while (m.Length < 65536)
        {
            int b = s.ReadByte(); if (b < 0) return null;
            m.WriteByte((byte)b);
            if (b == '\n') { if (st == 1) return Encoding.GetEncoding(28591).GetString(m.ToArray()); st = 1; }
            else if (b != '\r') st = 0;
        }
        return null;
    }

    static void Handle(TcpClient c)
    {
        TcpClient up = null;
        try
        {
            IPAddress who = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
            if (!IsPrivate(who)) return;
            lock (Clients) if (Clients.Add(who.ToString())) Log("设备已连上代理： " + who);
            NetworkStream cs = c.GetStream();
            string head = ReadHead(cs); if (head == null) return;
            string[] lines = head.Replace("\r\n", "\n").Split('\n');
            string[] rq = lines[0].Split(' ');
            if (rq.Length < 3) return;
            byte[] send;
            if (rq[0] == "CONNECT")
            {
                int k = rq[1].LastIndexOf(':');
                string h = rq[1].Substring(0, k); int p = int.Parse(rq[1].Substring(k + 1));
                if (p != 443 && p != 5223) { Reply(cs, "403 Forbidden"); return; }
                try { up = Dial(h, p); } catch { Reply(cs, "502 Bad Gateway"); return; }
                byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection established\r\n\r\n");
                cs.Write(ok, 0, ok.Length);
                send = new byte[0];
            }
            else
            {
                Uri u;
                if (!Uri.TryCreate(rq[1], UriKind.Absolute, out u) || u.Scheme != "http") { Reply(cs, "400 Bad Request"); return; }
                Inspect(rq[1], u);
                // Keep the path exactly as the PS3 wrote it.
                int sl = rq[1].IndexOf('/', 7);
                StringBuilder sb = new StringBuilder(rq[0] + " " + (sl < 0 ? "/" : rq[1].Substring(sl)) + " " + rq[2] + "\r\n");
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].Length == 0) break;
                    string lo = lines[i].ToLowerInvariant();
                    if (lo.StartsWith("proxy-") || lo.StartsWith("connection:") || lo.StartsWith("keep-alive:")) continue;
                    sb.Append(lines[i]).Append("\r\n");
                }
                sb.Append("Connection: close\r\n\r\n");
                send = Encoding.GetEncoding(28591).GetBytes(sb.ToString());
                try { up = Dial(u.Host, u.Port); } catch { Reply(cs, "502 Bad Gateway"); return; }
            }
            NetworkStream us = up.GetStream();
            us.Write(send, 0, send.Length);
            TcpClient up2 = up;
            Thread t = new Thread(delegate() { Pump(cs, us, up2); }); t.IsBackground = true; t.Start();
            Pump(us, cs, c);
        }
        catch { }
        finally { c.Close(); if (up != null) up.Close(); }
    }

    static void Reply(Stream s, string st)
    {
        byte[] b = Encoding.ASCII.GetBytes("HTTP/1.1 " + st + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        s.Write(b, 0, b.Length);
    }

    static void Pump(Stream a, Stream b, TcpClient dst)
    {
        byte[] buf = new byte[65536];
        try { int n; while ((n = a.Read(buf, 0, buf.Length)) > 0) b.Write(buf, 0, n); } catch { }
        try { dst.Client.Shutdown(SocketShutdown.Send); } catch { }
    }

    static void Inspect(string raw, Uri u)
    {
        string h = u.Host.ToLowerInvariant();
        if (!(h == "playstation.net" || h.EndsWith(".playstation.net"))) return;
        if (!u.AbsolutePath.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase)) return;
        lock (Seen)
            if (!Seen.Add(u.AbsolutePath)) // the PS3 asks for one file in many pieces
            {
                if (Done.Contains(u.AbsolutePath) && Told.Add(u.AbsolutePath)) Log("以前抓过了，不重复下载： " + Path.GetFileName(u.AbsolutePath));
                return;
            }
        if (IsVita(u.AbsolutePath)) { Log("跳过 PS Vita 的包： " + Path.GetFileName(u.AbsolutePath)); return; }
        Log("抓到 PKG： " + Path.GetFileName(u.AbsolutePath));
        try { lock (FileLock) File.AppendAllText(Path.Combine(OutDir, "links.txt"), raw + "\r\n"); } catch { }
        lock (Jobs) { Jobs.Enqueue(raw); Monitor.Pulse(Jobs); }
    }

    static void DownloadLoop()
    {
        while (true)
        {
            string url;
            lock (Jobs) { while (Jobs.Count == 0) Monitor.Wait(Jobs); url = Jobs.Dequeue(); Active++; }
            try { Download(url); }
            catch (Exception e)
            {
                Log("下载失败： " + e.Message + "。重开本工具，或在 PS3 上重新点一次下载，即可续传。");
                lock (Seen) Seen.Remove(new Uri(url).AbsolutePath);
            }
            lock (Jobs) { Active--; if (Active == 0 && Jobs.Count == 0) Log("=== 队列里的都处理完了，可以关窗口了 ==="); else Log("还剩 " + (Active + Jobs.Count) + " 个"); }
        }
    }

    static void Download(string url)
    {
        string name = Path.GetFileName(new Uri(url).AbsolutePath);
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        string part = Path.Combine(OutDir, (name.Length > 100 ? name.Substring(0, 100) : name) + ".part");
        long total = -1; int fails = 0;
        string[] seg = new Uri(url).AbsolutePath.Split('/');
        string tag = "[" + (seg.Length > 1 ? seg[seg.Length - 2] : "") + " " + name.Substring(0, Math.Min(6, name.Length)) + "] ";
        while (true)
        {
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (total >= 0 && have >= total) break;
            try
            {
                HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
                r.Proxy = null; r.UserAgent = "Mozilla/5.0 (PLAYSTATION 3; 1.00)"; r.Timeout = 30000; r.ReadWriteTimeout = 30000;
#if TEST
                r.Proxy = new WebProxy("127.0.0.1", 9099);
#endif
                if (have > 0) r.AddRange(have);
                using (HttpWebResponse w = (HttpWebResponse)r.GetResponse())
                {
                    if (have > 0 && w.StatusCode != HttpStatusCode.PartialContent) have = 0;
                    total = have + w.ContentLength;
                    if (w.ContentLength < 0) throw new IOException("服务器没有给出文件大小");
                    long free = new DriveInfo(Path.GetPathRoot(OutDir)).AvailableFreeSpace;
                    if (free < w.ContentLength) { Log("硬盘空间不够，需要 " + Mb(w.ContentLength)); throw new OperationCanceledException("硬盘空间不够"); }
                    Log(tag + "开始下载到电脑，共 " + Mb(total) + (have > 0 ? "，从 " + Mb(have) + " 续传" : ""));
                    using (Stream s = w.GetResponseStream())
                    using (FileStream f = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create))
                    {
                        byte[] buf = new byte[262144]; int n; DateTime last = DateTime.Now;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            f.Write(buf, 0, n); have += n; fails = 0;
                            if ((DateTime.Now - last).TotalSeconds >= 15) { last = DateTime.Now; Log(tag + (have * 100 / total) + "%  " + Mb(have) + " / " + Mb(total)); }
                        }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (WebException e)
            {
                HttpWebResponse w = e.Response as HttpWebResponse;
                if (w != null && w.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && have > 0) break; // already complete; verified below
                if (++fails >= 6) throw;
                Log(tag + "网络中断，5 秒后续传（" + e.Message + "）"); Thread.Sleep(5000);
            }
            catch (IOException e)
            {
                if (++fails >= 6) throw;
                Log(tag + "网络中断，5 秒后续传（" + e.Message + "）"); Thread.Sleep(5000);
            }
        }
        Finish(part, name, url);
    }

    // One row per finished file: address, IDs and whole-file hashes.
    static void Record(string file, string id, string verdict, string url)
    {
        Log("正在计算哈希...");
        uint[] tab = new uint[256];
        for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; tab[i] = c; }
        uint crc = 0xFFFFFFFFu; long size = 0; string row;
        using (MD5 m = MD5.Create()) using (SHA1 s1 = SHA1.Create()) using (SHA256 s2 = SHA256.Create())
        {
            using (FileStream f = File.OpenRead(file))
            {
                byte[] buf = new byte[1048576]; int n;
                while ((n = f.Read(buf, 0, buf.Length)) > 0)
                {
                    for (int i = 0; i < n; i++) crc = tab[(crc ^ buf[i]) & 0xFF] ^ (crc >> 8);
                    m.TransformBlock(buf, 0, n, null, 0); s1.TransformBlock(buf, 0, n, null, 0); s2.TransformBlock(buf, 0, n, null, 0); size += n;
                }
            }
            m.TransformFinalBlock(new byte[0], 0, 0); s1.TransformFinalBlock(new byte[0], 0, 0); s2.TransformFinalBlock(new byte[0], 0, 0);
            string title = id.Length >= 16 ? id.Substring(7, 9) : "";
            string[] v = { DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), title, id, Path.GetFileName(file), size.ToString(),
                (~crc).ToString("x8"), Hex(m.Hash), Hex(s1.Hash), Hex(s2.Hash), verdict, url };
            for (int i = 0; i < v.Length; i++) v[i] = "\"" + v[i].Replace("\"", "\"\"") + "\"";
            row = string.Join(",", v);
        }
        string csv = Path.Combine(OutDir, "records.csv");
        while (true)
        {
            try
            {
                lock (FileLock)
                {
                if (!File.Exists(csv)) File.WriteAllText(csv, "时间,Serial,Content ID,文件名,大小(字节),CRC32,MD5,SHA-1,SHA-256,校验,下载地址\r\n", new UTF8Encoding(true));
                File.AppendAllText(csv, row + "\r\n", new UTF8Encoding(false));
                }
                break;
            }
            catch (IOException) { Log("records.csv 正被占用（是不是用 Excel 开着？），请先关掉，10 秒后重试"); Thread.Sleep(10000); }
        }
        Log("已记录下载地址和哈希 -> records.csv");
    }

    static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    static string Mb(long b) { return (b / 1048576.0).ToString("0.0") + " MB"; }

    static void Finish(string part, string name, string url)
    {
        Log("下载完成，正在校验...");
        string id = ""; string verdict;
        using (FileStream f = File.OpenRead(part))
        {
            byte[] h = new byte[0x60]; int got = f.Read(h, 0, h.Length);
            if (got < h.Length || h[0] != 0x7F || h[1] != 'P' || h[2] != 'K' || h[3] != 'G') verdict = "警告：文件头不是 PKG，可能下到了错误页面";
            else
            {
                id = Encoding.ASCII.GetString(h, 0x30, 0x24).TrimEnd('\0');
                foreach (char ch in id) if (!(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')) { id = ""; break; }
                long size = 0; for (int i = 0; i < 8; i++) size = (size << 8) | h[0x18 + i];
                if (size != f.Length) verdict = "警告：大小与包头记录不一致（包头 " + size + "，实际 " + f.Length + "），可能是分卷或没下全";
                else
                {
                    f.Position = 0; long left = f.Length - 0x20; byte[] buf = new byte[1048576];
                    using (SHA1 sha = SHA1.Create())
                    {
                        while (left > 0) { int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) break; sha.TransformBlock(buf, 0, n, null, 0); left -= n; }
                        sha.TransformFinalBlock(buf, 0, 0);
                        byte[] tail = new byte[20]; f.Read(tail, 0, 20); bool ok = true;
                        for (int i = 0; i < 20; i++) if (tail[i] != sha.Hash[i]) ok = false;
                        verdict = ok ? "校验通过" : "警告：SHA1 与包尾记录不一致，建议重新下载";
                    }
                }
            }
        }
        string stem = Path.GetFileNameWithoutExtension(name);
        // Store files have long random names; use the Content ID so it matches the .rap name.
        if (id != "" && stem.Length > 50) stem = id + "_" + stem.Substring(0, 8);
        if (verdict != "校验通过") stem = "CHECK_" + stem;
        string dst;
        lock (FileLock)
        {
            dst = Path.Combine(OutDir, stem + ".pkg");
            for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(OutDir, stem + "(" + i + ").pkg");
            File.Move(part, dst);
        }
        Record(dst, id, verdict, url);
        try { lock (FileLock) Organize.Run(OutDir); } catch (IOException) { }
        Log(verdict + " -> " + Path.GetFileName(dst));
        if (id != "") Log("Content ID： " + id + "（对应的许可证应叫 " + id + ".rap）");
    }
}
