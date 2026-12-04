using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Forms;
using System.Windows.Threading;
using System.Diagnostics;
using NpsPilot.Infrastructure;
using NpsPilot.Models;
using NpsPilot.Services;

namespace NpsPilot;

public partial class App : System.Windows.Application
{
    private SingleInstance? _singleInstance;
    private DispatcherTimer? _themeWatcher;
    private DispatcherTimer? _idleTimer;
    private DispatcherTimer? _memoryTimer;
    private DispatcherTimer? _logTimer;
    private DispatcherTimer? _updateTimer;
    private readonly UpdateService _updates = new();
    private bool _updateCheckRunning;
    private string _promptedAppVersion = "";
    private string _promptedCoreVersion = "";
    private DateTime _lastActivity = DateTime.UtcNow;
    private Windows.PriorityNotificationWindow? _priorityNotification;
    private bool _lastSystemDark;

    public static new App Current => (App)System.Windows.Application.Current;

    public AppState State { get; private set; } = null!;
    public SettingsStore SettingsStore { get; private set; } = null!;
    public NpsApiClient Api { get; private set; } = null!;
    public NpcRunner Npc { get; private set; } = null!;
    public P2PConnector P2P { get; private set; } = null!;
    public ConnectionManager Connection { get; private set; } = null!;
    public NotifyIcon TrayIcon { get; private set; } = null!;
    public bool IsExiting { get; private set; }
    public bool IsRebuilding { get; private set; }

    public App()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.WriteException("dispatcher", args.Exception);
            System.Windows.MessageBox.Show(args.Exception.Message, "NPS Pilot 发生错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) AppLog.WriteException("domain", ex);
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new SingleInstance();
        if (!_singleInstance.IsFirst)
        {
            _singleInstance.ActivateExisting();
            Shutdown();
            return;
        }
        _singleInstance.ActivateRequested += ShowMainWindow;

        base.OnStartup(e);
        AppLog.Write("app", $"NPS Pilot {AppInfo.Version} started");

        SettingsStore = new SettingsStore();
        State = new AppState(SettingsStore.Load());
        Api = new NpsApiClient();
        Npc = new NpcRunner(State);
        P2P = new P2PConnector(State, Npc);
        Connection = new ConnectionManager(State, Api, Npc, SettingsStore);
        Connection.Notify = ShowTrayNotification;

        ThemeManager.Apply(State.Config.ThemeMode, force: true);
        _lastSystemDark = ThemeManager.IsSystemDark();
        StartThemeWatcher();

        if (State.Config.RunAtLogin)
            StartupService.SetEnabled(true, out _);
        else
            StartupService.SetEnabled(false, out _);

        SetupTray();

        var bootLaunch = e.Args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
        var shouldConnect = State.Config.IsConfigured &&
                            (State.Config.AutoConnect || (bootLaunch && State.Config.AutoStartTunnelOnBoot));

        var window = new MainWindow("home");
        MainWindow = window;

        if (shouldConnect)
        {
            window.Loaded += async (_, _) =>
            {
                State.AddLog(bootLaunch && State.Config.AutoStartTunnelOnBoot
                    ? "检测到开机启动，正在自动连接隧道…"
                    : "检测到“启动时自动连接”，正在连接…");
                await Connection.ConnectAsync();
            };
        }

        // Developer preview: NPSPILOT_DEBUG_EDITOR=host|tcp|udp|mixProxy|secret
        var preview = Environment.GetEnvironmentVariable("NPSPILOT_DEBUG_EDITOR");
        if (!string.IsNullOrWhiteSpace(preview))
        {
            window.Loaded += (_, _) =>
            {
                window.Dispatcher.BeginInvoke(() =>
                {
                    var editor = new Windows.TunnelEditorWindow(preview, State.Config.ClientId, null, null)
                    {
                        Owner = window
                    };
                    editor.ShowDialog();
                });
            };
        }

        window.Show();
        if (State.Config.StartMinimized)
        {
            window.WindowState = WindowState.Minimized;
            window.Hide();
        }

        window.PreviewMouseMove += (_, _) => NotifyActivity();
        window.PreviewMouseDown += (_, _) => NotifyActivity();
        window.PreviewKeyDown += (_, _) => NotifyActivity();

        if (Npc.AttachExistingService())
        {
            Connection.StartPolling();
            _ = Connection.RefreshAsync();
        }

        StartHousekeeping();
        _ = DetectCoreVersionAsync();
    }

