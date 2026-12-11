using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using HardmacroCraft.Services;

namespace HardmacroCraft.Views.Tools;

/// <summary>
/// v0.16.22：UUID / 头像查询 —— 玩家名 → Mojang API 正版 UUID + mc-heads 头像。
/// 与账号体系无关，纯只读查询（离线玩家查不到时会说明）。
/// </summary>
public partial class UuidTool : UserControl
{
    public UuidTool()
    {
        InitializeComponent();
    }

    private async void BtnQuery_Click(object sender, RoutedEventArgs e) => await QueryAsync();

    private void TxtName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = QueryAsync();
    }

    private async Task QueryAsync()
    {
        var name = TxtName.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.UuidEmpty") ?? "请输入玩家名。";
            return;
        }
        if (name.Length > 16 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            TxtStatus.Text = (string?)TryFindResource("S.Tool.UuidInvalid") ?? "玩家名只允许字母 / 数字 / 下划线（≤16 位）。";
            return;
        }

        BtnQuery.IsEnabled = false;
        TxtStatus.Text = (string?)TryFindResource("S.Tool.UuidFetching") ?? "正在查询…";
        try
        {
            var http = App.LauncherService.Http;
            using var resp = await http.GetAsync(
                $"https://api.mojang.com/users/profiles/minecraft/{Uri.EscapeDataString(name)}");
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                ResultCard.Visibility = Visibility.Collapsed;
                TxtStatus.Text = string.Format(
                    (string?)TryFindResource("S.Tool.UuidNotFound") ?? "Mojang 没有叫「{0}」的正版玩家（离线名查不到 UUID）。", name);
                return;
            }
            resp.EnsureSuccessStatusCode();
            var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var rawId = json.RootElement.GetProperty("id").GetString() ?? "";
            var realName = json.RootElement.TryGetProperty("name", out var nm) ? nm.GetString() ?? name : name;
            var uuid = FormatUuid(rawId);
            if (uuid is null)
            {
                TxtStatus.Text = (string?)TryFindResource("S.Tool.UuidBad") ?? "Mojang 返回了无法解析的 UUID。";
                return;
            }

            TxtPlayerName.Text = realName;
            TxtUuid.Text = uuid;
            ImgAvatar.Source = await LoadAvatarAsync(realName);
            ResultCard.Visibility = Visibility.Visible;
            TxtStatus.Text = "";
        }
        catch (Exception ex)
        {
            ResultCard.Visibility = Visibility.Collapsed;
            TxtStatus.Text = ((string?)TryFindResource("S.Tool.UuidFail") ?? "查询失败：") + ex.Message;
        }
        finally
        {
            BtnQuery.IsEnabled = true;
        }
    }

    /// <summary>Mojang 返回的无连字符 id → 标准连字符 UUID。</summary>
    private static string? FormatUuid(string raw) => raw.Length != 32 || !raw.All(char.IsAsciiHexDigit)
        ? null
        : $"{raw[0..8]}-{raw[8..12]}-{raw[12..16]}-{raw[16..20]}-{raw[20..32]}";

    /// <summary>mc-heads 头像（已裁剪头部含盔甲层）；失败返回 null（不显示头像不阻塞 UUID）。</summary>
    private static async Task<BitmapSource?> LoadAvatarAsync(string name)
    {
        try
        {
            var bytes = await App.LauncherService.Http.GetByteArrayAsync(
                $"https://mc-heads.net/avatar/{Uri.EscapeDataString(name)}/128");
            if (bytes.Length < 8) return null;
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void BtnCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TxtUuid.Text ?? ""); } catch { /* 剪贴板被占用时忽略 */ }
        TxtStatus.Text = (string?)TryFindResource("S.Tool.UuidCopied") ?? "已复制到剪贴板。";
    }
}
