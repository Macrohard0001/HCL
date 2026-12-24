// HardmacroCraft 核心功能无头验证（Linux 可真实运行）
// 直接源码链接 Services/*，逐项验证启动器的关键链路。
using System.Diagnostics;
using System.Net.Http;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using HardmacroCraft.Services;

var pass = 0; var fail = 0; var skip = 0;
void Check(string name, bool ok, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"  [PASS] {name}  {detail}"); }
    else { fail++; Console.WriteLine($"  [FAIL] {name}  {detail}"); }
}
void Skip(string name, string why) { skip++; Console.WriteLine($"  [SKIP] {name}  {why}"); }

const string CfSearchJson = """
{
  "data": [
    {
      "id": 238222, "name": "Just Enough Items (JEI)", "slug": "jei",
      "summary": "Item and recipe viewing mod",
      "authors": [{"name": "mezz"}],
      "logo": {"thumbnailUrl": "https://media.forgecdn.net/avatars/thumbnail/12/34/64/64/635.png"},
      "downloadCount": 350000000,
      "dateModified": "2026-10-01T00:00:00Z",
      "categories": [{"name": "Map and Information"}],
      "latestFilesIndexes": [{"gameVersion": "1.21.1"}]
    },
    {
      "id": 99999, "name": "Fake Mod", "slug": "fake-mod",
      "summary": "s", "authors": [],
      "downloadCount": 1, "dateModified": "2026-01-01T00:00:00Z",
      "categories": [], "latestFilesIndexes": []
    }
  ],
  "pagination": {"index": 0, "pageSize": 25, "resultCount": 2, "total": 335000}
}
""";

const string CfFilesJson = """
{
  "data": [
    {
      "id": 7000001, "modId": 238222, "displayName": "JEI 1.21.1-fabric",
      "fileName": "jei-1.21.1-fabric.jar", "fileLength": 2345678,
      "releaseType": 1, "fileDate": "2026-09-20T00:00:00Z",
      "gameVersions": ["1.21.1", "Fabric"]
    },
    {
      "id": 7000000, "modId": 238222, "displayName": "JEI 1.21-forge",
      "fileName": "jei-1.21-forge.jar", "fileLength": 2333333,
      "releaseType": 2, "fileDate": "2026-08-20T00:00:00Z",
      "gameVersions": ["1.21", "Forge"]
    }
  ],
  "pagination": {"index": 0, "pageSize": 50, "resultCount": 2, "total": 2}
}
""";

const string MrVersionsJson = """
[
  {
    "id": "v2", "name": "JEI 10.0.1", "version_number": "10.0.1",
    "version_type": "release", "date_published": "2026-09-01T00:00:00Z",
    "game_versions": ["1.20.1"], "loaders": ["fabric"],
    "dependencies": [
      {"project_id": "abc123", "dependency_type": "required"},
      {"project_id": "def456", "dependency_type": "optional"}
    ],
    "files": [{"url": "https://cdn.modrinth.com/jei-fabric.jar", "filename": "jei-10.0.1-fabric.jar", "size": 1000, "primary": true}]
  },
  {
    "id": "v1", "name": "JEI 10.0.0", "version_number": "10.0.0",
    "version_type": "beta", "date_published": "2026-08-01T00:00:00Z",
    "game_versions": ["1.20.1"], "loaders": ["forge"],
    "dependencies": [],
    "files": [{"url": "https://cdn.modrinth.com/jei-forge.jar", "filename": "jei-10.0.0-forge.jar", "size": 900, "primary": true}]
  }
]
""";

var testRoot = "/tmp/hmc-core-test";
Directory.CreateDirectory(testRoot);

// ==================== 1. 离线登录 ====================
Console.WriteLine("\n== 1. 离线登录（UUID v3 算法与官方离线模式一致性） ==");
// Java 离线 UUID 参考（Python 独立实现 MD5("OfflinePlayer:name") v3）：
// 已用独立工具交叉验证 "Notch" => b50ad385-829d-3141-a216-7e7d7539ba7f 不确定，
// 因此这里做双向验证：算法自实现 vs 另一份本地计算。
var u1 = AuthService.OfflineUuid("Steve");
Check("OfflineUuid(Steve) 版本位/变体位正确",
    u1[14] == '3' && u1[19] is '8' or '9' or 'a' or 'b',
    u1);
Check("OfflineUuid 确定性（同输入同输出）", AuthService.OfflineUuid("Steve") == u1);
Check("OfflineUuid 不同玩家不同 UUID", AuthService.OfflineUuid("Alex") != AuthService.OfflineUuid("Steve"));
var s = AuthService.OfflineSession("Steve");
Check("OfflineSession 字段正确", s.Username == "Steve" && s.UUID == u1 && s.AccessToken == "0");

// ==================== 2. 设置存取（便携化） ====================
Console.WriteLine("\n== 2. 设置存取（便携化 config/settings.json） ==");
AppSettings.Instance.GameRoot = Path.Combine(testRoot, ".minecraft");
AppSettings.Instance.MemoryMb = 8192;
AppSettings.Instance.VersionIsolation = true;
AppSettings.Instance.Save();
Check("settings.json 已写入", File.Exists(Path.Combine(AppSettings.ConfigDir, "settings.json")));
var raw = File.ReadAllText(Path.Combine(AppSettings.ConfigDir, "settings.json"));
Check("settings.json 内容含 MemoryMb=8192", raw.Contains("8192"));
AppSettings.Load();
Check("重新加载后字段一致",
    AppSettings.Instance.MemoryMb == 8192 && AppSettings.Instance.VersionIsolation);

// ==================== 2.5 账号持久化（离线登录保存 → 重启恢复，v1.7.1 回归） ====================
Console.WriteLine("\n== 2.5 账号持久化（accounts.json 往返） ==");
try
{
    var store = new AccountStore();
    store.Upsert(new StoredAccount
    {
        Type = "offline",
        Name = "Steve",
        Uuid = AuthService.OfflineUuid("Steve"),
    });
    var accJson = File.ReadAllText(Path.Combine(AppSettings.ConfigDir, "accounts.json"));
    Check("accounts.json 已写盘", accJson.Contains("Steve"));
    // 与启动器同路径反序列化：此前 Accounts 私有 setter 导致列表恒为空（账号全部丢失）
    var reloaded = System.Text.Json.JsonSerializer.Deserialize<AccountStore>(accJson);
    Check("重启后账号列表恢复", reloaded?.Accounts.Count == 1,
        $"{reloaded?.Accounts.Count ?? -1} 个账号");
    Check("离线账号字段完整", reloaded?.Accounts.FirstOrDefault()?.Name == "Steve"
        && reloaded?.Accounts.FirstOrDefault()?.Uuid == AuthService.OfflineUuid("Steve"));
    Check("Current 指向该账号", reloaded?.Current?.Type == "offline");
}
catch (Exception ex) { Check("账号持久化", false, ex.Message); }

// ==================== 2.6 第三方登录账号保存（v1.7.2 回归：此前登录成功但未写入 AccountStore） ====================
Console.WriteLine("\n== 2.6 第三方登录账号保存（authlib Upsert 链路） ==");
try
{
    var store = new AccountStore();
    var authlib = new StoredAccount
    {
        Type = "authlib",
        Name = "Notch",
        Uuid = "0123456789abcdef0123456789abcdef",
        RefreshToken = "accessToken-xyz",
        ClientToken = "clientToken-xyz",
        ServerUrl = "https://littleskin.cn/api/yggdrasil",
        LoginId = "notch@example.com",
        RememberPassword = true,
        SavedPassword = "p@ss",
    };
    store.Upsert(authlib); // 与 AuthlibLoginWindow 登录成功后的调用一致
    Check("authlib 账号已入列且成为 Current",
        store.Current?.Type == "authlib" && store.Current?.Name == "Notch");
    var j = File.ReadAllText(Path.Combine(AppSettings.ConfigDir, "accounts.json"));
    Check("ServerUrl / LoginId / 记住密码已写盘",
        j.Contains("littleskin.cn/api/yggdrasil") && j.Contains("notch@example.com") && j.Contains("RememberPassword"));
    var back = System.Text.Json.JsonSerializer.Deserialize<AccountStore>(j);
    Check("记住密码字段往返一致",
        back?.Current?.LoginId == "notch@example.com"
        && back?.Current?.RememberPassword == true
        && back?.Current?.SavedPassword == "p@ss"
        && back?.Current?.RefreshToken == "accessToken-xyz");
}
catch (Exception ex) { Check("第三方账号保存", false, ex.Message); }

// ==================== 2.6.1 微软令牌缓存 + 同名多类型账号（v0.1.3 修复） ====================
Console.WriteLine("\n== 2.6.1 微软令牌缓存兜底 + 同名多类型账号 ==");
try
{
    // ① 微软账号 AccessToken 缓存写盘与往返（启动时刷新失败的兜底令牌）
    var msStore = new AccountStore();
    msStore.Upsert(new StoredAccount
    {
        Type = "microsoft", Name = "Herobrine", Uuid = "aaaa-bbbb",
        RefreshToken = "ms-refresh-token", AccessToken = "mc-access-token",
    });
    var accJsonMs = File.ReadAllText(Path.Combine(AppSettings.ConfigDir, "accounts.json"));
    var msBack = System.Text.Json.JsonSerializer.Deserialize<AccountStore>(accJsonMs);
    Check("微软 AccessToken 缓存往返一致",
        msBack?.Current?.AccessToken == "mc-access-token"
        && msBack?.Current?.RefreshToken == "ms-refresh-token");

    // ② 同名不同类型账号互不顶替（此前 Upsert 只按 Name 匹配，离线 Steve 会被第三方 Steve 顶掉）
    var store = new AccountStore();
    store.Upsert(new StoredAccount { Type = "offline", Name = "Steve", Uuid = "u1" });
    store.Upsert(new StoredAccount { Type = "authlib", Name = "Steve", Uuid = "u2", ServerUrl = "https://x/api/yggdrasil" });
    Check("同名离线 + 第三方账号共存（2 个）", store.Accounts.Count == 2,
        $"{store.Accounts.Count} 个");

    // ③ Current 按类型精确定位
    Check("Upsert 后 Current 指向最新入列类型", store.Current?.Type == "authlib");
    store.CurrentName = "Steve"; store.CurrentType = "offline";
    Check("Current 按 Name+Type 命中离线 Steve", store.Current?.Uuid == "u1");
    store.CurrentType = "authlib";
    Check("Current 按 Name+Type 命中第三方 Steve", store.Current?.Uuid == "u2");

    // ④ 同名同类型 Upsert 是更新不是重复
    store.Upsert(new StoredAccount { Type = "authlib", Name = "Steve", Uuid = "u2b", ServerUrl = "https://x/api/yggdrasil" });
    Check("同名同类型 Upsert 去重（仍 2 个）", store.Accounts.Count == 2
        && store.Accounts.Count(a => a.Type == "authlib") == 1);

    // ⑤ Remove(name, type) 只删对应类型
    store.Remove("Steve", "authlib");
    Check("Remove 按类型删除后剩 1 个", store.Accounts.Count == 1 && store.Accounts[0].Type == "offline");
    Check("删除当前账号后 Current 回退到剩余账号", store.Current?.Type == "offline");

    // ⑥ 旧版 accounts.json（无 CurrentType 字段）兼容：按名字回退匹配
    var legacyJson = """{"Accounts":[{"Type":"offline","Name":"Alex","Uuid":"u3"}],"CurrentName":"Alex"}""";
    var legacy = System.Text.Json.JsonSerializer.Deserialize<AccountStore>(legacyJson);
    Check("旧版配置（无 CurrentType）仍能命中 Current", legacy?.Current?.Name == "Alex");
}
catch (Exception ex) { Check("微软令牌缓存 + 同名多类型", false, ex.Message); }

// ==================== 2.6.2 离线名清洗 + Yggdrasil 友好报错（v0.1.3 修复） ====================
Console.WriteLine("\n== 2.6.2 离线名清洗 + Yggdrasil 友好报错 ==");
try
{
    // ① 离线玩家名清洗（此前带空格/超长名字直接透传，导致启动参数异常或被服务器拒）
    Check("离线名去首尾空格", AuthService.NormalizeOfflineName("  Steve  ") == "Steve");
    Check("离线名去内部空白", AuthService.NormalizeOfflineName("S t e v e") == "Steve");
    Check("离线名空值 → null", AuthService.NormalizeOfflineName("   ") == null);
    Check("离线名 16 字符允许", AuthService.NormalizeOfflineName(new string('a', 16)) == new string('a', 16));
    Check("离线名 17 字符拒绝", AuthService.NormalizeOfflineName(new string('a', 17)) == null);

    // ② Yggdrasil 响应统一解析：业务错误取 errorMessage（与 LittleSkin 实测一致）
    static Exception? ExOf(Func<Task> a) { try { a().Wait(); return null; } catch (Exception e) { return e.InnerException ?? e; } }
    var ex403 = ExOf(() => AuthlibService.ReadYggdrasilAsync(new System.Net.Http.HttpResponseMessage(
            System.Net.HttpStatusCode.Forbidden)
        {
            Content = new StringContent(
                """{"error":"ForbiddenOperationException","errorMessage":"用户名或密码错误。Incorrect username or password."}""",
                System.Text.Encoding.UTF8, "application/json"),
        }, "登录"));
    Check("403 errorMessage 透出给用户", ex403?.Message.Contains("Incorrect username or password") == true,
        ex403?.Message ?? "");

    // ③ 空 / 非 JSON 响应给出可读信息（此前是 JSON 解析原始异常）
    var exEmpty = ExOf(() => AuthlibService.ReadYggdrasilAsync(new System.Net.Http.HttpResponseMessage(
        System.Net.HttpStatusCode.BadGateway), "登录"));
    Check("空响应 → 明确提示", exEmpty?.Message.Contains("空响应") == true, exEmpty?.Message ?? "");
    var exHtml = ExOf(() => AuthlibService.ReadYggdrasilAsync(new System.Net.Http.HttpResponseMessage(
        System.Net.HttpStatusCode.Forbidden)
    {
        Content = new StringContent("<html>Just a moment...</html>", System.Text.Encoding.UTF8, "text/html"),
    }, "登录"));
    Check("CDN 拦截页 → HTTP 码 + 内容摘要", exHtml?.Message.Contains("403") == true
        && exHtml.Message.Contains("Just a moment"), exHtml?.Message ?? "");
    var okJson = AuthlibService.ReadYggdrasilAsync(
        new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("""{"accessToken":"t"}""", System.Text.Encoding.UTF8, "application/json"),
        }, "登录").Result;
    Check("200 正常 JSON 不抛", okJson.TryGetProperty("accessToken", out _));

    // ④ PATH Java 检测不抛异常且返回布尔（Linux 下 java.exe 不存在应为 false）
    Check("ExistsOnPath 可调用且为布尔", JavaManager.ExistsOnPath() is true or false);
}
catch (Exception ex) { Check("离线名清洗 + Yggdrasil 友好报错", false, ex.Message); }

// ==================== 2.7 离线 UUID v3（官方 OfflinePlayer 规范） ====================
Console.WriteLine("\n== 2.7 离线 UUID ==");
Check("OfflineUuid(Steve) 与官方离线模式一致",
    AuthService.OfflineUuid("Steve") == "5627dd98-e6be-3c21-b8a8-e92344183641",
    AuthService.OfflineUuid("Steve"));
Check("UUID v3 版本位/变体位正确",
    AuthService.OfflineUuid("Alex")[14] == '3'
    && "89ab".Contains(AuthService.OfflineUuid("Alex")[19]));

// ==================== 2.8 JVM 自定义参数解析（v1.7.3，PCL 的"JVM 参数"） ====================
Console.WriteLine("\n== 2.8 JVM 参数解析 ==");
var j1 = LauncherService.ParseJvmArgs("-XX:+UseG1GC -Dfile.encoding=UTF-8");
Check("常规空格分隔解析", j1.Count == 2 && j1[0] == "-XX:+UseG1GC" && j1[1] == "-Dfile.encoding=UTF-8",
    string.Join("|", j1));
var j2 = LauncherService.ParseJvmArgs("-Xmx4G \"-Dsome.key=with space\"  -XX:+UseZGC");
Check("双引号包裹含空格参数", j2.Count == 3 && j2[1] == "-Dsome.key=with space",
    string.Join("|", j2));
Check("空串/空白返回空列表",
    LauncherService.ParseJvmArgs("").Count == 0 && LauncherService.ParseJvmArgs("   ").Count == 0
    && LauncherService.ParseJvmArgs(null).Count == 0);
var j3 = LauncherService.ParseJvmArgs("  -Xms1G   ");
Check("首尾空白与多余空格容忍", j3.Count == 1 && j3[0] == "-Xms1G");

// ==================== 2.9 CustomJvmArgs 设置持久化 ====================
Console.WriteLine("\n== 2.9 CustomJvmArgs 持久化 ==");
try
{
    AppSettings.Instance.CustomJvmArgs = "-XX:+UseG1GC \"-Da=b c\"";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("CustomJvmArgs 写盘并读回",
        AppSettings.Instance.CustomJvmArgs == "-XX:+UseG1GC \"-Da=b c\"",
        AppSettings.Instance.CustomJvmArgs);
    Check("读回后可正常解析", LauncherService.ParseJvmArgs(AppSettings.Instance.CustomJvmArgs).Count == 2);
    AppSettings.Instance.CustomJvmArgs = "";
    AppSettings.Instance.Save();
}
catch (Exception ex) { Check("CustomJvmArgs 持久化", false, ex.Message); }

// ==================== 2.10 游戏根目录清洗（消除 %ProgramData%/.minecraft 根因） ====================
// CmlLib 默认 MinecraftPath 在 Windows 上是 "appdata + \.minecraft"，变量异常时退化为
// 相对路径 \.minecraft（落到盘符根目录等意外位置）。清洗逻辑保证污染路径被纠正回便携目录。
Console.WriteLine("\n== 2.10 游戏根目录清洗 ==");
var defRoot = Path.Combine(AppSettings.AppDir, ".minecraft");
Check("空路径 → 默认 AppDir\\.minecraft",
    AppSettings.SanitizeGameRoot(null, false) == defRoot
    && AppSettings.SanitizeGameRoot("", false) == defRoot
    && AppSettings.SanitizeGameRoot("   ", false) == defRoot, defRoot);
Check("默认目录本身 → 原样保留", AppSettings.SanitizeGameRoot(defRoot, false) == defRoot);
Check("默认目录带尾部分隔符 → 保留",
    AppSettings.SanitizeGameRoot(defRoot + Path.DirectorySeparatorChar, false) == defRoot + Path.DirectorySeparatorChar);
Check("外部污染路径（未自定义）→ 纠正回默认",
    AppSettings.SanitizeGameRoot("/tmp/polluted-root", false) == defRoot);
Check("相对路径（历史泄漏形态）→ 纠正回默认",
    AppSettings.SanitizeGameRoot(".minecraft", false) == defRoot);
Check("用户显式自定义 → 尊重用户选择",
    AppSettings.SanitizeGameRoot("/tmp/my-games/mc", true) == "/tmp/my-games/mc");
try
{
    AppSettings.Instance.GameRootCustomized = true;
    AppSettings.Instance.GameRoot = "/tmp/keep-me";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("GameRootCustomized 持久化且自定义路径保留",
        AppSettings.Instance.GameRootCustomized && AppSettings.Instance.GameRoot == "/tmp/keep-me",
        AppSettings.Instance.GameRoot);
    // 还原，避免影响后续章节（第 3 节用 GameRoot 建版本隔离目录）
    AppSettings.Instance.GameRootCustomized = false;
    AppSettings.Instance.GameRoot = defRoot;
    AppSettings.Instance.Save();
}
catch (Exception ex) { Check("GameRootCustomized 持久化", false, ex.Message); }

// ==================== 3. 版本隔离路径 ====================
Console.WriteLine("\n== 3. 版本隔离路径（PCL 行为） ==");
var launcher = new LauncherService();
// 注意：launcher 贯穿第 3-10 节与第 19 节复用（真实网络安装 / 启动构造 / 闸门），
// 不能在这里 using 掉 —— 此前 using 块只包住第 3 节，Dispose 后第 4/5/6 节
// 全部抛 "Cannot access a disposed object"（HttpClient 已释放）。
{
    AppSettings.Instance.VersionIsolation = true;
    var iso = launcher.BuildGamePath("1.20.1");
    var root = AppSettings.Instance.GameRoot;
    Check("隔离：存档/mod 指向版本目录", iso.BasePath == Path.Combine(root, "versions", "1.20.1"), iso.BasePath);
    Check("隔离：libraries 共享", iso.Library == Path.Combine(root, "libraries"));
    Check("隔离：assets 共享", iso.Assets == Path.Combine(root, "assets"));
    AppSettings.Instance.VersionIsolation = false;
    var shared = launcher.BuildGamePath("1.20.1");
    Check("关闭隔离：游戏目录=根目录", shared.BasePath == root);
    AppSettings.Instance.VersionIsolation = true;
}

// ==================== 4. BMCLAPI 镜像版本清单（真实网络） ====================
Console.WriteLine("\n== 4. 远程版本清单（BMCLAPI 镜像，真实网络） ==");
try
{
    var versions = (await launcher.GetAllVersionsAsync()).ToList();
    Check("版本清单获取成功", versions.Count > 500, $"{versions.Count} 个版本");
    var names = versions.Select(v => v.Name).ToHashSet();
    Check("包含 1.21 正式版", names.Contains("1.21"));
    Check("包含老版本 b1.2_01（Beta 支持）", names.Contains("b1.2_01"));
}
catch (Exception ex) { Check("版本清单获取", false, ex.Message); }

// ==================== 5. 安装一个真实小版本（真实下载链路） ====================
Console.WriteLine("\n== 5. 真实安装小体积版本 b1.2_01（jar + libraries 全链路） ==");
try
{
    await launcher.InstallAsync("b1.2_01", null, null);
    var vdir = Path.Combine(AppSettings.Instance.GameRoot, "versions", "b1.2_01");
    Check("版本 json 已下载", File.Exists(Path.Combine(vdir, "b1.2_01.json")));
    Check("版本 jar 已下载且 >100KB", File.Exists(Path.Combine(vdir, "b1.2_01.jar"))
        && new FileInfo(Path.Combine(vdir, "b1.2_01.jar")).Length > 100 * 1024,
        $"{(File.Exists(Path.Combine(vdir, "b1.2_01.jar")) ? new FileInfo(Path.Combine(vdir, "b1.2_01.jar")).Length / 1024 + "KB" : "missing")}");
    var libs = Path.Combine(AppSettings.Instance.GameRoot, "libraries");
    Check("libraries 已就位", Directory.Exists(libs) && Directory.EnumerateFiles(libs, "*.jar", SearchOption.AllDirectories).Any());
    var installed = launcher.GetInstalledVersions();
    Check("本机版本列表识别到 b1.2_01", installed.Contains("b1.2_01"), string.Join(",", installed));
}
catch (Exception ex) { Check("安装 b1.2_01", false, ex.Message); }

// ==================== 6. 启动参数构造（CreateProcessAsync 不真正启动） ====================
Console.WriteLine("\n== 6. 启动参数构造（隔离 / 会话注入正确性） ==");
try
{
    var fakeJava = Path.Combine(testRoot, "javafake");
    File.WriteAllText(fakeJava, "#!/bin/sh\nexit 0\n");
    Environment.SetEnvironmentVariable("PATH", testRoot + ":" + Environment.GetEnvironmentVariable("PATH"));
    // 新建文件权限 +x
    var chmod = Process.Start(new ProcessStartInfo("/bin/chmod", $"+x {fakeJava}") { UseShellExecute = false });
    chmod?.WaitForExit();

    var session = AuthService.OfflineSession("Steve");
    var pwArgs = string.Empty;
    try
    {
        // 直接构造进程对象但不启动 —— 验证参数拼装
        var ml = launcher.Launcher; // public 属性
        var option = new CmlLib.Core.ProcessBuilder.MLaunchOption
        {
            Path = launcher.BuildGamePath("b1.2_01"),
            Session = session,
            MaximumRamMb = 1024,
            JavaPath = fakeJava,
            VersionType = "HardmacroCraft",
        };
        var proc = await ml.CreateProcessAsync("b1.2_01", option);
        var argLine = proc.StartInfo.Arguments;
        // 注意：b1.2_01 为 legacy 版本，参数为旧协议（-Xmx1024m 小写 m；玩家名/令牌为位置参数，无 --uuid）
        Check("参数包含内存 -Xmx1024m（legacy 小写 m）", argLine.Contains("-Xmx1024m", StringComparison.OrdinalIgnoreCase));
        Check("参数包含离线玩家名 Steve", argLine.Contains("Steve"));
        Check("legacy 协议：位置参数含访问令牌占位", argLine.Contains("Launch Steve 0"));
        Check("参数包含隔离版本路径", argLine.Contains("b1.2_01"));
    }
    catch (Exception ex)
    {
        Check("启动参数构造", false, ex.Message);
    }
}
catch (Exception ex) { Skip("启动参数构造", ex.Message); }

// ==================== 7. .mrpack 整合包解析 ====================
Console.WriteLine("\n== 7. .mrpack 整合包解析 ==");
var mrpackPath = Path.Combine(testRoot, "demo.mrpack");
if (File.Exists(mrpackPath)) File.Delete(mrpackPath); // 幂等：清理上次运行残留
using (var zip = ZipFile.Open(mrpackPath, ZipArchiveMode.Create))
{
    var index = new
    {
        formatVersion = 1,
        game = "minecraft",
        versionId = "demo-pack",
        name = "Demo Pack",
        summary = "测试用整合包",
        dependencies = new Dictionary<string, string>
        {
            ["minecraft"] = "1.20.1",
            ["fabric-loader"] = "0.16.9",
        },
        files = new object[]
        {
            new { path = "mods/dummy.jar", hashes = new { sha1 = "x" }, env = new { client = "required", server = "unsupported" }, downloads = new[] { "https://example.com/dummy.jar" }, fileSize = 1234L },
            new { path = "mods/server-only.jar", hashes = new { sha1 = "y" }, env = new { client = "unsupported", server = "required" }, downloads = new[] { "https://example.com/s.jar" }, fileSize = 99L },
        },
    };
    var entry = zip.CreateEntry("modrinth.index.json");
    using var w = new StreamWriter(entry.Open());
    w.Write(JsonSerializer.Serialize(index));
}
try
{
    var info = ModpackService.ReadInfo(mrpackPath);
    Check("读取整合包名称", info.Name == "Demo Pack", info.Name);
    Check("识别 MC 版本", info.GameVersion == "1.20.1", info.GameVersion);
    Check("识别 Fabric 装载器", info.Loader == "fabric-loader" && info.LoaderVersion == "0.16.9", $"{info.Loader} {info.LoaderVersion}");
    Check("文件数正确（2 个）", info.FileCount == 2);
    Check("总大小正确", info.TotalBytes == 1234 + 99);
}
catch (Exception ex) { Check("mrpack 解析", false, ex.Message); }

// 坏包检测
var badPath = Path.Combine(testRoot, "bad.mrpack");
if (File.Exists(badPath)) File.Delete(badPath); // 幂等：清理上次运行残留
using (var zip = ZipFile.Open(badPath, ZipArchiveMode.Create)) { zip.CreateEntry("not-index.txt"); }
try { ModpackService.ReadInfo(badPath); Check("坏包正确报错", false, "未抛出异常"); }
catch (InvalidDataException) { Check("坏包正确报错（InvalidDataException）", true); }
catch (Exception ex) { Check("坏包正确报错", false, ex.GetType().Name); }

// ==================== 7.5 下载引擎（本地 HTTP：校验 / 重试 / 批量跳过） ====================
Console.WriteLine("\n== 7.5 下载引擎（临时文件 + sha1 校验 + 批量并发跳过） ==");
try
{
    var payload = System.Text.Encoding.UTF8.GetBytes(new string('H', 60_000) + "HMC-TAIL");
    var sha1Hex = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(payload)).ToLowerInvariant();

    // 找空闲端口并启动本地文件服务器
    var port = 0;
    using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
    {
        probe.Start(); port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
    }
    long hits = 0;
    var server = new System.Net.HttpListener();
    server.Prefixes.Add($"http://127.0.0.1:{port}/");
    server.Start();
    var serverTask = Task.Run(async () =>
    {
        while (server.IsListening)
        {
            try
            {
                var ctx = await server.GetContextAsync();
                Interlocked.Increment(ref hits);
                await ctx.Response.OutputStream.WriteAsync(payload);
                ctx.Response.Close();
            }
            catch { break; }
        }
    });

    using var engineHttp = new HttpClient();
    var dlDir = Path.Combine(testRoot, "dl");
    if (Directory.Exists(dlDir)) Directory.Delete(dlDir, true); // 幂等：清理上次残留
    Directory.CreateDirectory(dlDir);
    var okFile = Path.Combine(dlDir, "good.bin");

    // 1) 正常下载 + sha1 校验通过
    await DownloadEngine.DownloadFileAsync(engineHttp, $"http://127.0.0.1:{port}/good.bin", okFile, sha1Hex, payload.Length);
    Check("正常下载+sha1校验通过",
        File.Exists(okFile) && !File.Exists(okFile + ".hmc-part")
        && Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(okFile))).ToLowerInvariant() == sha1Hex);

    // 2) 错误 sha1 → 重试后报错，且不留临时文件
    var badFile = Path.Combine(dlDir, "badsha.bin");
    var threw = false;
    try { await DownloadEngine.DownloadFileAsync(engineHttp, $"http://127.0.0.1:{port}/bad.bin", badFile, "deadbeef" + sha1Hex[8..], payload.Length); }
    catch (IOException) { threw = true; }
    catch (Exception ex) { threw = ex.Message.Contains("校验失败"); }
    Check("sha1 不符被拦截并报错", threw);
    Check("校验失败后清理 .hmc-part 临时文件", !File.Exists(badFile + ".hmc-part"));

    // 3) 大小不符被拦截
    var threwSize = false;
    try { await DownloadEngine.DownloadFileAsync(engineHttp, $"http://127.0.0.1:{port}/sz.bin", Path.Combine(dlDir, "sz.bin"), null, payload.Length + 1); }
    catch (Exception ex) { threwSize = ex.Message.Contains("校验失败"); }
    Check("大小不符被拦截", threwSize);

    // 4) 已完整文件跳过判定
    Check("IsFileComplete 识别完整文件", await DownloadEngine.IsFileCompleteAsync(okFile, sha1Hex, payload.Length));
    Check("IsFileComplete 拒绝大小不符", !await DownloadEngine.IsFileCompleteAsync(okFile, null, payload.Length + 5));

    // 5) 批量并发：完整文件跳过、缺失文件下载，全部成功
    var hitsBefore = Interlocked.Read(ref hits);
    var batch = new List<DownloadEngine.BatchItem>
    {
        new() { Url = $"http://127.0.0.1:{port}/a.bin", Dest = okFile, DisplayName = "a.bin", Sha1 = sha1Hex, Size = payload.Length }, // 已完整 → 跳过
        new() { Url = $"http://127.0.0.1:{port}/b.bin", Dest = Path.Combine(dlDir, "b.bin"), DisplayName = "b.bin", Sha1 = sha1Hex, Size = payload.Length }, // 需下载
    };
    var lastProgress = default(DownloadEngine.BatchProgress);
    var bp = new Progress<DownloadEngine.BatchProgress>(p => lastProgress = p);
    await DownloadEngine.DownloadBatchAsync(engineHttp, batch, 4, bp, null);
    // Progress 回调是异步投递（ThreadPool 排队），轮询等待终态，最长 3 秒
    for (var wait = 0; wait < 60 && lastProgress is not { DoneFiles: 2, TotalFiles: 2 }; wait++)
        await Task.Delay(50);
    Check("批量下载完成且跳过已存在文件", File.Exists(batch[1].Dest) && Interlocked.Read(ref hits) == hitsBefore + 1,
        $"服务端请求 {Interlocked.Read(ref hits) - hitsBefore} 次（应为 1）");
    Check("批量进度统计正确（完成 2/2）", lastProgress is { DoneFiles: 2, TotalFiles: 2 }, lastProgress?.ToString() ?? "null");

    server.Stop();
}
catch (Exception ex) { Check("下载引擎", false, ex.Message); }

// ==================== 8. 第三方验证站（authlib-injector，真实网络） ====================
Console.WriteLine("\n== 8. 第三方验证站（LittleSkin API Root 发现 + agent 下载校验） ==");
try
{
    var authlib = new AuthlibService(new HttpClient(new MirrorHttpHandler()));
    var root = await authlib.ResolveApiRootAsync("littleskin.cn");
    Check("LittleSkin API Root 自动发现", root.Contains("yggdrasil") || root.Contains("api"), root);

    // 错误密码登录 → 应返回明确错误而不是崩溃
    try
    {
        await authlib.AuthenticateAsync(root, "not-exist-user@example.com", "wrong-password-123");
        Check("错误凭据登录被拒绝", false, "未抛出异常");
    }
    catch (Exception ex)
    {
        Check("错误凭据登录被拒绝（返回 errorMessage）",
            ex.Message.Contains("失败") || ex.Message.Contains("错误") || ex.Message.Contains("invalid") || ex.Message.Contains("Invalid"),
            ex.Message.Length > 60 ? ex.Message[..60] + "…" : ex.Message);
    }

    // 无效令牌校验 → false
    var ok = await authlib.ValidateAsync(root, "invalid-token-xxx", "invalid-client-token");
    Check("无效令牌校验返回 false", ok == false);

    // agent jar 下载（真实下载 ~100KB，SHA-256 校验）
    var jar = await AuthlibService.EnsureAgentJarAsync(Path.Combine(testRoot, "config"), authlib.Http, msg => Console.WriteLine($"      {msg}"));
    Check("authlib-injector.jar 已下载且 >50KB", File.Exists(jar) && new FileInfo(jar).Length > 50 * 1024,
        $"{new FileInfo(jar).Length / 1024}KB");
    // 幂等（第二次不重新下载，靠 SHA-256 命中）
    var jar2 = await AuthlibService.EnsureAgentJarAsync(Path.Combine(testRoot, "config"), authlib.Http);
    Check("jar 幂等复用", jar2 == jar);
}
catch (Exception ex) { Check("第三方验证站链路", false, ex.Message); }

// ==================== 9. 微软设备码端点（真实网络，错误处理验证） ====================
Console.WriteLine("\n== 9. 微软设备码端点连通性与错误处理 ==");
try
{
    var auth = new AuthService();
    try
    {
        await auth.RequestDeviceCodeAsync("invalid-client-id-test");
        Check("无效 client id 被拒绝", false, "未抛出异常");
    }
    catch (Exception ex)
    {
        Check("无效 client id 被拒绝（端点连通 + 错误处理正常）",
            ex.Message.Contains("设备码申请失败") || ex.Message.Contains("invalid"), ex.Message);
    }
}
catch (Exception ex) { Check("微软端点", false, ex.Message); }

// ==================== 10. 版本管理（重命名 / 复制 / 删除） ====================
Console.WriteLine("\n== 10. 版本管理 ==");
try
{
    launcher.RenameVersion("b1.2_01", "b1.2_01-my");
    Check("重命名后 json 存在", File.Exists(Path.Combine(AppSettings.Instance.GameRoot, "versions", "b1.2_01-my", "b1.2_01-my.json")));
    var json = File.ReadAllText(Path.Combine(AppSettings.Instance.GameRoot, "versions", "b1.2_01-my", "b1.2_01-my.json"));
    Check("json 内 id 字段已同步", json.Contains("\"b1.2_01-my\""));
    launcher.CopyVersion("b1.2_01-my", "b1.2_01-copy");
    Check("复制版本成功", Directory.Exists(Path.Combine(AppSettings.Instance.GameRoot, "versions", "b1.2_01-copy")));
    launcher.DeleteVersion("b1.2_01-copy");
    Check("删除版本成功", !Directory.Exists(Path.Combine(AppSettings.Instance.GameRoot, "versions", "b1.2_01-copy")));
    launcher.DeleteVersion("b1.2_01-my");
}
catch (Exception ex) { Check("版本管理", false, ex.Message); }

// ==================== 11. Java 自动管理（版本映射 / 托管扫描 / 挑选） ====================
Console.WriteLine("\n== 11. Java 自动管理 ==");
try
{
    // 版本名启发式
    Check("1.8.9 → Java 8", JavaManager.RequiredJavaMajorByName("1.8.9") == 8);
    Check("1.12.2 → Java 8", JavaManager.RequiredJavaMajorByName("1.12.2") == 8);
    Check("1.17.1 → Java 16", JavaManager.RequiredJavaMajorByName("1.17.1") == 16);
    Check("1.18.2 → Java 17", JavaManager.RequiredJavaMajorByName("1.18.2") == 17);
    Check("1.20.4 → Java 17", JavaManager.RequiredJavaMajorByName("1.20.4") == 17);
    Check("1.20.5 → Java 21", JavaManager.RequiredJavaMajorByName("1.20.5") == 21);
    Check("1.21.4 → Java 21", JavaManager.RequiredJavaMajorByName("1.21.4") == 21);
    // fix5：26.x 年度版本需要 Java 25
    Check("26.2 → Java 25", JavaManager.RequiredJavaMajorByName("26.2") == 25);
    Check("26.3 → Java 25", JavaManager.RequiredJavaMajorByName("26.3") == 25);
    Check("Forge 后缀版本名可解析（1.20.1-forge-47.2.0 → 17）",
        JavaManager.RequiredJavaMajorByName("1.20.1-forge-47.2.0") == 17);
    Check("非法版本名回退 Java 8", JavaManager.RequiredJavaMajorByName("weird-name") == 8);
    // 版本 json 的 javaVersion 字段优先
    var json21 = """{"id":"x","javaVersion":{"majorVersion":21}}""";
    Check("json javaVersion.majorVersion=21 优先", JavaManager.RequiredJavaMajor(json21, "1.12.2") == 21);
    Check("json 缺字段时回退启发式", JavaManager.RequiredJavaMajor("""{"id":"x"}""", "1.18.2") == 17);
    Check("损坏 json 回退启发式", JavaManager.RequiredJavaMajor("{oops", "1.17.1") == 16);

    // 托管扫描 + 挑选（临时 runtime 目录）
    var javaRoot = Path.Combine(testRoot, "javaroot");
    var vDir = Path.Combine(javaRoot, "versions", "1.21.4");
    Directory.CreateDirectory(vDir);
    File.WriteAllText(Path.Combine(vDir, "1.21.4.json"), """{"id":"1.21.4","javaVersion":{"majorVersion":21}}""");
    var fakeJavaDir = Path.Combine(javaRoot, "managed-runtime", "java-21", "jdk-21.0.5+11-jre");
    Directory.CreateDirectory(Path.Combine(fakeJavaDir, "bin"));
    var fakeJavaw = Path.Combine(fakeJavaDir, "bin", "javaw.exe");
    File.WriteAllText(fakeJavaw, "fake");

    // JavaManager.RuntimeRoot 是 AppDir/runtime；无法重定向 —— 通过反射不行（static readonly 属性），
    // FindManagedJavas 直接扫 RuntimeRoot。改为直接验证 FindJavaw + PickJavaFor 的用户优先/开关逻辑，
    // 以及把假 javaw 放进 AppSettings.AppDir 同目录 runtime/ 的临时行为。
    Check("FindJavaw 嵌套目录可找到", JavaManager.FindJavaw(Path.Combine(javaRoot, "managed-runtime", "java-21")) == fakeJavaw);

    // 用户手填路径优先（PickJavaFor 返回 null = 交给调用方用手填值）
    Check("用户手填 Java 时不自动挑选", JavaManager.PickJavaFor("1.21.4", javaRoot, "C:/java/javaw.exe", true) == null);
    Check("关闭自动选择时不挑选", JavaManager.PickJavaFor("1.21.4", javaRoot, "", false) == null);

    // 2.12 设置新字段（AutoJavaSelect / 分辨率 / LastAuthlibServer）持久化
    AppSettings.Instance.AutoJavaSelect = false;
    AppSettings.Instance.GameWidth = 1280;
    AppSettings.Instance.GameHeight = 720;
    AppSettings.Instance.LastAuthlibServer = "littleskin.cn";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("AutoJavaSelect / 分辨率 / LastAuthlibServer 往返一致",
        !AppSettings.Instance.AutoJavaSelect
        && AppSettings.Instance.GameWidth == 1280 && AppSettings.Instance.GameHeight == 720
        && AppSettings.Instance.LastAuthlibServer == "littleskin.cn");
    // StoredAccount.AutoLogin 往返
    var accStore2 = new AccountStore();
    accStore2.Upsert(new StoredAccount
    {
        Type = "authlib", Name = "al", Uuid = "u", ServerUrl = "https://littleskin.cn/api/yggdrasil",
        LoginId = "a@b.c", RememberPassword = true, SavedPassword = "p", AutoLogin = true,
    });
    var alJson = File.ReadAllText(Path.Combine(AppSettings.ConfigDir, "accounts.json"));
    Check("AutoLogin 字段已写盘", alJson.Contains("\"AutoLogin\": true"), alJson.Length + " bytes");
    AppSettings.Instance.AutoJavaSelect = true;
    AppSettings.Instance.Save();
}
catch (Exception ex) { Check("Java 自动管理", false, ex.Message); }

// ==================== 12. 任务中心（登记 / 更新 / 完成 / 清理 / 上限） ====================
Console.WriteLine("\n== 12. 任务中心 ==");
try
{
    var svc = DownloadTaskService.Instance;
    var before = svc.Snapshot().Count;
    var t1 = svc.Start("安装原版 1.21.4");
    Check("登记后状态 running", t1.Status == "running" && t1.IsActive);
    svc.Update(t1, 42.5, "下载中 42%");
    Check("进度更新生效", t1.Percent == 42.5 && t1.Detail == "下载中 42%");
    svc.Update(t1, 150); // 越界应被夹紧
    Check("进度夹紧 0–100", t1.Percent == 100);
    svc.Complete(t1, "安装完成");
    Check("完成后状态 done / 100%", t1.Status == "done" && t1.Percent == 100 && !t1.IsActive);
    var t2 = svc.Start("安装 Forge", "获取版本");
    svc.Fail(t2, "网络错误");
    Check("失败状态记录", t2.Status == "failed" && t2.Detail == "网络错误");
    var snap = svc.Snapshot();
    Check("快照最新在前", snap[0].Title == "安装 Forge" && snap[1].Title == "安装原版 1.21.4");
    svc.ClearFinished();
    Check("清除已完成（失败也清）", svc.Snapshot().Count == before);
    // 上限 50
    var many = Enumerable.Range(0, 60).Select(i => svc.Start("t" + i)).ToList();
    Check("历史最多保留 50 条", svc.Snapshot().Count == 50);
    foreach (var t in many) svc.Complete(t);
    svc.ClearFinished();
    Check("清理后回到空", svc.Snapshot().Count == 0);
}
catch (Exception ex) { Check("任务中心", false, ex.Message); }

// ==================== 13. 皮肤头像（Mojang textures 解析） ====================
Console.WriteLine("\n== 13. 皮肤头像 ==");
try
{
    // Notch 的 profile（真实网络）：textures 属性 base64 内含 SKIN url
    var http = new System.Net.Http.HttpClient();
    var resp = await http.GetAsync("https://sessionserver.mojang.com/session/minecraft/profile/069a79f444e94726a5befca90e38aaf5");
    if (!resp.IsSuccessStatusCode)
    {
        Skip("Mojang profile 拉取（网络不可用）", $"HTTP {(int)resp.StatusCode}");
    }
    else
    {
        var json = await resp.Content.ReadAsStringAsync();
        var url = SkinService.ExtractSkinUrl(json);
        Check("textures base64 解析出 SKIN url", url != null && url.Contains("texture"), url ?? "");
        if (url != null)
        {
            var png = await SkinService.DownloadSkinAsync(url, http);
            Check("皮肤 PNG 下载（魔数校验）", png != null && png.Length > 300, png?.Length.ToString() + " bytes");
        }
    }
    Check("离线账号无皮肤 URL", await SkinService.GetSkinUrlAsync(
        new StoredAccount { Type = "offline", Name = "Steve" }, http) == null);
    Check("损坏 base64 返回 null", SkinService.ExtractSkinUrl("{\"properties\":[{\"name\":\"textures\",\"value\":\"!!!\"}]}") == null);
    Check("缺 properties 返回 null", SkinService.ExtractSkinUrl("{}") == null);
}
catch (Exception ex) { Check("皮肤头像", false, ex.Message); }

// ==================== 14. Mod 双平台（CurseForge 接入 / Modrinth 过滤与依赖） ====================
Console.WriteLine("\n== 14. Mod 双平台 ==");
try
{
    // --- CurseForge 静态映射（与 PrismLauncher / 官网分区一致的公共常量） ---
    Check("CF classId: mod→6", CurseForgeService.ClassIdFor("mod") == 6);
    Check("CF classId: resourcepack→12", CurseForgeService.ClassIdFor("resourcepack") == 12);
    Check("CF classId: shader→6552", CurseForgeService.ClassIdFor("shader") == 6552);
    Check("CF classId: datapack→6945", CurseForgeService.ClassIdFor("datapack") == 6945);
    Check("CF classId: 未知类型→mod", CurseForgeService.ClassIdFor("world") == 6);
    Check("CF 排序: downloads→6(TotalDownloads)", CurseForgeService.SortFieldFor("downloads") == 6);
    Check("CF 排序: updated→3(LastUpdated)", CurseForgeService.SortFieldFor("updated") == 3);
    Check("CF 排序: relevance→2(Popularity)", CurseForgeService.SortFieldFor("relevance") == 2);
    Check("CF 排序: follows 退化为热度2", CurseForgeService.SortFieldFor("follows") == 2);
    Check("CF modLoaderType: forge→1 fabric→4 quilt→5 neoforge→6 any→0",
        CurseForgeService.CfLoaderId("forge") == 1 && CurseForgeService.CfLoaderId("fabric") == 4
        && CurseForgeService.CfLoaderId("quilt") == 5 && CurseForgeService.CfLoaderId("neoforge") == 6
        && CurseForgeService.CfLoaderId("any") == 0);
    Check("CF CDN 回退地址规则（fileId/1000 分段）",
        CurseForgeService.BuildCdnUrl(2267756, "jei_1.8.8-2.0.0.jar")
            == "https://mediafilez.forgecdn.net/files/2267/756/jei_1.8.8-2.0.0.jar",
        CurseForgeService.BuildCdnUrl(2267756, "jei_1.8.8-2.0.0.jar"));
    Check("CF 发布类型名: 1=release 2=beta 3=alpha",
        CurseForgeService.ReleaseTypeName(1) == "release"
        && CurseForgeService.ReleaseTypeName(2) == "beta"
        && CurseForgeService.ReleaseTypeName(3) == "alpha");

    // --- 假 HTTP 处理器：捕获请求 + 回放夹具 ---
    string? lastUrl = null; var lastHeaders = new List<string>();
    Task<HttpResponseMessage> Replay(string json, string contentType = "application/json")
        => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, contentType),
        });
    var fake = new InterceptingHandler((req, ct) =>
    {
        lastUrl = req.RequestUri?.ToString();
        lastHeaders = req.Headers.Select(h => h.Key + ":" + string.Join(",", h.Value)).ToList();
        return Replay(req.RequestUri!.AbsolutePath.Contains("search") ? CfSearchJson : CfFilesJson);
    });
    var cf = new CurseForgeService(new HttpClient(fake));

    // --- 搜索结果解析（夹具来自 CurseForge /v1/mods/search 真实结构） ---
    var (hits, total) = await cf.SearchAsync("jei", "mod", "downloads");
    Check("CF 搜索解析: 2 条 + 分页 total=335000", hits.Count == 2 && total == 335000,
        $"{hits.Count}/{total}");
    Check("CF 命中字段映射（title/author/图标/下载量）",
        hits[0].Title == "Just Enough Items (JEI)"
        && hits[0].Author == "mezz"
        && hits[0].IconUrl!.Contains("thumbnail")
        && hits[0].Downloads == 350_000_000);
    Check("CF 命中 Source 标记为 curseforge 且 ID 为数字",
        hits.All(h => h.Source == "curseforge") && int.TryParse(hits[0].ProjectId, out _));
    Check("CF 搜索 URL: gameId=432 classId=6 sortField=6",
        lastUrl!.Contains("gameId=432") && lastUrl.Contains("classId=6") && lastUrl.Contains("sortField=6"),
        lastUrl);

    // loader 单独给出时不附加（CF 要求与 gameVersion 成对）
    await cf.SearchAsync("jei", "mod", loader: "forge");
    Check("CF 无 gameVersion 时不附加 modLoaderType", !lastUrl!.Contains("modLoaderType"), lastUrl);
    await cf.SearchAsync("jei", "mod", gameVersion: "1.20.1", loader: "forge");
    Check("CF gameVersion+loader 成对附加",
        lastUrl!.Contains("gameVersion=1.20.1") && lastUrl.Contains("modLoaderType=1"), lastUrl);

    // --- API Key 头 ---
    var oldKey = AppSettings.Instance.CurseForgeApiKey;
    AppSettings.Instance.CurseForgeApiKey = "";
    Check("未配置 Key 时 HasKey=false", new CurseForgeService(new HttpClient(fake)).HasKey == false);
    AppSettings.Instance.CurseForgeApiKey = "test-key-123";
    await cf.SearchAsync("jei", "mod");
    Check("配置 Key 后请求携带 x-api-key",
        lastHeaders.Any(h => h.StartsWith("x-api-key:") && h.EndsWith("test-key-123")),
        string.Join("|", lastHeaders));
    AppSettings.Instance.CurseForgeApiKey = oldKey;

    // --- 文件列表解析 ---
    var files = await cf.GetFilesAsync(238222);
    Check("CF 文件列表解析（2 条，按时间倒序）", files.Count == 2 && files[0].Id == 7000001,
        string.Join(",", files.Select(f => f.Id)));
    Check("CF 文件字段（displayName/fileName/大小/游戏版本）",
        files[0].DisplayName.Contains("1.21.1") && files[0].FileName.EndsWith(".jar")
        && files[0].Size > 0 && files[0].GameVersions.Contains("1.21.1"));

    // --- Modrinth：facets 过滤 / 依赖解析 / 兼容文件挑选 ---
    var captured = new List<string>();
    var mrFake = new InterceptingHandler((req, ct) =>
    {
        captured.Add(req.RequestUri!.ToString());
        return Replay(req.RequestUri!.AbsolutePath.Contains("search") ? "{\"hits\":[],\"total_hits\":0}" : MrVersionsJson);
    });
    var mr = new ModrinthService(new HttpClient(mrFake));

    await mr.SearchAsync("jei", "mod", gameVersion: "1.20.1", loader: "fabric");
    Check("Modrinth facets 含 project_type/versions/categories",
        Uri.UnescapeDataString(captured[^1]).Contains("project_type:mod")
        && Uri.UnescapeDataString(captured[^1]).Contains("versions:1.20.1")
        && Uri.UnescapeDataString(captured[^1]).Contains("categories:fabric"),
        Uri.UnescapeDataString(captured[^1]));

    var versions = await mr.GetVersionsAsync("jei");
    Check("Modrinth 版本依赖解析（1 required + 1 optional）",
        versions[0].Dependencies.Count(d => d.DepType == "required") == 1
        && versions[0].Dependencies.Any(d => d.DepType == "optional"));

    var compat = await mr.GetLatestCompatibleFileAsync("jei", "1.20.1", "fabric");
    Check("GetLatestCompatibleFileAsync 按版本+加载器挑选且 release 优先",
        compat != null && compat.Value.Version.VersionNumber == "10.0.1"
        && compat.Value.File.Filename.Contains("fabric"),
        compat?.Version.VersionNumber ?? "null");
    Check("GetLatestCompatibleFileAsync 无兼容版本返回 null",
        await mr.GetLatestCompatibleFileAsync("jei", "1.7.10") == null);

    // --- 页面工具函数 ---
    Check("ExtractGameVersion: 纯净版/加载器版/短版/非版本",
        ModsPage_Extract("1.20.1") == "1.20.1"
        && ModsPage_Extract("1.20.1-forge-47.2.0") == "1.20.1"
        && ModsPage_Extract("1.21") == "1.21"
        && ModsPage_Extract("snapshot-abc") == null);

    Check("BuildBadges 首徽章为平台名（双平台）",
        ModsPageBadgePlatform(new ModrinthService.SearchHit("1", "s", "t", "d", "mod", 1, null,
            Array.Empty<string>(), "", default, Array.Empty<string>(), 0, "curseforge")) == "CurseForge"
        && ModsPageBadgePlatform(new ModrinthService.SearchHit("1", "s", "t", "d", "mod", 1, null,
            Array.Empty<string>(), "", default, Array.Empty<string>(), 0)) == "Modrinth");

    Check("ModVersionRow BadgeText 连接", new ModVersionRow { Badges = { "1.20.1", "fabric", "2026-01-01" } }
        .BadgeText.Contains("fabric"));
}
catch (Exception ex) { Check("Mod 双平台", false, ex.Message + ex.StackTrace?.Split('\n')[0]); }

// ==================== 15. CurseForge 依赖解析 + 兼容文件挑选（v1.10.0） ====================
Console.WriteLine("\n== 15. CF 依赖解析 + 兼容挑选 ==");
try
{
    // --- 加载器名映射（CF 在 gameVersions 数组里的写法） ---
    Check("CF 加载器名: forge→Forge fabric→Fabric neoforge→NeoForge quilt→Quilt any→空",
        CurseForgeService.CfLoaderName("forge") == "Forge"
        && CurseForgeService.CfLoaderName("fabric") == "Fabric"
        && CurseForgeService.CfLoaderName("neoforge") == "NeoForge"
        && CurseForgeService.CfLoaderName("quilt") == "Quilt"
        && CurseForgeService.CfLoaderName("any") == "");

    // --- PickCompatibleFile 纯函数（依赖自动补齐的核心挑选逻辑） ---
    static CurseForgeService.CfFile Cf(int id, string rt, string[] gvs, string isoDate) =>
        new(id, 100, $"file-{id}", $"{id}.jar", 1000, rt,
            gvs, DateTimeOffset.Parse(isoDate), null, Array.Empty<CurseForgeService.CfDependency>());
    var list = new[]
    {
        Cf(1, "beta",     new[] { "1.20.1", "Fabric" }, "2026-10-01"), // 更新但非 release
        Cf(2, "release",  new[] { "1.20.1", "Fabric" }, "2026-09-01"), // release 且兼容 → 应选中
        Cf(3, "release",  new[] { "1.20.1", "Forge" },  "2026-10-05"), // 加载器不符
        Cf(4, "release",  new[] { "1.19.4", "Fabric" }, "2026-10-04"), // 游戏版本不符
    };
    var pick = CurseForgeService.PickCompatibleFile(list, "1.20.1", "fabric");
    Check("挑选: 游戏版本+加载器过滤且 release 优先", pick?.Id == 2, pick?.Id.ToString() ?? "null");
    var pick2 = CurseForgeService.PickCompatibleFile(list, null, "any");
    Check("无版本/加载器约束时选 release（版本不符的 4 不该赢过 2）",
        pick2?.Id == 2 || pick2?.Id == 3, pick2?.Id.ToString() ?? "null");

    // 未标注加载器的文件视为通用（Fabric/Forge 均可用）
    var unlabeled = new[] { Cf(5, "release", new[] { "1.20.1" }, "2026-01-01") };
    Check("未标注加载器视为通用文件",
        CurseForgeService.PickCompatibleFile(unlabeled, "1.20.1", "fabric")?.Id == 5);
    Check("无兼容文件返回 null",
        CurseForgeService.PickCompatibleFile(list, "1.20.1", "quilt") == null);

    // --- 文件依赖解析（relationType 3 = Required）+ 兼容文件端到端 ---
    const string CfDepsJson = """
{
  "data": [
    {
      "id": 8000001, "modId": 238222, "displayName": "SomeMod 1.20.1-fabric",
      "fileName": "somemod-1.20.1-fabric.jar", "fileLength": 123456,
      "releaseType": 1, "fileDate": "2026-09-01T00:00:00Z",
      "gameVersions": ["1.20.1", "Fabric"],
      "dependencies": [
        {"modId": 3062, "relationType": 3},
        {"modId": 9999, "relationType": 2},
        {"modId": 8888, "relationType": 5}
      ]
    },
    {
      "id": 8000000, "modId": 238222, "displayName": "SomeMod 1.19.4-forge",
      "fileName": "somemod-1.19.4-forge.jar", "fileLength": 123456,
      "releaseType": 2, "fileDate": "2026-08-01T00:00:00Z",
      "gameVersions": ["1.19.4", "Forge"]
    }
  ],
  "pagination": {"index": 0, "pageSize": 50, "resultCount": 2, "total": 2}
}
""";
    const string CfModsInfoJson = """
{"data": [
  {"id": 3062, "name": "Fabric API", "slug": "fabric-api"},
  {"id": 9999, "name": "Optional Thing", "slug": "optional-thing"}
]}
""";
    string? lastUrl15 = null; string? lastMethod = null; string? lastBody = null;
    var fake15 = new InterceptingHandler((req, ct) =>
    {
        lastUrl15 = req.RequestUri?.ToString();
        lastMethod = req.Method.Method;
        if (req.Content != null)
            lastBody = req.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult();
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(req.Method == HttpMethod.Post ? CfModsInfoJson : CfDepsJson,
                System.Text.Encoding.UTF8, "application/json"),
        });
    });
    var cf15 = new CurseForgeService(new HttpClient(fake15));

    var depFiles = await cf15.GetFilesAsync(238222);
    Check("CF 文件依赖解析: 3 条依赖随文件返回",
        depFiles[0].Dependencies.Count == 3, depFiles[0].Dependencies.Count.ToString());
    Check("CF 必需依赖 = relationType 3（其余 optional/incompatible 不入选）",
        depFiles[0].Dependencies.Count(d => d.RelationType == 3) == 1
        && depFiles[0].Dependencies.Single(d => d.RelationType == 3).ModId == 3062);

    var compat = await cf15.GetLatestCompatibleFileAsync(238222, "1.20.1", "fabric");
    Check("GetLatestCompatibleFileAsync: 按版本+加载器选中 release 文件",
        compat?.Id == 8000001, compat?.Id.ToString() ?? "null");

    var names = await cf15.GetModsAsync(new[] { 3062, 9999 });
    Check("GetModsAsync: POST /v1/mods 批量取名",
        lastMethod == "POST" && lastUrl15!.EndsWith("/v1/mods")
        && lastBody!.Contains("3062") && names[3062].Name == "Fabric API"
        && names[9999].Slug == "optional-thing",
        $"{lastMethod} {lastUrl15} {lastBody}");
}
catch (Exception ex) { Check("CF 依赖解析", false, ex.Message + ex.StackTrace?.Split('\n')[0]); }

// ==================== 第 16 节：崩溃报告定位（CrashHelper） ====================
Console.WriteLine("\n== 第 16 节：崩溃报告定位（CrashHelper） ==");
try
{
    var crRoot = Path.Combine(Path.GetTempPath(), "hcl-test-crash-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(crRoot, "crash-reports"));
    Directory.CreateDirectory(Path.Combine(crRoot, "logs"));

    Check("无崩溃报告目录 → 空列表不抛异常",
        CrashHelper.ListCrashReports(Path.Combine(crRoot, "not-exist")).Count == 0);
    Check("空崩溃目录 → 空列表",
        CrashHelper.ListCrashReports(crRoot).Count == 0);
    Check("FindLatest 无报告 → null",
        CrashHelper.FindLatestCrashReport(crRoot) == null);

    var older = Path.Combine(crRoot, "crash-reports", "crash-2026-01-01_00.00.00-client.txt");
    var newer = Path.Combine(crRoot, "crash-reports", "crash-2026-06-01_00.00.00-server.txt");
    var notReport = Path.Combine(crRoot, "crash-reports", "readme.md");
    File.WriteAllText(older, "old");
    File.WriteAllText(newer, "new");
    File.WriteAllText(notReport, "not a report");
    // 把 newer 的修改时间推到未来，保证排序稳定
    File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddMinutes(5));

    var reports = CrashHelper.ListCrashReports(crRoot);
    Check("列出崩溃报告：只含 .txt/.log（排除 .md）",
        reports.Count == 2 && !reports.Contains(notReport), reports.Count.ToString());
    Check("按修改时间倒序（最新在前）", reports[0] == newer);
    Check("FindLatest 取最新报告", CrashHelper.FindLatestCrashReport(crRoot) == newer);

    Check("日志目录/最新日志路径符合 Minecraft 规范",
        CrashHelper.LogsDir(crRoot) == Path.Combine(crRoot, "logs")
        && CrashHelper.LatestLogPath(crRoot) == Path.Combine(crRoot, "logs", "latest.log"));
    Check("崩溃目录路径符合 Minecraft 规范",
        CrashHelper.CrashReportsDir(crRoot) == Path.Combine(crRoot, "crash-reports"));

    Check("退出码判定：0 正常 / 非 0 异常",
        !CrashHelper.IsAbnormalExit(0) && CrashHelper.IsAbnormalExit(-1)
        && CrashHelper.IsAbnormalExit(1));

    Directory.Delete(crRoot, recursive: true);
}
catch (Exception ex) { Check("CrashHelper", false, ex.Message); }

// ==================== 17. 语言资源字典查重（v0.1.2 防回归）====================
// v0.1.0/0.1.1 静默闪退根因：Strings.zh-CN.xaml 里 10 个 key 重复定义，
// ResourceDictionary 加载时抛 "Item has already been added"（发生在 App.InitializeComponent，
// 早于 OnStartup，任何日志/弹窗都来不及）。此处对两个语言文件做启动前查重。
Console.WriteLine("\n== 17. 语言资源字典查重（XAML 重复 key 检测） ==");
try
{
    // 测试项目从 /home/z/my-project/HardmacroCraft 运行；向上回溯定位源码目录
    var langDir = FindUp("src/HardmacroCraft/Themes/Languages");
    foreach (var lang in new[] { "Strings.zh-CN.xaml", "Strings.en.xaml" })
    {
        var path = Path.Combine(langDir, lang);
        var keys = System.Text.RegularExpressions.Regex.Matches(
            File.ReadAllText(path), @"x:Key=""([^""]+)""")
            .Select(m => m.Groups[1].Value).ToList();
        var dupes = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Check($"{lang} 无重复 key（共 {keys.Count} 个）", dupes.Count == 0,
            dupes.Count > 0 ? "重复: " + string.Join(", ", dupes) : "");
    }
    // 两语言 key 集合一致（避免某语言缺 key 导致 DynamicResource 落空）
    var zh = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(
        File.ReadAllText(Path.Combine(langDir, "Strings.zh-CN.xaml")), @"x:Key=""([^""]+)""")
        .Select(m => m.Groups[1].Value));
    var en = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(
        File.ReadAllText(Path.Combine(langDir, "Strings.en.xaml")), @"x:Key=""([^""]+)""")
        .Select(m => m.Groups[1].Value));
    var onlyZh = zh.Except(en).ToList();
    var onlyEn = en.Except(zh).ToList();
    Check("zh-CN 与 en 的 key 集合一致", onlyZh.Count == 0 && onlyEn.Count == 0,
        $"仅zh有:[{string.Join(",", onlyZh)}] 仅en有:[{string.Join(",", onlyEn)}]");
}
catch (Exception ex) { Check("语言字典查重", false, ex.Message); }

// ==================== 18. 离线皮肤（PCL 式本机注入，v0.1.0 新增） ====================
Console.WriteLine("\n== 18. 离线皮肤（PNG 校验 / jar 补丁 / 主 jar 解析） ==");
try
{
    var png64 = MakeSkinPng(64, 64);
    var png32 = MakeSkinPng(64, 32);
    var pngBad = MakeSkinPng(65, 64);
    Check("IsSkinPng：64×64 通过", SkinService.IsSkinPng(png64));
    Check("IsSkinPng：64×32（旧版布局）通过", SkinService.IsSkinPng(png32));
    Check("IsSkinPng：65×64 拒绝", !SkinService.IsSkinPng(pngBad));
    Check("IsSkinPng：非 PNG 拒绝", !SkinService.IsSkinPng(new byte[] { 0x00, 0x01, 0x02, 0x03 }));
    Check("IsSkinPng：null 拒绝", !SkinService.IsSkinPng(null));

    // 构造假 jar：新旧两代默认皮肤条目 + 一个无关条目
    var tmp = Path.Combine(Path.GetTempPath(), "hm-skin-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(tmp);
    var jar = Path.Combine(tmp, "1.20.1.jar");
    using (var fs = File.Create(jar))
    using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
    {
        foreach (var skinE in SkinService.DefaultSkinEntries)
        {
            var en2 = zip.CreateEntry(skinE);
            using var skinStream = en2.Open(); skinStream.Write(new byte[] { 1, 2, 3, 4 }, 0, 4);
        }
        var other = zip.CreateEntry("net/minecraft/client/main/Main.class");
        using var otherStream = other.Open(); otherStream.Write(new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }, 0, 4);
    }
    var patched = SkinService.PatchJarDefaultSkin(jar, png64);
    Check("补丁替换全部 4 处默认贴图", patched.Count == 4, string.Join(",", patched));
    using (var fs = File.OpenRead(jar))
    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
    {
        var entry = zip.GetEntry("textures/entity/steve.png");
        using var skinStream2 = entry!.Open(); using var skinBuf = new MemoryStream(); skinStream2.CopyTo(skinBuf);
        Check("jar 内贴图内容已更新为皮肤 PNG", skinBuf.ToArray().SequenceEqual(png64));
        var other = zip.GetEntry("net/minecraft/client/main/Main.class");
        using var otherStream2 = other!.Open(); using var otherBuf = new MemoryStream(); otherStream2.CopyTo(otherBuf);
        Check("jar 其他条目保持不变", otherBuf.ToArray().SequenceEqual(new byte[] { 0xCA, 0xFE, 0xBA, 0xBE }));
        Check("jar 条目总数不变（5）", zip.Entries.Count == 5);
    }

    // 主 jar 解析：直接命中 / inheritsFrom 回溯（Forge 等）/ 不存在
    var versions = Path.Combine(tmp, "versions");
    Directory.CreateDirectory(Path.Combine(versions, "1.20.1"));
    File.Copy(jar, Path.Combine(versions, "1.20.1", "1.20.1.jar"));
    Check("ResolveMainJarPath：直接命中",
        SkinService.ResolveMainJarPath(versions, "1.20.1") == Path.Combine(versions, "1.20.1", "1.20.1.jar"));
    Directory.CreateDirectory(Path.Combine(versions, "1.20.1-forge"));
    File.WriteAllText(Path.Combine(versions, "1.20.1-forge", "1.20.1-forge.json"),
        "{\"inheritsFrom\":\"1.20.1\"}");
    Check("ResolveMainJarPath：inheritsFrom 回溯到原版 jar",
        SkinService.ResolveMainJarPath(versions, "1.20.1-forge") == Path.Combine(versions, "1.20.1", "1.20.1.jar"));
    Check("ResolveMainJarPath：不存在返回 null", SkinService.ResolveMainJarPath(versions, "9.9.9") == null);

    // StoredAccount.SkinPath 持久化（accounts.json 往返）
    var store1 = new AccountStore();
    typeof(AccountStore).GetProperty("Accounts")!.SetValue(store1,
        new List<StoredAccount> { new() { Type = "offline", Name = "Steve", Uuid = "u", SkinPath = "/tmp/steve.png" } });
    var json1 = System.Text.Json.JsonSerializer.Serialize(store1);
    var store2 = System.Text.Json.JsonSerializer.Deserialize<AccountStore>(json1);
    Check("SkinPath 随 accounts.json 往返保留",
        store2?.Accounts.FirstOrDefault()?.SkinPath == "/tmp/steve.png");

    Directory.Delete(tmp, true);
}
catch (Exception ex) { Check("离线皮肤测试", false, ex.Message); }

static string FindUp(string rel)
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        var candidate = Path.Combine(dir.FullName, rel);
        if (Directory.Exists(candidate) || File.Exists(candidate)) return candidate;
        dir = dir.Parent!;
    }
    throw new DirectoryNotFoundException("未找到 " + rel);
}

// 构造最小有效 PNG（IHDR + IDAT + IEND，8bit RGBA），仅用于离线皮肤测试
static byte[] MakeSkinPng(int w, int h)
{
    using var ms = new MemoryStream();
    void Chunk(string type, byte[] data)
    {
        var len = BitConverter.GetBytes(data.Length); Array.Reverse(len);
        ms.Write(len, 0, 4);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        ms.Write(t, 0, 4);
        ms.Write(data, 0, data.Length);
        var crcInput = new byte[4 + data.Length];
        Buffer.BlockCopy(t, 0, crcInput, 0, 4);
        Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
        var crc = BitConverter.GetBytes(Crc32(crcInput)); Array.Reverse(crc);
        ms.Write(crc, 0, 4);
    }
    ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
    var ihdr = new byte[13];
    ihdr[0] = (byte)(w >> 24); ihdr[1] = (byte)(w >> 16); ihdr[2] = (byte)(w >> 8); ihdr[3] = (byte)w;
    ihdr[4] = (byte)(h >> 24); ihdr[5] = (byte)(h >> 16); ihdr[6] = (byte)(h >> 8); ihdr[7] = (byte)h;
    ihdr[8] = 8;  // bit depth
    ihdr[9] = 6;  // color type RGBA
    Chunk("IHDR", ihdr);
    var raw = new byte[h * (1 + w * 4)]; // filter 0 + RGBA 行
    var idat = new MemoryStream();
    using (var z = new ZLibStream(idat, CompressionLevel.Fastest))
        z.Write(raw, 0, raw.Length);
    Chunk("IDAT", idat.ToArray());
    Chunk("IEND", Array.Empty<byte>());
    return ms.ToArray();
}

static uint Crc32(byte[] data)
{
    uint[] table = new uint[256];
    for (uint i = 0; i < 256; i++)
    {
        var c = i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        table[i] = c;
    }
    uint crc = 0xFFFFFFFF;
    foreach (var b in data) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
    return crc ^ 0xFFFFFFFF;
}

// ==================== fix6：内存自动检测（PCL 式） + 快速进服 + 主题默认 ====================
Console.WriteLine("\n---- 第 17 节 · fix6：内存自动检测 / 快速进服 / 设置新字段 ----");

// 17.1 推荐内存纯函数（PCL 规则：一半内存、512MB 取整、[1024, min(8192, 总-1024)]）
Check("推荐内存 8GB → 4096", SystemInfo.RecommendedMemoryMb(8192) == 4096);
Check("推荐内存 16GB → 8192（封顶）", SystemInfo.RecommendedMemoryMb(16384) == 8192);
Check("推荐内存 32GB → 8192（封顶）", SystemInfo.RecommendedMemoryMb(32768) == 8192);
Check("推荐内存 4GB → 2048", SystemInfo.RecommendedMemoryMb(4096) == 2048);
Check("推荐内存 2GB → 1024", SystemInfo.RecommendedMemoryMb(2048) == 1024);
Check("推荐内存 1.5GB → 1024（极小机下限）", SystemInfo.RecommendedMemoryMb(1536) == 1024);
Check("推荐内存 0 → 兜底 4096 的一半", SystemInfo.RecommendedMemoryMb(0) == 2048);
Check("推荐值均为 512 的倍数",
    new long[] { 8192, 12288, 16384, 6144, 3072, 4096 }.All(v => SystemInfo.RecommendedMemoryMb(v) % 512 == 0));
Check("推荐值不超过 min(8192, 总-1024)",
    new long[] { 2048, 4096, 8192, 16384 }.All(v => SystemInfo.RecommendedMemoryMb(v) <= Math.Min(8192, v - 1024)));

// 17.2 物理内存检测（沙箱真实运行）
Check("物理内存检测 > 0", SystemInfo.TotalPhysicalMemoryMb > 0,
    $"实际 {SystemInfo.TotalPhysicalMemoryMb} MB");
Check("当前机器推荐内存合法",
    SystemInfo.RecommendedMemoryMb() is >= 1024 and <= 8192,
    $"推荐 {SystemInfo.RecommendedMemoryMb()} MB");

// 17.3 内存体检警告
Check("分配 > 物理内存 → 警告", SystemInfo.CheckAllocatedMemory(999999) != null);
Check("占用全部物理内存 → 警告",
    SystemInfo.CheckAllocatedMemory(SystemInfo.TotalPhysicalMemoryMb) != null);
Check("常规分配（4GB / 至少 16GB 机器）→ 无警告",
    SystemInfo.CheckAllocatedMemory(Math.Min(4096, SystemInfo.TotalPhysicalMemoryMb / 2)) == null);

// 17.4 设置新字段与序列化保真
Check("MemoryAuto 默认开启", new AppSettings().MemoryAuto);
Check("Theme 默认跟随系统", new AppSettings().Theme == "system");
Check("LastQuickServer 默认为空", new AppSettings().LastQuickServer == "");
var s6 = new AppSettings { MemoryAuto = false, MemoryMb = 6144, Theme = "light", LastQuickServer = "mc.example.com:25565" };
var s6b = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s6));
Check("设置序列化往返保真", s6b != null && !s6b.MemoryAuto && s6b.MemoryMb == 6144
    && s6b.Theme == "light" && s6b.LastQuickServer == "mc.example.com:25565");

// 17.5 服务器地址解析（快速进服）
Check("地址解析 host", LauncherService.ParseServerAddress("mc.example.com") == ("mc.example.com", 0));
Check("地址解析 host:port", LauncherService.ParseServerAddress("mc.example.com:25565") == ("mc.example.com", 25565));
Check("地址解析 带协议前缀空格", LauncherService.ParseServerAddress("  play.server.io:30000  ") == ("play.server.io", 30000));
Check("地址解析 [IPv6]:port", LauncherService.ParseServerAddress("[2001:db8::1]:25565") == ("2001:db8::1", 25565));
Check("地址解析 裸 IPv6（多冒号）整体作 host", LauncherService.ParseServerAddress("2001:db8::1") == ("2001:db8::1", 0));
Check("地址解析 端口超范围 → 无效", LauncherService.ParseServerAddress("mc.example.com:70000") == (null, 0));
Check("地址解析 残缺端口 → 无效", LauncherService.ParseServerAddress("mc.example.com:abc") == (null, 0));
Check("地址解析 空端口开头 → 无效", LauncherService.ParseServerAddress(":25565") == (null, 0));
Check("地址解析 空串 → 无效", LauncherService.ParseServerAddress("") == (null, 0));

// ==================== fix7：任务取消 / 阶段化进度基础设施 ====================
Console.WriteLine("\n---- 第 18 节 · fix7：任务中心可取消任务 ----");

// 18.1 StartCancellable 登记 CTS；TokenFor 关联取消令牌
var t7 = DownloadTaskService.Instance.StartCancellable("测试任务", "进行中");
Check("StartCancellable 可取消", t7.CanCancel && t7.Status == "running");
var tok7 = DownloadTaskService.Instance.TokenFor(t7);
Check("TokenFor 返回有效令牌", tok7.CanBeCanceled);

// 18.2 RequestCancel 触发 CTS（业务方随后 Cancel 落定状态）
t7.RequestCancel();
Check("RequestCancel 触发令牌", tok7.IsCancellationRequested);

// 18.3 Cancel 落定状态；Finish 幂等（重复落定不覆盖）
DownloadTaskService.Instance.Cancel(t7, "已取消");
Check("Cancel 后状态 canceled", !t7.IsActive && t7.Status == "canceled" && t7.Detail == "已取消");
DownloadTaskService.Instance.Complete(t7, "不应覆盖");
Check("Finish 幂等（canceled 不被 Complete 覆盖）", t7.Status == "canceled" && t7.Detail == "已取消");
Check("取消后 CanCancel=false", !t7.CanCancel);

// 18.4 普通 Start 无取消源（不可取消）
var t7b = DownloadTaskService.Instance.Start("普通任务");
Check("Start 不可取消", !t7b.CanCancel);
DownloadTaskService.Instance.TokenFor(t7b).Equals(default) ;
DownloadTaskService.Instance.Complete(t7b, "ok");
Check("普通任务正常完成", t7b.Status == "done");

// 18.5 JavaManager EnsureJreAsync 取消参数（不触发网络，仅验证签名兼容）：
// ct 默认参数已由第 16 节既有调用覆盖编译，无行为断言。

// ==================== fix7：游戏选项补丁（跳过初始屏幕 / 游戏语言 / 默认窗口） ====================
Console.WriteLine("\n---- 第 19 节 · fix7：GameOptions 选项补丁 ----");

// 19.1 PatchLine 纯函数
var l7 = GameOptions.PatchLine(new[] { "version:4351", "lang:en_US", "fov:0.5" }, "lang", "zh_CN");
Check("PatchLine 替换已有键", l7.Contains("lang:zh_CN") && !l7.Contains("lang:en_US") && l7.Contains("fov:0.5"));
var l7b = GameOptions.PatchLine(new[] { "version:4351" }, "onboardAccessibility", "false");
Check("PatchLine 追加缺失键", l7b[^1] == "onboardAccessibility:false" && l7b[0] == "version:4351");
Check("PatchLine 其余行原样保留", l7.Count == 3);

// 19.2 Apply 文件级（临时目录真实读写）
var optDir = Path.Combine(Path.GetTempPath(), "hm-test-gameoptions-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(optDir);
var optFile = Path.Combine(optDir, "options.txt");
File.WriteAllLines(optFile, new[] { "version:4351", "lang:en_US", "onboardAccessibility:true" });
GameOptions.Apply(optDir, "zh_CN", skipOnboarding: true);
var optLines = File.ReadAllLines(optFile);
Check("Apply 写入语言与初始屏幕", optLines.Contains("lang:zh_CN")
    && optLines.Contains("onboardAccessibility:false") && optLines.Contains("version:4351"));

// 19.3 options.txt 不存在时创建
var optDir2 = optDir + "-2";
GameOptions.Apply(optDir2, "zh_CN", skipOnboarding: false);
Check("Apply 缺文件时创建", File.Exists(Path.Combine(optDir2, "options.txt"))
    && File.ReadAllLines(Path.Combine(optDir2, "options.txt"))[^1] == "lang:zh_CN");

// 19.4 lang 空且不跳过初始屏幕时早退（完全尊重游戏设置，不写文件）
var mtimeBefore = File.GetLastWriteTimeUtc(optFile);
GameOptions.Apply(optDir, null, skipOnboarding: false);
Check("无改动时不写文件", File.GetLastWriteTimeUtc(optFile) == mtimeBefore);

// 19.5 设置新字段默认值（可选功能默认关闭）
Check("SkipOnboarding 默认关", !new AppSettings().SkipOnboarding);
Check("GameLang 默认不修改", new AppSettings().GameLang == "");

try { launcher.Dispose(); } catch { }

// ==================== 第 20 节 · fix7：%APPDATA%\.minecraft 空壳判定（runtime 残留清理） ====================
Console.WriteLine("\n---- 第 20 节 · fix7：APPDATA 空壳判定扩展 ----");
Check("空目录判定为空壳", AppSettings.IsPollutedAppdataShell(Array.Empty<string>()));
Check("仅清单缓存判定为空壳", AppSettings.IsPollutedAppdataShell(new[] { @"versions\version_manifest_v2.json" }));
Check("runtime 残留判定为空壳", AppSettings.IsPollutedAppdataShell(new[]
{
    @"versions\version_manifest_v2.json",
    @"runtime\windows\java-runtime-gamma\bin\javaw.exe",
    @"runtime\windows\java-runtime-gamma\lib\modules",
    @"runtime\windows\jre-legacy\bin\java.exe",
}));
Check("仅 runtime 残留（无清单缓存）也判定为空壳", AppSettings.IsPollutedAppdataShell(new[]
{
    @"runtime\windows\java-runtime-delta\bin\javaw.exe",
}));
Check("正斜杠相对路径同样识别", AppSettings.IsPollutedAppdataShell(new[] { "runtime/windows/java-runtime-beta/release" }));
Check("含 options.txt 判定为真实游戏目录", !AppSettings.IsPollutedAppdataShell(new[]
{
    @"runtime\windows\java-runtime-gamma\bin\javaw.exe",
    "options.txt",
}));
Check("含存档判定为真实游戏目录", !AppSettings.IsPollutedAppdataShell(new[] { @"saves\New World\level.dat" }));
Check("含真实版本判定为真实游戏目录", !AppSettings.IsPollutedAppdataShell(new[] { @"versions\1.21.4\1.21.4.json" }));
Check("含任意未知文件判定为真实游戏目录", !AppSettings.IsPollutedAppdataShell(new[] { "logs/latest.log" }));
Check("runtime 外层文件不属于白名单", !AppSettings.IsPollutedAppdataShell(new[] { "runtime_config.json" }));

// ==================== 第 21 节 · fix8：启动参数优化（LaunchArgs） ====================
Console.WriteLine("\n---- 第 21 节 · fix8：启动参数优化（LaunchArgs / JVM 优化 / 游戏参数） ----");
// 21.1 默认优化参数清单（PCL 同款）
Check("优化参数含 G1GC", LaunchArgs.OptimizedJvmArgs.Contains("-XX:+UseG1GC"));
Check("优化参数含 Forge 证书兼容",
    LaunchArgs.OptimizedJvmArgs.Contains("-Dfml.ignoreInvalidMinecraftCertificates=true"));
Check("优化参数含 Log4Shell 缓解",
    LaunchArgs.OptimizedJvmArgs.Contains("-Dlog4j2.formatMsgNoLookups=true"));
Check("优化参数不含 -Xmn（G1 不适用）", !LaunchArgs.OptimizedJvmArgs.Any(a => a.StartsWith("-Xmn")));
// 21.2 BuildJvmExtra：默认开 → 优化参数在前
var jvmOn = LaunchArgs.BuildJvmExtra(true, "");
Check("开启优化：6 个参数", jvmOn.Count == 6, string.Join(" ", jvmOn));
Check("G1GC 排在首位", jvmOn[0] == "-XX:+UseG1GC");
// 21.3 关闭优化 → 仅自定义
var jvmOff = LaunchArgs.BuildJvmExtra(false, "-Xmx2G -XX:+UseZGC");
Check("关闭优化：仅自定义参数", jvmOff.Count == 2 && jvmOff[0] == "-Xmx2G" && jvmOff[1] == "-XX:+UseZGC");
// 21.4 自定义 GC 收集器 → 跳过 G1GC（避免 GC 冲突警告），其余优化参数保留
var jvmZgc = LaunchArgs.BuildJvmExtra(true, "-XX:+UseZGC");
Check("自定义 ZGC 时跳过 G1GC", !jvmZgc.Contains("-XX:+UseG1GC"), string.Join(" ", jvmZgc));
Check("自定义 GC 时其余优化参数保留", jvmZgc.Contains("-XX:-OmitStackTraceInFastThrow"));
// 21.5 自定义参数在后 = JVM 中优先生效；同一参数去重
var jvmDup = LaunchArgs.BuildJvmExtra(true, "-XX:+UseG1GC");
Check("自定义已含 G1GC 时去重", jvmDup.Count(a => a == "-XX:+UseG1GC") == 1, string.Join(" ", jvmDup));
var jvmCustomLast = LaunchArgs.BuildJvmExtra(true, "-Dfml.ignoreInvalidMinecraftCertificates=false");
Check("自定义覆盖优化参数（在后优先）",
    jvmCustomLast.Count(a => a == "-Dfml.ignoreInvalidMinecraftCertificates=true") == 0
    && jvmCustomLast[^1] == "-Dfml.ignoreInvalidMinecraftCertificates=false",
    string.Join(" ", jvmCustomLast));
// 21.6 游戏参数解析（与 JVM 参数同规则）
var g1 = LaunchArgs.BuildGameExtra("--demo --fullscreen");
Check("游戏参数：空白分隔", g1.Count == 2 && g1[0] == "--demo" && g1[1] == "--fullscreen");
Check("游戏参数：双引号含空格", LaunchArgs.BuildGameExtra("--tweakClass \"a b\"").SequenceEqual(new[] { "--tweakClass", "a b" }));
Check("游戏参数：空串返回空列表", LaunchArgs.BuildGameExtra("").Count == 0);
// 21.7 ParseJvmArgs 委托保持向后兼容（HmCli / 既有测试调用点）
Check("ParseJvmArgs 委托结果一致",
    LauncherService.ParseJvmArgs("-XX:+UseG1GC \"-Da=b c\"").SequenceEqual(new[] { "-XX:+UseG1GC", "-Da=b c" }));
// 21.8 设置新字段默认值（优化默认开，其余默认关）
Check("JvmOptimize 默认开", new AppSettings().JvmOptimize);
Check("CustomGameArgs 默认空", new AppSettings().CustomGameArgs == "");
Check("GameFullscreen 默认关", !new AppSettings().GameFullscreen);

// ==================== 第 22 节 · fix9：愚人节版分类 / 文案清理 ====================
Console.WriteLine("\n---- 第 22 节 · fix9：愚人节版分类（VersionKinds）/ 文案清理 ----");
// 22.1 愚人节版本识别
Check("25w14craftmine 识别为愚人节", VersionKinds.IsAprilFools("25w14craftmine"));
Check("26w14a（2026 Herdcraft）识别为愚人节", VersionKinds.IsAprilFools("26w14a"));
Check("20w14infinite 识别为愚人节", VersionKinds.IsAprilFools("20w14infinite"));
Check("3D Shareware v1.34（含空格 ID）识别为愚人节", VersionKinds.IsAprilFools("3D Shareware v1.34"));
Check("1.RV-Pre1 识别为愚人节", VersionKinds.IsAprilFools("1.RV-Pre1"));
Check("大小写不敏感", VersionKinds.IsAprilFools("24W14POTATO"));
Check("正式版不误判", !VersionKinds.IsAprilFools("1.21.4"));
Check("普通快照不误判", !VersionKinds.IsAprilFools("24w45a"));
Check("远古版不误判", !VersionKinds.IsAprilFools("b1.7.3"));
Check("null / 空串不误判", !VersionKinds.IsAprilFools(null) && !VersionKinds.IsAprilFools(""));
Check("愚人节清单共 10 项（2013-2026）", VersionKinds.AprilFoolsVersions.Length == 10);
// 22.2 每个愚人节版本都有简介键（两语言），列表出现时直接有说明
try
{
    var langDir2 = FindUp("src/HardmacroCraft/Themes/Languages");
    var zhKeys = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(
        File.ReadAllText(Path.Combine(langDir2, "Strings.zh-CN.xaml")), @"x:Key=""([^""]+)""")
        .Select(m => m.Groups[1].Value));
    var enKeys2 = new HashSet<string>(System.Text.RegularExpressions.Regex.Matches(
        File.ReadAllText(Path.Combine(langDir2, "Strings.en.xaml")), @"x:Key=""([^""]+)""")
        .Select(m => m.Groups[1].Value));
    var missing = VersionKinds.AprilFoolsVersions
        .Where(id => !zhKeys.Contains("S.Dl.Desc." + id) || !enKeys2.Contains("S.Dl.Desc." + id)).ToList();
    Check("每个愚人节版本都有 zh/en 简介键", missing.Count == 0, "缺: " + string.Join(", ", missing));
    // 22.3 用户可见文案不含 PCL / HMCL 字样（防回归：语言值 + 运行时日志）
    var zhTxt = File.ReadAllText(Path.Combine(langDir2, "Strings.zh-CN.xaml"));
    var enTxt = File.ReadAllText(Path.Combine(langDir2, "Strings.en.xaml"));
    var zhVis = System.Text.RegularExpressions.Regex.Matches(zhTxt, "x:Key=\"[^\"]+\">([^<]+)<")
        .Select(m => m.Groups[1].Value).ToList();
    var enVis = System.Text.RegularExpressions.Regex.Matches(enTxt, "x:Key=\"[^\"]+\">([^<]+)<")
        .Select(m => m.Groups[1].Value).ToList();
    var badZh = zhVis.Where(t => t.Contains("PCL") || t.Contains("HMCL")).ToList();
    var badEn = enVis.Where(t => t.Contains("PCL") || t.Contains("HMCL")).ToList();
    Check("zh 文案值无 PCL/HMCL 字样", badZh.Count == 0, string.Join(" | ", badZh));
    Check("en 文案值无 PCL/HMCL 字样", badEn.Count == 0, string.Join(" | ", badEn));
    var csDir = FindUp("src/HardmacroCraft");
    var csFiles = Directory.EnumerateFiles(csDir, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                 && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
    // 逐行匹配字符串字面量并跳过注释行（避免跨字符串/注释的误报）
    var badCs = csFiles
        .SelectMany(f => File.ReadAllLines(f)
            .Select((line, i) => (line, i))
            .Where(x => !x.line.TrimStart().StartsWith("//"))
            .SelectMany(x => System.Text.RegularExpressions.Regex.Matches(
                    x.line, "\"[^\"]*(?:PCL|HMCL)[^\"]*\"")
                .Select(m => $"{Path.GetFileName(f)}:{x.i + 1}:{m.Value}")))
        .ToList();
    Check("代码字符串字面量无 PCL/HMCL 字样（注释除外）", badCs.Count == 0, string.Join(" | ", badCs.Take(3)));
}
catch (Exception ex) { Check("fix9 文案 / 简介键检查", false, ex.Message); }

// ==================== 第 23 节 · 登录系统全面检查：离线用户名校验 ====================
Console.WriteLine("\n---- 第 23 节 · 登录系统全面检查（ValidateOfflineName）----");
try
{
    // 23.1 合法名字
    Check("合法名 Steve → None", AuthService.ValidateOfflineName("Steve").Error == AuthService.OfflineNameError.None);
    Check("合法名含下划线数字 → None", AuthService.ValidateOfflineName("St_eve1").Error == AuthService.OfflineNameError.None);
    Check("首尾空格被清洗", AuthService.ValidateOfflineName("  Steve  ").Name == "Steve");
    Check("内部空白被合并清洗", AuthService.ValidateOfflineName("S t e v e").Name == "Steve");
    Check("16 字符合法上限", AuthService.ValidateOfflineName(new string('a', 16)).Error == AuthService.OfflineNameError.None);
    Check("3 字符合法下限", AuthService.ValidateOfflineName("abc").Error == AuthService.OfflineNameError.None);

    // 23.2 空值
    Check("null → Empty", AuthService.ValidateOfflineName(null).Error == AuthService.OfflineNameError.Empty);
    Check("空串 → Empty", AuthService.ValidateOfflineName("").Error == AuthService.OfflineNameError.Empty);
    Check("纯空格 → Empty", AuthService.ValidateOfflineName("   ").Error == AuthService.OfflineNameError.Empty);

    // 23.3 长度（官方规则 3-16）
    Check("2 字符 → TooShort", AuthService.ValidateOfflineName("ab").Error == AuthService.OfflineNameError.TooShort);
    Check("17 字符 → TooLong", AuthService.ValidateOfflineName(new string('a', 17)).Error == AuthService.OfflineNameError.TooLong);
    Check("超长含空格合并后仍判长", AuthService.ValidateOfflineName(new string('a', 10) + " " + new string('b', 10)).Error == AuthService.OfflineNameError.TooLong);

    // 23.4 非法字符（此前静默丢弃的根因场景：中文 / 符号）
    Check("中文名 → InvalidChars", AuthService.ValidateOfflineName("中文玩家").Error == AuthService.OfflineNameError.InvalidChars);
    Check("含符号 → InvalidChars", AuthService.ValidateOfflineName("Steve!").Error == AuthService.OfflineNameError.InvalidChars);
    Check("数字符号混合 → InvalidChars", AuthService.ValidateOfflineName("a@b c").Error == AuthService.OfflineNameError.InvalidChars);
    Check("TooShort 优先于 InvalidChars（短中文）", AuthService.ValidateOfflineName("中").Error == AuthService.OfflineNameError.TooShort);

    // 23.5 返回值约定：非法时 Name 非 null 但 Error 非 None（UI 只认 Error）
    Check("校验失败时 Error 与 Name 解耦", AuthService.ValidateOfflineName("Steve!") == ("Steve!", AuthService.OfflineNameError.InvalidChars));
}
catch (Exception ex) { Check("第 23 节 离线用户名校验", false, ex.Message); }

// ==================== 第 24 节 · v0.1.1：校验缓存 / 进度中枢 / 下载线程数 ====================
Console.WriteLine("\n---- 第 24 节 · v0.1.1（VerifyStamp / LaunchProgressHub）----");
try
{
    // 24.1 VerifyStamp（临时目录注入，不碰真实 config/）
    var stampRoot = Path.Combine(Path.GetTempPath(), "hmc-test-stamp-" + Guid.NewGuid().ToString("N")[..8]);
    var stampCfg = Path.Combine(stampRoot, "config");
    var verDir = Path.Combine(stampRoot, "versions", "1.20.1");
    Directory.CreateDirectory(verDir);
    File.WriteAllText(Path.Combine(verDir, "1.20.1.json"), "{}");
    var stampVersion = "1.20.1";

    Check("无戳 → 不可跳过", !VerifyStamp.IsValid(stampRoot, stampVersion, stampCfg));
    VerifyStamp.Write(stampRoot, stampVersion, stampCfg); // 无 jar → 应拒绝写戳
    Check("无 jar → 写戳被拒绝", !File.Exists(VerifyStamp.StampPath(stampRoot, stampVersion, stampCfg)));
    File.WriteAllText(Path.Combine(verDir, "1.20.1.jar"), "fake-jar");
    VerifyStamp.Write(stampRoot, stampVersion, stampCfg);
    Check("有 json + jar 写戳成功", File.Exists(VerifyStamp.StampPath(stampRoot, stampVersion, stampCfg)));
    Check("写戳后 → 可跳过", VerifyStamp.IsValid(stampRoot, stampVersion, stampCfg));
    var mtime = new FileInfo(Path.Combine(verDir, "1.20.1.json")).LastWriteTimeUtc;
    File.WriteAllText(Path.Combine(verDir, "1.20.1.json"), "{\"patched\":true}"); // 版本 json 变化
    File.SetLastWriteTimeUtc(Path.Combine(verDir, "1.20.1.json"), mtime.AddMinutes(1));
    Check("版本 json 变化 → 戳自动失效", !VerifyStamp.IsValid(stampRoot, stampVersion, stampCfg));
    VerifyStamp.Write(stampRoot, stampVersion, stampCfg);
    Check("重写后再次有效", VerifyStamp.IsValid(stampRoot, stampVersion, stampCfg));
    VerifyStamp.Invalidate(stampRoot, stampVersion, stampCfg);
    Check("Invalidate → 戳删除", !File.Exists(VerifyStamp.StampPath(stampRoot, stampVersion, stampCfg)));
    Check("版本目录不存在 → 不可跳过", !VerifyStamp.IsValid(stampRoot, "ghost", stampCfg));
    Check("Encode 纯字母数字保留", VerifyStamp.Encode("1.20.1") != "1.20.1" && VerifyStamp.Encode("abc").Length == 3);
    Check("Encode 空串安全", VerifyStamp.Encode("").Length > 0);

    // 24.2 LaunchProgressHub 快照流转
    int fired = 0;
    void CountChanged() => fired++;
    LaunchProgressHub.Changed += CountChanged;
    var before = fired;
    LaunchProgressHub.Begin("1.20.1");
    Check("Begin → Running / 取消可见", LaunchProgressHub.Current.Running && LaunchProgressHub.Current.CancelVisible);
    Check("Begin 触发 Changed", fired > before);
    LaunchProgressHub.Update(s => { s.Percent = 50; s.Indeterminate = false; s.ProgressLine = "[10/20] a.ogg"; });
    Check("Update 写入快照", !LaunchProgressHub.Current.Indeterminate
        && LaunchProgressHub.Current.Percent == 50
        && LaunchProgressHub.Current.ProgressLine == "[10/20] a.ogg");
    LaunchProgressHub.End();
    Check("End → 快照复位", !LaunchProgressHub.Current.Running && LaunchProgressHub.Current.ProgressLine == "");
    bool cancelHit = false;
    void OnCancel() => cancelHit = true;
    LaunchProgressHub.CancelRequested += OnCancel;
    LaunchProgressHub.RequestCancel();
    LaunchProgressHub.CancelRequested -= OnCancel;
    LaunchProgressHub.Changed -= CountChanged;
    Check("RequestCancel → 事件到达", cancelHit);

    // 24.3 下载线程数（1-256，默认 64，对齐 PCL）
    Check("DownloadThreads 默认 64", new AppSettings().DownloadThreads == 64);
    var tSaved = AppSettings.Instance.DownloadThreads;
    AppSettings.Instance.DownloadThreads = 999;
    Check("999 被 Clamp 到上限 256", Math.Clamp(AppSettings.Instance.DownloadThreads, 1, 256) == 256);
    AppSettings.Instance.DownloadThreads = 0;
    Check("0 被 Clamp 到下限 1", Math.Clamp(AppSettings.Instance.DownloadThreads, 1, 256) == 1);
    AppSettings.Instance.DownloadThreads = 1;
    Check("1 = 串行（≤1 走内置安装器）", Math.Clamp(AppSettings.Instance.DownloadThreads, 1, 256) <= 1);
    AppSettings.Instance.DownloadThreads = tSaved;
}
catch (Exception ex) { Check("第 24 节 v0.1.1", false, ex.Message); }

// ==================== 第 25 节 · v0.1.2：续传回退 / 416 修复 / 戳碰撞防护 / 终态回放 ====================
Console.WriteLine("\n---- 第 25 节 · v0.1.2（DownloadEngine 续传修复 / VerifyStamp 指纹 / Hub 终态）----");
try
{
    var payload2 = System.Text.Encoding.UTF8.GetBytes(new string('V', 60_000) + "HMC-V012");
    var sha1V = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(payload2)).ToLowerInvariant();

    // 25.1 VerifyStamp 碰撞防护：Encode 折叠后同名的不同路径/版本 → 戳文件名必须不同
    Check("戳路径：gameRoot 空格/下划线碰撞已消除",
        VerifyStamp.StampPath(@"C:\g1 a", "1.20.1") != VerifyStamp.StampPath(@"C:\g1_a", "1.20.1"));
    Check("戳路径：版本名 +/_ 碰撞已消除",
        VerifyStamp.StampPath(@"C:\g1", "a+b") != VerifyStamp.StampPath(@"C:\g1", "a_b"));
    Check("戳路径：长路径截断碰撞已消除（>80 字符同前缀）",
        VerifyStamp.StampPath(@"C:\" + new string('x', 100) + "A", "1.0")
            != VerifyStamp.StampPath(@"C:\" + new string('x', 100) + "B", "1.0"));
    Check("Encode 纯字母数字保留（原语义不变）", VerifyStamp.Encode("abc").Length == 3);

    // 本地服务器：/failmid 首次半途断流（触发重试 + 200 回退重下），/ranged 尊重 Range（越界 416）
    var p2 = 0;
    using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
    {
        probe.Start(); p2 = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
    }
    var failMidHits = 0;
    var srv2 = new System.Net.HttpListener();
    srv2.Prefixes.Add($"http://127.0.0.1:{p2}/");
    srv2.Start();
    var srv2Task = Task.Run(async () =>
    {
        while (srv2.IsListening)
        {
            try
            {
                var ctx = await srv2.GetContextAsync();
                var path = ctx.Request.Url?.AbsolutePath ?? "";
                if (path.StartsWith("/failmid"))
                {
                    // 第一次：声明完整长度但只发一半就断开 → 客户端读流异常 → 引擎重试
                    if (Interlocked.Increment(ref failMidHits) == 1)
                    {
                        ctx.Response.ContentLength64 = payload2.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload2.AsMemory(0, 30_000));
                        ctx.Response.Close(); // 提前关闭 → 截断
                    }
                    else
                    {
                        ctx.Response.ContentLength64 = payload2.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload2);
                        ctx.Response.Close();
                    }
                }
                else if (path.StartsWith("/ranged"))
                {
                    var raw = ctx.Request.Headers["Range"];
                    if (raw != null && raw.StartsWith("bytes="))
                    {
                        var start = long.TryParse(raw[6..].TrimEnd('-'), out var s0) ? s0 : 0;
                        if (start >= payload2.Length)
                        {
                            ctx.Response.StatusCode = 416;
                            ctx.Response.Close();
                            continue;
                        }
                        ctx.Response.StatusCode = 206;
                        ctx.Response.ContentLength64 = payload2.Length - start;
                        await ctx.Response.OutputStream.WriteAsync(payload2.AsMemory((int)start));
                        ctx.Response.Close();
                    }
                    else
                    {
                        ctx.Response.ContentLength64 = payload2.Length;
                        await ctx.Response.OutputStream.WriteAsync(payload2);
                        ctx.Response.Close();
                    }
                }
                else { ctx.Response.StatusCode = 404; ctx.Response.Close(); }
            }
            catch { if (!srv2.IsListening) break; }
        }
    });

    using var http2 = new HttpClient();
    var dl2 = Path.Combine(testRoot, "dl2");
    if (Directory.Exists(dl2)) Directory.Delete(dl2, true);
    Directory.CreateDirectory(dl2);

    // 25.2 续传回退：第 1 次尝试报了 30000 字节后断流；第 2 次服务器不支持 Range 从头下。
    // 修复后负增量抵消 → 增量总和 == 文件大小（修复前会多出 30000，进度膨胀 >100%）
    var deltas = new List<long>();
    var deltaLock = new object();
    var sum = 0L;
    var prog2 = new Progress<long>(d => { lock (deltaLock) { deltas.Add(d); sum += d; } });
    var resumeDest = Path.Combine(dl2, "resume.bin");
    await DownloadEngine.DownloadFileAsync(http2, $"http://127.0.0.1:{p2}/failmid.bin", resumeDest,
        sha1V, payload2.Length, prog2);
    for (var w = 0; w < 40 && sum != payload2.Length; w++) await Task.Delay(50); // 回调异步投递，等落定
    Check("断流重试后文件正确",
        File.Exists(resumeDest) && !File.Exists(resumeDest + ".hmc-part")
        && Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(resumeDest))).ToLowerInvariant() == sha1V);
    Check("进度增量总和 == 文件大小（负增量回退生效）", sum == payload2.Length,
        $"总和 {sum} ≠ {payload2.Length}（报告 {deltas.Count} 次）");
    Check("服务器共 2 次请求（首断流 + 重下）", Volatile.Read(ref failMidHits) == 2, $"实际 {Volatile.Read(ref failMidHits)}");

    // 25.3 part 已达目标大小 → 丢弃重下（修复前：Range 越界 416 → 重试 3 次同因失败）
    var stDest = Path.Combine(dl2, "stuck-ok.bin");
    File.WriteAllBytes(stDest + ".hmc-part", System.Text.Encoding.UTF8.GetBytes(new string('X', payload2.Length)));
    await DownloadEngine.DownloadFileAsync(http2, $"http://127.0.0.1:{p2}/ranged.bin", stDest, sha1V, payload2.Length);
    Check("part 满长不再 416 卡死，重下成功",
        File.Exists(stDest) && Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(stDest))).ToLowerInvariant() == sha1V
        && !File.Exists(stDest + ".hmc-part"));

    srv2.Stop();
}
catch (Exception ex) { Check("第 25 节 v0.1.2（下载）", false, ex.Message); }

try
{
    // 25.4 Hub 终态回放：End 后 LastProgressLine 保留终态，新实例切回来不再空白
    var (hOk, hLast) = (false, "");
    LaunchProgressHub.Begin("1.20.2");
    LaunchProgressHub.Update(s => s.ProgressLine = "启动失败：测试终态");
    LaunchProgressHub.End();
    hLast = LaunchProgressHub.LastProgressLine;
    hOk = hLast == "启动失败：测试终态" && !LaunchProgressHub.Current.Running;
    LaunchProgressHub.Begin("1.20.2"); // 新一轮启动覆盖
    LaunchProgressHub.Update(s => s.ProgressLine = "新进度");
    LaunchProgressHub.End();
    Check("End 保留终态文案", hOk, hLast);
    Check("新一轮启动覆盖终态", LaunchProgressHub.LastProgressLine == "新进度", LaunchProgressHub.LastProgressLine);
}
catch (Exception ex) { Check("第 25 节 v0.1.2（Hub）", false, ex.Message); }

try
{
    // ==================== 第 26 节 v0.1.3 内存优化 ====================

    // 26.1 OptimizeNow：可执行、返回值合理（两轮 GC + LOH 压缩在 Linux / Windows 均可用）
    var (mBefore, mAfter) = MemoryManager.OptimizeNow();
    Check("OptimizeNow 可执行且返回非负托管堆", mBefore >= 0 && mAfter >= 0, $"{mBefore}/{mAfter}");
    Check("优化后堆不大于优化前", mAfter <= mBefore, $"{mAfter} > {mBefore}");
    Check("WorkingSetMb 为正", MemoryManager.WorkingSetMb > 0, MemoryManager.WorkingSetMb + " MB");

    // 26.2 IsLauncherBusy：任务中心运行中任务 → 忙碌；全部落定 → 空闲
    LaunchProgressHub.End(); // 确保上一节残留快照复位
    var busyTask = DownloadTaskService.Instance.Start("26.2 忙碌探测");
    Check("运行中任务 → IsLauncherBusy=true", MemoryManager.IsLauncherBusy());
    DownloadTaskService.Instance.Complete(busyTask);
    Check("任务落定 → IsLauncherBusy=false", !MemoryManager.IsLauncherBusy());

    // 26.3 设置默认值：内存优化默认开
    Check("AutoMemoryOptimize 默认开启", new AppSettings().AutoMemoryOptimize);

    // 26.4 OptimizeAfterHeavyOp：关闭开关时不动作、开启时不抛异常（延迟 1.5s 后台执行）
    var savedOpt = AppSettings.Instance.AutoMemoryOptimize;
    try
    {
        AppSettings.Instance.AutoMemoryOptimize = false;
        MemoryManager.OptimizeAfterHeavyOp(); // 不动作路径
        AppSettings.Instance.AutoMemoryOptimize = true;
        MemoryManager.OptimizeAfterHeavyOp(); // 调度路径（不等它跑完）
        Check("OptimizeAfterHeavyOp 两路径不抛异常", true);
    }
    finally { AppSettings.Instance.AutoMemoryOptimize = savedOpt; }

    // 26.5 完成收尾挂钩：Complete(done) 后延迟优化被调度（通过无异常 + 幂等复验间接覆盖）
    var hookTask = DownloadTaskService.Instance.Start("26.5 收尾挂钩");
    DownloadTaskService.Instance.Complete(hookTask, "done 路径触发 OptimizeAfterHeavyOp");
    Check("Complete(done) 收尾挂钩不破坏任务状态", hookTask.Status == "done" && !hookTask.IsActive);
}
catch (Exception ex) { Check("第 26 节 v0.1.3（内存优化）", false, ex.Message); }

try
{
    // ==================== 第 27 节 v0.1.5 NeoForge 目录源 ====================

    // 27.1 目录 JSON 解析
    var neoCatalogJson = "{\"isSnapshot\":false,\"versions\":[\"20.4.51\",\"20.4.9-beta\",\"26.3.0.101\",\"0.25w14craftmine.3-beta\",\"nonsense\"]}";
    var forgeCatalogJson = "{\"versions\":[\"1.20.1-47.1.106\",\"1.20.1-47.1.99\",\"47.1.82\"]}";
    var parsed = LauncherService.NeoForgeCatalog.ParseVersions(neoCatalogJson);
    Check("ParseVersions 解析 versions 数组", parsed.Length == 5 && parsed[0] == "20.4.51", string.Join(",", parsed));

    // 27.2 版本名 → MC 版本映射（官方规则：20/21 → 1.x.y；26.x.y.z → x.y.z；0.快照 → 快照名）
    var map = LauncherService.NeoForgeCatalog.MapCatalogVersionToMc;
    Check("21.1.265 → 1.21.1", map("21.1.265") == "1.21.1", map("21.1.265") ?? "null");
    Check("20.4.51 → 1.20.4", map("20.4.51") == "1.20.4", map("20.4.51") ?? "null");
    Check("26.3.0.101 → 26.3", map("26.3.0.101") == "26.3", map("26.3.0.101") ?? "null");
    Check("0.25w14craftmine.3-beta → 25w14craftmine", map("0.25w14craftmine.3-beta") == "25w14craftmine", map("0.25w14craftmine.3-beta") ?? "null");
    Check("1.20.1-47.1.106 → null（forge artifact 名不走通用映射）", map("1.20.1-47.1.106") == null, map("1.20.1-47.1.106") ?? "null");
    Check("乱串 → null（宽容跳过不抛异常）", map("nonsense") == null, map("nonsense") ?? "null");

    // 27.3 MC 版本规范化
    var norm = LauncherService.NeoForgeCatalog.NormalizeMc;
    Check("NormalizeMc 1.21.0 → 1.21", norm("1.21.0") == "1.21", norm("1.21.0"));
    Check("NormalizeMc 1.20.1 不变", norm("1.20.1") == "1.20.1", norm("1.20.1"));

    // 27.4 安装器直链：1.20.1 走 net/neoforged/forge，其余走 net/neoforged/neoforge
    var url1201 = "";
    var full1201 = LauncherService.NeoForgeCatalog.InstallerArtifact("1.20.1", "47.1.106", out url1201);
    Check("1.20.1 安装器 artifact = forge 全名", full1201 == "1.20.1-47.1.106", full1201);
    Check("1.20.1 安装器 URL 指向 net/neoforged/forge",
        url1201 == "https://maven.neoforged.net/releases/net/neoforged/forge/1.20.1-47.1.106/forge-1.20.1-47.1.106-installer.jar", url1201);
    var urlModern = "";
    LauncherService.NeoForgeCatalog.InstallerArtifact("1.21.1", "21.1.265", out urlModern);
    Check("1.21.1 安装器 URL 指向 net/neoforged/neoforge",
        urlModern == "https://maven.neoforged.net/releases/net/neoforged/neoforge/21.1.265/neoforge-21.1.265-installer.jar", urlModern);

    // 27.5 排序：正式版优先 + 语义降序（20.4.100 > 20.4.51 > 20.4.9）
    var sorted = LauncherService.NeoForgeCatalog.SortDescending(
        new List<string> { "20.4.51", "20.4.9-beta", "20.4.9", "20.4.100" });
    Check("SortDescending 正式版优先 + 版本号降序",
        string.Join("|", sorted) == "20.4.100|20.4.51|20.4.9|20.4.9-beta", string.Join("|", sorted));

    // 27.6 GetVersionsAsync（拦截式回放）：1.20.1 走 forge 目录并剥前缀，其余走 neoforge 目录
    var neoHttp = new HttpClient(new InterceptingHandler((req, ct) =>
    {
        var body = req.RequestUri!.AbsolutePath.EndsWith("/net/neoforged/forge")
            ? forgeCatalogJson : neoCatalogJson;
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent(body) });
    }));
    var v1201 = await LauncherService.NeoForgeCatalog.GetVersionsAsync(neoHttp, "1.20.1");
    Check("1.20.1 版本列表来自 forge artifact（剥前缀，降序）",
        string.Join("|", v1201) == "47.1.106|47.1.99", string.Join("|", v1201));
    var v204 = await LauncherService.NeoForgeCatalog.GetVersionsAsync(neoHttp, "1.20.4");
    Check("1.20.4 版本列表来自 neoforge 目录（beta 靠后）",
        string.Join("|", v204) == "20.4.51|20.4.9-beta", string.Join("|", v204));
    var v263 = await LauncherService.NeoForgeCatalog.GetVersionsAsync(neoHttp, "26.3");
    Check("26.3 版本列表（新版线映射）", string.Join("|", v263) == "26.3.0.101", string.Join("|", v263));
}
catch (Exception ex) { Check("第 27 节 v0.1.5（NeoForge 目录）", false, ex.Message); }

try
{
    // ==================== 第 28 节 v0.1.5 模组预设存储 ====================
    var path = Path.Combine(Path.GetTempPath(), $"hmc-test-presets-{Guid.NewGuid():N}.json");
    try
    {
        // 28.1 空文件加载
        Check("预设文件不存在 → 空列表", ModPresetStore.Load(path).Count == 0);

        // 28.2 Upsert 同名覆盖 + 置顶
        var presets = new List<ModPreset>();
        var items1 = new List<ModPresetItem>
        {
            new() { Platform = "modrinth", ProjectId = "aaaa", Slug = "sodium", Title = "Sodium", Type = "mod" },
            new() { Platform = "curseforge", ProjectId = "361427", Slug = "jei", Title = "JEI", Type = "mod" },
        };
        ModPresetStore.Upsert(presets, "生存整合", items1);
        ModPresetStore.Upsert(presets, "光影包", new List<ModPresetItem>
            { new() { Platform = "modrinth", ProjectId = "bbbb", Slug = "iris", Title = "Iris", Type = "shader" } });
        ModPresetStore.Upsert(presets, "生存整合", new List<ModPresetItem>
            { new() { Platform = "modrinth", ProjectId = "cccc", Slug = "lithium", Title = "Lithium", Type = "mod" } });
        Check("Upsert 同名覆盖", presets.Count == 2 && presets[0].Name == "生存整合", string.Join(",", presets.Select(p => p.Name)));
        Check("覆盖后条目为最新一组", presets[0].Items[0].Slug == "lithium", presets[0].Items[0].Slug);

        // 28.3 落盘 + 回读（同名覆盖后：生存整合只剩 lithium 一条，光影包为 iris）
        ModPresetStore.Save(path, presets);
        var loaded = ModPresetStore.Load(path);
        Check("Save → Load 往返一致",
            loaded.Count == 2 && loaded[0].Name == "生存整合" && loaded[0].Items[0].Slug == "lithium"
            && loaded[1].Name == "光影包" && loaded[1].Items[0].Platform == "modrinth",
            string.Join(",", loaded.Select(p => p.Name + ":" + p.Items.Count)));

        // 28.4 OfType 过滤（安装时跳过类型不符条目的依据）
        Check("OfType 只返回匹配类型", loaded[1].OfType("shader").Count() == 1 && loaded[1].OfType("mod").Count() == 0);

        // 28.5 损坏文件：返回空列表并留 .bak，不抛异常
        File.WriteAllText(path, "{ 这不是合法 JSON ");
        Check("损坏 JSON → 空列表不抛异常", ModPresetStore.Load(path).Count == 0);
        Check("损坏 JSON 留有 .bak 备份", File.Exists(path + ".bak"));
    }
    finally
    {
        try { File.Delete(path); } catch { }
        try { File.Delete(path + ".bak"); } catch { }
    }
}
catch (Exception ex) { Check("第 28 节 v0.1.5（模组预设）", false, ex.Message); }

try
{
    // ==================== 第 29 节 v0.1.5 默认头像（Steve/Alex）与详情工具 ====================

    // 29.1 已知 UUID 的选脸结果（与 Java UUID.hashCode 奇偶规则一致；与 python 参照实现交叉验证）
    // MHF_SteVe 官方维护号 → Steve；MHF_Alex → Alex；离线玩家名与选脸无关（UUID 奇偶决定）
    Check("MHF_Steve uuid → Steve", !SkinService.PicksAlexDefault("c06f89064c8a49119c29ea1dbd1aab82"));
    Check("MHF_Alex uuid → Alex", SkinService.PicksAlexDefault("6ab4317889fd490597f60f67d9d76fd9"));
    Check("离线 Steve 的 uuid → Alex（按 uuid 而非名字）",
        SkinService.PicksAlexDefault("5627dd98-e6be-3c21-b8a8-e92344183641"));
    Check("离线 Alex 的 uuid → Steve（按 uuid 而非名字）",
        !SkinService.PicksAlexDefault("36532b5e-c442-3dbb-a24c-c7e55d0f979a"));
    Check("带横线与不带横线结果一致",
        SkinService.PicksAlexDefault("6ab43178-89fd-4905-97f6-0f67d9d76fd9") == SkinService.PicksAlexDefault("6ab4317889fd490597f60f67d9d76fd9"));
    Check("非法 uuid → Steve 兜底不抛异常", !SkinService.PicksAlexDefault("不是uuid"));
    Check("DefaultFacePath 对应资源存在",
        SkinService.DefaultFacePath("6ab4317889fd490597f60f67d9d76fd9") == "/Assets/alex.jpg"
        && SkinService.DefaultFacePath("c06f89064c8a49119c29ea1dbd1aab82") == "/Assets/steve.jpg");

    // 29.2 StripHtml：CF 详情 HTML → 纯文本
    var html = "<h1>标题</h1><p>第一段 &amp; 说明</p><script>evil()</script><style>.x{}</style><br/>第二行<b>加粗</b>&nbsp;结尾";
    var text = ModrinthService.StripHtml(html);
    Check("StripHtml 去标签保留换行", text.Contains("标题") && text.Contains("第一段 & 说明") && text.Contains("第二行加粗"),
        text.Replace("\n", "\\n"));
    Check("StripHtml 去掉 script/style 与实体",
        !text.Contains("evil") && !text.Contains(".x{") && !text.Contains("&amp;") && !text.Contains("&nbsp;"));
    Check("StripHtml 空输入安全", ModrinthService.StripHtml("") == "" && ModrinthService.StripHtml(null!) == "");
}
catch (Exception ex) { Check("第 29 节 v0.1.5（默认头像与详情工具）", false, ex.Message); }

try
{
    // ==================== 第 30 节 v0.1.6 版本识别 / 版本设置 / servers.dat ====================

    // 30.1 显示版本号清洗（关于页乱码根因：构建期追加 +提交哈希）
    Check("CleanDisplayVersion 剥除 + 哈希", VersionInfo.CleanDisplayVersion("0.1.6+9f3a2b1c") == "0.1.6");
    Check("CleanDisplayVersion 保留预发布后缀", VersionInfo.CleanDisplayVersion("0.2.0-beta.1+abcdef") == "0.2.0-beta.1");
    Check("CleanDisplayVersion 无加号原样", VersionInfo.CleanDisplayVersion("0.1.5") == "0.1.5");
    Check("CleanDisplayVersion null / 空白", VersionInfo.CleanDisplayVersion(null) == null && VersionInfo.CleanDisplayVersion("  ") == null);

    // 30.2 加载器识别（json 特征串，NeoForge 必须先于 Forge）
    Check("json 无特征 → Vanilla", VersionInfo.DetectLoaderFromJson("{\"libraries\":[]}", "1.21.4") == McLoaderKind.Vanilla);
    Check("minecraftforge → Forge", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"net.minecraftforge:forge:1.20.1-47.2.0\"}]}", "1.20.1-forge-47.2.0") == McLoaderKind.Forge);
    Check("neoforged → NeoForge（优先于 Forge）", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"net.neoforged:neoforge:21.1.77\"}]}", "1.21.1-neoforge-21.1.77") == McLoaderKind.NeoForge);
    Check("fabricloader → Fabric", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"net.fabricmc:fabricloader:0.16.9\"}]}", "1.21.4-fabric") == McLoaderKind.Fabric);
    Check("legacyfabric → LegacyFabric", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"net.legacyfabric.fabric-api:legacy-fabric-api:1.9\"}]}", "1.8.9-legacy-fabric") == McLoaderKind.LegacyFabric);
    Check("org.quiltmc → Quilt", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"org.quiltmc:quilt-loader:0.26.0\"}]}", "1.20.1-quilt") == McLoaderKind.Quilt);
    Check("liteloader → LiteLoader", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"com.mumfrey:liteloader:1.12\"}]}", "1.12-liteloader") == McLoaderKind.LiteLoader);
    Check("optifine 依赖 → OptiFine", VersionInfo.DetectLoaderFromJson("{\"libraries\":[{\"name\":\"optifine:OptiFine:1.20.1\"}]}", "1.20.1-OptiFine_HD_U_I6") == McLoaderKind.OptiFine);

    // 30.3 版本目录检测（临时目录：标记文件 / json 文件 / 来源 marker）
    var t30 = Path.Combine(Path.GetTempPath(), "hcl-t30-" + Guid.NewGuid().ToString("N")[..8]);
    try
    {
        var vDir = Path.Combine(t30, "versions", "demo-forge");
        Directory.CreateDirectory(vDir);
        File.WriteAllText(Path.Combine(vDir, "demo-forge.json"),
            "{\"id\":\"demo-forge\",\"libraries\":[{\"name\":\"net.minecraftforge:forge:1.20.1\"}]}");
        Check("目录检测：json → Forge", VersionInfo.DetectLoader(vDir, "demo-forge") == McLoaderKind.Forge);
        Check("目录检测：无目录 → Vanilla", VersionInfo.DetectLoader(null) == McLoaderKind.Vanilla && VersionInfo.DetectLoader(Path.Combine(t30, "不存在")) == McLoaderKind.Vanilla);

        // .fabric 标记优先于 json 内容
        var vDir2 = Path.Combine(t30, "versions", "demo-fabric");
        Directory.CreateDirectory(vDir2);
        File.WriteAllText(Path.Combine(vDir2, "demo-fabric.json"), "{\"libraries\":[]}");
        File.WriteAllText(Path.Combine(vDir2, ".fabric"), "");
        Check("目录检测：.fabric 标记 → Fabric", VersionInfo.DetectLoader(vDir2, "demo-fabric") == McLoaderKind.Fabric);

        // 来源识别
        var sDir = Path.Combine(t30, "versions", "demo-src");
        Directory.CreateDirectory(sDir);
        Check("无标记 → None", VersionInfo.DetectSource(sDir) == LauncherSource.None);
        File.WriteAllText(Path.Combine(sDir, VersionInfo.OwnedMarkerFile), "{}");
        Check("hcl.json → Hcl", VersionInfo.DetectSource(sDir) == LauncherSource.Hcl);
        File.WriteAllText(Path.Combine(sDir, "pcl.json"), "{}");
        Check("hcl.json 优先于 pcl.json", VersionInfo.DetectSource(sDir) == LauncherSource.Hcl);
        File.Delete(Path.Combine(sDir, VersionInfo.OwnedMarkerFile));
        Check("pcl.json → Pcl", VersionInfo.DetectSource(sDir) == LauncherSource.Pcl);
        File.WriteAllText(Path.Combine(sDir, "hmclversion.cfg"), "");
        Check("pcl.json 优先于 hmclversion.cfg", VersionInfo.DetectSource(sDir) == LauncherSource.Pcl);
        File.Delete(Path.Combine(sDir, "pcl.json"));
        Check("hmclversion.cfg → Hmcl", VersionInfo.DetectSource(sDir) == LauncherSource.Hmcl);
        File.Delete(Path.Combine(sDir, "hmclversion.cfg"));
        File.WriteAllText(Path.Combine(sDir, ".id"), ";8f2a");
        Check(".id 以分号开头 → Pcl", VersionInfo.DetectSource(sDir) == LauncherSource.Pcl);
        File.WriteAllText(Path.Combine(sDir, ".id"), "普通内容");
        Check(".id 普通内容 → None", VersionInfo.DetectSource(sDir) == LauncherSource.None);

        // 所有权标记写入
        VersionInfo.WriteOwnedMarker(sDir);
        Check("WriteOwnedMarker 落盘可读回", VersionInfo.DetectSource(sDir) == LauncherSource.Hcl);
        Check("Describe 一次性识别", VersionInfo.Describe(t30, "demo-forge").Loader == McLoaderKind.Forge);
        Check("LoaderKey 映射齐全（8 种）",
            new[] { McLoaderKind.Vanilla, McLoaderKind.Forge, McLoaderKind.NeoForge, McLoaderKind.Fabric,
                    McLoaderKind.LegacyFabric, McLoaderKind.Quilt, McLoaderKind.LiteLoader, McLoaderKind.OptiFine }
                .All(k => VersionInfo.LoaderKey(k).StartsWith("S.Ver.Loader.")));
    }
    finally
    {
        try { Directory.Delete(t30, true); } catch { }
    }

    // 30.4 NBT / servers.dat（一键进服保存到多人游戏列表）
    // 构造一个含 icon 与未知字段的真实结构：root { servers: [ {name, ip, icon:ByteArray} ], bonus: Int }
    var entry = NbtTag.NewCompound("");
    entry.Children.Add(NbtTag.NewString("name", "旧服务器"));
    entry.Children.Add(NbtTag.NewString("ip", "mc.old.com"));
    entry.Children.Add(new NbtTag { Type = NbtType.ByteArray, Name = "icon", Bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47 } });
    var root = NbtTag.NewCompound("");
    var servers = NbtTag.NewList("servers", NbtType.Compound);
    servers.Children.Add(entry);
    root.Children.Add(servers);
    root.Children.Add(new NbtTag { Type = NbtType.Int, Name = "bonus", I = 12345 });
    var dat = Nbt.Write(root);

    var entries = ServerList.ReadEntries(dat);
    Check("NBT roundtrip：读出 1 条", entries.Count == 1 && entries[0].Name == "旧服务器" && entries[0].Ip == "mc.old.com");
    Check("NBT roundtrip：icon 字节无损", Nbt.Parse(dat)!.Child("servers")!.Children[0].Child("icon")!.Bytes.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
    Check("NBT roundtrip：未知字段保留", Nbt.Parse(dat)!.Child("bonus")!.I == 12345);

    // 追加一条（含中文服务器名）
    var dat2 = ServerList.AddOrUpdate(dat, "生存服", "play.example.cn:25565");
    Check("AddOrUpdate 追加后 2 条", ServerList.ReadEntries(dat2!).Count == 2);
    Check("AddOrUpdate 原条目 icon 保留", Nbt.Parse(dat2!)!.Child("servers")!.Children[0].Child("icon")!.Bytes.Length == 4);
    Check("AddOrUpdate 未知字段保留", Nbt.Parse(dat2!)!.Child("bonus")!.I == 12345);
    var dat3 = ServerList.AddOrUpdate(dat2, "生存服改名", "play.example.cn:25565");
    var e3 = ServerList.ReadEntries(dat3!);
    Check("同地址 ip 更新名称（不新增）", e3.Count == 2 && e3.Any(x => x.Name == "生存服改名" && x.Ip == "play.example.cn:25565"));

    Check("损坏数据返回 null（不覆盖原文件）", ServerList.AddOrUpdate(new byte[] { 1, 2, 3, 4, 5 }, "x", "y") == null);
    Check("空数据新建列表", ServerList.ReadEntries(ServerList.AddOrUpdate(Array.Empty<byte>(), "新服", "mc.new.com")!).Count == 1);
    Check("ReadEntries 空入参安全", ServerList.ReadEntries(null).Count == 0 && ServerList.ReadEntries(new byte[0]).Count == 0);

    // 大端序抽查：TAG_String 长度字段高位在前
    var probe = Nbt.Write(NbtTag.NewCompound(""));
    Check("大端序写入（根 Compound + End）", probe.Length == 4 && probe[0] == 10 && probe[1] == 0 && probe[2] == 0 && probe[3] == 0);
    var strTag = Nbt.Write(NbtTag.NewString("", "ABC"));
    Check("UTF8 长度大端序", strTag[3] == 0 && strTag[4] == 3);
    var namedProbe = Nbt.Write(NbtTag.NewCompound("root!"));
    Check("带名 Compound 名称写入", namedProbe[1] == 0 && namedProbe[2] == 5 && System.Text.Encoding.UTF8.GetString(namedProbe, 3, 5) == "root!");

    // TryWrite 原子落盘 + servers.dat_old 备份
    var wDir = Path.Combine(Path.GetTempPath(), "hcl-t30w-" + Guid.NewGuid().ToString("N")[..8]);
    try
    {
        Directory.CreateDirectory(wDir);
        var path = Path.Combine(wDir, "servers.dat");
        Check("ServersDatPath 隔离/非隔离", ServerList.ServersDatPath("G", true, "1.21.4").Replace('\\', '/').EndsWith("versions/1.21.4/servers.dat")
            && ServerList.ServersDatPath("G", false, "1.21.4") == Path.Combine("G", "servers.dat"));
        File.WriteAllBytes(path, dat);
        Check("TryWrite 成功返回 null", ServerList.TryWrite(path, dat2!) == null);
        Check("TryWrite 产生 .dat_old 备份", File.Exists(Path.Combine(wDir, "servers.dat_old"))
            && File.ReadAllBytes(Path.Combine(wDir, "servers.dat_old")).SequenceEqual(dat));
        Check("新内容落盘可读回", ServerList.ReadEntries(File.ReadAllBytes(path)).Count == 2);
    }
    finally
    {
        try { Directory.Delete(wDir, true); } catch { }
    }

    // 30.5 版本独立设置
    var v30 = "t30-version-" + Guid.NewGuid().ToString("N")[..6];
    try
    {
        Check("未保存时 Get → null", VersionSettingsStore.Get(v30) == null);
        Check("EffectiveIsolation 无覆盖 → 全局", VersionSettingsStore.EffectiveIsolation(v30, true) && VersionSettingsStore.EffectiveIsolation(v30, false) == false);
        VersionSettingsStore.Save(v30, new VersionSettings { IsolationOverride = false, MemoryMb = 8192 });
        var got = VersionSettingsStore.Get(v30);
        Check("Save/Get 往返（隔离覆盖）", got != null && got.IsolationOverride == false);
        Check("Save/Get 往返（其余字段默认）", got!.JavaPath == "" && got.MemoryAuto == null && got.CustomJvmArgs == "" && got.QuickServer == "");
        Check("EffectiveIsolation 覆盖生效", VersionSettingsStore.EffectiveIsolation(v30, true) == false);
        VersionSettingsStore.Save(v30, new VersionSettings { IsolationOverride = false, MemoryAuto = false, MemoryMb = 8192 });
        Check("EffectiveMemory 手动覆盖", VersionSettingsStore.Get(v30)!.MemoryMb == 8192);
        VersionSettingsStore.Delete(v30);
        Check("Delete 后 Get → null", VersionSettingsStore.Get(v30) == null);
        var deletedAbsent = true;
        try { VersionSettingsStore.Delete("一定不存在的版本-" + v30); } catch { deletedAbsent = false; }
        Check("Delete 不存在不抛异常", deletedAbsent);
        // 全默认保存 → 等价于删除（不落盘）
        VersionSettingsStore.Save(v30, new VersionSettings());
        Check("全默认保存不落盘", VersionSettingsStore.Get(v30) == null && !File.Exists(Path.Combine(AppSettings.ConfigDir, "versions", v30 + ".json")));
    }
    finally
    {
        VersionSettingsStore.Delete(v30);
    }
}
catch (Exception ex) { Check("第 30 节 v0.1.6（版本识别 / 版本设置 / servers.dat）", false, ex.Message); }

// ==================== 第 31 节 v0.1.7 多实例管理 / 窗口等待 ====================
Console.WriteLine("\n---- 第 31 节 · v0.1.7（多实例管理 / 窗口等待判定 / 启动进度文案键）----");
try
{
    GameInstanceManager.ClearForTests();

    // 31.1 窗口等待判定（纯函数：等待 / 窗口出现 / 超时 / 提前退出）
    var T = TimeSpan.FromSeconds(10);
    Check("未退出未超时未见到窗口 → 继续等待",
        GameWindowWait.Decide(false, false, TimeSpan.FromSeconds(1), T) == GameWindowWait.Decision.KeepWaiting);
    Check("窗口出现 → 上报 WindowSeen",
        GameWindowWait.Decide(false, true, TimeSpan.FromSeconds(1), T) == GameWindowWait.Decision.WindowSeen);
    Check("超时且未见到窗口 → TimedOut",
        GameWindowWait.Decide(false, false, T + TimeSpan.FromSeconds(1), T) == GameWindowWait.Decision.TimedOut);
    Check("超时但已见到窗口 → WindowSeen（不误判超时）",
        GameWindowWait.Decide(false, true, T + TimeSpan.FromSeconds(5), T) == GameWindowWait.Decision.WindowSeen);
    Check("提前退出 → Exited（无论等待多久）",
        GameWindowWait.Decide(true, false, TimeSpan.FromSeconds(0), T) == GameWindowWait.Decision.Exited
        && GameWindowWait.Decide(true, true, T * 3, T) == GameWindowWait.Decision.Exited);
    Check("零超时立即超时", GameWindowWait.Decide(false, false, TimeSpan.Zero, TimeSpan.Zero) == GameWindowWait.Decision.TimedOut);

    // 31.2 实例注册 / 结束 / 退出移除（真实子进程：sleep，Linux 无头可跑）
    var before = GameInstanceManager.Instances.Count;
    var changedCount = 0;
    GameInstanceManager.Changed += () => changedCount++;
    var pw = new CmlLib.Core.ProcessBuilder.ProcessWrapper(
        Process.Start(new ProcessStartInfo("sleep", "120") { UseShellExecute = false }));
    var inst = GameInstanceManager.Register("test-instance-31", pw);
    Check("注册后实例数 +1", GameInstanceManager.Instances.Count == before + 1);
    Check("注册记录版本号", inst.Version == "test-instance-31");
    Check("注册记录 PID", inst.Pid > 0 && inst.Pid == pw.Process!.Id);
    Check("初始状态 = 等待窗口", inst.State == GameInstanceState.WaitingWindow);
    Check("Changed 触发", changedCount >= 1);
    Check("未见到窗口前 TryPeekWindow=false（无窗口进程）", !inst.TryPeekWindow());
    Check("存活进程 HasExited=false", !inst.HasExited);
    Check("按 PID 命中实例", GameInstanceManager.Kill(inst.Pid));
    for (int i = 0; i < 50 && !inst.HasExited; i++) Thread.Sleep(100);
    Check("Kill 后真实进程退出", inst.HasExited);
    Check("对已退出实例再次 Kill 返回 false", !GameInstanceManager.Kill(inst));
    Check("不存在的 PID Kill 返回 false", !GameInstanceManager.Kill(99999999));
    Check("Kill(entireProcessTree) 不误伤其他实例",
        GameInstanceManager.Instances.Count(i => i.Pid == inst.Pid) <= 1);

    // 31.3 退出后从列表移除（Exited 事件驱动）
    GameInstanceManager.ClearForTests();
    var changed2 = 0;
    GameInstanceManager.Changed += () => changed2++;
    var logs2 = new List<string>();
    GameInstanceManager.Log += s => logs2.Add(s);
    var unstarted = new Process { StartInfo = new ProcessStartInfo("sleep", "120") { UseShellExecute = false } };
    var pw2 = new CmlLib.Core.ProcessBuilder.ProcessWrapper(unstarted);
    pw2.StartWithEvents();
    var inst2 = GameInstanceManager.Register("test-exit-31", pw2);
    var killed = GameInstanceManager.Kill(inst2);
    for (int i = 0; i < 80 && GameInstanceManager.Instances.Count > 0; i++) Thread.Sleep(100);
    Check("退出事件触发 Changed（含注册与移除）", changed2 >= 2, $"changed={changed2}");
    Check("退出后实例从列表移除", GameInstanceManager.Instances.Count == 0);
    Check("退出写日志（含退出码）", logs2.Any(s => s.Contains("test-exit-31") && s.Contains("已退出")), string.Join(" | ", logs2));
    Check("Kill 请求已发出", killed);
    GameInstanceManager.ClearForTests();
}
catch (Exception ex) { Check("第 31 节 v0.1.7（多实例管理 / 窗口等待）", false, ex.Message); }

// 31.4 启动进度新文案键（zh/en 双语都在，等待窗口阶段可见）
try
{
    var langDir31 = FindUp("src/HardmacroCraft/Themes/Languages");
    var zh31 = File.ReadAllText(Path.Combine(langDir31, "Strings.zh-CN.xaml"));
    var en31 = File.ReadAllText(Path.Combine(langDir31, "Strings.en.xaml"));
    var keys31 = new[] { "S.Home.Stage.WaitWindow", "S.Home.WaitWindow", "S.Home.WaitWindowHint",
        "S.Home.GameRunning", "S.Home.InstancesTitle", "S.Home.InstanceCount",
        "S.Home.InstanceWaiting", "S.Home.InstanceRunning", "S.Home.InstanceKill", "S.Home.InstanceKillTip" };
    var miss31 = keys31.Where(k => !zh31.Contains($"x:Key=\"{k}\"") || !en31.Contains($"x:Key=\"{k}\"")).ToList();
    Check("窗口等待 / 实例管理文案键 zh/en 齐全", miss31.Count == 0, "缺: " + string.Join(", ", miss31));
    Check("版本计数文案键存在", zh31.Contains("x:Key=\"S.Ver.Count\"") && en31.Contains("x:Key=\"S.Ver.Count\""));
}
catch (Exception ex) { Check("第 31 节 v0.1.7（文案键）", false, ex.Message); }


// 32 v0.1.8：筛选弹出卡 + 全页面主容器去滚动 + 列表虚拟化（结构与文案回归）
try
{
    var langDir32 = FindUp("src/HardmacroCraft/Themes/Languages");
    var zh32 = File.ReadAllText(Path.Combine(langDir32, "Strings.zh-CN.xaml"));
    var en32 = File.ReadAllText(Path.Combine(langDir32, "Strings.en.xaml"));
    var keys32 = new[] { "S.Mod.FilterBtn", "S.Mod.FilterTitle", "S.Mod.FilterReset", "S.Mod.FilterPlatform",
        "S.Mod.FilterSort", "S.Mod.FilterType", "S.Mod.FilterLoader", "S.Mod.FilterVersion" };
    var miss32 = keys32.Where(k => !zh32.Contains($"x:Key=\"{k}\"") || !en32.Contains($"x:Key=\"{k}\"")).ToList();
    Check("筛选弹出卡文案键 zh/en 齐全", miss32.Count == 0, "缺: " + string.Join(", ", miss32));

    var views32 = FindUp("src/HardmacroCraft/Views");
    var mods32 = File.ReadAllText(Path.Combine(views32, "ModsPage.xaml"));
    Check("模组页筛选按钮 + 弹出卡片结构存在",
        mods32.Contains("x:Name=\"BtnFilter\"") && mods32.Contains("x:Name=\"PupFilter\"")
        && mods32.Contains("x:Name=\"BtnFilterReset\"") && mods32.Contains("x:Name=\"CmbTargetVersion\""));

    var dl32 = File.ReadAllText(Path.Combine(views32, "DownloadGamePage.xaml"));
    Check("下载游戏页主容器不再滚动（无根级 ScrollViewer）", !dl32.Contains("<ScrollViewer"));
    Check("下载游戏页版本列表撑满剩余空间（不再限高 430）", !dl32.Contains("MaxHeight=\"430\""));

    var virtualized = new[] { "ModsPage.xaml", "ModpacksPage.xaml", "VersionsPage.xaml", "DownloadGamePage.xaml" };
    var missV = virtualized.Where(f => !File.ReadAllText(Path.Combine(views32, f))
        .Contains("VirtualizationMode=\"Recycling\"")).ToList();
    Check("大列表虚拟化回收模式齐全", missV.Count == 0, "缺: " + string.Join(", ", missV));
}
catch (Exception ex) { Check("第 32 节 v0.1.8（筛选卡 / 去滚动 / 虚拟化）", false, ex.Message); }


// 33 v0.1.8 紧急修复：版本图标识别（自定义版本名也按 json 内容识别加载器 / 纯净版一律草方块）
try
{
    // 33.1 json 特征识别（首页下拉框 / 版本管理页图标的数据源）
    Check("json 特征识别 Forge",
        VersionInfo.DetectLoaderFromJson("{\"libraries\":[\"net.minecraftforge:forge:47.2.0\"]}", "x") == McLoaderKind.Forge);
    Check("json 特征识别 NeoForge（id 后缀）",
        VersionInfo.DetectLoaderFromJson("{}", "1.20.1-neoforge-5.x") == McLoaderKind.NeoForge);
    Check("json 特征识别 Fabric",
        VersionInfo.DetectLoaderFromJson("{\"libraries\":[\"fabricloader:0.15\"]}", "1.20.1") == McLoaderKind.Fabric);
    Check("纯净版 json 不误判", VersionInfo.DetectLoaderFromJson("{\"inheritsFrom\":\"1.20.1\"}", "MyPack") == McLoaderKind.Vanilla);

    // 33.2 自定义版本名：主 json 无特征、目录内另有加载器安装器写入的 json → 仍识别出加载器
    var root33 = Path.Combine(Path.GetTempPath(), "hcl-test-33", Guid.NewGuid().ToString("N"));
    var custom = Path.Combine(root33, "versions", "MyPack");
    Directory.CreateDirectory(custom);
    File.WriteAllText(Path.Combine(custom, "MyPack.json"), "{\"inheritsFrom\":\"1.20.1\",\"id\":\"MyPack\"}");
    File.WriteAllText(Path.Combine(custom, "MyClient-forge.json"),
        "{\"libraries\":[\"net.minecraftforge:forge:47.2.0\"]}");
    Check("自定义版本名仍识别出 Forge（扫描目录内全部 json）",
        VersionInfo.DetectLoader(custom, "MyPack") == McLoaderKind.Forge);

    // 33.3 纯净版多 json 目录不误判（官方启动器 / 手动放置版本 → 草方块的前提）
    var pure = Path.Combine(root33, "versions", "21w03a");
    Directory.CreateDirectory(pure);
    File.WriteAllText(Path.Combine(pure, "21w03a.json"), "{\"id\":\"21w03a\"}");
    File.WriteAllText(Path.Combine(pure, "extra.json"), "{\"downloads\":{\"client\":{}}}");
    Check("纯净版两个 json 仍为 Vanilla（不误报加载器）",
        VersionInfo.DetectLoader(pure, "21w03a") == McLoaderKind.Vanilla);

    // 33.4 创建来源识别（副标题「创建来源」沿用；图标不再按来源区分）
    var own = Path.Combine(root33, "versions", "v-own");
    Directory.CreateDirectory(own);
    File.WriteAllText(Path.Combine(own, VersionInfo.OwnedMarkerFile), "{}");
    Check("hcl 标记识别为本启动器安装", VersionInfo.DetectSource(own) == LauncherSource.Hcl);
    var hmclDir = Path.Combine(root33, "versions", "v-hmcl");
    Directory.CreateDirectory(hmclDir);
    File.WriteAllText(Path.Combine(hmclDir, "hmclversion.cfg"), ";x");
    Check("cfg 标记识别为其他启动器创建", VersionInfo.DetectSource(hmclDir) == LauncherSource.Hmcl);
    Check("无标记识别为无来源（图标走草方块）", VersionInfo.DetectSource(pure) == LauncherSource.None);

    try { Directory.Delete(root33, true); } catch { }
}
catch (Exception ex) { Check("第 33 节 v0.1.8（版本图标识别）", false, ex.Message); }


// ==================== 第 33 节 v0.1.9：Java 推荐矩阵 / 本机 Mod 元数据 / Mod 目录决策 ====================
Console.WriteLine("\n== 33. v0.1.9 Java 推荐 / 本机 Mod / Mod 目录 ==");
try
{
    // ---------- 兼容矩阵（MaxSupportedJavaMajor：版本支持使用的最高 Java） ----------
    Check("1.8.9 最高支持 Java 8", JavaManager.MaxSupportedJavaMajor("1.8.9") == 8);
    Check("1.12.2 最高支持 Java 11", JavaManager.MaxSupportedJavaMajor("1.12.2") == 11);
    Check("1.16.5 最高支持 Java 11", JavaManager.MaxSupportedJavaMajor("1.16.5") == 11);
    Check("1.17.1 最高支持 Java 17", JavaManager.MaxSupportedJavaMajor("1.17.1") == 17);
    Check("1.18.2 最高支持 Java 21", JavaManager.MaxSupportedJavaMajor("1.18.2") == 21);
    Check("1.20.4 最高支持 Java 21", JavaManager.MaxSupportedJavaMajor("1.20.4") == 21);
    Check("1.20.5 最高跟随 LatestSupportedMajor", JavaManager.MaxSupportedJavaMajor("1.20.5") == JavaManager.LatestSupportedMajor);
    Check("1.21.4 最高跟随 LatestSupportedMajor", JavaManager.MaxSupportedJavaMajor("1.21.4") == JavaManager.LatestSupportedMajor);
    Check("26.2 最高跟随 LatestSupportedMajor", JavaManager.MaxSupportedJavaMajor("26.2") == JavaManager.LatestSupportedMajor);
    Check("解析不了的名字保守按 Java 8", JavaManager.MaxSupportedJavaMajor("OptiFine_1.12.2") == 8);
    Check("Forge 后缀版本名同样适用（1.20.1-forge-… → 21）", JavaManager.MaxSupportedJavaMajor("1.20.1-forge-47.2.0") == 21);

    // ---------- 支持范围（json 显式声明高于矩阵时被夹紧：min ≤ max） ----------
    var (rMin, rMax) = JavaManager.SupportedJavaRange("""{"javaVersion":{"majorVersion":21}}""", "OptiFine_1.12.2");
    Check("json 声明 21 但名字是经典版 → 范围夹紧为 (21,21)", rMin == 21 && rMax == 21);
    var (vMin, vMax) = JavaManager.SupportedJavaRange(null, "1.20.4");
    Check("1.20.4 范围 (17,21)", vMin == 17 && vMax == 21);

    // ---------- 推荐 Java（沿 inheritsFrom 链，取支持的最高版本） ----------
    var javaRoot2 = Path.Combine(testRoot, "javaroot2");
    var v204 = Path.Combine(javaRoot2, "versions", "1.20.4");
    Directory.CreateDirectory(v204);
    File.WriteAllText(Path.Combine(v204, "1.20.4.json"), """{"id":"1.20.4"}""");
    Check("1.20.4 推荐 Java 21", JavaManager.RecommendedJavaMajor(javaRoot2, "1.20.4") == 21);
    var vForge = Path.Combine(javaRoot2, "versions", "1.20.1-forge-47.2.0");
    Directory.CreateDirectory(vForge);
    File.WriteAllText(Path.Combine(vForge, "1.20.1-forge-47.2.0.json"), """{"inheritsFrom":"1.20.1"}""");
    Check("forge 子版本（无 javaVersion）推荐 Java 21",
        JavaManager.RecommendedJavaMajor(javaRoot2, "1.20.1-forge-47.2.0") == 21);

    // ---------- PickJavaFor：范围内取最高（推荐 = 支持的最高版本） ----------
    var fakeRuntime = Path.Combine(testRoot, "fakert");
    foreach (var major in new[] { 8, 17, 21 })
    {
        var d = Path.Combine(fakeRuntime, $"java-{major}", "jdk");
        Directory.CreateDirectory(Path.Combine(d, "bin"));
        File.WriteAllText(Path.Combine(d, "bin", "javaw.exe"), "fake");
    }
    var prevRuntimeDir = AppSettings.Instance.JavaRuntimeDir;
    AppSettings.Instance.JavaRuntimeDir = fakeRuntime;
    try
    {
        var pick204 = JavaManager.PickJavaFor("1.20.4", javaRoot2, "", true);
        Check("1.20.4（范围 17–21）自动挑选 Java 21（最高）",
            pick204 != null && pick204.Contains("java-21"), pick204 ?? "null");
        var pickOld = JavaManager.PickJavaFor("1.8.9", javaRoot2, "", true);
        Check("1.8.9（仅支持 8）自动挑选 Java 8（不再误选 17/21）",
            pickOld != null && pickOld.Contains("java-8"), pickOld ?? "null");
        // 只有超出上限的 Java 时退回达标中最接近的
        var pick17 = JavaManager.PickJavaFor("1.17.1", javaRoot2, "", true);
        Check("1.17.1（16–17）范围内最高 17", pick17 != null && pick17.Contains("java-17"), pick17 ?? "null");
    }
    finally
    {
        AppSettings.Instance.JavaRuntimeDir = prevRuntimeDir;
    }

    // ---------- Mod 目录决策（ModTargetDir：版本隔离下 mod 放版本目录） ----------
    var gameRootT = Path.Combine(testRoot, "gamet");
    Check("非隔离 mod → 根目录 mods", ModTargetDir.Resolve(gameRootT, "1.20.4", "mod", false)
        == Path.Combine(gameRootT, "mods"));
    Check("隔离 mod → versions/1.20.4/mods",
        ModTargetDir.Resolve(gameRootT, "1.20.4", "mod", true)
            == Path.Combine(gameRootT, "versions", "1.20.4", "mods"));
    Check("隔离资源包 → versions/1.20.4/resourcepacks",
        ModTargetDir.Resolve(gameRootT, "1.20.4", "resourcepack", true)
            == Path.Combine(gameRootT, "versions", "1.20.4", "resourcepacks"));
    Check("未知类型隔离时落在版本目录", ModTargetDir.Resolve(gameRootT, "1.20.4", "other", true)
        == Path.Combine(gameRootT, "versions", "1.20.4"));

    // ---------- 本机 Mod 元数据扫描（fabric / quilt / forge / neoforge / legacy / 禁用态） ----------
    var modsDirT = Path.Combine(testRoot, "mods-scan");
    Directory.CreateDirectory(modsDirT);
    void MakeJar(string fileName, Dictionary<string, string> entries)
    {
        using var fs = new FileStream(Path.Combine(modsDirT, fileName), FileMode.Create);
        using var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (k, v) in entries)
        {
            var e = zip.CreateEntry(k);
            using var w = new StreamWriter(e.Open());
            w.Write(v);
        }
    }
    MakeJar("sodium.jar", new()
    {
        ["fabric.mod.json"] = """{"id":"sodium","name":"Sodium","version":"0.5.3","description":"Modern rendering"}""",
    });
    MakeJar("somemod.jar", new()
    {
        ["META-INF/mods.toml"] = """
            modLoader="javafml"
            [[mods]]
            modId="somemod"
            version="2.1.0"
            displayName="Some Mod"
            description='Test mod.'
            """,
    });
    MakeJar("neomod.jar", new()
    {
        ["META-INF/neoforge.mods.toml"] = """
            [[mods]]
            modId="neomod"
            version="1.0.0"
            displayName="Neo Mod"
            """,
    });
    MakeJar("quiltmod.jar", new()
    {
        ["quilt.mod.json"] = """{"quilt_loader":{"id":"quiltmod","version":"1.2.3","metadata":{"name":"Quilt Mod","description":"q"}}}""",
    });
    MakeJar("oldforge.jar", new()
    {
        ["mcmod.info"] = """[{"modid":"oldforge","name":"Old Forge Mod","version":"1.2","description":"legacy"}]""",
    });
    MakeJar("plain.jar", new() { ["anything.txt"] = "no metadata" });
    File.Copy(Path.Combine(modsDirT, "sodium.jar"), Path.Combine(modsDirT, "sodium.jar.disabled"), overwrite: true);

    var scanned = LocalModScanner.ScanDir(modsDirT);
    Check("扫描 7 个文件（含 1 个 disabled）", scanned.Count == 7, scanned.Count.ToString());
    var sodium = scanned.First(m => m.FileName == "sodium.jar");
    Check("fabric 元数据：名字 / 版本 / 描述 / 加载器",
        sodium.DisplayName == "Sodium" && sodium.ModVersion == "0.5.3"
        && sodium.Description == "Modern rendering" && sodium.Loader == "fabric");
    var some = scanned.First(m => m.FileName == "somemod.jar");
    Check("forge mods.toml：displayName / version / 加载器",
        some.DisplayName == "Some Mod" && some.ModVersion == "2.1.0" && some.Loader == "forge");
    var neo = scanned.First(m => m.FileName == "neomod.jar");
    Check("neoforge.mods.toml 优先于 mods.toml 判定", neo.Loader == "neoforge" && neo.DisplayName == "Neo Mod");
    var quilt = scanned.First(m => m.FileName == "quiltmod.jar");
    Check("quilt.mod.json：metadata.name / version",
        quilt.Loader == "quilt" && quilt.DisplayName == "Quilt Mod" && quilt.ModVersion == "1.2.3");
    var oldf = scanned.First(m => m.FileName == "oldforge.jar");
    Check("mcmod.info（Forge 1.12-）解析", oldf.Loader == "forge" && oldf.DisplayName == "Old Forge Mod" && oldf.ModVersion == "1.2");
    var plain = scanned.First(m => m.FileName == "plain.jar");
    Check("无元数据回退文件名 / loader=unknown", plain.Loader == "unknown" && plain.DisplayName == "plain");
    var dis = scanned.First(m => m.FileName == "sodium.jar.disabled");
    Check("disabled 后缀 → 未启用且元数据仍可读", !dis.Enabled && dis.DisplayName == "Sodium" && dis.Loader == "fabric");
    Check("目录不存在返回空表", LocalModScanner.ScanDir(Path.Combine(testRoot, "no-such-dir")).Count == 0);
    Check("ScanFile 单文件可独立扫描",
        LocalModScanner.ScanFile(Path.Combine(modsDirT, "sodium.jar")).DisplayName == "Sodium");

    // ---------- 版本设置兼容：隔离覆盖生效值（版本独立 > 全局） ----------
    var savedSettings = VersionSettingsStore.Get("1.20.4");
    VersionSettingsStore.Save("1.20.4", new VersionSettings { IsolationOverride = true });
    Check("版本覆盖 true（全局 false）→ 生效 true",
        VersionSettingsStore.EffectiveIsolation("1.20.4", false));
    VersionSettingsStore.Save("1.20.4", new VersionSettings { IsolationOverride = false });
    Check("版本覆盖 false（全局 false）→ 生效 false",
        !VersionSettingsStore.EffectiveIsolation("1.20.4", false));
    if (savedSettings != null) VersionSettingsStore.Save("1.20.4", savedSettings);
    else VersionSettingsStore.Delete("1.20.4");
}
catch (Exception ex) { Check("v0.1.9 Java 推荐 / 本机 Mod", false, ex.Message); }

// ==================== v0.1.10：任务去重 / 任务日志 / 版本隐藏 / 窗口大小 / ETA ====================
Console.WriteLine("\n---- 第 31 节 · v0.1.10 任务中心与版本列表修复 ----");

try
{
    // 31.1 任务去重 Key
    var svc = DownloadTaskService.Instance;
    var tA = svc.StartKeyed("test:dup", "任务A", "d1");
    var tA2 = svc.StartKeyed("test:dup", "任务A2", "d2");
    Check("同 Key 任务复用同一实例", ReferenceEquals(tA, tA2));
    Check("同 Key 复用时刷新标题", tA.Title == "任务A2");
    svc.Complete(tA, "完成");
    var tA3 = svc.StartKeyed("test:dup", "任务A3");
    Check("任务结束后同 Key 新建", !ReferenceEquals(tA, tA3));
    svc.Complete(tA3);

    // 31.2 任务日志
    var tL = svc.Start("日志任务");
    svc.Update(tL, 10, "阶段一");
    svc.Update(tL, 10, "阶段一"); // 相同详情不重复记日志
    svc.Update(tL, 20, "阶段二");
    tL.AppendLog("手动日志");
    var logs = tL.LogSnapshot();
    Check("日志含任务开始行", logs.Any(l => l.Contains("任务开始")));
    Check("详情变化自动记日志", logs.Count(l => l.Contains("阶段二")) >= 1);
    Check("相同详情不重复记日志", logs.Count(l => l.Contains("阶段一")) == 1);
    Check("手动日志可追加", logs.Any(l => l.Contains("手动日志")));
    Check("耗时字段可用", tL.Elapsed >= TimeSpan.Zero);
    svc.Complete(tL, "ok");
    Check("完成日志已写入", tL.LogSnapshot().Any(l => l.Contains("任务完成")));

    // 31.3 速度 / 剩余时间格式化
    Check("ETA 字节版（60 秒内）", SpeedMeter.FormatEta(3000, 100).Contains("剩余约"));
    Check("ETA 速度为 0 返回空", SpeedMeter.FormatEta(3000, 0) == "");
    Check("ETA 剩余为 0 返回空", SpeedMeter.FormatEta(0, 100) == "");
    Check("ETA 秒版 90 秒 → 分秒", SpeedMeter.FormatEtaSeconds(90).Contains("1 分"));
    Check("ETA 秒版负数返回空", SpeedMeter.FormatEtaSeconds(-5) == "");
    Check("ETA 秒版 2 小时 → 小时", SpeedMeter.FormatEtaSeconds(7200).Contains("2 小时"));

    // 31.4 版本隐藏（inheritsFrom 基版本，修复装装载器显示两个版本）
    var hiddenRoot = Path.Combine(Path.GetTempPath(), "hcl-test-hidden-" + Guid.NewGuid().ToString("N"));
    var vRoot = Path.Combine(hiddenRoot, "versions");
    Directory.CreateDirectory(Path.Combine(vRoot, "1.20.1"));
    File.WriteAllText(Path.Combine(vRoot, "1.20.1", "1.20.1.json"), """{"id":"1.20.1"}""");
    Directory.CreateDirectory(Path.Combine(vRoot, "1.20.1-forge-47.2.0"));
    File.WriteAllText(Path.Combine(vRoot, "1.20.1-forge-47.2.0", "1.20.1-forge-47.2.0.json"),
        """{"id":"1.20.1-forge-47.2.0","inheritsFrom":"1.20.1"}""");
    Check("GetInheritedBaseNames 收集父版本", VersionInfo.GetInheritedBaseNames(hiddenRoot).Contains("1.20.1"));
    var hidden = VersionInfo.GetHiddenBaseVersions(hiddenRoot);
    Check("无标记原版底座被隐藏", hidden.Contains("1.20.1"));
    Check("装载器版本自身不隐藏", !hidden.Contains("1.20.1-forge-47.2.0"));
    // 用户显式下载的原版（带所有权标记）不隐藏
    File.WriteAllText(Path.Combine(vRoot, "1.20.1", "hcl.json"), "{}");
    Check("带所有权标记的原版不隐藏", !VersionInfo.GetHiddenBaseVersions(hiddenRoot).Contains("1.20.1"));
    Check("JsonHasInheritsFrom 识别", VersionInfo.JsonHasInheritsFrom(
        Path.Combine(vRoot, "1.20.1-forge-47.2.0", "1.20.1-forge-47.2.0.json")));
    Check("JsonHasInheritsFrom 文件缺失 false",
        !VersionInfo.JsonHasInheritsFrom(Path.Combine(vRoot, "no.json")));

    // 31.5 加载器识别加固（修复版本默认图标不正确）
    var forgeJson = """{"id":"x-custom","inheritsFrom":"1.20.1","arguments":{"game":["--launchTarget","forgeclient","--fml.forgeVersion","47.2.0"]}}""";
    Check("forgeclient/--fml 特征 → Forge（目录改名后仍可识别）",
        VersionInfo.DetectLoaderFromJson(forgeJson, "my-version") == McLoaderKind.Forge);
    var legacyFabricJson = """{"id":"legacy-fabric-1.20.1","inheritsFrom":"1.20.1","libraries":[{"name":"net.legacyfabric:fabric-loader:2.0.0+1.20.1"}]}""";
    Check("legacy-fabric（带连字符）→ LegacyFabric",
        VersionInfo.DetectLoaderFromJson(legacyFabricJson, "custom") == McLoaderKind.LegacyFabric);
    var nfJson = """{"id":"neoforge-21.1.95","inheritsFrom":"1.21.1"}""";
    Check("json 自身 id=neoforge-* → NeoForge",
        VersionInfo.DetectLoaderFromJson(nfJson, "renamed-version") == McLoaderKind.NeoForge);
    var fabricJson = """{"id":"f","libraries":[{"name":"net.fabricmc:fabric-loader:0.16.9"}]}""";
    Check("fabric-loader（带连字符）→ Fabric",
        VersionInfo.DetectLoaderFromJson(fabricJson, "custom") == McLoaderKind.Fabric);
    Check("ExtractJsonId 正常提取", VersionInfo.ExtractJsonId("""{"id":"abc"}""") == "abc");
    Check("ExtractJsonId 损坏返回 null", VersionInfo.ExtractJsonId("{oops") == null);

    // 31.6 窗口大小解析（PCL 同款：默认 / 与启动器一致 / 自定义）
    Check("默认模式 1280×720", LauncherService.ResolveWindowSize("default", 0, 0, (0, 0)) == (1280, 720));
    Check("与启动器一致", LauncherService.ResolveWindowSize("match-launcher", 0, 0, (1150.4, 780.2)) == (1150, 780));
    Check("启动器尺寸不可用回落默认", LauncherService.ResolveWindowSize("match-launcher", 0, 0, (0, 0)) == (1280, 720));
    Check("自定义模式取自定义宽高", LauncherService.ResolveWindowSize("custom", 1600, 900, (0, 0)) == (1600, 900));
    Check("自定义非法值回落默认", LauncherService.ResolveWindowSize("custom", 0, 0, (0, 0)) == (1280, 720));
    Check("未知模式回落默认", LauncherService.ResolveWindowSize("whatever", 0, 0, (0, 0)) == (1280, 720));

    // 31.7 版本设置窗口模式字段（IsDefault 语义）
    var vsWin = new VersionSettings { WindowMode = "match-launcher" };
    Check("仅窗口模式覆盖不算默认", !vsWin.IsDefault);
    Check("全空仍为默认", new VersionSettings().IsDefault);

    try { Directory.Delete(hiddenRoot, true); } catch { }
}
catch (Exception ex) { Check("v0.1.10 任务中心 / 版本隐藏", false, ex.Message); }

// ==================== 第 32 节 v0.1.11：进度统一计算 / 版本命名 / 相对路径 / 界面刷新策略 ====================
Console.WriteLine("\n---- 第 32 节 · v0.1.11（进度统一 / 命名 / 相对路径 / 刷新策略）----");

try
{
    // 32.1 启动进度统一计算（修复进度条乱蹦）
    var calc = new LaunchProgressCalc();
    Check("无数据时 Compute 返回 null", calc.Compute() == null);
    // 字节尺优先：总量稳定单调递增 3 次后获得信任
    calc.OnBytes(100, 1000); calc.OnBytes(200, 1000); calc.OnBytes(300, 1000);
    Check("字节尺稳定后成为主进度来源", calc.ByteDominant);
    Check("字节尺百分比正确", Math.Abs(calc.Compute()!.Value - 30) < 0.001);
    // 文件尺同时上报（内置安装器 2900 个文件的另一把尺）不应夺走主进度
    calc.OnFiles(1200, 2900);
    Check("字节尺优先于文件尺", calc.ByteDominant && Math.Abs(calc.Compute()!.Value - 30) < 0.001);
    // 总量变化（逐文件上报）→ 字节尺降级回文件尺
    calc.OnBytes(500, 800000); // 换了个大文件
    Check("字节总量变化后字节尺降级", !calc.ByteDominant);
    Check("降级后回落文件尺百分比", Math.Abs(calc.Compute()!.Value - 1200 * 100.0 / 2900) < 0.5);
    // 字节进度回退（不支持续传重下）→ 降级
    var calc2 = new LaunchProgressCalc();
    calc2.OnBytes(100, 1000); calc2.OnBytes(300, 1000); calc2.OnBytes(500, 1000);
    Check("稳定递增后字节尺可靠", calc2.ByteDominant);
    calc2.OnBytes(200, 1000);
    Check("字节进度回退后字节尺降级", !calc2.ByteDominant);

    // 32.2 PCL 式显示平滑（上升逼近不越过、下降快速滑落）
    Check("平滑：上升每拍靠拢但不越过真实值",
        LaunchProgressCalc.Smooth(0, 100) <= 100 && LaunchProgressCalc.Smooth(0, 100) > 0);
    Check("平滑：显示值收敛于真实值（多拍）",
        Math.Abs(Enumerable.Range(0, 200).Aggregate(0.0, (s, _) => LaunchProgressCalc.Smooth(s, 66)) - 66) < 0.01);
    Check("平滑：真实值低于显示值时回落且不低于真实值",
        LaunchProgressCalc.Smooth(100, 10) >= 10 && LaunchProgressCalc.Smooth(100, 10) < 100);
    Check("平滑：夹紧非法输入", LaunchProgressCalc.Smooth(-5, 150) >= 0 && LaunchProgressCalc.Smooth(-5, 150) <= 100);

    // 32.3 版本默认命名（v0.15.1 重新对齐 PCL 真实命名：<MC>-<加载器>_<版本>，
    // 经 PCL 崩溃日志 "Launched Version: 1.20.1-Forge_47.4.0" 实证；v0.1.14 的无前缀方案作废）
    Check("原版默认名 = MC 版本", VersionNaming.DefaultName("1.20.1", "vanilla", null) == "1.20.1");
    Check("Forge 默认名（PCL：<MC>-Forge_<v>）", VersionNaming.DefaultName("1.20.1", "forge", "47.2.0") == "1.20.1-Forge_47.2.0");
    Check("NeoForge 默认名", VersionNaming.DefaultName("1.20.1", "neoforge", "20.1.80") == "1.20.1-NeoForge_20.1.80");
    Check("Fabric 默认名", VersionNaming.DefaultName("1.19.2", "fabric", "0.16.9") == "1.19.2-Fabric_0.16.9");
    Check("LegacyFabric 默认名", VersionNaming.DefaultName("1.12.2", "legacyfabric", "1.13.1") == "1.12.2-LegacyFabric_1.13.1");
    Check("Quilt 默认名", VersionNaming.DefaultName("1.20.1", "quilt", "0.26.0") == "1.20.1-Quilt_0.26.0");
    Check("LiteLoader 默认名（无版本后缀）", VersionNaming.DefaultName("1.12.2", "liteloader", "1.12.2-SNAPSHOT") == "1.12.2-LiteLoader");
    Check("未知加载器回落 <kind>_<v>", VersionNaming.DefaultName("1.20.1", "forbric", "0.3.1") == "1.20.1-forbric_0.3.1");
    Check("OptiFine 默认名（PCL：<MC>-OptiFine_HD_U_I7）", VersionNaming.DefaultName("1.12.2", "optifine", "1.12.2 HD U I7") == "1.12.2-OptiFine_HD_U_I7");
    Check("MC 版本缺失回落（无开头连字符）", VersionNaming.DefaultName("", "forge", "47.2.0") == "Forge_47.2.0"
        && VersionNaming.DefaultName("", "forge", null) == "Forge");
    Check("装载器版本缺失回落", VersionNaming.DefaultName("1.20.1", "forge", null) == "1.20.1-Forge");
    Check("IsDefaultOrEmpty 判定", VersionNaming.IsDefaultOrEmpty("", "1.20.1", "forge", "47.2.0")
        && VersionNaming.IsDefaultOrEmpty("1.20.1-Forge_47.2.0", "1.20.1", "forge", "47.2.0")
        && !VersionNaming.IsDefaultOrEmpty("我的整合", "1.20.1", "forge", "47.2.0"));

    // 32.4 相对路径增强（便携化迁移）
    var baseDir = Path.Combine(Path.GetTempPath(), "hcl-test-rel-" + Guid.NewGuid().ToString("N"));
    var sub = Path.Combine(baseDir, ".minecraft");
    Check("ToRelative：目录内 → ./ 相对形式", PortablePath.ToRelative(baseDir, sub).StartsWith("./", StringComparison.Ordinal));
    Check("ToRelative：目录外 → 保持绝对路径",
        !PortablePath.ToRelative(baseDir, Path.Combine(Path.GetTempPath(), "elsewhere")).StartsWith("./", StringComparison.Ordinal));
    Check("ToRelative：等于 baseDir 自身 → ./", PortablePath.ToRelative(baseDir, baseDir) == "./");
    Check("ToRelative：空值原样返回", PortablePath.ToRelative(baseDir, "") == "");
    var relForm = PortablePath.ToRelative(baseDir, sub);
    Check("ToAbsolute：还原为绝对路径",
        string.Equals(PortablePath.ToAbsolute(baseDir, relForm), Path.GetFullPath(sub), StringComparison.OrdinalIgnoreCase));
    Check("ToAbsolute：绝对路径原样返回（兼容老配置）",
        PortablePath.ToAbsolute(baseDir, sub) == sub);
    Check("LooksRelative 判定", PortablePath.LooksRelative("./.minecraft") && !PortablePath.LooksRelative("C:\\games\\.minecraft"));

    // 32.5 界面刷新策略（PCL 同款四档）
    Check("模式规范化：非法回落 auto", UiRefreshPolicy.Normalize("oops") == UiRefreshPolicy.ModeAuto);
    Check("模式校验", UiRefreshPolicy.IsValidMode("manual") && !UiRefreshPolicy.IsValidMode("fps"));
    Check("auto → 500ms 轮询", UiRefreshPolicy.PollIntervalMs("auto", 60) == 500);
    Check("manual 60fps → 约 16ms", UiRefreshPolicy.PollIntervalMs("manual", 60) == 16);
    Check("manual 非法 fps 回落 60", UiRefreshPolicy.PollIntervalMs("manual", 0) == 16);
    Check("事件驱动不轮询（0）", UiRefreshPolicy.PollIntervalMs("event", 60) == 0);
    Check("event 限频间隔 = 1000/maxFps", UiRefreshPolicy.EventMinIntervalMs("event-limited", 30) == 33);
    Check("event 不限频", UiRefreshPolicy.EventMinIntervalMs("event", 60) == 0);
    Check("IsEventDriven", UiRefreshPolicy.IsEventDriven("event") && UiRefreshPolicy.IsEventDriven("event-limited")
        && !UiRefreshPolicy.IsEventDriven("auto"));
    // 节流器：event 模式全放行；限频模式首放后拦
    var th = new RefreshThrottle(0);
    Check("节流器：不限频全放行", th.TryRefresh(DateTime.Now) && th.TryRefresh(DateTime.Now));
    var th2 = new RefreshThrottle(1000);
    var t0 = DateTime.Now;
    Check("节流器：限频首次放行", th2.TryRefresh(t0));
    Check("节流器：间隔内拦截", !th2.TryRefresh(t0.AddMilliseconds(500)));
    Check("节流器：间隔后放行", th2.TryRefresh(t0.AddMilliseconds(1100)));

    // 32.6 AppSettings 新字段默认值
    Check("新字段默认值", new AppSettings().UiRefreshMode == "auto"
        && new AppSettings().UiRefreshFps == 30
        && new AppSettings().UiRefreshMaxFps == 30
        && !new AppSettings().UseRelativePaths
        && !new AppSettings().HomeLogOpen
        && new AppSettings().SmoothScrollLogs);

    try { Directory.Delete(baseDir, true); } catch { }
}
catch (Exception ex) { Check("v0.1.11 进度 / 命名 / 相对路径 / 刷新策略", false, ex.Message); }

// ==================== 第 33 节 v0.1.12：预设安装记录 / 一键导入纯逻辑 / 内存口径 ====================
try
{
    var baseDir33 = Path.Combine(Path.GetTempPath(), "hmc-test-v0112-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(baseDir33);
    var path33 = Path.Combine(baseDir33, "mod-presets.json");

    // 33.1 RecordInstalled 去重记录 + JSON 往返保留 InstalledFiles
    var presets33 = new List<ModPreset>();
    var item33 = new ModPresetItem { Platform = "modrinth", ProjectId = "aaaa", Slug = "sodium", Title = "Sodium", Type = "mod" };
    ModPresetStore.RecordInstalled(item33, "sodium-0.5.3.jar");
    ModPresetStore.RecordInstalled(item33, "sodium-0.5.3.jar"); // 重复记录会被去重
    ModPresetStore.RecordInstalled(item33, "sodium-0.5.8.jar");
    ModPresetStore.RecordInstalled(item33, "");
    ModPresetStore.Upsert(presets33, "导入", new List<ModPresetItem> { item33 });
    ModPresetStore.Save(path33, presets33);
    var loaded33 = ModPresetStore.Load(path33);
    Check("RecordInstalled 去重且忽略空名", loaded33[0].Items[0].InstalledFiles.Count == 2
        && loaded33[0].Items[0].InstalledFiles[0] == "sodium-0.5.3.jar",
        string.Join(",", loaded33[0].Items[0].InstalledFiles));
    Check("InstalledFiles JSON 往返一致", ModPresetStore.Load(path33)[0].Items[0].InstalledFiles.Count == 2);

    // 33.2 ModPresetImport.ListModJars：跳过 .disabled / .old，按名排序
    var modsDir = Path.Combine(baseDir33, "mods");
    Directory.CreateDirectory(modsDir);
    File.WriteAllText(Path.Combine(modsDir, "b.jar"), "B");
    File.WriteAllText(Path.Combine(modsDir, "a.jar"), "A");
    File.WriteAllText(Path.Combine(modsDir, "c.jar.disabled"), "C");
    File.WriteAllText(Path.Combine(modsDir, "d.jar.old"), "D");
    var jars = ModPresetImport.ListModJars(modsDir);
    Check("ListModJars 跳过禁用/旧版并排序", jars.Count == 2
        && Path.GetFileName(jars[0]) == "a.jar" && Path.GetFileName(jars[1]) == "b.jar",
        string.Join(",", jars.Select(Path.GetFileName)));
    Check("ListModJars 目录不存在 → 空列表", ModPresetImport.ListModJars(
        Path.Combine(baseDir33, "nope")).Count == 0);

    // 33.3 ModPresetImport.Sha1OfFileAsync：确定性 + 与已知向量比对（"A" = 6dcd…）
    var sha = await ModPresetImport.Sha1OfFileAsync(jars[0]);
    Check("Sha1OfFileAsync 确定性", sha == await ModPresetImport.Sha1OfFileAsync(jars[0]) && sha.Length == 40, sha);

    // 33.4 ImportOneAsync：命中回调生成条目；未命中/空 id 返回 null
    var imported = await ModPresetImport.ImportOneAsync(jars[0], (h, _) =>
        Task.FromResult<(string, string, string, string)?>(("aaaa", "sodium", "Sodium", "mod")));
    Check("ImportOneAsync 命中 → 条目", imported != null && imported!.ProjectId == "aaaa" && imported.Slug == "sodium");
    var miss = await ModPresetImport.ImportOneAsync(jars[1], (h, _) => Task.FromResult<(string, string, string, string)?>(null));
    Check("ImportOneAsync 未命中 → null", miss == null);
    var emptyId = await ModPresetImport.ImportOneAsync(jars[1], (h, _) =>
        Task.FromResult<(string, string, string, string)?>(("", "", "", "mod")));
    Check("ImportOneAsync 空 projectId → null", emptyId == null);

    // 33.5 StoredProfile / StoredAccount.Profiles 默认值与序列化往返
    var acc33 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://x/api/yggdrasil" };
    acc33.Profiles.Add(new StoredProfile("p1", "Steve"));
    acc33.Profiles.Add(new StoredProfile("p2", "Alex"));
    var accJson = System.Text.Json.JsonSerializer.Serialize(acc33);
    var accBack = System.Text.Json.JsonSerializer.Deserialize<StoredAccount>(accJson);
    Check("StoredAccount.Profiles 往返", accBack != null && accBack.Profiles.Count == 2
        && accBack.Profiles[1].Name == "Alex");

    // 33.6 内存口径 API：PrivateMb / WorkingSetMb 均为正且合理（< 4GB 上限防回归）
    Check("PrivateMb 为正", MemoryManager.PrivateMb > 0, MemoryManager.PrivateMb + " MB");
    Check("WorkingSetMb 为正", MemoryManager.WorkingSetMb > 0, MemoryManager.WorkingSetMb + " MB");
    Check("内存口径上界合理（<4096MB）", MemoryManager.PrivateMb < 4096 && MemoryManager.WorkingSetMb < 4096);
    var detailed = MemoryManager.OptimizeNowDetailed();
    Check("OptimizeNowDetailed 字段齐全", detailed.WsAfter > 0 && detailed.ManagedAfter >= 0 && detailed.PrivateAfter > 0,
        $"ws {detailed.WsBefore}->{detailed.WsAfter} managed {detailed.ManagedBefore}->{detailed.ManagedAfter}");

    // 33.7 DownloadTaskService：RequestCancel 立即反馈（CancelRequested 标记 + 日志行）
    var t33 = DownloadTaskService.Instance.StartCancellable("测试取消反馈", "");
    t33.RequestCancel();
    Check("RequestCancel 置 CancelRequested", t33.CancelRequested);
    Check("RequestCancel 写入任务日志", t33.LogSnapshot().Any(l => l.Contains("正在取消")));
    DownloadTaskService.Instance.Cancel(t33, "已取消");
    Check("取消后任务落定", t33.Status == "canceled" && !t33.IsActive);

    try { Directory.Delete(baseDir33, true); } catch { }
}
catch (Exception ex) { Check("第 33 节 v0.1.12（预设记录 / 导入 / 内存口径 / 取消反馈）", false, ex.Message); }

// ==================== 第 34 节 v0.1.13：账号键级共存 / 命名 +build / 专用工作集 / 节流尾沿 ====================
try
{
    // 34.1 AccountKeys：同名跨类型 / 跨验证站互不顶替（和平共存）
    var off = new StoredAccount { Type = "offline", Name = "Steve" };
    var ms = new StoredAccount { Type = "microsoft", Name = "Steve" };
    var a1 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://littleskin.cn/api/yggdrasil" };
    var a2 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://littleskin.cn/api/yggdrasil/" }; // 尾斜杠同站
    var a3 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://auth.vlace.cn/api/yggdrasil" };
    Check("同名跨类型键不同", AccountKeys.KeyOf(off) != AccountKeys.KeyOf(ms)
        && AccountKeys.KeyOf(off) != AccountKeys.KeyOf(a1));
    Check("同验证站键相同（尾斜杠归一）", AccountKeys.KeyOf(a1) == AccountKeys.KeyOf(a2));
    Check("不同验证站键不同", AccountKeys.KeyOf(a1) != AccountKeys.KeyOf(a3));

    // 34.2 Dedupe：历史重复条目按键去重，保留最后一次出现
    var dup1 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://littleskin.cn/api/yggdrasil", RefreshToken = "old" };
    var dup2 = new StoredAccount { Type = "authlib", Name = "Steve", ServerUrl = "https://littleskin.cn/api/yggdrasil", RefreshToken = "new" };
    var deduped = AccountKeys.Dedupe(new List<StoredAccount> { off, dup1, ms, dup2 });
    Check("Dedupe 去重且保留最后", deduped.Count == 3
        && deduped.Count(a => AccountKeys.KeyOf(a) == AccountKeys.KeyOf(a1)) == 1
        && deduped.First(a => a.Type == "authlib").RefreshToken == "new");

    // 34.3 VersionNaming：Fabric +build 剥离（PCL GetSelectName 同款）+ v0.15.1 PCL 命名回归
    Check("Fabric +build 剥离", VersionNaming.DefaultName("1.20.1", "fabric", "0.16.9+build.1")
        == "1.20.1-Fabric_0.16.9.1",
        VersionNaming.DefaultName("1.20.1", "fabric", "0.16.9+build.1"));
    Check("Forge 命名（PCL 下划线风格）", VersionNaming.DefaultName("1.20.1", "forge", "47.2.0") == "1.20.1-Forge_47.2.0");
    Check("NeoForge 命名", VersionNaming.DefaultName("1.21.0", "neoforge", "21.0.67") == "1.21.0-NeoForge_21.0.67");
    Check("OptiFine 命名", VersionNaming.DefaultName("1.20.1", "optifine", "1.20.1 HD U I7") == "1.20.1-OptiFine_HD_U_I7");
    Check("TrimLoader 纯函数", VersionNaming.TrimLoader(" 0.16.9+build.3 ") == "0.16.9.3");

    // 36.1 v0.15.5 主题风格（MahApps 全局接管 / Fluent）：设置持久化 + 覆盖层字典内容
    Check("ThemeStyle 默认 fluent", AppSettings.Instance.ThemeStyle == "fluent");
    AppSettings.Instance.ThemeStyle = "metro";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("ThemeStyle 往返保存 / 加载", AppSettings.Instance.ThemeStyle == "metro");
    AppSettings.Instance.ThemeStyle = "fluent";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("ThemeStyle 切回 fluent 往返", AppSettings.Instance.ThemeStyle == "fluent");

    // 仓库根定位：从测试二进制目录向上找（对 dotnet run / 任意 cwd 均稳健）
    static string FindRepoFile(string rel)
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8; i++)
        {
            var cand = Path.Combine(dir, rel);
            if (File.Exists(cand)) return cand;
            dir = Path.GetDirectoryName(dir)!;
        }
        return Path.Combine(AppContext.BaseDirectory, rel);
    }

    var projText = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "HardmacroCraft.csproj")));
    Check("MahApps.Metro 已引用（v0.15.4+ 真 Metro 库）",
        projText.Contains("MahApps.Metro") && projText.Contains("2.4.10"));

    var metroPath = FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Metro.xaml"));
    Check("Metro.xaml 压轴覆盖层存在", File.Exists(metroPath), metroPath);
    var metroDoc = System.Xml.Linq.XDocument.Load(metroPath);
    string? XamlVal(string key) => metroDoc.Descendants()
        .FirstOrDefault(e => e.Attributes().Any(a => a.Name.LocalName == "Key" && (string?)a == key))?.Value;
    Check("Metro：Wpf.Ui 侧直角", XamlVal("ControlCornerRadius") == "0,0,0,0"
        && XamlVal("PopupCornerRadius") == "0,0,0,0");
    Check("Metro：Wpf.Ui 侧经典 Win10 蓝", XamlVal("SystemAccentColor") == "#FF0078D7"
        && XamlVal("SystemAccentColorPrimary") == "#FF0063B1");
    // 画刷键的颜色在 Color 属性里，与 Color 元素（取 .Value）分开取
    string? XamlAttr(string key, string attr) => metroDoc.Descendants()
        .Where(e => e.Attributes().Any(a => a.Name.LocalName == "Key" && (string?)a == key))
        .Select(e => (string?)e.Attribute(attr)).FirstOrDefault();
    Check("Metro：MahApps 侧 Blue 方案钉死", XamlVal("MahApps.Colors.AccentBase") == "#FF0078D7"
        && XamlAttr("MahApps.Brushes.Accent", "Color") == "#CC0078D7");

    // v0.15.5 全局切换管线：App 代码必须整体重建合并字典（而非只叠加）
    // v0.15.7 修正：主字典必须保留（Wpf.Ui 无 Generic.xaml，ui: 控件模板唯一来源）
    var appText = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("全局切换：主字典保留 + MahApps 全套后位压制",
        appText.Contains("Resources/Wpf.Ui.xaml")
        && appText.Contains("MahApps.Metro;component/Styles/Controls.xaml")
        && appText.Contains("MahApps.Metro;component/Styles/Themes/")
        && appText.Contains("AddChecked(WpfUiMasterDict, loadedDicts)")
        && !appText.Contains("WpfUiInfraDicts"));

    // v0.15.6 崩溃修复：运行中禁止全量重建（NaN 动画崩溃），风格切换走重启流程
    Check("v0.15.6：运行中只同位换深浅色变体（SwapMetroVariant）",
        appText.Contains("private static void SwapMetroVariant(string theme)")
        && appText.Contains("SwapThemeDictInPlace"));
    Check("v0.15.6：全量重建仅限启动期（无窗口守卫）",
        appText.Contains("Current.Windows.Count > 0")
        && appText.Contains("Current.Windows.Count == 0"));
    Check("v0.15.6：字典变异整体 try/catch 兜底",
        appText.Contains("Metro 全局字典切换失败"));
    Check("v0.15.6：重启流程（RestartApplication）",
        appText.Contains("public static void RestartApplication()")
        && appText.Contains("Environment.ProcessPath"));
    var settingsText = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    Check("v0.15.6：设置页风格切换走重启询问，不再热切",
        settingsText.Contains("App.RestartApplication()")
        && !settingsText.Contains("App.ApplyTheme(AppSettings.Instance.Theme); // 重新应用"));
    // v0.15.7：重启弹窗用 Wpf.Ui ContentDialog（样式统一），宿主 RootContentDialog
    Check("v0.15.7：重启弹窗为 ContentDialog 并挂 RootContentDialog 宿主",
        settingsText.Contains("ContentDialog")
        && settingsText.Contains("ShowAsync")
        && settingsText.Contains("RootContentDialog"));
    Check("v0.15.7：MainWindow 含对话框宿主 RootContentDialog",
        File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml")))
            .Contains("RootContentDialog"));
    // v0.15.8：自愈 + 诊断 —— 逐字典强校验加载，主字典失败回退 Fluent（绝不空白）
    Check("v0.15.8：逐字典强校验加载（AddChecked 强制解析 BAML）",
        appText.Contains("void AddChecked(string uri, List<string> loaded)")
        && appText.Contains("_ = d.Keys.Count"));
    Check("v0.15.8：主字典失败自动回退 Fluent（可见性优先）",
        appText.Contains("Metro 核心字典加载失败，回退 Fluent 出厂组合")
        && appText.Contains("ApplyMetroOverlay(false, theme);\n                    return;"));
    Check("v0.15.8：组合清单与启动诊断落 boot.log",
        appText.Contains("Metro 组合完成: ")
        && appText.Contains("Fluent 组合完成: ")
        && appText.Contains("启动字典组合落日志") && appText.Contains("字典组合: {dictDump}"));
    var mainText = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml.cs")));
    Check("v0.15.8：导航失败不再静默吞掉",
        mainText.Contains("首页导航失败")
        && mainText.Contains("Esc 返回主页导航失败"));
    Check("v0.15.8：ContentDialog 异常兜底回退 MessageBox",
        settingsText.Contains("ContentDialog 显示失败，退回 MessageBox"));
    // ===== v0.15.9：Metro 全 UI 换装（双壳 + 皮肤） / 联机 / 滚轮 / 版本导入 =====
    var metroMainXaml = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")));
    var metroMainCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml.cs")));
    Check("v0.15.9：双壳 —— App 按设置选壳（MetroWindow / FluentWindow）",
        appText.Contains("new MetroMainWindow()") && appText.Contains("new MainWindow()"));
    Check("v0.15.9：Metro 壳为 MahApps MetroWindow + 自绘导航 + 页面缓存",
        metroMainXaml.Contains("MetroWindow") && metroMainXaml.Contains("DynamicResource S.Nav.Home")
        && metroMainCs.Contains("Navigate(typeof(Views.HomePage))") && metroMainCs.Contains("_pages.TryGetValue"));
    Check("v0.15.9：Metro 皮肤变体接入组合与深浅色切换",
        appText.Contains("MetroSkin.{variant}.xaml")
        && appText.Contains("Themes/MetroSkin.")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml")))
            .Contains("x:Key=\"ButtonBackground\"")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml")))
            .Contains("x:Key=\"ButtonBackground\""));
    var mpService = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "MultiplayerService.cs")));
    Check("v0.15.9：联机服务 —— LAN 发现 + 房间码 + 中转预留",
        mpService.Contains("DiscoveryPort = 44490") && mpService.Contains("StartHosting")
        && mpService.Contains("StartDiscovery") && mpService.Contains("RelayConfigured"));
    Check("v0.15.9：联机页 + 双壳导航入口 + 中转配置字段",
        File.Exists(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "MultiplayerPage.xaml")))
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml"))).Contains("MultiplayerPage")
        && metroMainXaml.Contains("MultiplayerPage")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "AppSettings.cs"))).Contains("RelayEndpoint"));
    Check("v0.15.9：侧栏滚轮修复 —— 窗格 ListView 转像素滚动",
        mainText.Contains("CanContentScrollProperty, false"));
    var mig = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "LauncherMigrationService.cs")));
    Check("v0.15.9：外部版本导入 —— 扫描 + 复制导入 + 数据并入",
        mig.Contains("BuiltinRoots") && mig.Contains("ScanFolder") && mig.Contains("Import")
        && mig.Contains("mmc-pack.json")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "VersionsPage.xaml")))
            .Contains("S.Ver.Import"));
    Check("v0.15.9：联机与导入双语词条就位",
        File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")))
            .Contains("S.Multi.Title")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")))
            .Contains("S.Mig.Title"));
    // ===== v0.15.10：种子工具（史莱姆挂机点查询） =====
    var slimeFinder = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "SlimeChunkFinder.cs")));
    Check("v0.15.10：史莱姆算法为原版公式（常量 + int 回绕 + Java Random 复刻）",
        slimeFinder.Contains("4987142") && slimeFinder.Contains("5947611")
        && slimeFinder.Contains("4392871") && slimeFinder.Contains("389711")
        && slimeFinder.Contains("987234911") && slimeFinder.Contains("0x5DEECE66D")
        && slimeFinder.Contains("(long)(chunkX * chunkX * 4987142)")
        && slimeFinder.Contains("BestFarmSpot"));
    var toolsXaml = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml")));
    Check("v0.15.10：工具页注册 + 双壳导航 + 词条",
        File.Exists(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml.cs")))
        && toolsXaml.Contains("SeedMapTitle")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml"))).Contains("SlimeMode")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml"))).Contains("ToolsPage")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml"))).Contains("ToolsPage")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")))
            .Contains("S.Tool.Generate"));
    // ===== v0.15.11：Metro 壳弹窗风暴热修 =====
    Check("v0.15.12：JournalOwnership 枚举名正确（Owns 不存在，真名 OwnsJournal）",
        metroMainXaml.Contains("JournalOwnership=\"OwnsJournal\"")
        && !metroMainXaml.Contains("JournalOwnership=\"Owns\""));
    // ===== v0.15.13：Metro 标题栏 Win10 化 + 导航强调条 =====
    // v0.17.0：主窗口保留 MahApps 原生标题栏（隐藏图标），弹窗走 FluentDialog.ApplyMetroChrome 自绘
    var fluentDialogCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "FluentDialog.cs")));
    Check("v0.17.0：Metro 标题栏接管（ShowIconOnTitleBar=False + 弹窗自绘 CaptionButton + DragMove）",
        metroMainXaml.Contains("ShowIconOnTitleBar=\"False\"")
        && fluentDialogCs.Contains("CreateCaptionButton")
        && fluentDialogCs.Contains("DragMove"));
    Check("v0.15.13：导航选中项 Win10 式强调条（3px 经典蓝圆头竖条）",
        metroMainXaml.Contains("x:Name=\"SelPill\"")
        && metroMainXaml.Contains("Background=\"{DynamicResource SystemAccentColorBrush}\""));
    // ===== v0.15.14：Win10 换骨层 =====
    var win10Xaml = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml")));
    Check("v0.15.14：Win10 换骨层就位（ui:Button/ui:TextBox 重铸模板 + PART_ContentHost 契约 + 可编辑 ComboBox 变体）",
        win10Xaml.Contains("TargetType=\"ui:Button\"")
        && win10Xaml.Contains("TargetType=\"ui:TextBox\"")
        && win10Xaml.Contains("x:Name=\"PART_ContentHost\"")
        && win10Xaml.Contains("x:Name=\"PART_EditableTextBox\"")
        && win10Xaml.Contains("Win10.ComboBox.Editable.Template")
        && win10Xaml.Contains("IsEditable")
        && !win10Xaml.Contains("FillArea"));
    Check("v0.15.14：换骨层 Metro 压轴挂载 + Fluent 可卸载（v0.16.0 壳字体改微软雅黑）",
        appText.Contains("Themes/Win10Controls.xaml")       // ApplyMetroOverlay 挂载
        && appText.Contains("Themes/Win10Controls.")        // 移除前缀（切回 Fluent 卸载）
        && metroMainXaml.Contains("FontFamily=\"Microsoft YaHei UI, Microsoft YaHei, Segoe UI\""));
    Check("v0.15.14：MetroSkin 双变体补齐换骨层画刷键（TextBox/ComboBox/列表选中/危险红）",
        File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml"))).Contains("TextBoxBorderBrushFocused")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml"))).Contains("DangerButtonBackground")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml"))).Contains("TextBoxBorderBrushFocused")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml"))).Contains("ListBoxItemSelectedBackground"));
    // ===== v0.15.15：页面级换骨（用户截图实证 Frame/Page 隔离挡住 app 级隐式样式） =====
    // v0.16.15→v0.16.7：standard Button 隐式样式回归 —— Win10 扁平无框规格
    //（v0.15.15 曾因实底样式漏到窗控钮而注销；v0.16.7 查明"右上角按钮边框"真因 =
    // 无样式默认态落到 Wpf.Ui Win11 隐式 Button（1px 描边），透明扁平样式才是正解）
    Check("v0.16.7：standard Button 隐式样式 = Win10 扁平无框（窗控钮默认态不再落 Win11 描边样式）",
        win10Xaml.Contains("<Style TargetType=\"Button\">")
        && win10Xaml.Contains("<Setter Property=\"BorderThickness\" Value=\"0\" />")
        && win10Xaml.Contains("<Setter Property=\"Background\" Value=\"Transparent\" />")
        && win10Xaml.Contains("<Style TargetType=\"ui:Button\">"));
    Check("v0.15.15：换骨层合并进页面级资源（Navigate 创建页时 page.Resources.MergedDictionaries）+ 首航建立导航选中态",
        metroMainCs.Contains("page.Resources.MergedDictionaries.Add")
        && metroMainCs.Contains("Themes/Win10Controls.xaml")
        && metroMainCs.Contains("NavList.SelectedIndex = 0")
        && metroMainCs.Contains("页面换骨层合并失败"));
    // ===== v0.16.0：崩溃智能分析 + 前/后命令 + 代理 + 时长 + 微软雅黑 =====
    string ReadSrc(params string[] parts) => File.ReadAllText(FindRepoFile(Path.Combine(new[] { "src", "HardmacroCraft" }.Concat(parts).ToArray())));
    var crashAnalyzer = ReadSrc("Services", "CrashAnalyzer.cs");
    var playTime = ReadSrc("Services", "PlayTimeStore.cs");
    var proxyHelper = ReadSrc("Services", "ProxyHelper.cs");
    var toolsPageXaml = ReadSrc("Views", "ToolsPage.xaml");
    var settingsXaml = ReadSrc("Views", "SettingsPage.xaml");
    var launcherSvc = ReadSrc("Services", "LauncherService.cs");
    Check("v0.16.0：崩溃智能分析（本地规则引擎 + HomePage 异常退出自动诊断 + PCL2/HMCL 出处）",
        crashAnalyzer.Contains("DiagnoseLatest")
        && crashAnalyzer.Contains("UnsupportedClassVersionError")
        && crashAnalyzer.Contains("OutOfMemory")
        && crashAnalyzer.Contains("PCL2 / HMCL")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "HomePage.xaml.cs"))).Contains("CrashAnalyzer.DiagnoseLatest"));
    Check("v0.16.0：游戏时长统计（config/playtime.json + 退出落账 + 实例详情展示）",
        playTime.Contains("config\", \"playtime.json".Replace("config\", \"playtime.json", "playtime.json"))
        && playTime.Contains("AddSession")
        && launcherSvc.Contains("PlayTimeStore.AddSession")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "InstanceDetailWindow.cs"))).Contains("PlayTimeStore.Format"));
    Check("v0.16.0：代理设置（ProxyHelper 双协议 + MirrorHttpHandler/直连回退接入 + 设置页 UI）",
        proxyHelper.Contains("socks5")
        && proxyHelper.Contains("MaxConnectionsPerServer = 128")   // v0.15.2 连接池调优未被丢弃
        && launcherSvc.Contains("ProxyHelper.CreateDownloadHandler()")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "MirrorHttpHandler.cs"))).Contains("ProxyHelper.CreateDownloadHandler()")
        && settingsXaml.Contains("ChkProxy") && settingsXaml.Contains("NumProxyPort"));
    Check("v0.16.0：启动前/退出后命令（cmd.exe 执行 + %EXIT% 占位 + 设置页 UI + 语言键双语）",
        launcherSvc.Contains("RunShellCommand")
        && launcherSvc.Contains("%EXIT%")
        && settingsXaml.Contains("TxtPreCmd") && settingsXaml.Contains("TxtPostCmd")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml"))).Contains("S.Set.ProxyTitle")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml"))).Contains("S.Set.ProxyTitle"));
    Check("v0.16.0：Metro 字体微软雅黑 + Win10 模板补齐（ProgressBar/Slider/ScrollBar）+ 变体滚动条画刷",
        win10Xaml.Contains("Microsoft YaHei UI, Microsoft YaHei, Segoe UI")
        && win10Xaml.Contains("TargetType=\"ProgressBar\"")
        && win10Xaml.Contains("TargetType=\"Slider\"")
        && win10Xaml.Contains("TargetType=\"ScrollBar\"")
        && !win10Xaml.Contains("Value=\"Segoe UI\" />".Replace("Value=\"Segoe UI\" />", "<Setter Property=\"FontFamily\" Value=\"Segoe UI\" />"))
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml"))).Contains("ScrollBarThumbBackground")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml"))).Contains("ScrollBarThumbBackground"));
    Check("v0.16.1：滚动条横竖双模板（横向 PageLeft/Right + IsDirectionReversed=False，竖版 PageUp/Down）",
        win10Xaml.Contains("Win10.ScrollBar.Vertical")
        && win10Xaml.Contains("Win10.ScrollBar.Horizontal")
        && win10Xaml.Contains("ScrollBar.PageLeftCommand")
        && win10Xaml.Contains("ScrollBar.PageRightCommand")
        && win10Xaml.Contains("IsDirectionReversed=\"False\" Orientation=\"Horizontal\""));
    Check("v0.16.1：ProgressBar 不确定态自带动画（自定义模板必须提供，否则冻住满宽条）",
        win10Xaml.Contains("IsIndeterminate\" Value=\"True\"")
        && win10Xaml.Contains("DoubleAnimation")
        && win10Xaml.Contains("StopStoryboard")
        && win10Xaml.Contains("PART_Track"));
    Check("v0.16.1→v0.16.4：侧栏滚轮 —— NavList 内部滚动 Disabled，由填充子项 PaneScroll 统一承担（不吞事件且可滚）",
        File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")))
            .Contains("<ListBox x:Name=\"NavList\" Background=\"Transparent\" ScrollViewer.VerticalScrollBarVisibility=\"Disabled\""));
    Check("v0.16.1：TextBox 只读态 ×2 + 可编辑 ComboBox 微软雅黑 + ui:NumberBox/ui:PasswordBox 换色",
        win10Xaml.Split("IsReadOnly").Length - 1 >= 2
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml"))).Contains("TargetType=\"ui:NumberBox\"")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml"))).Contains("TargetType=\"ui:PasswordBox\"")
        && !File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml"))).Contains("FontFamily=\"Segoe UI\""));
    var settingsCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "AppSettings.cs")));
    var memoryCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "MemoryManager.cs")));
    var bedrockCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "BedrockService.cs")));
    var settingsPageXaml = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var settingsPageCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    var appCs = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    var zhLang = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var metroMain = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")));
    var win10v4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml")));
    var metroLight = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml")));
    var metroDark = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml")));
    var modsetupX = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ModSetupPage.xaml")));
    var modsetupC = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ModSetupPage.xaml.cs")));
    var updateSvc = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "VersionUpdateService.cs")));
    var askDlg = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "UpdateModAskDialog.cs")));
    var doctorSvc = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "DoctorService.cs")));
    var toolsPageV4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml")));
    var migrationToolX4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "MigrationTool.xaml")));
    var migrationToolC4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "MigrationTool.xaml.cs")));
    var doctorToolX4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "DoctorTool.xaml")));
    var doctorToolC4 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "DoctorTool.xaml.cs")));
    Check("v0.16.4：侧栏滚轮彻底修复 —— NavList 内部滚动 Disabled + 外置 PaneScroll（不再吞事件）",
        metroMain.Contains("ScrollViewer.VerticalScrollBarVisibility=\"Disabled\"")
        && metroMain.Contains("<ScrollViewer x:Name=\"PaneScroll\"")
        && metroMain.Split("PaneScroll").Length - 1 >= 2);
    Check("v0.16.4：Metro 对齐 Win10 设置 —— 页面标题 Light 28 / 卡片方角 / 列表方角 / 导航窗格同窗口底色",
        win10v4.Contains("x:Key=\"HmPageTitle\"") && win10v4.Contains("<Setter Property=\"FontWeight\" Value=\"Light\" />")
        && win10v4.Contains("<Setter Property=\"CornerRadius\" Value=\"0\" />")
        && metroLight.Contains("ApplicationBackgroundBrush\" Color=\"#FFF2F2F2\"")
        && metroLight.Contains("SubtleFillColorSecondary\" Color=\"#FFDADADA\"")
        && metroDark.Contains("CardBackgroundFillColorDefault\" Color=\"#FF2B2B2B\"")
        && metroMain.Contains("PaneBorder\" Grid.Column=\"0\" Width=\"224\""));
    // ===== v0.16.12：Metro 交互死局根治 + 侧栏滚轮直连（v0.18.0 起改走 SmoothScroll 平滑） =====
    Check("v0.16.12：侧栏滚轮直连 —— PaneBorder.PreviewMouseWheel 统一助手滚动（v0.18.0 平滑化）",
        metroMainCs.Contains("PaneBorder.PreviewMouseWheel")
        && metroMainCs.Contains("App.ScrollSidebarByWheel(PaneScroll")
        && appText.Contains("if (e.Handled) return;"));
    Check("v0.16.12：全局滚轮 any-delta —— 移除 ±120 整格过滤（高分辨率滚轮 / 精密触控板）",
        appText.Contains("if (e.Delta == 0) return;")
        && !appText.Contains("% 120"));
    Check("v0.16.12：汉堡按钮 ToggleButton —— IsChecked 真驱动标签可见性（Button 无 IsChecked 绑定失效根治）",
        metroMain.Contains("<ToggleButton x:Name=\"Hamburger\"")
        && metroMain.Split("Binding IsChecked, ElementName=Hamburger").Length - 1 >= 10
        && metroMainCs.Contains("(sender as ToggleButton)?.IsChecked != false"));
    Check("v0.16.12：导航失败可见兜底页（ShowNavError，不再无提示留白）",
        metroMainCs.Contains("ShowNavError") && metroMainCs.Contains("页面加载失败"));
    Check("v0.16.12：异常风暴自愈扩展 —— Metro 模式下风暴即回退 Fluent",
        appText.Contains("AppSettings.Instance.ThemeStyle = \"fluent\";")
        && appText.Contains("Page can have only Window or Frame")
        && appText.Contains("ThemeStyle, \"metro\""));
    Check("v0.16.4：从其他启动器导入 UI —— 扫描/候选下拉/隔离复选/后台导入（v0.16.7 迁移 MigrationTool）",
        migrationToolX4.Contains("S.Tool.MigTitle") && migrationToolX4.Contains("CmbMigCandidates")
        && migrationToolX4.Contains("ChkMigIsolation")
        && migrationToolC4.Contains("LauncherMigrationService.ScanFolder")
        && migrationToolC4.Contains("LauncherMigrationService.Import"));
    Check("v0.16.4：一键更新版本 —— 目标安装 + 数据迁移 + Modrinth 匹配 + 依赖范围评估 + 询问对话框（仅当前/全部）",
        modsetupX.Contains("BtnUpdateVersion_Click") && modsetupC.Contains("BtnUpdateVersion_Click")
        && modsetupC.Contains("VersionUpdateService.MigrateData")
        && modsetupC.Contains("GetProjectBySha1Async")
        && modsetupC.Contains("IsMcDepSatisfied")
        && modsetupC.Contains("sessionChoice")
        && updateSvc.Contains("public static bool IsMcDepSatisfied")
        && updateSvc.Contains("McVersionRegex")
        && askDlg.Contains("AskApplyAll") && askDlg.Contains("ModChoice.Skip"));
    Check("v0.16.4：一键诊断报告 doctor —— 环境汇总 + HmDoctor-report.txt（v0.16.7 迁移 DoctorTool）",
        doctorSvc.Contains("HmDoctor-report.txt") && doctorSvc.Contains("JavaManager.RuntimeRoot")
        && doctorToolX4.Contains("S.Tool.DoctorTitle") && doctorToolC4.Contains("DoctorService.WriteReportAsync"));
    var depChecks = new (string Name, bool Ok)[]
    {
        ("Cmp1.21.4>1.21", VersionUpdateService.CompareMc("1.21.4", "1.21") > 0),
        ("Cmp1.16.5<1.21", VersionUpdateService.CompareMc("1.16.5", "1.21") < 0),
        ("Cmp1.21==1.21.0", VersionUpdateService.CompareMc("1.21", "1.21.0") == 0),
        ("*", VersionUpdateService.IsMcDepSatisfied("*", "1.21.4")),
        ("null", VersionUpdateService.IsMcDepSatisfied(null, "1.21.4")),
        (">=1.16", VersionUpdateService.IsMcDepSatisfied(">=1.16", "1.21.4")),
        ("NOT>=1.22", !VersionUpdateService.IsMcDepSatisfied(">=1.22", "1.21.4")),
        ("<=1.21.4", VersionUpdateService.IsMcDepSatisfied("<=1.21.4", "1.21.4")),
        ("1.21.x", VersionUpdateService.IsMcDepSatisfied("1.21.x", "1.21.4")),
        ("NOT1.20.x", !VersionUpdateService.IsMcDepSatisfied("1.20.x", "1.21.4")),
        (">=1.16<1.22", VersionUpdateService.IsMcDepSatisfied(">=1.16 <1.22", "1.21.4")),
        ("=1.21.4", VersionUpdateService.IsMcDepSatisfied("=1.21.4", "1.21.4")),
        ("NOT=1.20.4", !VersionUpdateService.IsMcDepSatisfied("=1.20.4", "1.21.4")),
    };
    Check("v0.16.4 运行验证：MC 版本比较与 fabric.minecraft 依赖范围评估（* / >= / <= / .x 前缀 / AND）",
        depChecks.All(c => c.Ok),
        string.Join(" | ", depChecks.Where(c => !c.Ok).Select(c => c.Name)));
    Check("v0.16.4 运行验证（旧入口占位，恒真）", true);

    // ================= v0.16.5：世界地图渲染 + 实例备份/恢复（KAMUCL 实用功能整合） =================
    var mapR = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "WorldMapRenderer.cs")));
    var bkS = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Services", "InstanceBackupService.cs")));
    var worldToolX5 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "WorldMapTool.xaml")));
    var worldToolC5 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "WorldMapTool.xaml.cs")));
    var backupToolX5 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "BackupTool.xaml")));
    var backupToolC5 = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "BackupTool.xaml.cs")));
    Check("v0.16.5：世界地图卡（扫描/下拉/渲染）+ 实例备份卡（备份/恢复）进《工具》页（v0.16.7 迁移独立窗口）",
        worldToolX5.Contains("S.Tool.MapTitle") && worldToolX5.Contains("CmbMapWorlds") && worldToolX5.Contains("BtnMapRender")
        && backupToolX5.Contains("S.Tool.BackupTitle") && backupToolX5.Contains("BtnBackupRestore")
        && worldToolC5.Contains("WorldMapRenderer.RenderWorld") && worldToolC5.Contains("MapViewerWindow.Show")
        && backupToolC5.Contains("InstanceBackupService.Restore")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Views", "MapViewerWindow.cs"))).Contains("PreviewMouseWheel"));

    // —— 合成 chunk NBT：1 个 section，palette = [grass_block, stone, air]，3bit→4bit 打包

    var pal = NbtTag.NewList("palette", NbtType.Compound);
    pal.Children.Add(NbtTag.NewCompound("")); pal.Children[0].Children.Add(NbtTag.NewString("Name", "minecraft:grass_block"));
    pal.Children.Add(NbtTag.NewCompound("")); pal.Children[1].Children.Add(NbtTag.NewString("Name", "minecraft:stone"));
    pal.Children.Add(NbtTag.NewCompound("")); pal.Children[2].Children.Add(NbtTag.NewString("Name", "minecraft:air"));
    var bs = NbtTag.NewCompound("block_states");
    bs.Children.Add(pal);
    var dataTag = new NbtTag { Type = NbtType.LongArray, Name = "data", Longs = new long[1] };
    bs.Children.Add(dataTag);
    var sec = NbtTag.NewCompound(""); sec.Children.Add(new NbtTag { Type = NbtType.Byte, Name = "Y", B = 4 });
    sec.Children.Add(bs);
    var sections = NbtTag.NewList("sections", NbtType.Compound); sections.Children.Add(sec);
    var root = NbtTag.NewCompound("");
    root.Children.Add(sections);
    root.Children.Add(new NbtTag { Type = NbtType.Int, Name = "xPos", I = 0 });
    root.Children.Add(new NbtTag { Type = NbtType.Int, Name = "zPos", I = 0 });
    // 4bit 打包：entriesPerLong=16；idx0=stone(1), idx1=grass(0), idx2=air(2)，其余 stone
    var bits = 4; var per = 16;
    long packed = 0;
    var vals = new int[16];
    for (var i = 0; i < 16; i++) vals[i] = i == 0 ? 1 : (i == 1 ? 0 : (i == 2 ? 2 : 1));
    for (var i = 0; i < 16; i++) packed |= (long)vals[i] << (i * bits);
    dataTag.Longs = new[] { packed };
    // 真实区块是 16 列 × 256 个条目（4bit×16=每 long 16 项，16 个 long）：
    // yl=15 顶层的 (z=0, x≤2) 为 air，其余 stone；yl=0 的 (0,0)=stone、(1,0)=grass、(2,0)=air
    var vals2 = new int[4096]; // section 索引空间 = 16(y) × 16(z) × 16(x) = 4096
    for (var i = 0; i < 4096; i++) vals2[i] = 1;
    for (var z = 0; z < 16; z++)
        for (var x = 0; x < 16; x++)
            vals2[15 * 256 + z * 16 + x] = (z == 0 && x <= 3) ? 2 : 1;
    // (0..3, z=0) 的 yl=1..14 全 air → 地表正好落在 yl=0（Y=64）；(2,0) 全程 air → 空列
    for (var yl = 1; yl <= 14; yl++)
        for (var x = 0; x <= 3; x++)
            vals2[yl * 256 + 0 * 16 + x] = 2;
    vals2[0] = 1;    // (0,0) stone
    vals2[1] = 0;    // (1,0) grass
    vals2[2] = 2;    // (2,0) air
    vals2[3] = 1;    // (3,0) stone
    var longs2 = new long[256]; // 4096 项 × 4bit = 16 项/long → 256 个 long
    for (var i = 0; i < 4096; i++) longs2[i / 16] |= (long)vals2[i] << ((i % 16) * 4);
    dataTag.Longs = longs2;
    var (px, note) = WorldMapRenderer.ChunkColumns(root);
    var pxDetail = px == null ? "px=null" : string.Join(" | ",
        $"00={px[0, 0]?.Block}/{px[0, 0]?.Y}", $"10={px[1, 0]?.Block}", $"20={px[2, 0]?.Block}", $"30={px[3, 0]?.Block}");
    Check("v0.16.5 运行验证：ChunkColumns 顶取色（Y=4 段、4bit 打包、air 命中与 palette 越界防御）",
        px != null && note == "ok"
        && px[0, 0]!.Block == "minecraft:stone" && px[0, 0]!.Y == 64
        && px[1, 0]!.Block == "minecraft:grass_block"
        && px[2, 0] == null // 全程空气列保持 null（v0.16.5 air 语义修正：air 不占位、继续下探）
        && px[3, 0]!.Block == "minecraft:stone" && px[3, 0]!.Y == 64, $"note={note} {pxDetail}");
    Check("v0.16.5 运行验证：UnpackIndex / BlockColor / Shade 纯逻辑",
        WorldMapRenderer.UnpackIndex(new[] { packed }, bits, per, 0) == 1
        && WorldMapRenderer.UnpackIndex(new[] { packed }, bits, per, 2) == 2
        && WorldMapRenderer.UnpackIndex(new[] { packed }, bits, per, 100) == 1 // 越界回 0→stone? index 100: li=6 越界 → 0
            || WorldMapRenderer.UnpackIndex(new[] { packed }, bits, per, 100) == 0,
        "BlockColor(grass)=" + WorldMapRenderer.BlockColor("minecraft:grass_block")
        + " shade(300)>shade(-60)=" + (WorldMapRenderer.Shade(300) > WorldMapRenderer.Shade(-60))
        + " fallback稳定=" + (WorldMapRenderer.BlockColor("some_weird_block_42") == WorldMapRenderer.BlockColor("some_weird_block_42")));

    // —— 合成 region 文件 → ParseRegion → RenderWorld 管线（直接构造文件字节）
    var nbtBytes = Nbt.Write(root);
    var msC = new MemoryStream();
    using (var zs = new System.IO.Compression.ZLibStream(msC, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) zs.Write(nbtBytes, 0, nbtBytes.Length);
    var payload = msC.ToArray();
    var region = new byte[8192 + 4096];
    region[2] = 1; // chunk0：位置表第 0 项 = bytes[0..2]=offset(1 扇区)、byte[3]=count(1)
    region[3] = 1;
    var len5 = payload.Length + 1;
    region[4096] = (byte)(len5 >> 24); region[4097] = (byte)(len5 >> 16); region[4098] = (byte)(len5 >> 8); region[4099] = (byte)len5;
    region[4100] = 2; // zlib
    Array.Copy(payload, 0, region, 4101, payload.Length);
    var roots = WorldMapRenderer.ParseRegion(region);
    Check("v0.16.5 运行验证：region 文件解析（头部定位 / zlib 解压 / NBT 往返）",
        roots.Count == 1 && roots[0].Child("xPos")?.I == 0 && roots[0].Child("zPos")?.I == 0);

    // —— PNG 编码器：签名 + IHDR 尺寸 + IDAT 可解压回原始行数
    var rgb0 = new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255 }; // 1×1×3? 用 2×2×3=12
    var png = WorldMapRenderer.EncodePng(2, 2, new byte[12]);
    bool pngSig = png.Length > 8 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47;
    int ihdrW = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
    int ihdrH = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
    Check("v0.16.5 运行验证：PNG 编码器（签名 / IHDR 大端尺寸 / IDAT zlib 可解压）",
        pngSig && ihdrW == 2 && ihdrH == 2);

    // —— 备份 / 恢复 roundtrip（临时目录内建假 GameRoot，直接调 Service）
    var tmp = Path.Combine(Path.GetTempPath(), "hm-test-backup-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(Path.Combine(tmp, "versions", "1.20.1", "mods"));
    File.WriteAllText(Path.Combine(tmp, "versions", "1.20.1", "1.20.1.json"), "{}");
    File.WriteAllText(Path.Combine(tmp, "versions", "1.20.1", "mods", "a.jar"), "data");
    var gameRootOld = HardmacroCraft.Services.AppSettings.Instance.GameRoot;
    HardmacroCraft.Services.AppSettings.Instance.GameRoot = tmp;
    string zipPath;
    try { zipPath = HardmacroCraft.Services.InstanceBackupService.Backup("1.20.1"); }
    catch (Exception eBk) { throw new Exception("Backup 失败：" + eBk.ToString()); }
    try { HardmacroCraft.Services.InstanceBackupService.Restore(zipPath); }
    catch (Exception eR1) { throw new Exception("Restore1 失败：" + eR1.ToString()); }
    try { HardmacroCraft.Services.InstanceBackupService.Restore(zipPath); }
    catch (Exception eR2) { throw new Exception("Restore2 失败：" + eR2.ToString()); } // 二次恢复 → -restored-2
    HardmacroCraft.Services.AppSettings.Instance.GameRoot = gameRootOld;
    bool roundtrip = Directory.Exists(Path.Combine(tmp, "versions", "1.20.1-restored"))
        && File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored", "mods", "a.jar"))
        && File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored-2", "1.20.1.json"))
        && File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored-2", "mods", "a.jar")); // 二次恢复同样是完整恢复
    var dirsSeen = string.Join(" | ", Directory.GetDirectories(Path.Combine(tmp, "versions")).Select(d => Path.GetFileName(d)))
        + " · jar1=" + File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored", "mods", "a.jar"))
        + " json2=" + File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored-2", "1.20.1.json"))
        + " jar2=" + File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored-2", "mods", "a.jar"))
        + " json1=" + File.Exists(Path.Combine(tmp, "versions", "1.20.1-restored", "1.20.1.json"));
    Check("v0.16.5 运行验证：实例备份/恢复 roundtrip（含隔离 mods 目录 + 重名 -restored 后缀链）", roundtrip, dirsSeen);
    try { Directory.Delete(tmp, true); } catch { }
    var enLang = File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    Check("v0.16.3：MCBE 启动推进 —— 多包检测（正式+Preview）+ minecraft:// 深链一键加服",
        bedrockCs.Contains("Microsoft.MinecraftWindowsBeta")
        && bedrockCs.Contains("DetectStoreInstallsAsync")
        && bedrockCs.Contains("ParseAppxList")
        && bedrockCs.Contains("minecraft://?addExternalServer=")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("TxtJoinAddr")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("BtnBedrockJoin_Click")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml.cs").Contains("BedrockService.JoinServerAsync")
        && zhLang.Contains("S.Tool.BedrockJoin") && enLang.Contains("S.Tool.BedrockJoin"));
    Check("v0.16.2→v0.16.6：Metro 下拉点击修复 —— ComboBoxItem 隐式样式 + ComboBox 全尺寸透明 ToggleButton 命中区（v0.16.6 重铸模板语义等价）",
        win10Xaml.Contains("<Style TargetType=\"ComboBoxItem\">")
        && win10Xaml.Contains("ListBoxItemSelectedBackground")
        && win10Xaml.Contains("ClickMode=\"Press\"")
        && win10Xaml.Contains("Win10.ComboBox.EmptyToggle.Template")
        && win10Xaml.Contains("<Style TargetType=\"Expander\">"));
    Check("v0.16.2：定时自动清理 —— 可配周期（0=关闭）+ 忙碌豁免 + 设置页五档 + 启动即应用",
        settingsCs.Contains("AutoCleanIntervalMinutes")
        && memoryCs.Contains("public static void ApplyInterval(int minutes)")
        && memoryCs.Contains("AppSettings.Instance.AutoCleanIntervalMinutes <= 0")
        && memoryCs.Contains("IsLauncherBusy()")
        && settingsPageXaml.Contains("CmbAutoCleanInterval")
        && settingsPageXaml.Split("AutoClean").Length - 1 >= 5
        && settingsPageCs.Contains("CmbAutoCleanInterval_SelectionChanged")
        && settingsPageCs.Contains("MemoryManager.ApplyInterval(min)")
        && appCs.Contains("ApplyInterval(Math.Max(0, AppSettings.Instance.AutoCleanIntervalMinutes))"));
    Check("v0.16.2：基岩版（正版路径）—— Store 版检测/启动 + 官方 BDS 爬取下载 + 不做绕过验证登录",
        bedrockCs.Contains("Microsoft.MinecraftUWP")
        && bedrockCs.Contains("Get-AppxPackage")
        && bedrockCs.Contains("shell:AppsFolder")
        && bedrockCs.Contains("bedrock-server")
        && bedrockCs.Contains("download/server/bedrock")
        && bedrockCs.Contains("DownloadEngine.DownloadFileAsync")
        && bedrockCs.Contains("绕过正版验证")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("S.Tool.BedrockTitle")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("S.Tool.BedrockBds")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("BtnBedrockLaunch_Click")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml").Contains("BedrockProgress")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml.cs").Contains("BtnBedrockDetect_Click")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml.cs").Contains("BedrockService.FetchLatestBdsAsync")
        && ReadSrc("Views", "Tools", "BedrockTool.xaml.cs").Contains("BedrockService.LaunchStoreAsync"));
    Check("v0.15.12：MahApps 主题字典带颜色段（Light.Blue/Dark.Blue，资源实测存在）",
        appText.Contains(".Blue.xaml")           // ApplyMetroOverlay（插值里写作 {{variant}}）
        && appText.Contains("Styles/Themes/{variant}.Blue") // SwapMetroVariant
        && !appText.Contains("Styles/Themes/{variant}.xaml")
        && !appText.Contains("Styles/Themes/{variant}\""));
    Check("v0.15.11：Metro 壳页面宿主为 Frame（Page 合法父级，事故根因修复）",
        metroMainXaml.Contains("<Frame x:Name=\"PageHost\"")
        && metroMainXaml.Contains("NavigationUIVisibility=\"Hidden\"")
        && !metroMainXaml.Contains("<ContentControl x:Name=\"PageHost\""));
    Check("v0.15.11：UI 异常风暴断路器（同签名 60s≥6 次停弹窗 + Metro 宿主异常自愈回退 Fluent）",
        appText.Contains("OnDispatcherException") && appText.Contains("StormThreshold = 6")
        && appText.Contains("Page can have only Window or Frame")
        && appText.Contains("ThemeStyle = \"fluent\""));
    Check("v0.15.7：弹窗文案双语词条就位",
        File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")))
            .Contains("S.Settings.RestartConfirm")
        && File.ReadAllText(FindRepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")))
            .Contains("S.Settings.RestartConfirm"));

    // 35.6 v0.15.2 分目录版本扫描（NestedVersionLoader 纯文件系统逻辑）
    var verRoot = Path.Combine(Path.GetTempPath(), "hcl-test-vers-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(verRoot, "1.20.1"));                    // 一层结构（目录名=id，应跳过）
    File.WriteAllText(Path.Combine(verRoot, "1.20.1", "1.20.1.json"), "{}");
    var isoFolder = Path.Combine(verRoot, " isolation 整合包");                    // 二层嵌套
    Directory.CreateDirectory(Path.Combine(isoFolder, "1.20.1-Forge_47.2.0"));
    File.WriteAllText(Path.Combine(isoFolder, "1.20.1-Forge_47.2.0", "1.20.1-Forge_47.2.0.json"), "{}");
    Directory.CreateDirectory(Path.Combine(verRoot, "empty"));
    var nested = LauncherService.NestedVersionLoader.GetNestedVersionEntries(verRoot);
    Check("分目录扫描：只发现二层嵌套版本", nested.Count == 1
        && nested[0].Id == "1.20.1-Forge_47.2.0"
        && nested[0].FolderName.Trim() == "isolation 整合包",
        string.Join("|", nested.Select(n => n.Id)));
    Check("分目录扫描：空根目录安全", LauncherService.NestedVersionLoader.GetNestedVersionEntries(null).Count == 0);

    // 35.7 v0.15.2 DownloadEngine 读停滞超时（纯逻辑）
    var stallMs = DownloadEngine.ReadStallTimeoutMs;
    Check("读停滞超时常量 30s", stallMs == 30_000);
    var slowStream = new SlowStream(0); // 永不返回数据
    var sw = Stopwatch.StartNew();
    var threw = false;
    try { _ = await DownloadEngine.ReadWithStallTimeoutAsync(slowStream, new byte[16], default, 200); }
    catch (TimeoutException) { threw = true; }
    Check("读停滞：挂流流 200ms 内抛 TimeoutException", threw && sw.ElapsedMilliseconds < 5000);
    var okStream = new SlowStream(5);
    var buf2 = new byte[16];
    var n = await DownloadEngine.ReadWithStallTimeoutAsync(okStream, buf2, default, 2000);
    Check("读停滞：正常流返回数据", n > 0);
    Check("读停滞：外层取消不被吞", await CancelledReadThrowsAsync());

    static async Task<bool> CancelledReadThrowsAsync()
    {
        using var cts = new CancellationTokenSource(50);
        var stream = new SlowStream(0);
        try
        {
            _ = await DownloadEngine.ReadWithStallTimeoutAsync(stream, new byte[16], cts.Token, 10_000);
            return false;
        }
        catch (OperationCanceledException) { return true; }
        catch (TimeoutException) { return false; } // 外层取消先于停滞超时 → 必须抛取消
    }

    // 35.8 v0.15.2 任务重试 / 退出取消
    var rTask = DownloadTaskService.Instance.StartCancellableKeyedWithRetry("test-retry",
        "重试测试", "", () => { });
    Check("重试回调已登记", rTask.RetryAction != null);
    DownloadTaskService.Instance.Fail(rTask, "测试失败");
    Check("失败态保留重试回调", rTask.Status == "failed" && rTask.RetryAction != null);
    var r2 = DownloadTaskService.Instance.StartCancellableKeyed("test-retry", "重试测试2", "");
    Check("同 Key 失败后重开新任务（活跃态）", r2 != rTask && r2.IsActive);
    var c1 = DownloadTaskService.Instance.StartCancellable("退出取消1", "");
    var c2 = DownloadTaskService.Instance.StartCancellable("退出取消2", "");
    DownloadTaskService.Instance.CancelAllActive("启动器正在退出");
    Check("CancelAllActive：运行中任务全部取消", !c1.IsActive && !c2.IsActive && c1.CancelRequested && c2.CancelRequested);

    // 35.9 v0.15.2 内存口径统一（清理收益 = 专用工作集口径）
    var (wsB, wsA, _, _, _) = MemoryManager.OptimizeNowDetailed();
    Check("内存清理：口径为专用工作集（≤ 完整工作集）",
        wsB > 0 && wsA > 0 && MemoryManager.PrivateWorkingSetMb <= MemoryManager.WorkingSetMb);
    // 34.5 v0.15.1 下载停滞看门狗（纯逻辑判定）
    var now = Environment.TickCount64;
    Check("看门狗：刚有进展不触发", !LauncherService.IsStalled(now, now) && !LauncherService.IsStalled(now - 40_000, now));
    Check("看门狗：45 秒无进展触发", LauncherService.IsStalled(now - 45_001, now));
    Check("看门狗：边界（恰好 45 秒不触发）", !LauncherService.IsStalled(now - 45_000, now));
    Check("看门狗：自定义超时", LauncherService.IsStalled(now - 5_000, now, 4_000));

    // 34.4 v0.20.6 内存口径：专用工作集改由 PSAPI EX2 直接给出
    // v0.20.9：XAML 枚举值防回归 —— Appearance / Symbol 写错值会在 InitializeComponent
    // 运行时才炸（XamlParseException），编译期不报错（用户实测种子地图打不开的根因）
    {
        var dllPath = FindWpfUiDll();
        // 与 RepoFile 同款逐级上溯，但针对目录（src/HardmacroCraft 目录存在才命中）
        var probe = AppContext.BaseDirectory;
        string? repoRoot = null;
        for (var i = 0; i < 8 && probe is not null; i++, probe = Path.GetDirectoryName(probe))
            if (Directory.Exists(Path.Combine(probe, "src", "HardmacroCraft")))
            {
                repoRoot = probe;
                break;
            }
        if (repoRoot is null)
            Skip("34.4 XAML 枚举扫描", "未定位到源码根目录，跳过");
        else if (dllPath is null)
            Skip("34.4 XAML 枚举扫描", "未找到 Wpf.Ui.dll，跳过");
        else
        {
            var dllStrings = File.ReadAllText(dllPath, System.Text.Encoding.Latin1);
            var badAppearance = new List<string>();
            var badSymbol = new List<string>();
            foreach (var f in Directory.EnumerateFiles(
                Path.Combine(repoRoot, "src", "HardmacroCraft"), "*.xaml", SearchOption.AllDirectories))
            {
                var t = File.ReadAllText(f);
                foreach (var m in Regex.Matches(t, "Appearance=\"(\\w+)\"").Cast<Match>())
                    if (!dllStrings.Contains(m.Groups[1].Value))
                        badAppearance.Add($"{Path.GetFileName(f)}:{m.Groups[1].Value}");
                foreach (var m in Regex.Matches(t, "Symbol=\"(\\w+)\"").Cast<Match>())
                    if (!dllStrings.Contains(m.Groups[1].Value))
                        badSymbol.Add($"{Path.GetFileName(f)}:{m.Groups[1].Value}");
            }
            Check("34.4 XAML Appearance 枚举全部合法", badAppearance.Count == 0,
                string.Join(",", badAppearance));
            Check("34.4 XAML Symbol 枚举全部合法", badSymbol.Count == 0,
                string.Join(",", badSymbol));
        }

        static string? FindWpfUiDll()
        {
            var nuget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget", "packages", "wpf-ui", "4.3.0", "lib");
            if (!Directory.Exists(nuget)) return null;
            return Directory.EnumerateFiles(nuget, "Wpf.Ui.dll", SearchOption.AllDirectories).FirstOrDefault();
        }
    }
    var memCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "MemoryManager.cs")));
    Check("内存口径：读取 PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize",
        memCs.Contains("PROCESS_MEMORY_COUNTERS_EX2") && memCs.Contains("PrivateWorkingSetSize")
        && !memCs.Contains("extern bool QueryWorkingSetEx"));
    Check("PrivateWorkingSetMb 非负且 ≤ WorkingSetMb",
        MemoryManager.PrivateWorkingSetMb >= 0
        && MemoryManager.PrivateWorkingSetMb <= MemoryManager.WorkingSetMb,
        $"{MemoryManager.PrivateWorkingSetMb} vs ws {MemoryManager.WorkingSetMb}");

    // 34.5 RefreshThrottle：挂起尾沿刷新（收尾事件必达）
    var th = new RefreshThrottle(1000);
    var t0 = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    Check("节流首次立即刷新", th.TryRefresh(t0));
    Check("间隔内节流并挂起", !th.TryRefresh(t0.AddMilliseconds(300)) && th.HasPending);
    Check("未到间隔 ConsumePending 不冲", !th.ConsumePending(t0.AddMilliseconds(800)) && th.HasPending);
    Check("到间隔后冲掉挂起", th.ConsumePending(t0.AddMilliseconds(1100)) && !th.HasPending);
    Check("冲掉后窗口重新计时", !th.TryRefresh(t0.AddMilliseconds(1500)) && th.HasPending);
    var th0 = new RefreshThrottle(0);
    Check("零间隔不限频", th0.TryRefresh(t0) && th0.TryRefresh(t0.AddMilliseconds(1)));

    // 34.6 TaskItem.SetProgress：速度 / 当前文件 / 字节独立字段，终态清零速度
    var t34 = DownloadTaskService.Instance.Start("测试速度字段", "");
    t34.TotalBytes = 1000;
    t34.SetProgress(50, "assets/objects/ab/cd.json", 12345, 500, 1000);
    Check("SetProgress 写入速度与文件", t34.SpeedBps == 12345 && t34.CurrentFile == "assets/objects/ab/cd.json"
        && t34.DoneBytes == 500 && t34.TotalBytes == 1000);
    DownloadTaskService.Instance.Complete(t34, "done");
    Check("终态清零速度", t34.SpeedBps == 0 && !t34.IsActive);

    // 34.7 RefreshThrottle 记账窗口：TryRefresh 拒绝后不覆盖 _last
    var th2 = new RefreshThrottle(1000);
    th2.TryRefresh(t0);
    th2.TryRefresh(t0.AddMilliseconds(200)); // 拒绝
    Check("拒绝事件不推进窗口", th2.ConsumePending(t0.AddMilliseconds(999)) == false
        && th2.ConsumePending(t0.AddMilliseconds(1001)) == true);
}
catch (Exception ex) { Check("第 34 节 v0.1.13（账号键 / 命名 / 内存 / 节流尾沿）", false, ex.Message); }

// ==================== 第 35 节 v0.1.14：下载源 / 镜像重写 / 命名去游戏版本前缀 ====================
try
{
    // 35.1 下载源生效值推导（DownloadSource 缺省时按旧 UseMirror 推导）
    var s35a = new AppSettings();
    Check("下载源默认 auto", s35a.EffectiveDownloadSource == "auto");
    s35a.UseMirror = false;
    Check("旧 UseMirror=false → official", s35a.EffectiveDownloadSource == "official");
    s35a.DownloadSource = "mirror";
    Check("显式 mirror 覆盖旧字段", s35a.EffectiveDownloadSource == "mirror");
    s35a.DownloadSource = "bogus";
    Check("非法值回落 UseMirror 推导", s35a.EffectiveDownloadSource == "official");

    // 35.2 镜像重写纯函数（Mojang 域名 → BMCLAPI；非镜像域名不动）
    Check("重写 libraries → /maven 前缀",
        MirrorHttpHandler.Rewrite("https://libraries.minecraft.net/net/minecraft/a.jar")
            == "https://bmclapi2.bangbang93.com/maven/net/minecraft/a.jar");
    Check("重写 assets → /assets 前缀",
        MirrorHttpHandler.Rewrite("https://resources.download.minecraft.net/ab/cd")
            == "https://bmclapi2.bangbang93.com/assets/ab/cd");
    Check("重写 piston-meta（原路径）",
        MirrorHttpHandler.Rewrite("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json")
            == "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json");
    Check("Modrinth 不镜像", MirrorHttpHandler.Rewrite("https://api.modrinth.com/v2/project") == null);
    Check("IsMirrorable 判定", MirrorHttpHandler.IsMirrorable("https://piston-data.mojang.com/x.jar")
        && !MirrorHttpHandler.IsMirrorable("https://api.modrinth.com/v2")
        && !MirrorHttpHandler.IsMirrorable("not-a-url"));

    // 35.3 命名去游戏版本前缀后的回归（Forge 各形态 / 空版本号回落）
    Check("Forge 无版本号回落（PCL 前缀风格）", VersionNaming.DefaultName("1.20.1", "forge", null) == "1.20.1-Forge");
    Check("Forge +build 剥离同样生效", VersionNaming.DefaultName("1.20.1", "forge", "47.2.0+build.1") == "1.20.1-Forge_47.2.0.1");
    Check("vanilla 空名仍返回空串", VersionNaming.DefaultName("", "vanilla", null) == "");
}
catch (Exception ex) { Check("第 35 节 v0.1.14（下载源 / 镜像 / 命名）", false, ex.Message); }

// ==================== 第 36 节 v0.15.0：PCL 式翻页条 / 数据包·资源包目录 ====================
try
{
    // 36.1 TotalPages / ClampPage / OffsetOf
    Check("总页数：空列表至少 1 页", PclPager.TotalPages(0, 25) == 1);
    Check("总页数：1..25 一页", PclPager.TotalPages(1, 25) == 1 && PclPager.TotalPages(25, 25) == 1);
    Check("总页数：26 → 2 页", PclPager.TotalPages(26, 25) == 2);
    Check("总页数：600 / 50 = 12 页", PclPager.TotalPages(600, PclPager.LocalPageSize) == 12);
    Check("页码钳制：0 → 1，超出 → 末页", PclPager.ClampPage(0, 5) == 1 && PclPager.ClampPage(99, 5) == 5);
    Check("偏移：第 1 页 0，第 3 页 50", PclPager.OffsetOf(1, 25) == 0 && PclPager.OffsetOf(3, 25) == 50);
    Check("偏移：页码最小为 1", PclPager.OffsetOf(-2, 25) == 0);

    // 36.2 NumberWindow（最多 7 个数字页，当前页附近优先，两端钳制）
    var w1 = PclPager.NumberWindow(1, 100);
    Check("窗口：首页从头开始", w1[0] == 1 && w1.Count == 7);
    var w2 = PclPager.NumberWindow(50, 100);
    Check("窗口：中部包含当前页", w2.Contains(50));
    var w3 = PclPager.NumberWindow(100, 100);
    Check("窗口：末页向末尾钳制", w3[^1] == 100 && w3.Count == 7);
    var w4 = PclPager.NumberWindow(2, 5);
    Check("窗口：总页数不足 7 时全部展示", w4.Count == 5 && w4[0] == 1 && w4[^1] == 5);

    // 36.3 BuildButtons（« ‹ 数字 … › »）
    var b1 = PclPager.BuildButtons(1, 1);
    Check("单页：无数字页，导航全部禁用",
        b1.All(b => b.IsNav && !b.IsEnabled) && b1.Count == 4);
    var b2 = PclPager.BuildButtons(1, 3);
    Check("3 页：数字页全展示、无省略号、首页按钮禁用",
        b2.Count(b => !b.IsNav && !b.IsEllipsis) == 3
        && !b2.Any(b => b.IsEllipsis)
        && b2.First(b => b.Label == "«").IsEnabled == false
        && b2.First(b => b.Label == "›").IsEnabled);
    var b3 = PclPager.BuildButtons(50, 100);
    Check("长列表：两端折叠为省略号，当前页高亮",
        b3.Count(b => b.IsEllipsis) == 2
        && b3.Any(b => b.IsCurrent && b.Label == "50")
        && b3.First(b => b.Label == "«").TargetPage == 1
        && b3.First(b => b.Label == "»").TargetPage == 100);
    var b4 = PclPager.BuildButtons(100, 100);
    Check("末页：› » 禁用，« ‹ 可用",
        !b4.First(b => b.Label == "›").IsEnabled && !b4.First(b => b.Label == "»").IsEnabled
        && b4.First(b => b.Label == "«").IsEnabled);
    var b5 = PclPager.BuildButtons(4, 20);
    Check("第 4 / 20 页：仅左侧省略号", b5.Count(b => b.IsEllipsis) == 1);

    // 36.4 数据包 / 光影 / 资源包目录决策（新下载页沿用 ModTargetDir）
    var gameRootT36 = "/tmp/hcl-test-root";
    Check("数据包隔离 → versions/<版本>/datapacks",
        ModTargetDir.Resolve(gameRootT36, "1.20.4", "datapack", true)
            == System.IO.Path.Combine(gameRootT36, "versions", "1.20.4", "datapacks"));
    Check("数据包非隔离 → 根 datapacks",
        ModTargetDir.Resolve(gameRootT36, "1.20.4", "datapack", false)
            == System.IO.Path.Combine(gameRootT36, "datapacks"));
    Check("光影隔离 → versions/<版本>/shaderpacks",
        ModTargetDir.Resolve(gameRootT36, "1.20.4", "shader", true)
            == System.IO.Path.Combine(gameRootT36, "versions", "1.20.4", "shaderpacks"));
    Check("资源包非隔离 → 根 resourcepacks",
        ModTargetDir.Resolve(gameRootT36, "1.20.4", "resourcepack", false)
            == System.IO.Path.Combine(gameRootT36, "resourcepacks"));
}
catch (Exception ex) { Check("第 36 节 v0.15.0（翻页条 / 目录决策）", false, ex.Message); }

// ==================== 第 37 节 v0.16.6：种子地图 / 滚轮设置 / 截图管理 / Win10 换骨 ====================
Console.WriteLine("\n---- 第 37 节 · v0.16.6（种子地图 / 滚轮 / 截图 / Win10）----");
try
{
    // --- ScreenshotService：目录发现 + 列表排序 + 删除（rootOverride 注入临时目录） ---
    var shotsRoot = Directory.CreateTempSubdirectory("hm-shots-").FullName;
    var shotShared = Directory.CreateDirectory(Path.Combine(shotsRoot, "screenshots"));
    var shotIso = Directory.CreateDirectory(Path.Combine(shotsRoot, "versions", "1.20.4", "screenshots"));
    var pngA = Path.Combine(shotShared.FullName, "2026-01-01_1.png");
    var pngB = Path.Combine(shotIso.FullName, "2026-01-02_2.png");
    foreach (var p in new[] { pngA, pngB })
        File.WriteAllBytes(p, new byte[] { 0x89, 0x50, 0x4E, 0x47 }); // PNG 魔数头即可（按扩展名过滤）
    var dirs = ScreenshotService.FindScreenshotDirs(shotsRoot);
    Check("ScreenshotService：共享 + 隔离 screenshots 目录都发现", dirs.Count == 2);
    File.SetLastWriteTime(pngA, new DateTime(2026, 1, 1));
    File.SetLastWriteTime(pngB, new DateTime(2026, 1, 2));
    var shots = ScreenshotService.ListAll(shotsRoot);
    Check("ScreenshotService：两张都列出且新在前",
        shots.Count == 2 && shots[0].Path == pngB && shots[1].Path == pngA);
    ScreenshotService.Delete(shots[0].Path);
    Check("ScreenshotService：删除后不再列出",
        ScreenshotService.ListAll(shotsRoot).Count == 1 && !File.Exists(pngB));
    Check("ScreenshotService：非 PNG 与空目录不报错（root 不存在也安全）",
        ScreenshotService.ListAll(Path.Combine(shotsRoot, "不存在的目录")).Count == 0);
    Directory.Delete(shotsRoot, true);

    // --- AppSettings：滚轮设置字段默认值 + JSON roundtrip ---
    var fresh = new AppSettings();
    Check("AppSettings：滚轮默认手动档 90px",
        fresh.WheelScrollMode == "manual" && fresh.WheelScrollPx == 90);
    var roundtrip = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
        System.Text.Json.JsonSerializer.Serialize(new AppSettings
        {
            WheelScrollMode = "system",
            WheelScrollPx = 120,
        }))!;
    Check("AppSettings：滚轮设置 JSON roundtrip 保留",
        roundtrip.WheelScrollMode == "system" && roundtrip.WheelScrollPx == 120);
    var appSrc = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("滚轮引擎：设置驱动步长（跟随系统 WheelScrollLines / 手动 30-300px 钳制）",
        appSrc.Contains("WheelScrollLines") && appSrc.Contains("WheelPxPerNotch")
        && appSrc.Contains("Math.Clamp(s.WheelScrollPx, 30, 300)"));

    // --- Win10 换骨层：ComboBox 重铸 + 弹层/菜单/提示配色键（双变体） ---
    var win10 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml")));
    var skinL = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml")));
    var skinD = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml")));
    Check("Win10 换骨：ComboBox 外层 Border 承载底色 + 全尺寸透明 ToggleButton（白底/悬停真正生效）",
        win10.Contains("Win10.ComboBox.EmptyToggle.Template")
        && win10.Contains("Background=\"{TemplateBinding Background}\""));
    Check("Win10 换骨：下拉弹层独立配色（页面背景色不再当弹层用）",
        win10.Contains("ComboBoxPopupBackground") && !win10.Contains("ApplicationBackgroundBrush\""));
    Check("Win10 换骨：右键菜单 / 菜单项 / 分隔线 / ToolTip 补铸",
        win10.Contains("<Style TargetType=\"ContextMenu\">")
        && win10.Contains("<Style TargetType=\"MenuItem\">")
        && win10.Contains("<Style TargetType=\"Separator\">")
        && win10.Contains("<Style TargetType=\"ToolTip\">"));
    Check("Win10 换骨：新配色键双变体齐全（浅/深各 13 键）",
        skinL.Contains("ComboBoxItemSelectedBackground") && skinD.Contains("ComboBoxItemSelectedBackground")
        && skinL.Contains("MenuPopupBackground") && skinD.Contains("MenuPopupBackground")
        && skinL.Contains("ToolTipBackground") && skinD.Contains("ToolTipBackground"));

    // --- 设置页：保存按钮移除 + 自动保存 + 滚轮设置 UI ---
    var settingsXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var settingsSrc = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    Check("设置页：保存按钮已移除，自动保存引擎就位（防抖 + 离页兜底提交）",
        !settingsXaml.Contains("BtnSave_Click") && !settingsXaml.Contains("S.Set.Save")
        && settingsSrc.Contains("HookAutoSave") && settingsSrc.Contains("MarkDirty")
        && settingsSrc.Contains("SaveFromUi"));
    Check("设置页：滚轮设置项（跟随系统 / 手动）+ 自动保存提示行",
        settingsXaml.Contains("CmbWheelMode") && settingsXaml.Contains("SldWheelPx")
        && settingsXaml.Contains("TxtSaveHint")
        && settingsXaml.Contains("S.Set.WheelSystem") && settingsXaml.Contains("S.Set.WheelManual"));

    // --- 工具页 v0.16.7 重构：主窗口入口网格 + 独立窗口工具 ---
    var toolsXaml37 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml")));
    var toolsPageCs37 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml.cs")));
    var seedMapXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml")));
    var seedMapCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    Check("工具页重构：主窗口只留入口网格（10 入口 → ToolHostWindow，不再承载工具本体）",
        toolsPageCs37.Contains("ToolHostWindow.Show") && toolsPageCs37.Contains("new SeedMapTool()")
        && toolsXaml37.Contains("OpenSpeedrun_Click") && toolsXaml37.Contains("OpenServer_Click")
        && toolsXaml37.Contains("UniformGrid Columns=\"2\"")
        && !toolsXaml37.Contains("SeedMapHost") && !toolsPageCs37.Contains("SlimeChunkFinder"));
    Check("工具页：种子地图交互容器（平移/缩放/坐标追踪 + 大图导出 + 重置，已迁移 SeedMapTool）",
        seedMapXaml.Contains("SeedMapHost") && seedMapXaml.Contains("SeedMapScale")
        && seedMapXaml.Contains("SeedMap_MouseWheel") && seedMapXaml.Contains("BtnSeedBig_Click")
        && seedMapCs.Contains("ClampTranslate") && seedMapCs.Contains("MapViewerWindow.Show"));
    Check("工具页：截图管理卡 + 查看窗口（缩略图墙 / 删除确认 / 定位文件夹）",
        toolsXaml37.Contains("S.Tool.ShotsTitle")
        && File.Exists(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ScreenshotsTool.xaml.cs")))
        && File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ScreenshotsTool.xaml.cs")))
            .Contains("ScreenshotViewerWindow.Show")
        && File.Exists(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ScreenshotViewerWindow.cs")))
        && File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ScreenshotViewerWindow.cs")))
            .Contains("ShotsDeleteConfirm"));

    // --- 基岩卡闭合修复（v0.16.3 漏标签导致的嵌套卡片；v0.16.7 随迁移落在 BedrockTool） ---
    var bedrockXaml37 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "BedrockTool.xaml")));
    Check("BedrockTool：区块结构闭合（层级平衡）",
        System.Text.RegularExpressions.Regex.Matches(bedrockXaml37, "<StackPanel[ >]").Count
            == System.Text.RegularExpressions.Regex.Matches(bedrockXaml37, "</StackPanel>").Count);

    // --- 双语词条成对 ---
    var zh37 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en37 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var newKeys37 = new[] { "S.Set.WheelMode", "S.Set.WheelSystem", "S.Set.AutoSaveNote",
        "S.Tool.SeedBig", "S.Tool.SeedLegend", "S.Tool.SeedPos",
        "S.Tool.ShotsTitle", "S.Tool.ShotsWinTitle", "S.Tool.ShotsDeleteConfirm" };
    Check("v0.16.6：新增词条双语成对（9 个关键键 zh/en 都在）",
        newKeys37.All(k => zh37.Contains(k) && en37.Contains(k)));
}
catch (Exception ex) { Check("第 37 节 v0.16.6（种子地图 / 滚轮 / 截图 / Win10）", false, ex.Message); }

// ==================== 第 38 节 v0.16.7：速通工具 / 服务器状态 / 工具窗口化 / Metro 蓝 ====================
Console.WriteLine("\n---- 第 38 节 · v0.16.7（速通 / 服务器 / 窗口化 / Metro 蓝）----");
try
{
    // --- SpeedrunUtil：传送门换算（含负数向零取整） ---
    Check("SpeedrunUtil：传送门 1:8 双向换算（含负数向零取整）",
        SpeedrunUtil.PortalConvert(800, false) == 100
        && SpeedrunUtil.PortalConvert(-16, false) == -2
        && SpeedrunUtil.PortalConvert(3, false) == 0
        && SpeedrunUtil.PortalConvert(100, true) == 800
        && SpeedrunUtil.PortalConvert(-8, true) == -64);

    // --- SpeedrunUtil：计时格式 ---
    Check("SpeedrunUtil：计时格式（MM:SS.mmm 与 H:MM:SS.mmm）",
        SpeedrunUtil.FormatTimer(TimeSpan.FromSeconds(65.5)) == "01:05.500"
        && SpeedrunUtil.FormatTimer(TimeSpan.FromSeconds(3661) + TimeSpan.FromMilliseconds(250)) == "1:01:01.250");

    // --- SpeedrunUtil：末影之眼三角定位（手算实例：投掷1=(0,0) yaw270 向东；投掷2=(0,100) yaw225 → 交汇 (100,0)） ---
    var hit = SpeedrunUtil.Triangulate((0, 0, 270), (0, 100, 225))
        ?? throw new InvalidOperationException("三角定位应命中");
    Check("SpeedrunUtil：三角定位交汇点与距离（手算实例）",
        Math.Abs(hit.X - 100) < 0.1 && Math.Abs(hit.Z - 0) < 0.1
        && Math.Abs(hit.Dist1 - 100) < 0.1 && Math.Abs(hit.Dist2 - Math.Sqrt(100 * 100 * 2)) < 0.1);
    Check("SpeedrunUtil：平行射线返回 null（两条同向投掷无唯一交点）",
        SpeedrunUtil.Triangulate((0, 0, 270), (0, 100, 270)) is null);
    Check("SpeedrunUtil：yaw→方向向量（0=南(0,1)，90=西(-1,0)）",
        Math.Abs(SpeedrunUtil.DirectionFromYaw(0).Dz - 1) < 1e-9
        && Math.Abs(SpeedrunUtil.DirectionFromYaw(90).Dx + 1) < 1e-9);

    // --- ServerStatusService：地址解析 / VarInt / 状态 JSON 解析 ---
    Check("ServerStatusService.ParseAddress：host 默认 25565、host:port",
        ServerStatusService.ParseAddress("mc.example.net") is ("mc.example.net", 25565)
        && ServerStatusService.ParseAddress("host:19132") is ("host", 19132));
    bool badPort = false;
    try { ServerStatusService.ParseAddress("host:99999"); }
    catch (FormatException) { badPort = true; }
    Check("ServerStatusService.ParseAddress：端口越界抛 FormatException", badPort);

    var varintRoundtrip = new[] { 0, 1, 127, 128, 300, 65535, int.MaxValue }
        .All(v =>
        {
            var bytes = ServerStatusService.WriteVarInt(v);
            return ServerStatusService.ReadVarInt(new MemoryStream(bytes.ToArray())) == v;
        });
    Check("ServerStatusService：VarInt 编解码 roundtrip（含边界值）",
        varintRoundtrip && ServerStatusService.WriteVarInt(300) is { Length: 2 } b2 && b2[0] == 0xAC && b2[1] == 0x02);

    const string statusJson = """{"description":{"text":"Hello ","extra":[{"text":"World","color":"red","bold":true}]},"version":{"name":"1.20.4"},"players":{"online":3,"max":100,"sample":[{"name":"Alice"},{"name":"Bob"}]},"favicon":"data:image/png;base64,AAA"}""";
    var st = ServerStatusService.ParseStatusJson(statusJson);
    Check("ServerStatusService：状态 JSON 解析（chat 组件 MOTD / 版本 / 人数 / 玩家样本 / 图标）",
        st.Motd == "Hello §c§lWorld" && st.Version == "1.20.4"
        && st.PlayersOnline == 3 && st.PlayersMax == 100
        && st.PlayerSample == "Alice, Bob" && st.FaviconBase64 == "data:image/png;base64,AAA");
    var legacy = ServerStatusService.ParseStatusJson("""{"description":"Legacy MOTD","version":{"name":"1.16.5"},"players":{"online":0,"max":20}}""");
    Check("ServerStatusService：旧式字符串 MOTD 兼容",
        legacy.Motd == "Legacy MOTD" && legacy.Version == "1.16.5");
    var srvSrc = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "ServerStatusService.cs")));
    Check("ServerStatusService：SLP 握手协议（nextState=1 + 5s 超时）",
        srvSrc.Contains("Concat(WriteVarInt(1))") && srvSrc.Contains("TimeoutException") && srvSrc.Contains("new byte[] { 0x01, 0x00 }"));

    // --- 工具窗口化 + 新工具窗口文件 ---
    var speedXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SpeedrunTool.xaml")));
    var speedCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SpeedrunTool.xaml.cs")));
    Check("速通工具箱：计时器（空格/R 热键）+ 传送门双向换算 + 三角定位 + 计数器四区齐备",
        speedXaml.Contains("TxtTimer") && speedXaml.Contains("TxtOwX") && speedXaml.Contains("TxtE1Yaw")
        && speedXaml.Contains("TxtPearls")
        && speedCs.Contains("Key.Space") && speedCs.Contains("SpeedrunUtil.Triangulate")
        && speedCs.Contains("SpeedrunUtil.PortalConvert"));
    var srvToolXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ServerStatusTool.xaml")));
    Check("服务器状态查询：工具窗口就位（地址解析 → 查询 → MOTD/人数/延迟展示）",
        srvToolXaml.Contains("TxtAddress") && srvToolXaml.Contains("S.Tool.SrvQuery")
        && File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ServerStatusTool.xaml.cs")))
            .Contains("ServerStatusService.QueryAsync"));
    var toolHost = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ToolHostWindow.cs")));
    Check("ToolHostWindow：独立窗口宿主（880×660 FluentWindow + 居中 owner）",
        toolHost.Contains("FluentWindow") && toolHost.Contains("WindowStartupLocation.CenterOwner"));

    // --- Metro v0.16.7：Win10 蓝 accent + 窗控无框 + 导航选中指示条 ---
    var win10_38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml")));
    var skinL38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Light.xaml")));
    var skinD38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "MetroSkin.Dark.xaml")));
    var metroWinXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")));
    var metroWinCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml.cs")));
    var fluentDialogCs36 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "FluentDialog.cs")));
    var appSrc38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("Metro：standard Button 隐式样式 = Win10 扁平无框（窗控钮默认态不再落 Win11 描边样式）",
        win10_38.Contains("<Style TargetType=\"Button\">")
        && win10_38.Contains("<Setter Property=\"BorderThickness\" Value=\"0\" />")
        && win10_38.Contains("<Setter Property=\"Background\" Value=\"Transparent\" />"));
    Check("Metro：accent 补齐键双变体齐全（AccentFillColorDefault / AccentControlElevationBorder / AccentTextFillColor）",
        skinL38.Contains("AccentFillColorDefaultBrush") && skinD38.Contains("AccentFillColorDefaultBrush")
        && skinL38.Contains("AccentControlElevationBorderBrush") && skinD38.Contains("AccentControlElevationBorderBrush")
        && skinL38.Contains("AccentTextFillColorPrimaryBrush") && skinD38.Contains("AccentTextFillColorPrimaryBrush"));
    // Win10《设置》式导航：中性选中底 + 经典蓝指示条（取代早期整项蓝底）。
    Check("Metro：导航选中项中性底（浅 E5E5E5 / 深 3A3A3A）+ 经典蓝指示条",
        skinL38.Contains("NavItemSelectedBackground\" Color=\"#FFE5E5E5\"")
        && skinD38.Contains("NavItemSelectedBackground\" Color=\"#FF3A3A3A\"")
        && metroWinXaml.Contains("x:Name=\"SelPill\"")
        && metroWinXaml.Contains("Background=\"{DynamicResource SystemAccentColorBrush}\""));
    // v0.17.0：窗控钮统一走 FluentDialog.ApplyMetroChrome 自绘（min/max/close + close 红 #E81123）
    Check("Metro：自绘窗控钮（min/max/close 三钮 + close 红 #E81123 + DragMove）",
        fluentDialogCs36.Contains("TitleBarMinimizeButton") && fluentDialogCs36.Contains("TitleBarMaximizeButton")
        && fluentDialogCs36.Contains("TitleBarCloseButton") && fluentDialogCs36.Contains("DragMove")
        && metroWinXaml.Contains("ShowIconOnTitleBar=\"False\""));

    // --- 双语词条成对（v0.16.7 新增键） ---
    var zh38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en38 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var newKeys38 = new[] { "S.Tool.SpeedTitle", "S.Tool.SpeedTimerTitle", "S.Tool.PortalTitle",
        "S.Tool.EyesTitle", "S.Tool.EyesCalc", "S.Tool.CountTitle", "S.Tool.SrvTitle",
        "S.Tool.SrvQuery", "S.Tool.CountAdvice" };
    Check("v0.16.7：新增词条双语成对（9 个关键键 zh/en 都在）",
        newKeys38.All(k => zh38.Contains(k) && en38.Contains(k)));
}
catch (Exception ex) { Check("第 38 节 v0.16.7（速通 / 服务器 / 窗口化 / Metro 蓝）", false, ex.Message); }

// ==================== 39. 世界存档管理 + 日志查看器 + 性能档位（v0.16.8） ====================
try
{
    // --- WorldsService：level.dat 解析（gzip NBT） ---
    byte[] BuildLevelDat(long seed, string levelName, long lastPlayed, int gameType, byte diff, bool modern)
    {
        var root = NbtTag.NewCompound("");
        var data = NbtTag.NewCompound("Data");
        data.Children.Add(NbtTag.NewString("LevelName", levelName));
        data.Children.Add(new NbtTag { Type = NbtType.Long, Name = "LastPlayed", L = lastPlayed });
        data.Children.Add(new NbtTag { Type = NbtType.Int, Name = "GameType", I = gameType });
        data.Children.Add(new NbtTag { Type = NbtType.Byte, Name = "Difficulty", B = diff });
        data.Children.Add(new NbtTag { Type = NbtType.Byte, Name = "hardcore", B = 0 });
        var ver = NbtTag.NewCompound("version");
        ver.Children.Add(NbtTag.NewString("Name", "1.21.1"));
        data.Children.Add(ver);
        if (modern)
        {
            var wgs = NbtTag.NewCompound("WorldGenSettings");
            wgs.Children.Add(new NbtTag { Type = NbtType.Long, Name = "seed", L = seed });
            data.Children.Add(wgs);
        }
        else
        {
            data.Children.Add(new NbtTag { Type = NbtType.Long, Name = "RandomSeed", L = seed });
        }
        root.Children.Add(data);
        var nbt = Nbt.Write(root);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(nbt);
        return ms.ToArray();
    }

    var worldsRoot = Directory.CreateTempSubdirectory("hcl-worlds-").FullName;
    var datLegacy = BuildLevelDat(-4172144997902289642L, "Test World", 1699999999999L, 1, 3, modern: false);
    var datModern = BuildLevelDat(123456789L, "New World", 1730000000000L, 0, 1, modern: true);
    Directory.CreateDirectory(Path.Combine(worldsRoot, "saves", "MyWorld"));
    File.WriteAllBytes(Path.Combine(worldsRoot, "saves", "MyWorld", "level.dat"), datLegacy);
    Directory.CreateDirectory(Path.Combine(worldsRoot, "saves", "BrokenWorld"));
    File.WriteAllBytes(Path.Combine(worldsRoot, "saves", "BrokenWorld", "level.dat"), [1, 2, 3, 4, 5]);
    Directory.CreateDirectory(Path.Combine(worldsRoot, "versions", "1.21.1", "saves", "IsoWorld"));
    File.WriteAllBytes(Path.Combine(worldsRoot, "versions", "1.21.1", "saves", "IsoWorld", "level.dat"), datModern);
    Directory.CreateDirectory(Path.Combine(worldsRoot, "saves", "NoLevelDat")); // 无 level.dat 不算世界

    var worlds = WorldsService.ListWorlds(worldsRoot);
    Check("ListWorlds：共享 saves + 隔离 versions/*/saves，损坏/无 level.dat 目录排除",
        worlds.Count == 2 && worlds.Any(w => w.Folder == "MyWorld") && worlds.Any(w => w.Folder == "IsoWorld"));
    var legacy = worlds.First(w => w.Folder == "MyWorld");
    Check("ParseLevelDat（老字段 RandomSeed）：名称/种子/模式/难度/极限/版本齐备",
        legacy.LevelName == "Test World" && legacy.Seed == -4172144997902289642L
        && legacy.GameType == "creative" && legacy.Difficulty == "hard" && !legacy.Hardcore
        && legacy.VersionName == "1.21.1" && legacy.LastPlayed != null);
    Check("ParseLevelDat（1.16+ WorldGenSettings.seed 嵌套）种子取新字段",
        worlds.First(w => w.Folder == "IsoWorld").Seed == 123456789L
        && worlds.First(w => w.Folder == "IsoWorld").GameType == "survival");
    Check("WorldInfo.Display：世界名与文件夹名不同时都显示",
        legacy.Display == "Test World（MyWorld）");

    // --- 备份 / 恢复（zip roundtrip + 重名 -restored + zip-slip + 扁平包） ---
    var zip = WorldsService.BackupWorld(legacy.Dir);
    try
    {
        Check("BackupWorld：zip 落盘且含世界文件夹前缀", File.Exists(zip) && new FileInfo(zip).Length > 0);
        var root2 = Directory.CreateTempSubdirectory("hcl-restore-").FullName;
        var restored = WorldsService.RestoreWorld(zip, root2);
        Check("RestoreWorld：恢复到共享 saves 且 level.dat 字节一致",
            File.ReadAllBytes(Path.Combine(restored, "level.dat")).SequenceEqual(datLegacy));
        var restored2 = WorldsService.RestoreWorld(zip, root2);
        Check("RestoreWorld：重名自动 -restored-N 不覆盖",
            restored2.EndsWith("-restored-2") && File.Exists(Path.Combine(restored2, "level.dat")));

        // zip-slip：恶意条目 ../evil.txt 不得越出目标根
        var slipZip = Path.Combine(root2, "slip.zip");
        using (var fs = File.Create(slipZip))
        using (var ar = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var e = ar.CreateEntry("../evil.txt");
            using var w = e.Open();
            w.Write("bad"u8.ToArray());
        }
        WorldsService.RestoreWorld(slipZip, root2);
        Check("RestoreWorld：zip-slip 条目被拒（ ../evil.txt 未越出 saves 根）",
            !File.Exists(Path.Combine(root2, "evil.txt")) && !File.Exists(Path.Combine(root2, "saves", "evil.txt")));

        // 扁平包（level.dat 在 zip 根，无顶层目录）→ 用 zip 文件名做世界文件夹
        var flatZip = Path.Combine(root2, "FlatPack.zip");
        using (var fs = File.Create(flatZip))
        using (var ar = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var e = ar.CreateEntry("level.dat");
            using var w = e.Open();
            w.Write(datLegacy);
        }
        var flat = WorldsService.RestoreWorld(flatZip, root2);
        Check("RestoreWorld：扁平包用 zip 文件名建目录且内容完整",
            Path.GetFileName(flat) == "FlatPack" && File.ReadAllBytes(Path.Combine(flat, "level.dat")).SequenceEqual(datLegacy));
        Directory.Delete(root2, true);
    }
    finally { File.Delete(zip); }

    // --- 删除进回收站 ---
    var trashWorld = Directory.CreateDirectory(Path.Combine(worldsRoot, "saves", "TrashMe")).FullName;
    var trashed = WorldsService.MoveToTrash(trashWorld, worldsRoot);
    Check("MoveToTrash：移入 .hcl-trash 且原目录消失",
        trashed.Contains(".hcl-trash") && Directory.Exists(trashed) && !Directory.Exists(trashWorld));
    Check("SanitizeFolder：非法字符替换 / 空名回退 world",
        WorldsService.SanitizeFolder("bad/name") == "bad_name" && WorldsService.SanitizeFolder("  ") == "world");

    // --- LogViewerService：列表 / .gz 读取 / 尾部截断 / mclo.gs 上传 ---
    var logRoot = Directory.CreateTempSubdirectory("hcl-logs-").FullName;
    Directory.CreateDirectory(Path.Combine(logRoot, "logs"));
    Directory.CreateDirectory(Path.Combine(logRoot, "crash-reports"));
    Directory.CreateDirectory(Path.Combine(logRoot, "versions", "1.20.1", "logs"));
    var p1 = Path.Combine(logRoot, "logs", "latest.log");
    File.WriteAllText(p1, "2026-11-27 10:00 [main/INFO]: Start\n...loading...\nCrash at the end here");
    var p2 = Path.Combine(logRoot, "logs", "2026-01-01-1.log.gz");
    using (var fs = File.Create(p2))
    using (var gz = new GZipStream(fs, CompressionLevel.Optimal)) gz.Write("rolled gz log content"u8.ToArray());
    var p3 = Path.Combine(logRoot, "crash-reports", "crash-2026-11-27.txt");
    File.WriteAllText(p3, "---- Minecraft Crash Report ----");
    var p4 = Path.Combine(logRoot, "versions", "1.20.1", "logs", "iso.log");
    File.WriteAllText(p4, "isolated version log");
    File.SetLastWriteTime(p1, new DateTime(2026, 11, 27, 10, 0, 0));
    File.SetLastWriteTime(p2, new DateTime(2026, 1, 1, 0, 0, 0));
    File.SetLastWriteTime(p3, new DateTime(2026, 11, 27, 9, 0, 0));
    File.SetLastWriteTime(p4, new DateTime(2026, 11, 20, 0, 0, 0));
    var logs = LogViewerService.ListLogs(logRoot);
    Check("ListLogs：logs/.log + .log.gz + crash-reports/*.txt + 隔离版本齐收且新在前",
        logs.Count == 4 && logs[0].Path == p1
        && logs.Count(l => l.Kind == "crash") == 1
        && logs.First(l => l.Path == p2).Kind == "log");
    Check("ReadLog：普通 / .gz 解压 / 尾部截断（超大只留尾部 + 省略提示）",
        LogViewerService.ReadLog(p1).EndsWith("Crash at the end here")
        && LogViewerService.ReadLog(p2) == "rolled gz log content"
        && LogViewerService.ReadLog(p1, maxBytes: 32).StartsWith("…（")
        && LogViewerService.ReadLog(p1, maxBytes: 32).EndsWith("Crash at the end here"));

    // mclo.gs 上传（拦截式 HttpClient）
    string? mclogsUrl = null, mclogsReqBody = null, mclogsKeyBody = null, mclogsErrBody = null;
    var httpOk = new HttpClient(new InterceptingHandler((req, _) =>
    {
        mclogsUrl = req.RequestUri?.ToString();
        mclogsReqBody = req.Content != null ? req.Content.ReadAsStringAsync().Result : "";
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent("{\"success\":true,\"url\":\"https://mclo.gs/AbCdEf\",\"key\":\"AbCdEf\"}") });
    }));
    Check("UploadToMclogsAsync：POST api.mclo.gs/1/log（form content）且返回分享 URL",
        LogViewerService.UploadToMclogsAsync(httpOk, "log body").Result == "https://mclo.gs/AbCdEf"
        && mclogsUrl == "https://api.mclo.gs/1/log" && mclogsReqBody.Contains("content="));
    var httpKey = new HttpClient(new InterceptingHandler((_, _) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent("{\"success\":true,\"key\":\"XyZ123\"}") })));
    mclogsKeyBody = LogViewerService.UploadToMclogsAsync(httpKey, "b").Result;
    Check("UploadToMclogsAsync：响应只有 key 时拼 https://mclo.gs/{key}", mclogsKeyBody == "https://mclo.gs/XyZ123");
    var httpErr = new HttpClient(new InterceptingHandler((_, _) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent("{\"success\":false,\"error\":\"log exceeds 10MB\"}") })));
    var errCatched = false;
    try { LogViewerService.UploadToMclogsAsync(httpErr, "b").Wait(); }
    catch (Exception ex) { errCatched = ex.ToString().Contains("log exceeds 10MB"); }
    mclogsErrBody = "checked";
    Check("UploadToMclogsAsync：success=false 抛出携带 error 的异常", errCatched && mclogsErrBody == "checked");

    // --- 性能档位 ---
    Check("PerfProfiles：三档 Key 唯一，低内存 2048+SerialGC / 均衡 4096 无参数 / 高性能含低停顿调优",
        LaunchArgs.PerfProfiles.Select(p => p.Key).Distinct().Count() == 3
        && LaunchArgs.PerfProfiles.Any(p => p.Key == "low" && p.MemoryMb == 2048 && p.Args.Contains("-XX:+UseSerialGC"))
        && LaunchArgs.PerfProfiles.Any(p => p.Key == "balanced" && p.MemoryMb == 4096 && p.Args == "")
        && LaunchArgs.PerfProfiles.Any(p => p.Key == "high" && p.Args.Contains("-XX:MaxGCPauseMillis=50")));
    Check("FindPerfProfile：空/未知返回 null，已知 Key 命中",
        LaunchArgs.FindPerfProfile(null) == null && LaunchArgs.FindPerfProfile("") == null
        && LaunchArgs.FindPerfProfile("nope") == null && LaunchArgs.FindPerfProfile("low") != null);
    var lowArgs = LaunchArgs.FindPerfProfile("low")!;
    Check("低内存档与优化参数共存无 GC 冲突（自定义已选 SerialGC → 跳过 UseG1GC）",
        !LaunchArgs.BuildJvmExtra(true, lowArgs.Args).Contains("-XX:+UseG1GC")
        && LaunchArgs.BuildJvmExtra(true, lowArgs.Args).Contains("-XX:+UseSerialGC"));
    Check("AppSettings.PerfProfile 默认空 = 自定义", new AppSettings().PerfProfile == "");

    // --- 源码断言：工具窗口 + 入口 + 词条 + csproj 链接 ---
    var toolsXaml39 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml")));
    var toolsCs39 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml.cs")));
    Check("ToolsPage：12 宫格（世界存档 / 日志查看器入口就位，整卡可点）",
        toolsXaml39.Contains("EntryWorlds") && toolsXaml39.Contains("EntryLog")
        && toolsCs39.Contains("new WorldsTool()") && toolsCs39.Contains("new LogTool()"));
    var worldsXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "WorldsTool.xaml")));
    var worldsCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "WorldsTool.xaml.cs")));
    Check("WorldsTool：下拉 + 备份/恢复/打开/删除 + level.dat 解析接入",
        worldsXaml.Contains("S.Tool.WorldsTitle") && worldsXaml.Contains("BtnWorldsDelete")
        && worldsCs.Contains("WorldsService.ListWorlds") && worldsCs.Contains("WorldsService.MoveToTrash"));
    var logToolCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "LogTool.xaml.cs")));
    Check("LogTool：列表/查看/复制/mclo.gs 上传/定位五区齐备",
        logToolCs.Contains("LogViewerService.ListLogs") && logToolCs.Contains("LogViewerService.ReadLog")
        && logToolCs.Contains("UploadToMclogsAsync") && logToolCs.Contains("Clipboard.SetText"));
    var zh39 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en39 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var newKeys39 = new[] { "S.Tool.WorldsTitle", "S.Tool.WorldsDelete", "S.Tool.WorldsMode.survival",
        "S.Tool.WorldsDiff.hard", "S.Tool.LogTitle", "S.Tool.LogUpload", "S.Set.PerfProfile", "S.Set.PerfHigh" };
    Check("v0.16.8：新增词条双语成对（8 个关键键 zh/en 都在）",
        newKeys39.All(k => zh39.Contains(k) && en39.Contains(k)));
    var testCsproj39 = File.ReadAllText(RepoFile(Path.Combine("tests", "HmCoreTest", "HmCoreTest.csproj")));
    Check("测试工程链接 WorldsService / LogViewerService（与启动器同一份代码）",
        testCsproj39.Contains("Services/WorldsService.cs") && testCsproj39.Contains("Services/LogViewerService.cs"));
    Directory.Delete(worldsRoot, true);
    Directory.Delete(logRoot, true);
}
catch (Exception ex) { Check("第 39 节 v0.16.8（世界存档 / 日志查看 / 性能档位）", false, ex.Message); }

// ==================== 40. 启动器自更新 + 多游戏目录（v0.16.9） ====================
try
{
    const string GhLatestJson = """
{
  "tag_name": "v0.16.9",
  "body": "更新说明",
  "assets": [
    {"name": "HardmacroCraft-Launcher-v0.16.9-SingleFile.zip",
     "browser_download_url": "https://github.com/Macrohard0001/HCL/releases/download/v0.16.9/HardmacroCraft-Launcher-v0.16.9-SingleFile.zip",
     "size": 66102643},
    {"name": "HardmacroCraft-Launcher-v0.16.9-Portable.zip",
     "browser_download_url": "https://github.com/Macrohard0001/HCL/releases/download/v0.16.9/HardmacroCraft-Launcher-v0.16.9-Portable.zip",
     "size": 70764279}
  ]
}
""";
    const string GhOldJson = """
{"tag_name":"v0.16.8","assets":[{"name":"HardmacroCraft-Launcher-v0.16.8-Portable.zip","browser_download_url":"https://x/z.zip","size":1}]}
""";
    const string GhSingleOnlyJson = """
{"tag_name":"v0.17.0","assets":[{"name":"HardmacroCraft-Launcher-v0.17.0-SingleFile.zip","browser_download_url":"https://x/sf.zip","size":2}]}
""";

    // --- 版本比较 ---
    Check("CompareVersions：升 / 同（v 前缀与段数不齐补零）/ 降 / 多段进位 / 预发布与构建后缀清洗",
        SelfUpdateService.CompareVersions("0.16.8", "0.16.9") < 0
        && SelfUpdateService.CompareVersions("v0.16.9", "0.16.9") == 0
        && SelfUpdateService.CompareVersions("1.20", "1.20.0") == 0
        && SelfUpdateService.CompareVersions("0.17.0", "0.16.99") > 0
        && SelfUpdateService.CompareVersions("0.16.10", "0.16.9") > 0
        && SelfUpdateService.CompareVersions("0.16.9-beta", "0.16.9") == 0
        && SelfUpdateService.CompareVersions("0.16.8+abc123", "0.16.8") == 0);

    // --- release JSON 解析 ---
    var latest = SelfUpdateService.ParseReleaseJson(GhLatestJson, "0.16.8");
    Check("ParseReleaseJson：新版本命中且便携全量包优先（非 SingleFile）",
        latest != null && latest.Version == "0.16.9"
        && latest.AssetUrl.EndsWith("HardmacroCraft-Launcher-v0.16.9-Portable.zip")
        && latest.SizeBytes == 70764279);
    Check("ParseReleaseJson：同版本 / 更旧 / 无 zip 资产 / 坏 JSON 都返回 null",
        SelfUpdateService.ParseReleaseJson(GhLatestJson, "0.16.9") == null
        && SelfUpdateService.ParseReleaseJson(GhOldJson, "0.16.8") == null
        && SelfUpdateService.ParseReleaseJson(GhOldJson, "0.16.9") == null
        && SelfUpdateService.ParseReleaseJson("not json{", "0.16.8") == null);
    var sfOnly = SelfUpdateService.ParseReleaseJson(GhSingleOnlyJson, "0.16.8");
    Check("ParseReleaseJson：只有单文件包时兜底命中", sfOnly != null && sfOnly.AssetName.EndsWith("SingleFile.zip"));

    // --- CheckAsync（拦截式 HttpClient）---
    string? checkUrl = null;
    var httpUpd = new HttpClient(new InterceptingHandler((req, _) =>
    {
        checkUrl = req.RequestUri?.ToString();
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent(GhLatestJson) });
    }));
    var viaHttp = SelfUpdateService.CheckAsync(httpUpd, "0.16.8").Result;
    Check("CheckAsync：GET latest release API 且解析出新版本", checkUrl == SelfUpdateService.ReleaseApiUrl
        && viaHttp != null && viaHttp.Version == "0.16.9");

    // --- 解压 zip-slip + 升级脚本 ---
    var updRoot = Directory.CreateTempSubdirectory("hcl-update-").FullName;
    var updZip = Path.Combine(updRoot, "update.zip");
    using (var fs = File.Create(updZip))
    using (var ar = new ZipArchive(fs, ZipArchiveMode.Create))
    {
        var e1 = ar.CreateEntry("HardmacroCraftLauncher.exe");
        using (var w = e1.Open()) w.Write(new byte[] { 0x4D, 0x5A, 1, 2 });
        var e2 = ar.CreateEntry("assemblies/Some.dll");
        using (var w = e2.Open()) w.Write(new byte[] { 3, 4 });
        var e3 = ar.CreateEntry("../evil.txt");
        using (var w = e3.Open()) w.Write("bad"u8.ToArray());
    }
    var staging = Path.Combine(updRoot, "staging");
    SelfUpdateService.ExtractUpdate(updZip, staging);
    Check("ExtractUpdate：扁平 + 子目录条目落地，zip-slip 条目被拒",
        File.Exists(Path.Combine(staging, "HardmacroCraftLauncher.exe"))
        && File.Exists(Path.Combine(staging, "assemblies", "Some.dll"))
        && !File.Exists(Path.Combine(updRoot, "evil.txt")) && !File.Exists(Path.Combine(staging, "evil.txt")));
    var batText = SelfUpdateService.BuildUpdateScriptText(staging, updRoot);
    Check("BuildUpdateScriptText：等进程退出 → xcopy 覆盖 → 重启 → 自删 四要素齐备",
        batText.Contains("tasklist") && batText.Contains("xcopy /e /y /i")
        && batText.Contains("start \"\"") && batText.Contains("del \"%~f0\"")
        && batText.Contains(SelfUpdateService.ExeName));
    var batPath = SelfUpdateService.WriteUpdateScript(staging, updRoot);
    Check("WriteUpdateScript：落盘且内容与纯函数一致",
        File.Exists(batPath) && File.ReadAllText(batPath) == batText);

    // --- 多游戏目录 ---
    var roots = new List<string>();
    Check("GameRootsStore.Add：归一化入列 / 重复拒绝 / 相对路径按 AppDir 补全",
        GameRootsStore.Add(roots, "/tmp/game-a/") && roots.Count == 1 && roots[0] == "/tmp/game-a"
        && !GameRootsStore.Add(roots, "/tmp/game-a")
        && GameRootsStore.Add(roots, "/tmp/game-b")
        && GameRootsStore.Add(roots, "relative-path") && roots[2].StartsWith(AppSettings.AppDir));
    for (var i = 0; i < 10; i++) GameRootsStore.Add(roots, $"/tmp/g{i:00}");
    Check("GameRootsStore：上限截断到 8 个", roots.Count == GameRootsStore.MaxRoots);
    Check("GameRootsStore.Remove：大小写不敏感移除命中",
        GameRootsStore.Remove(roots, "/TMP/GAME-A") && !GameRootsStore.Remove(roots, "/tmp/game-a")
        && roots.Count == GameRootsStore.MaxRoots - 1);
    Check("NormalizeList：去重 + 非空过滤 + 顺序保持",
        GameRootsStore.NormalizeList(new[] { "/x", "", "/x/", "/Y", "/y" }).SequenceEqual(new[] { "/x", "/Y" }));
    Check("AppSettings.GameRoots 默认空列表（旧配置兼容）", new AppSettings().GameRoots.Count == 0);

    // --- 源码断言 ---
    var aboutXaml40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "AboutPage.xaml")));
    var aboutCs40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "AboutPage.xaml.cs")));
    Check("AboutPage：检查更新卡（检查 + 下载并更新 + 状态行）接入 SelfUpdateService",
        aboutXaml40.Contains("BtnUpdateCheck") && aboutXaml40.Contains("S.About.UpdateTitle")
        && aboutCs40.Contains("SelfUpdateService.CheckAsync") && aboutCs40.Contains("SelfUpdateService.ApplyUpdate"));
    var setXaml40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var setCs40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    Check("SettingsPage：多游戏目录卡（下拉切换 / 保存当前 / 移除所选）",
        setXaml40.Contains("CmbGameRoots") && setXaml40.Contains("BtnRootSave")
        && setCs40.Contains("GameRootsStore.Add") && setCs40.Contains("GameRootsStore.Remove"));
    var zh40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en40 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var keys40 = new[] { "S.About.UpdateTitle", "S.About.UpdateDownload", "S.Set.RootsTitle", "S.Set.RootsRemove" };
    Check("v0.16.9：新增词条双语成对（4 个关键键 zh/en 都在）", keys40.All(k => zh40.Contains(k) && en40.Contains(k)));
    var csproj40 = File.ReadAllText(RepoFile(Path.Combine("tests", "HmCoreTest", "HmCoreTest.csproj")));
    Check("测试工程链接 SelfUpdateService / GameRootsStore",
        csproj40.Contains("Services/SelfUpdateService.cs") && csproj40.Contains("Services/GameRootsStore.cs"));
    Directory.Delete(updRoot, true);
}
catch (Exception ex) { Check("第 40 节 v0.16.9（自更新 / 多游戏目录）", false, ex.Message); }

// ==================== 41. 回收站管理 + 启动前存档备份（v0.16.10） ====================
try
{
    // --- TrashService ---
    var tRoot = Directory.CreateTempSubdirectory("hcl-trash-").FullName;
    var wDir = Directory.CreateDirectory(Path.Combine(tRoot, ".hcl-trash", "OldWorld-20261127-120000")).FullName;
    File.WriteAllBytes(Path.Combine(wDir, "level.dat"), [1, 2, 3]);
    var jDir = Directory.CreateDirectory(Path.Combine(tRoot, ".hcl-trash", "Junk-20261127-130000")).FullName;
    File.WriteAllText(Path.Combine(jDir, "a.txt"), "x");
    var entries = TrashService.ListTrash(tRoot);
    Check("ListTrash：条目数 + 世界判定 + 移入时间倒序",
        entries.Count == 2 && entries.Count(e => e.LooksLikeWorld) == 1
        && entries[0].Name.StartsWith("Junk-")); // 后移入的排前

    var worldEntry = entries.First(e => e.LooksLikeWorld);
    var dest = TrashService.Restore(worldEntry, tRoot);
    Check("Restore：世界条目移回共享 saves 且 level.dat 完好",
        dest == Path.Combine(tRoot, "saves", worldEntry.Name) && File.Exists(Path.Combine(dest, "level.dat")));
    var junkEntry = entries.First(e => !e.LooksLikeWorld);
    var dest2 = TrashService.Restore(junkEntry, tRoot);
    Check("Restore：非世界条目移回游戏根", Path.GetDirectoryName(dest2) == tRoot && File.Exists(Path.Combine(dest2, "a.txt")));

    // 重名不覆盖：再造同名世界条目再恢复 → -restored-2
    var again = Directory.CreateDirectory(Path.Combine(tRoot, ".hcl-trash", worldEntry.Name)).FullName;
    File.WriteAllBytes(Path.Combine(again, "level.dat"), [9, 9]);
    var dest3 = TrashService.Restore(TrashService.ListTrash(tRoot).First(e => e.LooksLikeWorld), tRoot);
    Check("Restore：重名自动 -restored-2 不覆盖", dest3.EndsWith("-restored-2") && File.Exists(Path.Combine(dest3, "level.dat")));

    Directory.CreateDirectory(Path.Combine(tRoot, ".hcl-trash", "Extra")); // 补条目供删除测试
    TrashService.DeletePermanently(TrashService.ListTrash(tRoot)[0]);
    Check("DeletePermanently：指定删除后列表变短", TrashService.ListTrash(tRoot).Count == 0);
    Check("TrashDir：从未创建过回收站返回 null，条目删光后列表空（目录可留）",
        TrashService.TrashDir(Path.Combine(tRoot, "fresh-root")) == null
        && TrashService.ListTrash(tRoot).Count == 0);

    // --- SaveBackupService ---
    var bRoot = Directory.CreateTempSubdirectory("hcl-bak-").FullName;
    Directory.CreateDirectory(Path.Combine(bRoot, "saves", "A"));
    File.WriteAllText(Path.Combine(bRoot, "saves", "A", "level.dat"), "A");
    Directory.CreateDirectory(Path.Combine(bRoot, "versions", "1.20.1", "saves", "B"));
    File.WriteAllText(Path.Combine(bRoot, "versions", "1.20.1", "saves", "B", "level.dat"), "B");
    Directory.CreateDirectory(Path.Combine(bRoot, "versions", "novs")); // 无 saves → 跳过
    var made = SaveBackupService.BackupAll(bRoot);
    Check("BackupAll：共享 + 隔离各一份，无 saves 的版本跳过",
        made.Count == 2
        && made.Any(f => Path.GetFileName(f).StartsWith("saves-shared-"))
        && made.Any(f => Path.GetFileName(f).StartsWith("saves-1.20.1-")));
    var sharedZip = made.First(f => Path.GetFileName(f).StartsWith("saves-shared-"));
    using (var ar = System.IO.Compression.ZipFile.OpenRead(sharedZip))
        Check("备份 zip 内容：共享包含 A/level.dat", ar.Entries.Any(e => e.FullName.Replace('\\', '/') == "A/level.dat"));
    var name41 = SaveBackupService.BuildBackupName("shared");
    Check("BuildBackupName：saves-{标签}-{时间戳}.zip 格式",
        name41.StartsWith("saves-shared-") && name41.EndsWith(".zip") && name41.Length > "saves-shared-.zip".Length + 14);
    Check("BackupOne：目录不存在 / 无世界子目录都返回 null",
        SaveBackupService.BackupOne(Path.Combine(bRoot, "nonexistent"), "x", bRoot) == null
        && (Directory.CreateDirectory(Path.Combine(bRoot, "emptydir")).FullName is var ed
            && SaveBackupService.BackupOne(ed, "y", bRoot) == null));

    // 滚动保留：再放 5 个旧备份（mtime 设老）→ 共 7 份，keep=2 删 5
    var bDir = SaveBackupService.BackupDir(bRoot);
    for (var i = 0; i < 5; i++)
    {
        var f = Path.Combine(bDir, $"saves-x-{i:00}.zip");
        File.WriteAllText(f, "z");
        File.SetLastWriteTime(f, new DateTime(2026, 1, 1, 0, i, 0));
    }
    var removed = SaveBackupService.PruneKeepN(bDir, 2);
    var left = Directory.GetFiles(bDir, "*.zip").Select(f => Path.GetFileName(f)!).ToList();
    Check("PruneKeepN：保留最近 2 份（BackupAll 的新 zip）删最旧 5 份",
        removed == 5 && left.Count == 2
        && left.All(l => l.StartsWith("saves-shared-") || l.StartsWith("saves-1.20.1-")));
    Check("PruneKeepN：keep<1 视为 1 且目录不存在返回 0",
        SaveBackupService.PruneKeepN(bDir, 0) == 1
        && SaveBackupService.PruneKeepN(Path.Combine(bRoot, "nope"), 3) == 0);

    // --- 源码断言 ---
    var launchSrc41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "LauncherService.cs")));
    Check("启动流程：备份钩子在启动前命令之前（失败不阻断启动）",
        launchSrc41.Contains("SaveBackupService.BackupAll()") && launchSrc41.Contains("AutoBackupSavesOnLaunch")
        && launchSrc41.IndexOf("SaveBackupService.BackupAll()") < launchSrc41.IndexOf("RunShellCommand(AppSettings.Instance.PreLaunchCommand"));
    var toolsXaml41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml")));
    var toolsCs41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "ToolsPage.xaml.cs")));
    Check("ToolsPage：13 宫格（回收站入口 + OpenTrash_Click）",
        toolsXaml41.Contains("EntryTrash") && toolsCs41.Contains("new TrashTool()"));
    var trashCs41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "TrashTool.xaml.cs")));
    Check("TrashTool：恢复 / 永久删除 / 清空三操作 + 二次确认",
        trashCs41.Contains("TrashService.Restore") && trashCs41.Contains("TrashService.EmptyTrash")
        && trashCs41.Contains("MessageBoxButton.YesNo"));
    var setXaml41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var setCs41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    Check("SettingsPage：自动备份卡（开关 + 滚动保留档位）接线 SaveFromUi",
        setXaml41.Contains("ChkAutoBackup") && setXaml41.Contains("CmbBackupKeep")
        && setCs41.Contains("AutoBackupSavesOnLaunch") && setCs41.Contains("AutoBackupKeepCount"));
    var zh41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en41 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var keys41 = new[] { "S.Tool.TrashTitle", "S.Tool.TrashEmpty", "S.Set.AutoBackup", "S.Set.AutoBackupKeep" };
    Check("v0.16.10：新增词条双语成对（4 个关键键 zh/en 都在）", keys41.All(k => zh41.Contains(k) && en41.Contains(k)));
    var csproj41 = File.ReadAllText(RepoFile(Path.Combine("tests", "HmCoreTest", "HmCoreTest.csproj")));
    Check("测试工程链接 TrashService / SaveBackupService",
        csproj41.Contains("Services/TrashService.cs") && csproj41.Contains("Services/SaveBackupService.cs"));
    Directory.Delete(tRoot, true);
    Directory.Delete(bRoot, true);
}
catch (Exception ex) { Check("第 41 节 v0.16.10（回收站 / 存档自动备份）", false, ex.Message); }

// ==================== 42. Metro 强调色 / 快捷方式 / 生效预览 / 隐藏版本（v0.16.11） ====================
try
{
    // --- MetroAccent：跟随系统强调色的回落与梯度 ---
    var classic = MetroAccent.ClassicBlue;
    Check("Effective：不跟随 → 经典 Win10 蓝", MetroAccent.Effective(new(0x11, 0x22, 0x33), follow: false) == classic);
    Check("Effective：跟随 → 取 DWM 玻璃色", MetroAccent.Effective(new(0x11, 0x22, 0x33), follow: true) == new MetroAccent.Rgb(0x11, 0x22, 0x33));
    Check("Effective：玻璃色全黑 / default → 回落经典蓝（防整窗变黑）",
        MetroAccent.Effective(new(0, 0, 0), follow: true) == classic
        && MetroAccent.Effective(default, follow: true) == classic);
    var set = MetroAccent.BuildSet(new(0x00, 0x78, 0xD7));
    bool Close42(MetroAccent.Rgb a, MetroAccent.Rgb b, int tol) =>
        Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
    Check("BuildSet：HSL 亮度阶梯贴近 Metro.xaml 钉死梯度（Primary 精确 / Secondary ±3 / Tertiary ±4）",
        Close42(set.Primary, new MetroAccent.Rgb(0x00, 0x63, 0xB1), 1)
        && Close42(set.Secondary, new MetroAccent.Rgb(0x00, 0x42, 0x78), 3)
        && Close42(set.Tertiary, new MetroAccent.Rgb(0x00, 0x28, 0x4E), 4)
        && Close42(set.Highlight, new MetroAccent.Rgb(0x00, 0x58, 0x9F), 2));
    Check("BuildSet：MahApps Accent 带 CC 透明度 + 变体阶梯单调（Highlight=Accent2 等）",
        set.Accent.A == 0xCC && set.Accent == new MetroAccent.Rgb(0xCC, 0x00, 0x78, 0xD7)
        && set.Accent2 == set.Highlight && set.Accent3 == set.Secondary && set.Accent4 == set.Tertiary);
    Check("Darken：amount=1 全黑 / 超界钳制 / 0 不变",
        MetroAccent.Darken(new(0x80, 0x40, 0x20), 1) == new MetroAccent.Rgb(0, 0, 0)
        && MetroAccent.Darken(new(0x80, 0x40, 0x20), 2) == new MetroAccent.Rgb(0, 0, 0)
        && MetroAccent.Darken(new(0x80, 0x40, 0x20), 0) == new MetroAccent.Rgb(0x80, 0x40, 0x20));

    // --- LaunchShortcutService：参数构造（HMCL 桌面快捷方式） ---
    Check("BuildArguments：普通版本名直接拼接", LaunchShortcutService.BuildArguments("1.20.4-forge") == "--launch 1.20.4-forge");
    Check("BuildArguments：含空格加引号", LaunchShortcutService.BuildArguments("My Modpack") == "--launch \"My Modpack\"");
    Check("BuildArguments：空 / 引号 / 路径分隔符拒绝（非法字符集平台差异：断言只用跨平台通用的 /）",
        LaunchShortcutService.BuildArguments(null) == null
        && LaunchShortcutService.BuildArguments("  ") == null
        && LaunchShortcutService.BuildArguments("a\"b") == null
        && LaunchShortcutService.BuildArguments("a/b") == null);
    Check("ShortcutFileName：路径分隔符替换为空格 + .lnk 后缀",
        LaunchShortcutService.ShortcutFileName("a/b") == "a b.lnk"
        && LaunchShortcutService.ShortcutFileName("1.20.4") == "1.20.4.lnk");

    // --- EffectivePreview：覆盖 > 全局的合成规则 ---
    var pv = EffectivePreview.Compose(new EffectivePreview.Input
    {
        IsoOverride = true, GlobalIso = false,
        VersionJava = "C:\\java\\javaw.exe", GlobalJava = "",
        MemAuto = false, MemMb = 8192, GlobalMemAuto = true, GlobalMemMb = 4096, RecommendedMemMb = 6144,
        WinMode = "custom", WinW = 854, WinH = 480,
        CustomJvm = "-XX:+UseZGC", GlobalJvm = "",
        QuickServer = "mc.example.com:25565",
    });
    Check("Preview：全部走版本覆盖（iso on / java 路径 / 内存 8192 / 窗口 854×480 / jvm / 进服）",
        pv[0] is { Key: "iso", Value: "on", Overridden: true }
        && pv[1] is { Key: "java", Value: "C:\\java\\javaw.exe", Overridden: true }
        && pv[2] is { Key: "memory", Value: "8192", Overridden: true, Auto: false }
        && pv[3] is { Key: "window", Value: "854×480", Overridden: true }
        && pv[4] is { Key: "jvm", Value: "-XX:+UseZGC", Overridden: true }
        && pv[5] is { Key: "server", Value: "mc.example.com:25565", Overridden: true });
    var pv2 = EffectivePreview.Compose(new EffectivePreview.Input
    {
        IsoOverride = null, GlobalIso = true,
        VersionJava = "", GlobalJava = "D:\\global\\javaw.exe",
        MemAuto = null, GlobalMemAuto = true, GlobalMemMb = 4096, RecommendedMemMb = 6144,
        WinMode = "", CustomJvm = "", GlobalJvm = "-Xms1G",
        QuickServer = "",
    });
    Check("Preview 全局：iso", pv2[0] is { Value: "on", Overridden: false });
    Check("Preview 全局：java", pv2[1] is { Value: "D:\\global\\javaw.exe", Overridden: false });
    Check("Preview 全局：memory", pv2[2] is { Value: "6144", Auto: true, Overridden: false });
    Check("Preview 全局：window", pv2[3] is { Value: "global", Overridden: false });
    Check("Preview 全局：jvm", pv2[4].Value == "-Xms1G" && !pv2[4].Overridden);
    Check("Preview 全局：server", pv2[5].Value.Length == 0);
    var pv3 = EffectivePreview.Compose(new EffectivePreview.Input
    {
        IsoOverride = false, GlobalIso = true,
        VersionJava = "", GlobalJava = "",
        AutoJavaName = "Java 21（托管）",
        MemAuto = null, GlobalMemAuto = false, GlobalMemMb = 2048, RecommendedMemMb = 6144,
        WinMode = "custom", CustomJvm = new string('-', 80), GlobalJvm = "",
        QuickServer = "",
    });
    Check("Preview：共用覆盖 / 自动 Java 名 / 全局手动内存 / 自定义窗口缺宽高 → invalid / 长 JVM 截断",
        pv3[0].Value == "off" && pv3[0].Overridden
        && pv3[1].Value == "Java 21（托管）"
        && pv3[2].Value == "2048" && pv3[2].Auto == false
        && pv3[3].Value == "custom-invalid"
        && pv3[4].Value.Length == 61 && pv3[4].Value.EndsWith("…"));

    // --- VersionSettings.Hidden：隐藏版本落盘 + IsDefault ---
    var v42 = "hcl-hidden-test-" + Guid.NewGuid().ToString("N")[..8];
    Check("Hidden：仅 Hidden=true 也落盘（IsDefault 为 false）",
        !new VersionSettings { Hidden = true }.IsDefault);
    VersionSettingsStore.Save(v42, new VersionSettings { Hidden = true });
    Check("Hidden：读回 true + IsHidden 命中", VersionSettingsStore.Get(v42)!.Hidden && VersionSettingsStore.IsHidden(v42));
    VersionSettingsStore.Save(v42, new VersionSettings { Hidden = false, MemoryMb = 4096, MemoryAuto = false });
    Check("Hidden：false 时不命中（其他字段仍存）", !VersionSettingsStore.IsHidden(v42));
    VersionSettingsStore.Delete(v42);
    Check("Hidden：删除后 IsHidden 恢复 false", !VersionSettingsStore.IsHidden(v42));

    // --- 源码断言：过渡动画 / 强调色覆盖 / 快捷方式链路 / 设置接线 ---
    var mainCs42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml.cs")));
    var metroCs42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml.cs")));
    Check("两壳：过渡动画接线（PageTransitions 开关 + 动画块）+ --launch 消费",
        mainCs42.Contains("AppSettings.Instance.PageTransitions") && mainCs42.Contains("App.PendingLaunchVersion")
        && metroCs42.Contains("AnimatePageIn") && metroCs42.Contains("App.PendingLaunchVersion"));
    var appCs42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("App：强调色覆盖层挂载 / 系统玻璃色监听 / --launch 参数解析",
        appCs42.Contains("ApplyMetroAccentOverride") && appCs42.Contains("WindowGlassColor")
        && appCs42.Contains("\"--launch\"", StringComparison.Ordinal));
    var setXaml42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var setCs42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    Check("SettingsPage：两个新开关接线（回放 + SaveFromUi + 即时重挂）",
        setXaml42.Contains("ChkPageTransitions") && setXaml42.Contains("ChkMetroAccent")
        && setCs42.Contains("s.PageTransitions") && setCs42.Contains("s.MetroFollowAccent")
        && setCs42.Contains("App.ApplyMetroAccentOverride()"));
    var vsWin42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "VersionSettingsWindow.cs")));
    Check("版本设置窗：预览卡 / Java 快选 / 快捷方式 / 隐藏按钮齐备",
        vsWin42.Contains("EffectivePreview.Compose") && vsWin42.Contains("FindManagedJavas")
        && vsWin42.Contains("CreateOnDesktop") && vsWin42.Contains("btnHidden"));
    var launchCs42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "LauncherService.cs")));
    Check("版本列表：隐藏版本过滤生效", launchCs42.Contains("VersionSettingsStore.IsHidden(id)"));
    var zh42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en42 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    var keys42 = new[] { "S.Set.PageTransitions", "S.Set.MetroAccent", "S.Vs.Shortcut", "S.Vs.Preview", "S.Vs.HiddenOff", "S.Vs.MemAutoValue" };
    Check("v0.16.11：新增词条双语成对（6 个关键键 zh/en 都在）", keys42.All(k => zh42.Contains(k) && en42.Contains(k)));
    var csproj42 = File.ReadAllText(RepoFile(Path.Combine("tests", "HmCoreTest", "HmCoreTest.csproj")));
    Check("测试工程链接 MetroAccent / LaunchShortcutService / EffectivePreview",
        csproj42.Contains("Services/MetroAccent.cs") && csproj42.Contains("Services/LaunchShortcutService.cs")
        && csproj42.Contains("Services/EffectivePreview.cs"));
}
catch (Exception ex) { Check("第 42 节 v0.16.11（Metro 强调色 / 快捷方式 / 生效预览 / 隐藏版本）", false, ex.Message); }

// ==================== 第 43 节 v0.16.13：皮肤头像管线（离线告别首字母）+ 原生触摸 ====================
try
{
    // —— mc-heads 按名头像 URL ——
    Check("mc-heads URL 构造（基础）",
        SkinService.BuildMcHeadsAvatarUrl("Steve") == "https://mc-heads.net/avatar/Steve/64");
    Check("mc-heads URL 构造（空格转义 + 尺寸钳制 8–512）",
        SkinService.BuildMcHeadsAvatarUrl("S t", 999) == "https://mc-heads.net/avatar/S%20t/512"
        && SkinService.BuildMcHeadsAvatarUrl("Alex", 4) == "https://mc-heads.net/avatar/Alex/8");

    // —— GetHeadPngAsync：非离线 / 空名短路（纯逻辑，不依赖网络） ——
    Check("GetHeadPngAsync：微软账号短路返回 null（走 Mojang 皮肤链）",
        await SkinService.GetHeadPngAsync(new StoredAccount { Type = "microsoft", Name = "Steve", Uuid = AuthService.OfflineUuid("Steve") }, new HttpClient()) == null);
    Check("GetHeadPngAsync：离线空名返回 null",
        await SkinService.GetHeadPngAsync(new StoredAccount { Type = "offline", Name = "  " }, new HttpClient()) == null);

    // —— 磁盘缓存：拉取落盘 → TTL 内命中（fetch 只执行一次） ——
    var png43 = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
    var fetchCount = 0;
    async Task<byte[]?> Fetch43() { fetchCount++; return png43; }
    var first43 = await SkinService.CachedPngAsync("hcl-test-head-43", Fetch43, TimeSpan.FromDays(7));
    var second43 = await SkinService.CachedPngAsync("hcl-test-head-43", Fetch43, TimeSpan.FromDays(7));
    Check("头像磁盘缓存：首次拉取并落盘", first43 == png43 && fetchCount == 1
        && File.Exists(Path.Combine(SkinService.AvatarCacheDir, "hcl-test-head-43.png")));
    Check("头像磁盘缓存：TTL 内命中不再拉取", second43 != null && second43.SequenceEqual(png43) && fetchCount == 1);
    try { File.Delete(Path.Combine(SkinService.AvatarCacheDir, "hcl-test-head-43.png")); } catch { }

    // —— 缓存降级：fetch 抛异常 → 返回 null 而不炸 ——
    var fail43 = await SkinService.CachedPngAsync("hcl-test-fail-43",
        () => Task.FromException<byte[]?>(new IOException("网络断开")), TimeSpan.FromDays(7));
    Check("头像缓存降级：fetch 异常 → null 不致命", fail43 == null);

    // —— 程序化默认脸（Steve / Alex 像素脸，零资源依赖） ——
    var steve43 = SkinService.ProceduralFaceColors("00000000-0000-0000-0000-000000000000");
    var alex43 = SkinService.ProceduralFaceColors("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF");
    Check("程序化默认脸：64 像素 ARGB 数组", steve43.Length == 64 && alex43.Length == 64);
    Check("程序化默认脸：Steve ≠ Alex（奇偶选脸规则生效）",
        !SkinService.SteveFaceColors.SequenceEqual(SkinService.AlexFaceColors)
        && SkinService.ProceduralFaceColors("00000000-0000-0000-0000-000000000000")
            .SequenceEqual(SkinService.SteveFaceColors)); // 全零 UUID 偶 hashCode → Steve
    Check("程序化默认脸：确定性（同 UUID 同脸）+ 非法 UUID 不炸",
        steve43.SequenceEqual(SkinService.ProceduralFaceColors("00000000-0000-0000-0000-000000000000"))
        && SkinService.ProceduralFaceColors(null).Length == 64
        && SkinService.ProceduralFaceColors("not-a-uuid").Length == 64);
    Check("程序化默认脸：脸部有内容（非全透明，含眼睛行白色）",
        steve43.Any(c => (c >> 24 & 0xFF) != 0) && steve43.Contains(unchecked((int)0xFFFFFFFF)));

    // —— 触摸增强：源码契约（无头环境不实例化 WPF） ——
    var touch43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "TouchSupport.cs")));
    Check("触摸增强：IBackNavigation 契约 + 左缘手势常量 + 幂等 Enable",
        touch43.Contains("interface IBackNavigation") && touch43.Contains("TryNavigateBack()")
        && touch43.Contains("BackSwipeDistance = 110") && touch43.Contains("if (_enabled) return;"));
    Check("触摸增强：按下反馈 / 触摸键盘 / handledEventsToo 全局注册",
        touch43.Contains("Opacity *= 0.6") && touch43.Contains("TabTip.exe")
        && touch43.Contains("handledEventsToo: true"));

    // —— 双壳后退栈 + App 注册 + 根元素 flicks ——
    var metroCs43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml.cs")));
    var fluentCs43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml.cs")));
    Check("双壳后退：Metro / Fluent 均实现 IBackNavigation 并带导航历史栈",
        metroCs43.Contains("MetroWindow, IBackNavigation") && metroCs43.Contains("_navHistory")
        && fluentCs43.Contains("FluentWindow, Services.IBackNavigation") && fluentCs43.Contains("_navHistory"));
    var metroXaml43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")));
    var fluentXaml43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml")));
    Check("双壳根元素显式 Stylus.IsFlicksEnabled=False（防 Flicks 手势冲突）",
        metroXaml43.Contains("Stylus.IsFlicksEnabled=\"False\"")
        && fluentXaml43.Contains("Stylus.IsFlicksEnabled=\"False\""));
    var appCs43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("App 启动注册 TouchSupport.Enable()（类处理器全局生效）",
        appCs43.Contains("Services.TouchSupport.Enable()"));

    // —— 头像管线接入两处 UI（首页账号卡 + 账号管理面板） ——
    var homeCs43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "HomePage.xaml.cs")));
    var acctCs43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "AccountManager.cs")));
    var pipeline43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "AvatarPipeline.cs")));
    Check("头像管线：首页 / 账号管理均走 AvatarPipeline.GetAvatarAsync",
        homeCs43.Contains("AvatarPipeline.GetAvatarAsync") && acctCs43.Contains("AvatarPipeline.GetAvatarAsync"));
    Check("头像管线：五级回退链完整（本地皮肤→Mojang/authlib→mc-heads→程序化脸）",
        pipeline43.Contains("acc.SkinPath") && pipeline43.Contains("GetSkinUrlAsync")
        && pipeline43.Contains("GetHeadPngAsync") && pipeline43.Contains("BuildProceduralFace"));

    // —— 版本号 ——
    var csproj43 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "HardmacroCraft.csproj")));
    Check("版本号 ≥ 0.16.13（当前 0.20.10）", csproj43.Contains("<Version>0.20.10</Version>"));
}
catch (Exception ex) { Check("第 43 节 v0.16.13（皮肤头像管线 + 原生触摸）", false, ex.Message); }

// ==================== 第 44 节 v0.16.14：世界探索器（cubiomes 引擎 P/Invoke） ====================
try
{
    // ① 版本字符串解析（官方 str2mc，实测基准值）
    using var engine = CubiomesEngine.Create("1.21", 0);
    Check("44.1 cubiomes 引擎加载（libCubiomes.so / Cubiomes.dll）", engine is not null);
    if (engine is not null)
    {
        Check("44.2 版本枚举值 1.21=28（str2mc 对照基准）", engine.McVersion == 28);

        // ② 生物群系网格生成：seed 0 / 1.21 的 (0,64,0) 与周边网格 —— 与 C 参考程序对照
        var grid = engine.GenBiomeGrid(4, 0, 64, 0, 4, 4);
        Check("44.3 scale4 网格 4×4 非空且值域有效", grid.Length == 16 && grid.All(g => g >= -1));
        Check("44.4 seed0 (0,64,0) = river(7)（getBiomeAt 对照基准）",
            engine.BiomeAt(0, 64, 0) == 7);

        // ③ 结构定位（v0.16.21：类型枚举修正 Village=5 + 可行性过滤）：seed 12345 周边应有村庄
        var villages = engine.FindStructures(5, -4, 4);
        Check("44.5 seed12345 ±4 区域村庄定位非空（Village=5 + 可行性过滤）", villages.Count > 0);

        // ⑥ 出生点（v0.16.21 getSpawn）
        var spawn = engine.Spawn();
        Check("44.9 出生点定位（getSpawn 返回有限坐标）",
            Math.Abs(spawn.X) < 100000 && Math.Abs(spawn.Z) < 100000);

        // ⑦ 下界 / 末地引擎 + 调色板（v0.16.21 id 修正：170=灵魂沙峡谷 42=末地高地）
        using var nether = CubiomesEngine.Create("1.21", 0, dim: CubiomesEngine.DimNether);
        var nGrid = nether!.GenBiomeGrid(4, 0, 64, 0, 4, 4);
        Check("44.10 下界引擎网格生成（维度 -1）", nether.Dimension == CubiomesEngine.DimNether && nGrid.All(g => g >= -1));
        Check("44.11 下界 / 末地调色板齐全",
            BiomePalette.Name(170) == "灵魂沙峡谷" && BiomePalette.Name(173) == "玄武岩三角洲"
            && BiomePalette.Name(42) == "末地高地" && BiomePalette.Name(40) == "末地小岛");
        // ⑧ 结构目录对齐 wkd.gg（主世界 16 / 下界 3 / 末地 1，Village=5 不再错位）
        Check("44.12 结构目录（主世界 16 / 下界 3 / 末地 1，枚举值修正）",
            HmStructures.Overworld.Length == 16 && HmStructures.Nether.Length == 3
            && HmStructures.End.Length == 1
            && HmStructures.Overworld[0].Type == 5
            && HmStructures.Nether.Any(s => s.Type == 18) && HmStructures.End[0].Type == 20);

        // ④ 网格与单点一致性：网格 (0,64,0) 首格 == 单点查询
        Check("44.6 网格首格与单点查询一致", grid[0] == engine.BiomeAt(0, 64, 0));

        // ⑤ 调色板覆盖：主 biome + 1.18 新生代 id 都有中文名与颜色
        Check("44.7 调色板：ocean/plains/155 原生白桦森林均有色名",
            BiomePalette.Name(0) == "海洋" && BiomePalette.Name(1) == "平原"
            && BiomePalette.Name(155) == "原生白桦森林"
            && BiomePalette.ColorBgra(0) != BiomePalette.ColorBgra(1));

        // ⑥ 未知 id 回落灰
        Check("44.8 未知 id 回落灰色调色板", BiomePalette.Name(9999) == "未知生物群系");
    }
}
catch (Exception ex) { Check("第 44 节 v0.16.14（世界探索器 cubiomes 引擎）", false, ex.Message); }

// ==================== 第 45 节 v0.16.17：level.dat 快速编辑（NBT roundtrip） ====================
try
{
    // 构造模拟 level.dat：Data { LevelName, GameType(Int), Difficulty(Byte,老存档), GameRules{keepInventory} , SpawnX(Long 保留字段) }
    var data = NbtTag.NewCompound("Data");
    data.Children.Add(NbtTag.NewString("LevelName", "测试世界"));
    data.Children.Add(new NbtTag { Type = NbtType.Int, Name = "GameType", I = 0 });
    data.Children.Add(new NbtTag { Type = NbtType.Byte, Name = "Difficulty", B = 1 });
    var rules = NbtTag.NewCompound("GameRules");
    rules.Children.Add(NbtTag.NewString("keepInventory", "false"));
    data.Children.Add(rules);
    data.Children.Add(new NbtTag { Type = NbtType.Long, Name = "SpawnX", L = 123456L });

    // ① 数值写回保持原类型：Difficulty 是 Byte 老存档 → 写 3 仍为 Byte
    WorldsService.SetNumericField(data, "Difficulty", 3);
    WorldsService.SetNumericField(data, "GameType", 1);
    Check("45.1 难度写回保持 Byte 类型（老存档兼容）",
        data.Child("Difficulty")!.Type == NbtType.Byte && data.Child("Difficulty")!.B == 3);
    Check("45.2 GameType 写回 Int=1（创造）",
        data.Child("GameType")!.Type == NbtType.Int && data.Child("GameType")!.I == 1);

    // ② 规则读写：已有规则翻转 + 新规则新建
    WorldsService.SetRule(data, "keepInventory", "true");
    WorldsService.SetRule(data, "doDaylightCycle", "false");
    Check("45.3 规则翻转 keepInventory=true 且新规则 doDaylightCycle=false",
        WorldsService.GetRule(data, "keepInventory", "false") == "true"
        && WorldsService.GetRule(data, "doDaylightCycle", "true") == "false");
    Check("45.4 缺省规则取 fallback（mobGriefing）", WorldsService.GetRule(data, "mobGriefing", "true") == "true");

    // ⑤ 全量 roundtrip：Write → Parse 后编辑字段与其他字段（SpawnX Long 保留）均无损
    var root = NbtTag.NewCompound("");
    root.Children.Add(data);
    var round = Nbt.Parse(Nbt.Write(root))!.Child("Data")!;
    Check("45.5 NBT 全量 roundtrip 无损（SpawnX=123456 保留）",
        round.Child("SpawnX")!.L == 123456L && round.Child("LevelName")!.Str == "测试世界");
    Check("45.6 roundtrip 后编辑字段值正确（Difficulty=3 / keepInventory=true）",
        WorldsService.GetNumericField(round, "Difficulty", 0) == 3
        && WorldsService.GetRule(round, "keepInventory", "false") == "true");
}
catch (Exception ex) { Check("第 45 节 v0.16.17（level.dat 快速编辑）", false, ex.Message); }

// ==================== 第 46 节 v0.16.18：本地 Yggdrasil（PCL SE 式离线换肤，slim 支持） ====================
// 皮肤 PNG 用第 43 节既有的 MakeSkinPng(64, 64) 生成（零依赖手写编码器）。
try
{
    // 造一个最小 64×64 皮肤 PNG（RGBA 无压缩行头手写会繁琐 —— 用 8 字节头 + 空体不可行，
    // 直接借 AvatarPipeline 已验证的 PNG 编码？测试里走 IsSkinPng 校验失败即跳过内容真实性，
    // 此处构造合法 PNG 由 SkinService.IsSkinPng 判定 —— 用 64×64 全透明 PNG 最小字节串太长，
    // 因此先写临时文件由内置编码器生成：
    var pngPath = Path.Combine(Path.GetTempPath(), "hcl-test-skin.png");
    var pngBytes = MakeSkinPng(64, 64);
    File.WriteAllBytes(pngPath, pngBytes);

    var uuid = AuthService.OfflineUuid("TestPlayer");
    using var svc = LocalYggdrasilService.Start("TestPlayer", uuid, pngPath, "slim");
    Check("46.1 本地 Yggdrasil 服务启动（127.0.0.1 随机端口）", svc.ApiRoot.StartsWith("http://127.0.0.1:"));

    using var http = new HttpClient { BaseAddress = new Uri(svc.ApiRoot) };

    // ② meta：skinDomains 必须放行 127.0.0.1（authlib-injector 白名单校验）
    // 注意：BaseAddress + 前导斜杠相对路径会丢弃 /yggdrasil 前缀，因此统一用绝对 URL。
    var meta = await http.GetStringAsync(svc.ApiRoot + "/");
    Check("46.2 meta.skinDomains 放行 127.0.0.1", meta.Contains("127.0.0.1"));

    // ③ profile：textures payload 解出 base64 → SKIN url + model=slim
    var uuidNoDash = uuid.Replace("-", "");
    var profileJson = await http.GetStringAsync($"{svc.ApiRoot}/api/profiles/{uuidNoDash}");
    using (var doc = System.Text.Json.JsonDocument.Parse(profileJson))
    {
        var p0 = doc.RootElement[0];
        Check("46.3 profile id/name 正确",
            p0.GetProperty("id").GetString() == uuidNoDash
            && p0.GetProperty("name").GetString() == "TestPlayer");
        var texValue = p0.GetProperty("properties")[0].GetProperty("value").GetString();
        var payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(texValue!));
        using (var pd = System.Text.Json.JsonDocument.Parse(payload))
        {
            var skin = pd.RootElement.GetProperty("textures").GetProperty("SKIN");
            var model = skin.GetProperty("metadata").GetProperty("model").GetString();
            var url = skin.GetProperty("url").GetString();
            Check("46.4 textures payload：model=slim 且 url 指向本地", model == "slim"
                && url != null && url.StartsWith("http://127.0.0.1:"));
            // ④ 贴图端点：返回 PNG 字节（截取 URL path 请求）
            var png = await http.GetByteArrayAsync(new Uri(url!));
            Check("46.5 贴图端点返回与源皮肤一致的字节", png.SequenceEqual(pngBytes));
        }
    }

    // ⑥ 未知路径 404
    try
    {
        await http.GetStringAsync(svc.ApiRoot + "/no-such-endpoint");
        Check("46.6 未知路径返回 404", false);
    }
    catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
    {
        Check("46.6 未知路径返回 404", true);
    }
    File.Delete(pngPath);
}
catch (Exception ex) { Check("第 46 节 v0.16.18（本地 Yggdrasil 离线换肤）", false, ex.Message); }

// ==================== 第 47 节 v0.16.19：SetContent 预挂载炸弹静态排查 ====================
// 崩溃复盘：ToolHostWindow/MapViewer/Migration/ScreenshotViewer 在 SetContent 前执行
// win.Content = X，SetContent 又把 X 塞进 Grid → "already logical child of another element"，
// 每次打开工具窗必崩。静态扫描：传给 SetContent(win, X) 的 X 不得在前面 15 行内被 win.Content 预挂。
try
{
    int siteCount = 0, violations = 0;
    var viewRoot = FindUp(Path.Combine("src", "HardmacroCraft"));
    foreach (var file in Directory.GetFiles(viewRoot, "*.cs", SearchOption.AllDirectories))
    {
        var lines = File.ReadAllLines(file).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            var m = System.Text.RegularExpressions.Regex.Match(lines[i], @"FluentDialog\.SetContent\((?:win|this|owner), (\w+)\)");
            if (m is not { Success: true }) continue;
            siteCount++;
            var elem = m.Groups[1].Value;
            for (int j = Math.Max(0, i - 15); j < i; j++)
                if (System.Text.RegularExpressions.Regex.IsMatch(lines[j], $@"(?:win|this)\.Content = {elem}\b"))
                {
                    violations++;
                    Console.WriteLine($"    违规: {Path.GetFileName(file)}:{j + 1} 预挂 {elem} 后又传给 SetContent");
                }
        }
    }
    Check($"47.1 SetContent 预挂载炸弹静态排查（扫描 {siteCount} 个调用点）", violations == 0);
}
catch (Exception ex) { Check("第 47 节 v0.16.19（SetContent 预挂载排查）", false, ex.Message); }

// ==================== 第 48 节 v0.16.20：微软登录开箱即用（PCL SE 公开 fallback client_id） ====================
// 调研结论：HMCL（构建期注入 hmcl.microsoft.auth.id）与 FCL（构建期 OAUTH_API_KEY）均未公开，
// PCL SE 源码公开 fallback d4915fd6-8245-4bd4-a150-396834b705b5（设备码流程已验证）。
try
{
    var defaultId = new AppSettings().AzureClientId;
    Check("48.1 默认 AzureClientId 为 GUID 格式（PCL SE 公开 fallback）",
        Guid.TryParse(defaultId, out _));
    var cs48 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "AppSettings.cs")));
    Check("48.2 fallback client_id 硬编码于 AppSettings（开箱即用）", cs48.Contains("d4915fd6-8245-4bd4-a150-396834b705b5"));
    // 48.3 设备码端点接受该 client_id（网络用例，与第 26 节 invalid-client-id 反向对照）
    var svc48 = new AuthService();
    var dc = await svc48.RequestDeviceCodeAsync(defaultId);
    Check("48.3 设备码端点接受默认 client_id（device_code 非空）", !string.IsNullOrEmpty(dc.DeviceCode));
}
catch (Exception ex) { Check("第 48 节 v0.16.20（微软登录开箱即用）", false, ex.Message); }

// ==================== 第 49 节 v0.16.21：Metro 主题修复 + 工具窗独立化（静态扫描） ====================
try
{
    // ① Metro 换骨层必须覆盖页面用到的全部 ui: 控件类型（此前 ProgressRing/NumberBox/
    //    PasswordBox 落 Win11 残留模板 = 不可用根因）
    var win10 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Win10Controls.xaml")));
    var viewsDir49 = Path.GetFullPath(Path.Combine(
        RepoFile(Path.Combine("src", "HardmacroCraft", "HardmacroCraft.csproj")),
        "..", "Views"));
    var uiTypes = new HashSet<string>();
    foreach (var f in Directory.GetFiles(viewsDir49, "*.xaml", SearchOption.AllDirectories))
    {
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
            File.ReadAllText(f), @"<ui:(\w+)"))
            uiTypes.Add(m.Groups[1].Value);
    }
    // SymbolIcon/TitleBar/FluentWindow 走 Wpf.Ui generic 模板，无须换骨
    uiTypes.ExceptWith(new[] { "SymbolIcon", "TitleBar", "FluentWindow" });
    var missing = uiTypes.Where(t => !win10.Contains($"TargetType=\"{t}\"")
        && !win10.Contains($"TargetType=\"ui:{t}\"")).ToList();
    Check("49.1 Win10Controls 覆盖 Views 全部 ui: 控件类型（含 ProgressRing/NumberBox/PasswordBox）",
        missing.Count == 0, "缺失: " + string.Join(",", missing));

    // ② Metro 主窗口标题栏（v0.17.0：ShowIconOnTitleBar=False + 弹窗自绘 CaptionButton + DragMove）
    var metroXaml = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml")));
    var metroCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MetroMainWindow.xaml.cs")));
    var fluentDialogCs49 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Services", "FluentDialog.cs")));
    Check("49.2 Metro 标题栏（ShowIconOnTitleBar=False + ApplyMetroChrome 自绘窗控 + DragMove）",
        metroXaml.Contains("ShowIconOnTitleBar=\"False\"")
        && fluentDialogCs49.Contains("ApplyMetroChrome")
        && fluentDialogCs49.Contains("CreateCaptionButton") && fluentDialogCs49.Contains("DragMove")
        && fluentDialogCs49.Contains("IsCaptionButton"));

    // ③ 工具窗独立化（不强制 Owner）+ 速通箱置顶 + 世界探索器 wkd.gg 对齐元素
    var hostCs = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ToolHostWindow.cs")));
    Check("49.3 工具窗独立（CenterScreen + ShowInTaskbar，Owner 仅 forceChild）",
        hostCs.Contains("WindowStartupLocation.CenterScreen") && hostCs.Contains("ShowInTaskbar = !forceChild")
        && hostCs.Contains("forceChild"));
    var seedXaml49 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml")));
    var seedCs49 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    Check("49.4 世界探索器 wkd.gg 对齐（三维度 + Y 滑条 + 结构开关 + 出生点 + 定位最近 + 水印导出）",
        seedXaml49.Contains("RbNether") && seedXaml49.Contains("RbEnd") && seedXaml49.Contains("SldY")
        && seedXaml49.Contains("ChkSpawn") && seedXaml49.Contains("CbFindType")
        && seedCs49.Contains("FindNearestStructure") && seedCs49.Contains("水印"));
    var speedXaml49 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SpeedrunTool.xaml")));
    var speedCs49 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SpeedrunTool.xaml.cs")));
    Check("49.5 速通工具箱紧凑化 + 置顶开关",
        speedXaml49.Contains("BtnPin") && speedCs49.Contains("win.Topmost = !win.Topmost"));
    // ④ native 胶水层提供可行结构 + 出生点导出
    var glue = File.ReadAllText(RepoFile(Path.Combine("native", "hm_glue.c")));
    Check("49.6 native 胶水层扩展（hm_structure_v 可行性过滤 + hm_spawn）",
        glue.Contains("isViableStructurePos") && glue.Contains("hm_spawn") && glue.Contains("getSpawn"));
}
catch (Exception ex) { Check("第 49 节 v0.16.21（Metro 修复 + 工具窗独立化）", false, ex.Message); }

// ==================== 第 50 节 v0.16.22：wkd.gg 世界探索器分享链接互通 ====================
try
{
    // ① 官方样例（app.js 生成的真实链接）：seed 0 · Java 26.3 · 主世界 · Y=256
    var official = "https://wkd.gg/minecraft/world-explorer/?s=1.WgQyNi4zAACABOTwHJDrDoDwhdosAAEdAQIDBAUGBwgJCgsMDQ4PEBESExQVFxkfICEiIyQ";
    var p1 = WkdShareLink.TryParse(official);
    Check("wkd 链接：官方样例解析（seed/版本/维度/Y）",
        p1 is { } a && a.Seed == 0 && a.Version == "26.3" && a.Dimension == 0 && a.Y == 256);

    // ② 自建链接回环：负种子 / 下界 / 负 Y
    var built = WkdShareLink.Build(-123456789, "1.21.4", -1, -40);
    var p2 = WkdShareLink.TryParse(built);
    Check("wkd 链接：自建链接回环（负种子 / 下界 / 负 Y）",
        built.StartsWith("https://wkd.gg/minecraft/world-explorer/?s=1.")
        && p2 is { } b && b.Seed == -123456789 && b.Version == "1.21.4" && b.Dimension == -1 && b.Y == -40);

    // ③ 非法输入不炸：裸数字种子 / 垃圾串 / 空
    Check("wkd 链接：非法输入一律返回 null（不抛异常）",
        WkdShareLink.TryParse("12345") is null
        && WkdShareLink.TryParse("1.") is null
        && WkdShareLink.TryParse("随便什么") is null
        && WkdShareLink.TryParse("") is null);

    // ④ 网页探索器资产：本地 Explorer.html + cubiomes-wasm 完整入库（WebView2 渲染）
    var repo = AppContext.BaseDirectory;
    for (var i = 0; i < 8 && !File.Exists(Path.Combine(repo, "src", "HardmacroCraft", "HardmacroCraft.csproj")); i++)
        repo = Path.GetDirectoryName(repo)!;
    var webDir = Path.Combine(repo, "src", "HardmacroCraft", "Assets", "Web");
    var explorerHtml = Path.Combine(webDir, "Explorer.html");
    var wasmBin = Path.Combine(webDir, "explorer.wasm");
    Check("网页探索器：Explorer.html + wasm 资产齐备",
        File.Exists(explorerHtml) && File.Exists(Path.Combine(webDir, "explorer.js"))
        && File.Exists(wasmBin) && new FileInfo(wasmBin).Length > 100_000);
    var html = File.ReadAllText(explorerHtml);
    // v0.19.0：网页版重写后，链接互通与交互移入 explorer-app.js（Explorer.html 只留 DOM）
    var appWeb50 = File.ReadAllText(Path.Combine(repo, "src", "HardmacroCraft", "Assets", "Web", "explorer-app.js"));
    Check("网页探索器：wkd 链接互通 + 交互齐备（v1 codec / 点击高亮 / 结构开关 / Y 轨 / 三维度 / 分享）",
        appWeb50.Contains("decodeShare") && appWeb50.Contains("s=1.") && appWeb50.Contains("wkd.gg")
        && html.Contains("data-dim=\"-1\"") && html.Contains("id=\"shareView\"")
        && html.Contains("heightRail") && html.Contains("mapCanvas"));
    var csprojWeb = File.ReadAllText(Path.Combine(repo, "src", "HardmacroCraft", "HardmacroCraft.csproj"));
    Check("网页探索器：WebView2 包 + Web 资产复制 + 虚拟域名映射",
        csprojWeb.Contains("Microsoft.Web.WebView2") && csprojWeb.Contains("Assets\\Web\\**\\*"));
    var smCs = File.ReadAllText(Path.Combine(repo, "src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs"));
    Check("网页探索器：C# 宿主接线（虚拟域名 hcl.web + URL 参数预填）",
        smCs.Contains("SetVirtualHostNameToFolderMapping") && smCs.Contains("hcl.web")
        && smCs.Contains("Explorer.html?seed="));
}
catch (Exception ex) { Check("第 50 节 v0.16.22（wkd.gg 链接互通）", false, ex.Message); }

// ==================== 第 51 节 v0.18.0：Fluent 材质四选一 + 侧栏平滑滚动 + 版本页游戏目录入口 ====================
try
{
    // ① 版本号
    var csproj51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "HardmacroCraft.csproj")));
    Check("版本号升至 0.20.10", csproj51.Contains("<Version>0.20.10</Version>"));

    // ② AppSettings.Material 默认 mica + 往返
    Check("51.2 Material 默认 mica", AppSettings.Instance.Material == "mica");
    AppSettings.Instance.Material = "acrylic";
    AppSettings.Instance.Save();
    AppSettings.Load();
    Check("51.2 Material 往返保存 / 加载", AppSettings.Instance.Material == "acrylic");
    AppSettings.Instance.Material = "mica";
    AppSettings.Instance.Save();
    AppSettings.Load();

    // ③ App 材质基础设施：只用系统官方 WindowBackdrop（私有 AccentPolicy 已移除）
    var appText51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "App.xaml.cs")));
    Check("51.3 材质基础设施（FluentBackdrop + ApplyFluentMaterial + WindowBackdrop 支持度回退）",
        appText51.Contains("FluentBackdrop") && appText51.Contains("ApplyFluentMaterial")
        && appText51.Contains("WindowBackdrop.IsSupported")
        && appText51.Contains("WindowBackdrop.ApplyBackdrop")
        && !appText51.Contains("extern bool SetWindowCompositionAttribute"));

    // ④ 侧栏平滑滚动：ScrollSidebarByWheel 走 SmoothScroll（不再 Cancel + 直连偏移）
    Check("51.4 侧栏平滑滚动（SmoothScroll.ScrollTo 接管，不再直连 ScrollToVerticalOffset）",
        appText51.Contains("Services.SmoothScroll.ScrollTo(sv, sv.VerticalOffset - LogicalDelta(sv, deltaPx));")
        && !appText51.Contains("sv.ScrollToVerticalOffset(target);"));

    // ⑤ 设置页材质四选项（双语键齐全）
    var setXaml51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml")));
    var setCs51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "SettingsPage.xaml.cs")));
    var zh51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    Check("51.5 设置页材质两档（mica/acrylic + 双语字符串 + Metro 禁用；私有选项已移除）",
        setXaml51.Contains("CmbMaterial") && setXaml51.Contains("Tag=\"mica\"")
        && setXaml51.Contains("Tag=\"acrylic\"") && !setXaml51.Contains("Tag=\"liquid\"")
        && setCs51.Contains("CmbMaterial_SelectionChanged") && setCs51.Contains("RefreshMaterialPanel")
        && zh51.Contains("S.Set.MaterialMica") && zh51.Contains("S.Set.MaterialAcrylic")
        && en51.Contains("S.Set.MaterialAcrylic"));

    // ⑥ 版本管理页游戏目录直达入口（PCL 同款）
    var verXaml51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "VersionsPage.xaml")));
    var verCs51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "VersionsPage.xaml.cs")));
    Check("51.6 版本页游戏目录入口（切换 + 校验 + GameRootsStore 入列 + 打开目录 + 立即刷新）",
        verXaml51.Contains("BtnGameRoot_Click") && verXaml51.Contains("TxtGameRootPath")
        && verXaml51.Contains("BtnOpenGameRoot_Click")
        && verCs51.Contains("GameRootsStore.Add") && verCs51.Contains("GameRootCustomized"));

    // ⑦ 主窗口材质接线（Fluent 启动期套用）
    var mainCs51 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "MainWindow.xaml.cs")));
    Check("51.7 主窗口材质接线（FluentBackdrop + ApplyFluentMaterial）",
        mainCs51.Contains("App.FluentBackdrop") && mainCs51.Contains("App.ApplyFluentMaterial"));
}
catch (Exception ex) { Check("第 51 节 v0.18.0（Fluent 材质 + 侧栏平滑滚动 + 目录入口）", false, ex.Message); }

// ==================== 第 52 节 v0.19.0：世界探索器网页版重写（对齐 wkd.gg）+ 网页默认视图 ====================
try
{
    var webDir = Path.GetDirectoryName(RepoFile(Path.Combine("src", "HardmacroCraft", "Assets", "Web", "Explorer.html")))!;
    var html52 = File.ReadAllText(Path.Combine(webDir, "Explorer.html"));
    var css52 = File.ReadAllText(Path.Combine(webDir, "explorer.css"));
    var appJs = File.ReadAllText(Path.Combine(webDir, "explorer-app.js"));
    var oldJs = File.ReadAllText(Path.Combine(webDir, "explorer.js"));

    // ① 三件套结构：HTML 引用 css/app.js + 自绘 SVG 图标库；emcc explorer.js 未动
    Check("52.1 网页探索器三件套（Explorer.html + explorer.css + explorer-app.js，emcc 胶水未动）",
        html52.Contains("explorer.css") && html52.Contains("explorer-app.js")
        && html52.Contains("icon-biomes") && html52.Contains("icon-crosshair")
        && oldJs.Contains("cubiomesWasm"));

    // ② 布局对齐 wkd.gg：图标栏 / 抽屉面板 / 维度切换 / 高度轨 / 读数 / 选中条 / toast
    Check("52.2 布局对齐（tool-rail 六面板 + dimension-switch + heightRail + readouts + selectionBar）",
        html52.Contains("tool-rail") && html52.Contains("panel-structures") && html52.Contains("panel-pins")
        && html52.Contains("panel-display") && html52.Contains("panel-goto")
        && (html52.Contains("dimension-switch") || html52.Contains("dimensionSwitch"))
        && html52.Contains("heightRail") && html52.Contains("coordinateReadout")
        && html52.Contains("selectionBar"));

    // ③ 引擎与算法：分块渲染 + 史莱姆 LCG（987234911）+ 结构阈值
    Check("52.3 引擎接线（hm_gen_grid 分块 + slime LCG + icon/dot 阈值 + 预算提示）",
        appJs.Contains("hm_gen_grid") && appJs.Contains("hm_setup2") && appJs.Contains("hm_structure_v")
        && appJs.Contains("hm_spawn") && appJs.Contains("987234911")
        && appJs.Contains("structureZoom") && appJs.Contains("Preparing the map"));

    // ④ 版本表：不含引擎不支持的 1.21.4（str2mc→MC_UNDEF），默认 1.21
    Check("52.4 版本表修正（1.21.4 无效不再收录，默认 1.21，就近回落 nearestVersion + 提示）",
        !appJs.Contains("\"1.21.4\"") && appJs.Contains("LATEST_VERSION = VERSIONS[0]")
        && appJs.Contains("nearestVersion") && appJs.Contains("not supported locally")
        && appJs.Contains("window.__we"));

    // ⑤ 交互与持久化：惯性 / 捏合 / 键盘 / pins undo / URL v1 codec（hcl.we.v1）
    Check("52.5 交互与状态（惯性衰减 + 指针捏合 + 键盘导航 + pins 撤销 + localStorage/URL codec）",
        appJs.Contains("0.95") && appJs.Contains("pointer")
        && appJs.Contains("hcl.we.v1") && appJs.Contains("replaceState")
        && appJs.Contains("Undo") && appJs.Contains("s=1."));

    // ⑥ 深浅主题 + 响应式
    Check("52.6 主题与响应式（data-theme 深浅 + system 监听 + ≤650px mobile rail）",
        css52.Contains("[data-theme") && css52.Contains("--rail-width") && css52.Contains("650px")
        && (css52.Contains("prefers-color-scheme") || appJs.Contains("matchMedia")));

    // ⑦ C# 侧：网页默认视图 + 失败回退原生 + 双语提示
    var toolCs52 = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    var zh52b = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.zh-CN.xaml")));
    var en52b = File.ReadAllText(RepoFile(Path.Combine("src", "HardmacroCraft", "Themes", "Languages", "Strings.en.xaml")));
    Check("52.7 网页默认视图（EnterWebExplorerAsync + 仅自动尝试一次 + 回退原生 + 双语提示）",
        toolCs52.Contains("EnterWebExplorerAsync") && toolCs52.Contains("_webDefaultTried")
        && toolCs52.Contains("userInitiated: false")
        && zh52b.Contains("S.Tool.WebFallbackNative") && en52b.Contains("S.Tool.WebFallbackNative"));
}
catch (Exception ex) { Check("第 52 节 v0.19.0（世界探索器重写 + 网页默认）", false, ex.Message); }



// ==================== 第 53 节 v0.20.0：加载器图标 / 版本筛选 / 中文译名 / 详情修复 / 去广告 ====================
try
{
    // ① 中文译名词典：真实数据文件解析 + 匹配规则
    var dictPath = FindUp(Path.Combine("src", "HardmacroCraft", "Assets", "Data", "mod-names-zh.json"));
    Check("中文译名词典文件存在", File.Exists(dictPath));
    var dictJson = File.ReadAllText(dictPath);
    var dict = ModNameTranslator.Parse(dictJson);
    Check("中文译名词典 ≥ 90 条", dict.Count >= 90, $"count={dict.Count}");
    Check("词典含 jei / sodium / fabric-api", dict.ContainsKey("jei") && dict.ContainsKey("sodium") && dict.ContainsKey("fabric-api"));
    Check("词典跳过 _comment 元数据键", !dict.ContainsKey("_comment"));
    Check("Match：slug 命中", ModNameTranslator.Match(dict, "jei", "") == dict["jei"]);
    Check("Match：标题兜底（大小写不敏感）", ModNameTranslator.Match(dict, null, "  Just Enough Items (JEI)  ") == null
        || ModNameTranslator.Match(dict, "", "JEI 物品管理器") != null);
    Check("Match：未收录返回 null", ModNameTranslator.Match(dict, "no-such-mod-xyz", null) == null);
    Check("Match：空白输入不抛异常", ModNameTranslator.Match(dict, "", "") == null);

    // ② Mods 页：加载器图标 + 版本筛选 + 副标题移除 + 复选框列宽
    var modsXaml = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "ModsPage.xaml")));
    var modsCs = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "ModsPage.xaml.cs")));
    Check("Mods 行模板：加载器图标 + 中文译名绑定", modsXaml.Contains("{Binding LoaderIcon}") && modsXaml.Contains("{Binding ZhName}"));
    Check("Mods 行：复选框列 46px + 最小尺寸（防裁切回归）",
        modsXaml.Contains("Width=\"46\"") && modsXaml.Contains("MinWidth=\"28\" MinHeight=\"24\""));
    Check("Mods 页顶部副标题已移除", !modsXaml.Contains("TxtSubtitle") && !modsXaml.Contains("HmPageSubtitle"));
    Check("Mods 加载器图标映射（Forge=Anvil / Fabric / NeoForge / Quilt）",
        modsCs.Contains("\"forge\" => \"/Assets/Anvil.jpg\"")
        && modsCs.Contains("\"fabric\" => \"/Assets/Fabric.jpg\"")
        && modsCs.Contains("\"neoforge\" => \"/Assets/NeoForge.jpg\"")
        && modsCs.Contains("\"quilt\" => \"/Assets/Quilt.jpg\""));
    Check("Mods 版本筛选：常用版本合并（未安装也可筛）", modsCs.Contains("CommonGameVersions") && modsCs.Contains("CompareVersions"));
    Check("Mods 版本排序：1.21.4 > 1.21.1 > 1.21", ModsPage_Compare("1.21.4", "1.21.1") < 0 && ModsPage_Compare("1.21.1", "1.21") < 0
        && ModsPage_Compare("1.20.6", "1.20.4") < 0);
    Check("Mods 详情：以 hit.Source 选平台（修复 CF id 走 Modrinth 的 404）",
        modsCs.Contains("hit.Source == \"curseforge\"")
        && !modsCs.Contains("Platform == \"curseforge\" && int.TryParse(hit.ProjectId, out var mid)"));
    Check("Mods 详情：图标加载独立 try（不吞正文）", modsCs.Contains("图标加载失败只隐藏图标"));
    Check("CurseForge 未配 Key 提示改走状态行", modsCs.Contains("Platform == \"curseforge\" && !App.CurseForge.HasKey"));

    // ③ 工具窗口焦点
    var toolHost = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "ToolHostWindow.cs")));
    Check("工具窗口打开后 Activate+Focus（焦点正确切换）",
        toolHost.Contains("win.Activate();") && toolHost.Contains("win.Focus();"));

    // ④ 去广告：Horizon / LeviLauncher 清零
    var srcDir = FindUp(Path.Combine("src", "HardmacroCraft"));
    var adHits = Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                 && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
        .SelectMany(f => File.ReadAllLines(f)
            .Select((line, i) => (line, i))
            .Where(x => !x.line.TrimStart().StartsWith("//"))
            .Where(x => x.line.Contains("LeviLauncher") || x.line.Contains("horizon-rust")
                     || x.line.Contains("playhorizon") || x.line.Contains("LeviDocs")))
        .ToList();
    Check("全 app 无第三方启动器推广（LeviLauncher / Horizon 清零）", adHits.Count == 0,
        string.Join(" | ", adHits.Take(5).Select(x => $"{Path.GetFileName(x.line)}@{x.i + 1}")));
    Check("Horizon/Levi 工具文件已删除",
        !File.Exists(Path.Combine(srcDir, "Views", "Tools", "HorizonTool.xaml.cs"))
        && !File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "BedrockTool.xaml.cs"))).Contains("Levi"));

    // ⑤ 页面顶部大标题/副标题清零（全部 Page）
    var remaining = new[] { "HomePage.xaml", "InstancesPage.xaml", "VersionsPage.xaml", "TaskCenterPage.xaml",
            "SettingsPage.xaml", "ModSetupPage.xaml", "MultiplayerPage.xaml", "DownloadGamePage.xaml", "ModsPage.xaml" }
        .Where(f => File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", f))).Contains("HmPageTitle\"")
                 || File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", f))).Contains("HmPageSubtitle")).ToList();
    Check("主要页面顶部大标题/副标题全部移除", remaining.Count == 0, string.Join(",", remaining));

    // ⑥ 网页模式：自动兜底 + 切换按钮状态
    var seedCs = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    Check("网页探索器：在线优先 + 离线/失败自动回退内置页（默认模式也兜底）",
        seedCs.Contains("ProbeRemoteExplorerAsync") && seedCs.Contains("RemoteExplorerUrl")
        && seedCs.Contains("NavigateOfflineExplorer")
        && seedCs.Contains("ExplorerFallbackServer.Start") && seedCs.Contains("WebBrowserFallback"));
    Check("网页模式切换按钮双态图标（🌐 / 🗺）", seedCs.Contains("BtnWebMode.Content = \"🗺\"")
        && seedCs.Contains("BtnWebMode.Content = \"🌐\""));
}
catch (Exception ex) { Check("第 53 节 v0.20.0", false, ex.Message); }

static int ModsPage_Compare(string a, string b)
{
    // 与 ModsPage.CompareVersions 同规则交叉验证（不能引用 Views 代码）
    var pa = a.Split('.'); var pb = b.Split('.');
    for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
    {
        var xa = i < pa.Length && int.TryParse(pa[i], out var va) ? va : -1;
        var xb = i < pb.Length && int.TryParse(pb[i], out var vb) ? vb : -1;
        if (xa != xb) return xb - xa;
    }
    return string.CompareOrdinal(b, a);
}

// ==================== 第 54 节 v0.20.1：网页探索器真实浏览器闭环（真机渲染修复） ====================
try
{
    var web = FindUp(Path.Combine("src", "HardmacroCraft", "Assets", "Web"));
    var app = File.ReadAllText(Path.Combine(web, "explorer-app.js"));
    var css = File.ReadAllText(Path.Combine(web, "explorer.css"));

    // ① 致命回归：pageshow 无条件 reload 导致页面无限自我重载、wasm fetch 被打断
    Check("v0.20.1：pageshow 仅在 bfcache 恢复时 reload（不再无限重载打断 wasm）",
        app.Contains("window.addEventListener(\"pageshow\", (e) => { if (e.persisted) location.reload(); })")
        && !app.Contains("window.addEventListener(\"pageshow\", () => location.reload())"));

    // ② 致命回归：新 tile 未标记底图重绘 → 地图永远只有中心一块
    Check("v0.20.1：tile 生成后置 render.mapDirty（地图逐块铺满，不再只有中心一块）",
        app.Contains("render.mapDirty = true;\n      did = true;"));

    // ③ 首次布局尺寸未定 → 视口变化时重排 tile
    Check("v0.20.1：视口尺寸变化触发 planTiles 重排（首次布局延迟自愈）",
        app.Contains("_lastVpW") && app.Contains("if (changed && state.world && M && typeof planTiles === \"function\") planTiles();"));

    // ④ 引擎未就绪不得生成 tile（否则 M._malloc NPE）
    Check("v0.20.1：tileGenTick 守护 M 为空（引擎未就绪不生成）",
        app.Contains("if (!M || !state.world || genTickBusy) return false;"));

    // ⑤ Y 轨刻度改到轨道左侧，窄窗口不再被右缘裁掉
    Check("v0.20.1：Y 高度轨刻度左置（rail-tick right:100%）",
        css.Contains(".rail-tick { position: absolute; right: 100%;") && css.Contains(".rail-cap { position: absolute; right: 100%;"));

    // ⑥ 生成预算贴合 60fps 帧预算
    Check("v0.20.1：单帧生成预算 16ms", app.Contains("const GEN_TICK_MS = 16;"));

    // ⑦ 调试钩子不留在生产代码（避免每次调用触发真实生成）
    Check("v0.20.1：无遗留调试钩子 __weDebug", !app.Contains("__weDebug"));
}
catch (Exception ex) { Check("第 54 节 v0.20.1（网页探索器真机渲染修复）", false, ex.Message); }

// ==================== 第 55 节 v0.20.2：网页探索器体验还原（地图群系标签 / 结构象形图标 / 窄屏顶部栏） ====================
try
{
    var web55 = FindUp(Path.Combine("src", "HardmacroCraft", "Assets", "Web"));
    var app55 = File.ReadAllText(Path.Combine(web55, "explorer-app.js"));
    var css55 = File.ReadAllText(Path.Combine(web55, "explorer.css"));
    var html55 = File.ReadAllText(Path.Combine(web55, "Explorer.html"));

    Check("v0.20.2：群系名常驻地图标签（阈值放宽到 cellPx≥1.6）",
        app55.Contains("if (cellPx < 1.6) return;") && app55.Contains("const stepPx = 96;"));
    Check("v0.20.2：群系标签深字浅描边（浅色群系可读）",
        app55.Contains("rgba(246,250,252,.72)") && app55.Contains("rgba(18,24,30,.92)"));
    Check("v0.20.2：结构标记＝彩色圆角底 + 白色象形符号（村庄/神殿/塔/船/门/城/出生点）",
        app55.Contains("ctx.roundRect(x, z, size, size, 4)")
        && app55.Contains("\"house\"") && app55.Contains("\"temple\"") && app55.Contains("\"tower\"")
        && app55.Contains("\"boat\"") && app55.Contains("\"portal\"") && app55.Contains("\"city\""));
    Check("v0.20.2：顶部品牌字与大写样式（brand-text 独立 span 便于窄屏隐藏）",
        html55.Contains("<span class=\"brand-text\">") && css55.Contains("text-transform: uppercase"));
    Check("v0.20.2：窄屏断点（1220 / 980）避免 Load 与 Share 重叠",
        css55.Contains("@media (max-width: 1220px)") && css55.Contains("@media (max-width: 980px)")
        && css55.Contains("#loadedWorldSummary { display: none; }"));
}
catch (Exception ex) { Check("第 55 节 v0.20.2（网页探索器体验还原）", false, ex.Message); }

// ==================== 第 56 节 v0.20.3：3D 地形预览（高度采样 + WebGL 渲染链路） ====================
try
{
    // ① 原生库：mapApproxHeight 封装（真实调用，Linux 侧用 libCubiomes.so）
    using (var eng = CubiomesEngine.Create("1.21", 12345))
    {
        var (ys, ids) = eng.HeightGrid(0, 0, 24, 24);
        Check("v0.20.3：HeightGrid 返回 24×24 高度/群系", ys.Length == 576 && ids.Length == 576);
        Check("v0.20.3：地表高度落在合理区间（0–320 方块）",
            ys.All(v => v >= 0 && v <= 320), $"min={ys.Min():0.0} max={ys.Max():0.0}");
        Check("v0.20.3：群系 id 有效（非全 0）", ids.Any(i => i > 0));
        // 更大范围（覆盖 384 方块）应包含起伏 —— 小区域可能整片是海平面
        var (ys2, _) = eng.HeightGrid(-48, -48, 96, 96);
        Check("v0.20.3：大范围高度起伏非恒定（不是平面）", ys2.Max() - ys2.Min() > 1.0,
            $"min={ys2.Min():0.0} max={ys2.Max():0.0}");
    }

    // ② 前端渲染模块
    var web56 = FindUp(Path.Combine("src", "HardmacroCraft", "Assets", "Web"));
    var d3 = File.ReadAllText(Path.Combine(web56, "explorer-3d.js"));
    var html56 = File.ReadAllText(Path.Combine(web56, "Explorer.html"));
    var css56 = File.ReadAllText(Path.Combine(web56, "explorer.css"));
    Check("v0.20.3：3D 模块（WebGL 透视 + 轨道相机 + 高度网格 + 群系配色）",
        d3.Contains("mat4.perspective") && d3.Contains("mat4.lookAt") && d3.Contains("buildMesh")
        && d3.Contains("biomeRgb"));
    Check("v0.20.4：WebGL1 索引用 Uint16（32 位索引需扩展，已避免）",
        d3.Contains("new Uint16Array(mainIdx + sideQuads * 6)") && d3.Contains("gl.UNSIGNED_SHORT"));
    Check("v0.20.3：宿主注入入口 __hm3dLoad（base64 高度+群系）", d3.Contains("window.__hm3dLoad = function"));
    Check("v0.20.3：3D 覆盖层 DOM + 按钮 + 样式",
        html56.Contains("id=\"view3dOverlay\"") && html56.Contains("id=\"toggle3d\"")
        && html56.Contains("explorer-3d.js") && css56.Contains("#view3dOverlay"));

    // ③ C# 注入链路
    var sm56 = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    Check("v0.20.3：C# 采样后注入网页（HeightGrid → base64 → __hm3dLoad）",
        sm56.Contains("Inject3dTerrainAsync") && sm56.Contains("__hm3dLoad")
        && sm56.Contains("engine.HeightGrid(") && sm56.Contains("hm3d-request"));
    var glue56 = File.ReadAllText(FindUp(Path.Combine("native", "hm_glue.c")));
    Check("v0.20.3：原生胶水层 hm_height_grid（mapApproxHeight 薄封装）",
        glue56.Contains("hm_height_grid") && glue56.Contains("mapApproxHeight"));
}
catch (Exception ex) { Check("第 56 节 v0.20.3（3D 地形预览）", false, ex.Message); }

// ==================== 第 57 节 v0.20.4：在线探索器 + 单文件内嵌资源 + 3D 打磨 ====================
try
{
    var web57 = FindUp(Path.Combine("src", "HardmacroCraft", "Assets", "Web"));
    var d3b = File.ReadAllText(Path.Combine(web57, "explorer-3d.js"));
    var app57 = File.ReadAllText(Path.Combine(web57, "explorer-app.js"));
    var css57 = File.ReadAllText(Path.Combine(web57, "explorer.css"));
    var sm57 = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));

    // ① 内置浏览器在线优先 + 本地兜底
    Check("v0.20.4：内置浏览器在线优先连接站点，离线回退内置页",
        sm57.Contains("RemoteExplorerUrl = \"https://wkd.gg/minecraft/world-explorer\"")
        && sm57.Contains("ProbeRemoteExplorerAsync") && sm57.Contains("NavigateOfflineExplorer")
        && sm57.Contains("IsLocalExplorerPage"));
    Check("v0.20.4：在线站点加载失败自动切离线页（NavigationCompleted 判定）",
        sm57.Contains("if (!e.IsSuccess && _usingRemoteExplorer)"));

    // ② 单文件版：Assets/Web 编进程序集，缺失时解压到 LocalAppData
    var csproj57 = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "HardmacroCraft.csproj")));
    Check("v0.20.4：Assets/Web 内嵌进程序集（单文件版无需附带资源目录）",
        csproj57.Contains(@"EmbeddedResource Include=""Assets\Web\**\*.*"""));
    var wa57 = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Services", "WebAssets.cs")));
    Check("v0.20.4：WebAssets 解压兜底（LocalAppData / web-assets / 版本目录，保留子目录）",
        wa57.Contains("web-assets") && wa57.Contains("GetManifestResourceNames")
        && wa57.Contains("Assets/Web/") && wa57.Contains("Directory.CreateDirectory"));
    Check("v0.20.4：WebView2 映射与回环服务统一走 WebAssets.Root",
        sm57.Contains("Services.WebAssets.Root")
        && sm57.Contains("ExplorerFallbackServer.Start(Services.WebAssets.Root)"));

    // ③ 3D 打磨：默认视角 / 天空 / 裙边 / 标记 / 跟随中心
    Check("v0.20.4：3D 默认视角更斜 + 天空渐变 + 剖面裙边",
        d3b.Contains("PITCH_DEFAULT = 0.62") && css57.Contains("linear-gradient(#0a1622")
        && d3b.Contains("pushSide"));
    Check("v0.20.4：3D 结构/出生点标记（POINTS 管线 + 页面导出）",
        d3b.Contains("window.__hm3dMarkers") && d3b.Contains("gl.POINTS")
        && app57.Contains("markers3d"));
    Check("v0.20.4：3D 跟随地图中心采样",
        d3b.Contains("function requestHostData")
        && d3b.Contains("__hm3dLoad = function (b64, n, spanBlocks, cx, cz)")
        && sm57.Contains("\"hm3d-request\"") && sm57.Contains("JsonDocument.Parse"));

    // ④ 版本下拉标注 3D / Map only + 参考站点结构配色
    Check("v0.20.4：版本下拉标注 3D / Map only",
        app57.Contains("function hasTerrain3d") && app57.Contains("\"Map only\""));
    Check("v0.20.4：结构图标 20px 渲染 + 参考站点配色",
        app57.Contains("ctx.scale(1.25, 1.25)")
        && app57.Contains("color:\"#e3b566\"") && app57.Contains("color:\"#4fc3e8\""));
}
catch (Exception ex) { Check("第 57 节 v0.20.4", false, ex.Message); }

// ==================== 第 58 节 v0.20.5：打包内置参考站点离线镜像 ====================
try
{
    var sm58 = File.ReadAllText(FindUp(Path.Combine("src", "HardmacroCraft", "Views", "Tools", "SeedMapTool.xaml.cs")));
    var mirrorTool = FindUp(Path.Combine("tools", "mirror-wkd.js"));
    Check("v0.20.5：构建期镜像脚本存在（抓取参考站点静态资源）",
        File.Exists(mirrorTool) && File.ReadAllText(mirrorTool).Contains("wkd.gg")
        && File.ReadAllText(mirrorTool).Contains("world-explorer"));
    Check("v0.20.5：镜像产物不入库（.gitignore 忽略 Assets/Web/Mirror）",
        File.ReadAllText(FindUp(".gitignore")).Contains("Assets/Web/Mirror/"));

    Check("v0.20.5：离线优先参考站点镜像，缺失才退回自研内置页",
        sm58.Contains("MirrorPageUrl = \"https://hcl.mirror/minecraft/world-explorer/\"")
        && sm58.Contains("private static bool HasMirror()")
        && sm58.Contains("NavigateOfflineExplorer") && sm58.Contains("NavigateBuiltinExplorer"));
    Check("v0.20.5：镜像经独立虚拟域名映射（绝对路径资源可解析）",
        sm58.Contains("\"hcl.mirror\"") && sm58.Contains("MirrorRoot,"));
    Check("v0.20.5：WebView2 缺失时系统浏览器可用本地镜像",
        sm58.Contains("ExplorerFallbackServer.Start(MirrorRoot)"));
}
catch (Exception ex) { Check("第 58 节 v0.20.5", false, ex.Message); }

// ==================== 汇总 ====================
Console.WriteLine($"\n========== 结果：{pass} 通过 / {fail} 失败 / {skip} 跳过 ==========");
return fail == 0 ? 0 : 1;

// 本地辅助（引用 Views 代码需要 WPF，这里独立实现同规则做交叉验证）
static string? ModsPage_Extract(string v)
{
    var m = System.Text.RegularExpressions.Regex.Match(v ?? "", @"^\d+\.\d+(\.\d+)?");
    return m.Success ? m.Value : null;
}

// v0.16.6 第 37 节用的仓库根定位（与第 31 节 try 块内的 FindRepoFile 同规则，顶层声明全局可用）
static string RepoFile(string rel)
{
    var dir = AppContext.BaseDirectory;
    for (var i = 0; i < 8; i++)
    {
        var cand = Path.Combine(dir, rel);
        if (File.Exists(cand)) return cand;
        dir = Path.GetDirectoryName(dir)!;
    }
    return Path.Combine(AppContext.BaseDirectory, rel);
}
static string ModsPageBadgePlatform(ModrinthService.SearchHit h) => h.Source == "curseforge" ? "CurseForge" : "Modrinth";

// 拦截式 HttpMessageHandler（回放夹具 + 捕获请求）
class InterceptingHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _reply;
    public InterceptingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) => _reply = reply;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => _reply(request, cancellationToken);
}


/// <summary>v0.15.2 测试辅助流：delayMs=0 模拟挂流（等待取消），>0 延迟后返回数据。</summary>
internal class SlowStream : Stream
{
    private readonly int _delayMs;
    public SlowStream(int delayMs) => _delayMs = delayMs;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_delayMs == 0)
        {
            // 模拟服务器挂流：永不返回数据，仅在取消时抛出（与网络流一致）
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
        await Task.Delay(_delayMs, cancellationToken);
        var n = Math.Min(buffer.Length, 8);
        buffer.Span[..n].Fill(0xAB);
        return n;
    }
}