    public void NotifyActivity() => _lastActivity = DateTime.UtcNow;

    private void StartHousekeeping()
    {
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _idleTimer.Tick += (_, _) =>
        {
            if (IsExiting || State.IsBusy || State.IsP2PConnected) return;
            if (System.Windows.Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && w != MainWindow)) return;
            var autoCloseMinutes = State.Config.AutoCloseMinutes;
            if (autoCloseMinutes <= 0) return;
            if (DateTime.UtcNow - _lastActivity < TimeSpan.FromMinutes(autoCloseMinutes)) return;
            State.AddLog($"长时间无操作（{autoCloseMinutes} 分钟），NPS Pilot 将退出；npc Windows 服务保持运行。");
            ExitApplication(automatic: true);
        };
        _idleTimer.Start();

        _memoryTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(5)
        };
        _memoryTimer.Tick += (_, _) =>
        {
            if (IsExiting) return;
            MemoryOptimizer.TrimProcesses("NpsPilot");
            Npc.TrimWorkingSet();
        };
        _memoryTimer.Start();

        _logTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _logTimer.Tick += (_, _) => Npc.PumpServiceLog();
        _logTimer.Start();

        _updateTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(45)
        };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            await CheckUpdatesAsync();
        };
        _updateTimer.Start();

    }

    private async Task DetectCoreVersionAsync()
    {
        try
        {
            var version = await Npc.GetInstalledVersionAsync();
            if (!string.IsNullOrWhiteSpace(version)) State.SetCoreVersion(version);
        }
        catch (Exception ex)
        {
            AppLog.Write("core-version", "读取核心版本失败：" + ex.Message);
        }
    }

    private async Task CheckUpdatesAsync()
    {
        if (_updateCheckRunning || IsExiting) return;
        _updateCheckRunning = true;
        try
        {
            try
            {
                var appUpdate = await _updates.CheckAppAsync(AppInfo.AppUpdateManifestUrl);
                if (appUpdate.SourceConfigured && appUpdate.IsNewer &&
                    !string.Equals(appUpdate.Version, _promptedAppVersion, StringComparison.OrdinalIgnoreCase))
                {
                    _promptedAppVersion = appUpdate.Version;
                    var answer = System.Windows.MessageBox.Show(MainWindow,
                        $"发现 NPS Pilot 新版本 v{appUpdate.Version}，当前版本 v{AppInfo.Version}。\n\n是否现在前往下载更新？",
                        "NPS Pilot 软件更新", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (answer == MessageBoxResult.Yes)
                    {
                        if (!string.IsNullOrWhiteSpace(appUpdate.DownloadUrl))
                            Process.Start(new ProcessStartInfo(appUpdate.DownloadUrl) { UseShellExecute = true });
                        else
                            RebuildMainWindow("about");
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("auto-app-update", ex.Message);
            }

            if (!State.Config.IsConfigured) return;

            try
            {
                var core = await Npc.GetInstalledVersionAsync();
                if (string.IsNullOrWhiteSpace(core)) return;
                State.SetCoreVersion(core);

                var server = State.ServerVersion;
                if (string.IsNullOrWhiteSpace(server))
                {
                    Api.Configure(State.Config.ServerUrl, State.Config.AllowInsecureTls);
                    server = await Api.GetServerVersionAsync();
                    State.SetServerVersion(server);
                }
                if (string.IsNullOrWhiteSpace(server)) return;

                // Only an older core than the connected server is worth recommending.
                if (UpdateService.CompareVersions(core, server) >= 0) return;

                var coreUpdate = await _updates.CheckCoreAsync(core, server);
                if (!coreUpdate.IsNewer ||
                    string.Equals(coreUpdate.Tag, _promptedCoreVersion, StringComparison.OrdinalIgnoreCase)) return;

                _promptedCoreVersion = coreUpdate.Tag;
                var answer = System.Windows.MessageBox.Show(MainWindow,
                    $"当前 NPC 核心 {core} 低于服务端 {server}。\n\n发现可更新核心 {coreUpdate.Tag}，是否前往“关于”页面更新？",
                    "NPC 核心更新", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (answer == MessageBoxResult.Yes) RebuildMainWindow("about");
            }
            catch (Exception ex)
            {
                AppLog.Write("auto-core-update", ex.Message);
            }
        }
        finally
        {
            _updateCheckRunning = false;
        }
    }

    private void StartThemeWatcher()
    {
        _themeWatcher = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _themeWatcher.Tick += (_, _) =>
        {
            if (!string.Equals(State.Config.ThemeMode, "system", StringComparison.OrdinalIgnoreCase)) return;
            var dark = ThemeManager.IsSystemDark();
            if (dark == _lastSystemDark) return;
            _lastSystemDark = dark;
            ApplyTheme(rebuildWindow: true);
        };
        _themeWatcher.Start();
    }

    public void ApplyTheme(bool rebuildWindow, string? page = null)
    {
        var changed = ThemeManager.Apply(State.Config.ThemeMode);
        _lastSystemDark = ThemeManager.IsSystemDark();
        if (changed)
        {
            if (MainWindow is MainWindow window && System.Windows.Application.Current.TryFindResource("BgBrush") is Brush background)
                window.Background = background;
            State.RefreshThemeBrushes();
            Npc.PumpServiceLog();
        }
    }

    public void RebuildMainWindow(string? page = null)
    {
        var old = MainWindow as MainWindow;
        var pageKey = page ?? old?.CurrentPage ?? "home";
        var wasVisible = old?.IsVisible == true;
        var wasMaximized = old?.WindowState == WindowState.Maximized;
        var width = old?.ActualWidth ?? 0;
        var height = old?.ActualHeight ?? 0;
        var left = old?.Left ?? 0;
        var top = old?.Top ?? 0;

        IsRebuilding = true;
        try
        {
            old?.Hide();
            old?.Close();
        }
        finally
        {
            IsRebuilding = false;
        }

        var window = new MainWindow(pageKey);
        MainWindow = window;
        if (width > 0 && height > 0)
        {
            window.Width = width;
            window.Height = height;
            window.Left = left;
            window.Top = top;
        }
        window.Show();
        if (wasMaximized) window.WindowState = WindowState.Maximized;
        if (!wasVisible)
        {
            window.WindowState = WindowState.Minimized;
            window.Hide();
        }
    }

    private void SetupTray()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        TrayIcon = new NotifyIcon
        {
            Text = "NPS Pilot",
            Visible = true,
            Icon = File.Exists(iconPath) ? new System.Drawing.Icon(iconPath) : System.Drawing.SystemIcons.Application
        };
        TrayIcon.DoubleClick += (_, _) => ShowMainWindow();
        TrayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMainWindow();
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开 NPS Pilot", null, (_, _) => ShowMainWindow());
        menu.Items.Add("连接 / 断开", null, async (_, _) =>
        {
            if (State.IsNpcRunning) await Connection.StopAsync();
            else await Connection.ConnectAsync();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitApplication());
        TrayIcon.ContextMenuStrip = menu;
    }

    public void ShowTrayNotification(string title, string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowTrayNotification(title, message));
            return;
        }

        try
        {
            _priorityNotification?.Close();
            var notification = new Windows.PriorityNotificationWindow(title, message);
            notification.Closed += (_, _) =>
            {
                if (ReferenceEquals(_priorityNotification, notification)) _priorityNotification = null;
            };
            _priorityNotification = notification;
            notification.Show();
        }
        catch
        {
            try { TrayIcon.ShowBalloonTip(6000, title, message, ToolTipIcon.Warning); }
            catch { /* Not critical. */ }
        }
    }

    public void ShowMainWindow()
    {
        if (MainWindow is not MainWindow window) return;
        NotifyActivity();
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }

    public void ExitApplication(bool automatic = false)
    {
        IsExiting = true;
        try { _themeWatcher?.Stop(); } catch { }
        try { _idleTimer?.Stop(); } catch { }
        try { _memoryTimer?.Stop(); } catch { }
        try { _logTimer?.Stop(); } catch { }
        try { _updateTimer?.Stop(); } catch { }
        try { _updates.Dispose(); } catch { }
        try { SettingsStore.Save(State.Config); } catch { }
        try { P2P.StopAll(); } catch { }
        try { Connection.Dispose(); } catch { }
        // Npc.Dispose is intentionally a no-op: the Windows service keeps
        // running so the tunnel survives the GUI and can be restored later.
        try { Npc.Dispose(); } catch { }
        try { Api.Dispose(); } catch { }
        if (automatic)
        {
            try { ShowTrayNotification("NPS Pilot 已退出", "npc 服务仍在后台运行，隧道保持连接。"); } catch { }
        }
        try { TrayIcon.Visible = false; TrayIcon.Dispose(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
