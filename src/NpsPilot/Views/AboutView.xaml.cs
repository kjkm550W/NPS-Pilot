using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NpsPilot.Infrastructure;
using NpsPilot.Services;

namespace NpsPilot.Views;

public partial class AboutView : UserControl
{
    private readonly UpdateService _updates = new();
    private CoreUpdateInfo? _latestCore;
    private AppUpdateInfo? _latestApp;

    public AboutView()
    {
        InitializeComponent();
        DataContext = App.Current.State;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        Loaded += async (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            AppVersionText.Text = "v" + AppInfo.Version;
            await RefreshEnvironmentAsync();
        };
    }

    private void OnThemeChanged()
    {
        Dispatcher.BeginInvoke(() =>
        {
            UpdateVersionBadge(App.Current.State.CoreVersion, App.Current.State.ServerVersion);
            SetResource(CoreStatusText, TextBlock.ForegroundProperty,
                App.Current.Npc.ResolveNpcPath() is null ? "DangerTextBrush" : "SuccessTextBrush");
        });
    }
    private async Task RefreshEnvironmentAsync()
    {
        var state = App.Current.State;
        var path = App.Current.Npc.ResolveNpcPath();
        CorePathText.Text = path ?? "未找到 npc.exe（请放入 core 目录或更新核心）";
        CoreStatusText.Text = path is null ? "核心缺失" : "核心已就绪";
        SetResource(CoreStatusText, TextBlock.ForegroundProperty, path is null ? "DangerTextBrush" : "SuccessTextBrush");
        NpcStatusText.Text = state.NpcStateText;

        var core = await App.Current.Npc.GetInstalledVersionAsync();
        state.SetCoreVersion(core);
        CoreVersionText.Text = string.IsNullOrWhiteSpace(core) ? "未检测" : core;

        string? server = null;
        if (state.Config.IsConfigured)
        {
            try
            {
                App.Current.Api.Configure(state.Config.ServerUrl, state.Config.AllowInsecureTls);
                server = await App.Current.Api.GetServerVersionAsync();
            }
            catch (Exception ex)
            {
                AppLog.Write("about-version", "读取服务端版本失败：" + ex.Message);
            }
        }
        state.SetServerVersion(server);
        ServerVersionText.Text = string.IsNullOrWhiteSpace(server) ? "未连接 / 不可读" : server;
        UpdateVersionBadge(core, server);
    }

    private void UpdateVersionBadge(string? core, string? server)
    {
        if (string.IsNullOrWhiteSpace(core) || string.IsNullOrWhiteSpace(server))
        {
            VersionMatchText.Text = "版本未知";
            SetResource(VersionMatchText, TextBlock.ForegroundProperty, "MutedBrush");
            SetResource(VersionMatchBadge, Border.BackgroundProperty, "SurfaceAltBrush");
            return;
        }

        var matches = App.Current.State.CoreVersionMatchesServer;
        VersionMatchText.Text = matches ? "版本一致" : "版本不一致";
        SetResource(VersionMatchText, TextBlock.ForegroundProperty, matches ? "SuccessTextBrush" : "DangerTextBrush");
        SetResource(VersionMatchBadge, Border.BackgroundProperty, matches ? "SoftSuccessBrush" : "SoftDangerBrush");
    }

    private void SetResource(FrameworkElement element, DependencyProperty property, string key)
    {
        if (TryFindResource(key) is { } value) element.SetValue(property, value);
    }

    // ───────────────────── NPS Pilot shell update ─────────────────────

