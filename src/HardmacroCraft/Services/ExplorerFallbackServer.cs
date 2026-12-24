using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.17.0：网页探索器的系统浏览器兜底。
/// 机器缺少 WebView2 运行时时，把 Assets/Web（Explorer.html + cubiomes-wasm）经
/// 本地回环 HTTP 服务暴露给系统默认浏览器（wasm/worker 在 file:// 下会被浏览器
/// 拦截，必须有 http origin）。实现用 TcpListener 裸写 HTTP GET 应答 —— HttpListener
/// 非管理员需要 urlacl，TcpListener 无此限制；只服务回环地址，安全面等于 WebView2
/// 的虚拟域名映射。进程退出即断，无常驻服务。
/// </summary>
public static class ExplorerFallbackServer
{
    private static TcpListener? _listener;
    private static string? _root;
    private static int _port;
    private static readonly ConcurrentBag<Thread> Workers = new();

    public static string? BaseUrl { get; private set; }

    /// <summary>启动（幂等）；失败返回 null。root = Assets/Web 目录。</summary>
    public static string? Start(string root)
    {
        if (BaseUrl is not null) return BaseUrl;
        try
        {
            _root = root;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            BaseUrl = $"http://127.0.0.1:{_port}/";
            var t = new Thread(AcceptLoop) { IsBackground = true, Name = "ExplorerFallbackServer" };
            t.Start();
            Workers.Add(t);
            return BaseUrl;
        }
        catch (Exception ex)
        {
            BootLogger.Error("网页探索器兜底服务启动失败: " + BootLogger.Format(ex));
            return null;
        }
    }

    private static void AcceptLoop()
    {
        while (true)
        {
            TcpClient client;
            try { client = _listener!.AcceptTcpClient(); }
            catch { break; } // listener stopped / process exiting
            var c = client;
            var worker = new Thread(() => Serve(c)) { IsBackground = true };
            worker.Start();
            Workers.Add(worker);
        }
    }

    private static void Serve(TcpClient client)
    {
        try
        {
            using var _ = client;
            client.ReceiveTimeout = 5000;
            var stream = client.GetStream();
            var first = ReadRequestLine(stream);
            if (first is null) return;
            // 读掉剩余请求头直到空行（浏览器必须收到完整请求才能接受应答）
            var buf = new byte[1];
            var header = new StringBuilder();
            while (stream.DataAvailable || header.Length < 4096)
            {
                var n = stream.Read(buf, 0, 1);
                if (n <= 0) break;
                header.Append((char)buf[0]);
                if (header.ToString().EndsWith("\r\n\r\n")) break;
            }

            var path = Uri.UnescapeDataString(first.Split(' ')[1] is { Length: > 0 } p ? p : "/");
            if (path.StartsWith('/')) path = path[1..];
            var q = path.IndexOf('?');
            if (q >= 0) path = path[..q];
            if (path.Length == 0) path = "Explorer.html";

            var rootFull = Path.GetFullPath(_root!);
            var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
            var file = Path.GetFullPath(Path.Combine(rootFull, path));
            if (!file.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(file))
            {
                WriteAll(stream, "404 Not Found", "text/plain", "not found"u8.ToArray());
                return;
            }

            var mime = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8",
                ".js" => "text/javascript; charset=utf-8",
                ".wasm" => "application/wasm",
                ".css" => "text/css; charset=utf-8",
                ".json" => "application/json",
                _ => "application/octet-stream",
            };
            WriteAll(stream, "200 OK", mime, File.ReadAllBytes(file));
        }
        catch { /* 单连接失败即断，无碍 */ }
    }

    private static string? ReadRequestLine(NetworkStream stream)
    {
        var line = new StringBuilder();
        var buf = new byte[1];
        while (line.Length < 2048)
        {
            var n = stream.Read(buf, 0, 1);
            if (n <= 0) return null;
            if (buf[0] == '\n') return line.ToString().TrimEnd('\r');
            line.Append((char)buf[0]);
        }
        return null;
    }

    private static void WriteAll(NetworkStream s, string status, string mime, byte[] body)
    {
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: {mime}\r\nContent-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\nConnection: close\r\n\r\n");
        s.Write(head, 0, head.Length);
        s.Write(body, 0, body.Length);
        s.Flush();
    }
}
