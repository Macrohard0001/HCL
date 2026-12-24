using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media.Imaging;

namespace HardmacroCraft.Services;

/// <summary>
/// v0.16.13 统一头像管线（UI 层）—— 首页账号卡与账号管理面板共用，取代此前两处
/// 各自为政的拉取实现。回退链（每一级失败都落入下一级，最终永不返回 null）：
/// ① 离线账号本机自定义皮肤（config/skins/，无需网络）；
/// ② 类型皮肤链：微软正版（Mojang sessionserver）/ 第三方验证站（authlib）→ 皮肤贴图 → 裁 8×8 脸；
/// ③ 离线按名：mc-heads.net/avatar/{name} → 撞名正版显示其皮肤头部，查不到给 Steve（已裁剪）；
/// ④ 程序化默认脸：Steve / Alex 8×8 像素脸（纯色数组生成，与游戏内 UUID 选脸规则一致）。
/// 所有位图 Freeze 后返回，可安全跨线程交付 UI。
/// </summary>
public static class AvatarPipeline
{
    /// <summary>取当前账号头像源（像素风缩放由调用方设置 NearestNeighbor）。</summary>
    public static async Task<BitmapSource> GetAvatarAsync(StoredAccount acc, HttpClient http)
    {
        BitmapSource? result = null;

        // ① 离线账号 + 本机自定义皮肤：直接读本机 PNG 裁脸（无网络）
        if (acc.Type == "offline" && !string.IsNullOrWhiteSpace(acc.SkinPath))
        {
            result = CropHead(DecodePng(await SafeReadAsync(acc.SkinPath), mustBeSkin: true));
        }

        // ② 微软正版 / 第三方验证站：皮肤贴图 → 裁 8×8 脸
        if (result == null && acc.Type is "microsoft" or "authlib")
        {
            try
            {
                var url = await SkinService.GetSkinUrlAsync(acc, http);
                var skin = url == null ? null : await SkinService.DownloadSkinAsync(url, http);
                result = CropHead(DecodePng(skin, mustBeSkin: true));
            }
            catch { /* 网络异常 → 落下一级 */ }
        }

        // ③ 离线按名（mc-heads 返回已裁剪的头部，含盔甲层覆盖）
        if (result == null && acc.Type == "offline")
        {
            try
            {
                var head = await SkinService.GetHeadPngAsync(acc, http);
                result = DecodePng(head, mustBeSkin: false); // 已是 8×8/任意尺寸头像，不裁剪
            }
            catch { /* 网络异常 → 落下一级 */ }
        }

        // ④ 程序化默认脸（Steve / Alex，按 UUID 奇偶，零资源依赖，永不失败）
        if (result == null) result = BuildProceduralFace(acc.Uuid);
        return result;
    }

    private static async Task<byte[]?> SafeReadAsync(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return await File.ReadAllBytesAsync(path);
        }
        catch { return null; }
    }

    /// <summary>解码 PNG 字节；无效 / 过小返回 null（mustBeSkin 限制 ≥32px 的皮肤贴图）。</summary>
    private static BitmapImage? DecodePng(byte[]? png, bool mustBeSkin)
    {
        if (png == null || png.Length < 8) return null;
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(png);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            if (mustBeSkin && (bmp.PixelWidth < 32 || bmp.PixelHeight < 32)) return null;
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>从皮肤贴图裁 8×8 头部（(8,8)–(16,16)，旧版 64×32 布局同样适用）。</summary>
    private static CroppedBitmap? CropHead(BitmapImage? skin)
    {
        if (skin == null) return null;
        try
        {
            // 头部区域固定 (8,8)-(16,16)：旧版 64×32 皮肤高度只有 32，除以 8 会只剩 4 行（半个头）
            return new CroppedBitmap(skin,
                new Int32Rect(8, 8, Math.Min(8, skin.PixelWidth - 8), Math.Min(8, skin.PixelHeight - 8)));
        }
        catch { return null; }
    }

    /// <summary>程序化像素脸 → 可显示位图（8×8 Bgra32，NearestNeighbor 放大由 UI 层设定）。</summary>
    private static BitmapSource BuildProceduralFace(string? uuid)
    {
        var colors = SkinService.ProceduralFaceColors(uuid);
        var wb = new System.Windows.Media.Imaging.WriteableBitmap(8, 8, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null);
        var stride = 8 * 4;
        var pixels = new byte[64 * 4];
        for (var i = 0; i < 64; i++)
        {
            var c = colors[i];
            pixels[i * 4 + 0] = (byte)(c & 0xFF);           // B
            pixels[i * 4 + 1] = (byte)((c >> 8) & 0xFF);    // G
            pixels[i * 4 + 2] = (byte)((c >> 16) & 0xFF);   // R
            pixels[i * 4 + 3] = (byte)((c >> 24) & 0xFF);   // A
        }
        wb.WritePixels(new Int32Rect(0, 0, 8, 8), pixels, stride, 0);
        wb.Freeze();
        return wb;
    }
}
