using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.18（PCL SE 同款）：本地 Yggdrasil 服务 —— 离线账号自定义皮肤经
/// authlib-injector 注入游戏进程，<b>纤细（slim）模型完整支持</b>
/// （jar 默认贴图补丁方案受 steve 骨架限制，本服务通过 profile 的
/// textures.metadata.model 传达模型类型，游戏按 slim 骨架渲染）。
/// 只监听 127.0.0.1 随机端口，皮肤不出本机；生命周期由调用方在游戏退出后 Stop。
/// </summary>
public sealed class LocalYggdrasilService : IDisposable
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly string _name;
    private readonly string _uuidNoDash;
    private readonly byte[] _skinPng;
    private readonly string _model;
    private readonly string _skinToken;
    private readonly RSA _rsa;
    private readonly string _publicKeyPem;
    private string _baseUrl = ""; // http://127.0.0.1:{port}，Start 后赋值
    private string _texturesValue = "";
    private string _texturesSignature = "";

    private LocalYggdrasilService(string name, string uuid, byte[] skinPng, string model)
    {
        _name = name;
        _uuidNoDash = uuid.Replace("-", "").ToLowerInvariant();
        _skinPng = skinPng;
        _model = model == "slim" ? "slim" : "classic";
        _skinToken = Guid.NewGuid().ToString("N"); // 贴图路径随机化，避免可猜测枚举
        // 游戏（requireSecure=true）会用 authlib-injector 下发的 signaturePublickey 校验
        // textures 属性的 SHA1withRSA 签名；缺签名 / 缺公钥都会让皮肤被丢弃回默认皮肤
        _rsa = RSA.Create();
        _rsa.KeySize = 2048;
        _publicKeyPem = ToPem(_rsa.ExportSubjectPublicKeyInfo());
    }

    /// <summary>API Root（authlib-injector -javaagent 参数值）。</summary>
    public string ApiRoot { get; private set; } = "";

    /// <summary>绑定 127.0.0.1 随机可用端口并开始服务；失败抛异常（调用方回退 jar 补丁）。</summary>
    public static LocalYggdrasilService Start(string name, string uuid, string skinPath, string? model)
    {
        var png = File.ReadAllBytes(skinPath);
        if (!SkinService.IsSkinPng(png))
            throw new InvalidDataException("皮肤文件不是有效的 64×64 / 64×32 PNG");
        var svc = new LocalYggdrasilService(name, uuid, png, model ?? "classic");

        // 先用 TcpListener 探一个空闲端口，再交给 HttpListener 绑定（HttpListener 不支持 :0）
        var port = 0;
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        svc._listener = listener;
        svc._cts = new CancellationTokenSource();
        svc._baseUrl = $"http://127.0.0.1:{port}";
        svc.ApiRoot = $"{svc._baseUrl}/yggdrasil";
        svc._texturesValue = svc.BuildTexturesPayload();
        svc._texturesSignature = svc.Sign(svc._texturesValue);
        _ = Task.Run(() => svc.ServeLoop(listener, svc._cts.Token));
        BootLogger.Info($"本地皮肤服务已启动：{svc.ApiRoot}（{svc._model}）");
        return svc;
    }

    private async Task ServeLoop(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch { break; } // Stop() 触发
            try { Handle(ctx); }
            catch { try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { /* 客户端已断开 */ } }
        }
    }

    private void Handle(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url?.AbsolutePath ?? "";
        var res = ctx.Response;
        res.ContentType = "application/json; charset=utf-8";
        switch (path)
        {
            // authlib-injector 服务元信息：skinDomains 必须放行本机地址，否则贴图 URL 被拒；
            // signaturePublickey 用于游戏校验 textures 属性签名（SHA1withRSA）
            case "/yggdrasil":
            case "/yggdrasil/":
                Write(res, JsonSerializer.Serialize(new
                {
                    meta = new { serverName = "HCL Local Skin", feature = new { } },
                    skinDomains = new[] { "127.0.0.1", "localhost" },
                    signaturePublickey = _publicKeyPem,
                }));
                break;

            // 标准 Yggdrasil profile 查询 —— authlib-injector 实际请求的路径：
            // {apiRoot}sessionserver/session/minecraft/profile/{uuid}?unsigned=false
            case var p when p == $"/yggdrasil/sessionserver/session/minecraft/profile/{_uuidNoDash}":
                Write(res, JsonSerializer.Serialize(new
                {
                    id = _uuidNoDash,
                    name = _name,
                    properties = new[]
                    {
                        new { name = "textures", value = _texturesValue, signature = _texturesSignature },
                    },
                }));
                break;

            // 兼容旧路径（数组形态）
            case var p when p == $"/yggdrasil/api/profiles/{_uuidNoDash}":
                Write(res, JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        id = _uuidNoDash,
                        name = _name,
                        properties = new[]
                        {
                            new { name = "textures", value = _texturesValue, signature = _texturesSignature },
                        },
                    },
                }));
                break;

            // 按名字批量查 UUID（authlib-injector 的 legacy skin API / 名字查询会 POST 这里）
            case "/yggdrasil/api/profiles/minecraft":
                Write(res, JsonSerializer.Serialize(new[] { new { id = _uuidNoDash, name = _name } }));
                break;

            case var p when p == $"/textures/{_skinToken}":
                res.ContentType = "image/png";
                res.ContentLength64 = _skinPng.Length;
                res.OutputStream.Write(_skinPng, 0, _skinPng.Length);
                res.OutputStream.Close();
                break;

            default:
                res.StatusCode = 404;
                res.OutputStream.Close();
                break;
        }
    }

    private string BuildTexturesPayload()
    {
        var textureObj = new Dictionary<string, object>
        {
            ["SKIN"] = new Dictionary<string, object>
            {
                ["url"] = $"{_baseUrl}/textures/{_skinToken}",
                ["metadata"] = new Dictionary<string, string> { ["model"] = _model },
            },
        };
        var payload = JsonSerializer.Serialize(new
        {
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            profileId = _uuidNoDash,
            profileName = _name,
            textures = textureObj,
        });
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
    }

    private string Sign(string value)
        => Convert.ToBase64String(_rsa.SignData(
            Encoding.UTF8.GetBytes(value), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));

    private static string ToPem(byte[] spki)
    {
        var b64 = Convert.ToBase64String(spki);
        var sb = new StringBuilder("-----BEGIN PUBLIC KEY-----\n");
        for (var i = 0; i < b64.Length; i += 64)
            sb.Append(b64, i, Math.Min(64, b64.Length - i)).Append('\n');
        sb.Append("-----END PUBLIC KEY-----");
        return sb.ToString();
    }

    private static void Write(HttpListenerResponse res, string json)
    {
        var b = Encoding.UTF8.GetBytes(json);
        res.ContentLength64 = b.Length;
        res.OutputStream.Write(b, 0, b.Length);
        res.OutputStream.Close();
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); _listener?.Stop(); _listener?.Close(); } catch { /* 已停止 */ }
        _cts?.Dispose();
        _listener = null;
        _rsa.Dispose();
    }
}