    private async void CheckAppUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckAppButton.IsEnabled = false;
        InstallAppButton.Visibility = Visibility.Collapsed;
        AppProgress.Visibility = Visibility.Collapsed;
        AppLatestText.Text = "";
        AppUpdateStatusText.Text = "正在读取应用更新清单…";
        try
        {
            _latestApp = await _updates.CheckAppAsync(AppInfo.AppUpdateManifestUrl);
            if (!_latestApp.SourceConfigured)
            {
                AppUpdateStatusText.Text = "未找到应用更新清单，请检查网络连接或稍后重试。";
                return;
            }

            AppUpdateNotesText.Text = FirstLine(_latestApp.Notes);
            AppLatestText.Text = string.IsNullOrWhiteSpace(_latestApp.Version)
                ? ""
                : $"清单版本：{_latestApp.Version}" +
                  (string.IsNullOrWhiteSpace(_latestApp.PublishedAt) ? "" : $" · {FormatDate(_latestApp.PublishedAt)}");

            if (_latestApp.IsNewer)
            {
                AppUpdateStatusText.Text = $"发现新版本 v{_latestApp.Version}，可以下载安装包进行更新。";
                InstallAppButton.Content = $"下载并安装 v{_latestApp.Version}";
                InstallAppButton.Visibility = string.IsNullOrWhiteSpace(_latestApp.DownloadUrl)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                if (string.IsNullOrWhiteSpace(_latestApp.DownloadUrl))
                    AppUpdateStatusText.Text += " 清单中未提供下载地址。";
            }
            else
            {
                AppUpdateStatusText.Text = $"当前版本 v{AppInfo.Version} 已是最新。";
            }
        }
        catch (Exception ex)
        {
            AppUpdateStatusText.Text = "检查应用更新失败：" + Friendly(ex);
            AppLog.WriteException("app-update-check", ex);
        }
        finally
        {
            CheckAppButton.IsEnabled = true;
        }
    }

    private async void InstallAppUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_latestApp is null || !_latestApp.IsNewer)
        {
            CheckAppUpdate_Click(sender, e);
            return;
        }

        var confirm = MessageBox.Show(Window.GetWindow(this),
            $"将下载并运行 NPS Pilot v{_latestApp.Version} 安装程序。\n\n安装程序启动后，当前 NPS Pilot 会退出，隧道会短暂中断。继续吗？",
            "更新 NPS Pilot", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        CheckAppButton.IsEnabled = false;
        InstallAppButton.IsEnabled = false;
        AppProgress.Visibility = Visibility.Visible;
        AppProgress.Value = 0;
        try
        {
            var progress = new Progress<double>(value =>
            {
                AppProgress.Value = value;
                AppUpdateStatusText.Text = $"正在下载 v{_latestApp.Version} 安装包… {value:0}%";
            });
            var installer = await _updates.DownloadAppInstallerAsync(_latestApp, progress);
            var run = MessageBox.Show(Window.GetWindow(this),
                "安装包已下载完成。现在运行安装程序吗？运行后请按向导完成安装。",
                "安装 NPS Pilot", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (run == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo { FileName = installer, UseShellExecute = true });
                await Task.Delay(700);
                App.Current.ExitApplication();
                return;
            }
            AppUpdateStatusText.Text = "安装包已保存到：" + installer;
        }
        catch (Exception ex)
        {
            AppUpdateStatusText.Text = "更新应用失败：" + Friendly(ex);
            AppLog.WriteException("app-update-download", ex);
        }
        finally
        {
            CheckAppButton.IsEnabled = true;
            InstallAppButton.IsEnabled = true;
            AppProgress.Visibility = Visibility.Collapsed;
        }
    }

    // ───────────────────── npc core update ─────────────────────

    private async void CheckCoreUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckCoreButton.IsEnabled = false;
        DownloadCoreButton.Visibility = Visibility.Collapsed;
        CoreProgress.Visibility = Visibility.Collapsed;
        CoreLatestText.Text = "";
        CoreUpdateStatusText.Text = "正在读取本地核心和服务端版本…";
        try
        {
            await RefreshEnvironmentAsync();
            var state = App.Current.State;
            var core = state.CoreVersion;
            var server = state.ServerVersion;

            if (string.IsNullOrWhiteSpace(core))
            {
                CoreUpdateStatusText.Text = "未找到或无法读取 npc.exe 的版本，暂不推荐更新。";
                return;
            }
            if (string.IsNullOrWhiteSpace(server))
            {
                CoreUpdateStatusText.Text = "无法读取服务端版本，无法校验核心一致性，暂不推荐更新核心。请先连接服务器。";
                return;
            }
            var coreVsServer = UpdateService.CompareVersions(core, server);
            if (coreVsServer >= 0)
            {
                CoreUpdateStatusText.Text = coreVsServer == 0
                    ? $"当前核心 v{core} 已与服务端 v{server} 一致，无需更新。"
                    : $"当前核心 v{core} 高于服务端 v{server}，不建议降级更新。";
                SetResource(CoreUpdateStatusText, TextBlock.ForegroundProperty, "MutedBrush");
                return;
            }

            SetResource(CoreUpdateStatusText, TextBlock.ForegroundProperty, "MutedBrush");
            _latestCore = await _updates.CheckCoreAsync(core, server);
            CoreUpdateNotesText.Text = FirstLine(_latestCore.Notes);
            CoreLatestText.Text = string.IsNullOrWhiteSpace(_latestCore.Tag)
                ? ""
                : $"服务端目标核心：{_latestCore.Tag} · {FormatDate(_latestCore.PublishedAt)}";

            if (!_latestCore.IsNewer)
            {
                CoreUpdateStatusText.Text = $"当前核心 {core} 已是最新，无需更新。";
                return;
            }

            if (UpdateService.CompareVersions(_latestCore.Tag, server) < 0)
            {
                CoreUpdateStatusText.Text =
                    $"最新核心 {_latestCore.Tag} 与当前服务端 v{server} 不一致，不推荐更新。请先升级服务端后再更新核心。";
                SetResource(CoreUpdateStatusText, TextBlock.ForegroundProperty, "WarningTextBrush");
                return;
            }

            CoreUpdateStatusText.Text =
                $"发现新核心 {_latestCore.Tag}，当前核心 v{core} 低于服务端 v{server}，建议更新。";
            DownloadCoreButton.Content = $"更新到 {_latestCore.Tag}";
            DownloadCoreButton.Visibility = string.IsNullOrWhiteSpace(_latestCore.AssetUrl)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        catch (Exception ex)
        {
            CoreUpdateStatusText.Text = "检查核心更新失败：" + Friendly(ex);
            AppLog.WriteException("core-update-check", ex);
        }
        finally
        {
            CheckCoreButton.IsEnabled = true;
        }
    }

    private async void DownloadCore_Click(object sender, RoutedEventArgs e)
    {
        if (_latestCore is null)
        {
            CheckCoreUpdate_Click(sender, e);
            return;
        }

        if (UpdateService.CompareVersions(App.Current.State.CoreVersion, App.Current.State.ServerVersion) >= 0)
        {
            MessageBox.Show(Window.GetWindow(this),
                "本地核心版本与服务端版本不一致，已取消更新。请先统一版本。",
                "npc 核心更新", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (App.Current.State.IsNpcRunning)
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                "更新核心需要先停止当前 npc 客户端，连接会短暂中断。继续吗？", "更新 npc 核心",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            await App.Current.Connection.StopAsync();
        }

        CheckCoreButton.IsEnabled = false;
        DownloadCoreButton.IsEnabled = false;
        CoreProgress.Visibility = Visibility.Visible;
        CoreProgress.IsIndeterminate = false;
        CoreProgress.Value = 0;
        try
        {
            var progress = new Progress<double>(value =>
            {
                CoreProgress.Value = value;
                CoreUpdateStatusText.Text = $"正在下载 nps 核心 {_latestCore.Tag}… {value:0}%";
            });
            await _updates.DownloadCoreAsync(_latestCore, progress);
            CoreUpdateStatusText.Text = $"核心已更新到 {_latestCore.Tag}。请重新测试连接。";
            CoreLatestText.Text = "npc.exe 已替换，建议重新测试连接。";
            App.Current.State.AddLog($"nps 核心已更新到 {_latestCore.Tag}。");
            await RefreshEnvironmentAsync();
            MessageBox.Show(Window.GetWindow(this), "npc 核心更新完成。", "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            CoreUpdateStatusText.Text = "更新失败：" + Friendly(ex);
            AppLog.WriteException("core-update-download", ex);
        }
        finally
        {
            CheckCoreButton.IsEnabled = true;
            DownloadCoreButton.IsEnabled = true;
            CoreProgress.Visibility = Visibility.Collapsed;
        }
    }

    // ───────────────────── helpers ─────────────────────

    private void OpenCore_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.CoreDirectory);
        OpenFolder(AppPaths.CoreDirectory);
    }

    private void OpenInstallDir_Click(object sender, RoutedEventArgs e) => OpenFolder(AppContext.BaseDirectory);

    private void OpenRepo_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.RepoUrl);
    private void OpenProject_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ProjectUrl);

    private void OpenDocs_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.DocsUrl);

    private void OpenReleases_Click(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ReleasesUrl);

    private void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "打开目录失败：" + ex.Message, "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch { /* ignored */ }
    }

    private static string NormalizeVersion(string text)
    {
        text = (text ?? "").Trim().TrimStart('v', 'V');
        var suffix = text.IndexOfAny(new[] { '-', '+' });
        return suffix >= 0 ? text[..suffix] : text;
    }

    private static string FormatDate(string text)
        => DateTimeOffset.TryParse(text, out var date) ? date.ToLocalTime().ToString("yyyy-MM-dd") : "未知";

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Replace("\r", "").Split('\n').FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
        return line.Length > 150 ? line[..150] + "…" : line;
    }

    private static string Friendly(Exception ex)
    {
        var text = ex.Message;
        if (text.Contains("Name or service not known", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("No such host", StringComparison.OrdinalIgnoreCase))
            return "无法解析更新服务器域名，请检查网络。";
        if (text.Contains("certificate", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("SSL", StringComparison.OrdinalIgnoreCase))
            return "HTTPS 证书校验失败，请检查系统时间或代理设置。";
        return text;
    }
}
