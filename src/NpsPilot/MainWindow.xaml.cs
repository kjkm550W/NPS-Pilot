using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using NpsPilot.Infrastructure;
using NpsPilot.Views;

namespace NpsPilot;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly string _initialPage;
    private bool _navigating;
    private bool _trayHintShown;

    public string CurrentPage { get; private set; } = "home";

    public MainWindow(string initialPage = "home")
    {
        InitializeComponent();
        WindowCorners.Attach(this, 16);
        _initialPage = initialPage;
        DataContext = App.Current.State;
        Icon = new System.Windows.Media.Imaging.BitmapImage(
            new Uri("pack://application:,,,/Assets/app.png"));

        var work = SystemParameters.WorkArea;
        Width = Math.Min(1280, Math.Max(980, work.Width - 24));
        Height = Math.Min(820, Math.Max(660, work.Height - 24));
        MinWidth = Math.Min(980, Width);
        MinHeight = Math.Min(660, Height);
        Loaded += (_, _) =>
        {
            Navigate(_initialPage);
            if (App.Current.State.Config.StartMinimized) Hide();
        };
    }

    public void Navigate(string key)
    {
        if (_navigating || PageHost is null) return;
        _navigating = true;
        try
        {
            if (!_views.TryGetValue(key, out var view))
            {
                view = key switch
                {
                    "launch" => new LaunchView(),
                    "tunnels" => new TunnelsView(),
                    "p2p" => new P2PView(),
                    "settings" => new SettingsView(),
                    "about" => new AboutView(),
                    _ => new HomeView()
                };
                _views[key] = view;
            }

            CurrentPage = key;
            PageHost.Content = view;
            TitleSection.Text = key switch
            {
                "launch" => "启动",
                "tunnels" => "隧道管理",
                "p2p" => "P2P 连接",
                "settings" => "设置",
                "about" => "关于",
                _ => "主页"
            };

            var radio = key switch
            {
                "launch" => NavLaunch,
                "tunnels" => NavTunnels,
                "p2p" => NavP2P,
                "settings" => NavSettings,
                "about" => NavAbout,
                _ => NavHome
            };
            if (radio.IsChecked != true) radio.IsChecked = true;

            view.Opacity = 0;
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            Dispatcher.BeginInvoke(() => FindScrollViewer(view)?.ScrollToTop());
        }
        finally
        {
            _navigating = false;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroll) return scroll;
            var nested = FindScrollViewer(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || PageHost is null || sender is not RadioButton { Tag: string key }) return;
        Navigate(key);
    }

    private async void SidebarConnect_Click(object sender, RoutedEventArgs e)
    {
        var state = App.Current.State;
        if (state.IsNpcRunning)
        {
            await App.Current.Connection.StopAsync();
            return;
        }

        if (!state.Config.IsConfigured)
        {
            Navigate("launch");
            return;
        }

        await App.Current.Connection.ConnectAsync();
    }

    private async void SidebarAddTunnel_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Current.State.Config.IsConfigured)
        {
            Navigate("launch");
            return;
        }

        Navigate("tunnels");
        if (PageHost.Content is TunnelsView tunnels)
            await tunnels.CreateTunnelFromShortcut();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            // DWMWA_BORDER_COLOR = 34, DWMWA_COLOR_NONE = 0xFFFFFFFE.
            // Windows 11 otherwise paints a bright native resize border around
            // a borderless WPF window; it looks like a stray white scrollbar.
            var none = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(hwnd, 34, ref none, sizeof(int));
        }
        catch
        {
            // Older Windows versions do not support this attribute.
        }
    }
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (MaximizeButton is not null)
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (App.Current.IsRebuilding)
        {
            base.OnClosing(e);
            return;
        }

        if (!App.Current.IsExiting)
        {
            if (App.Current.State.Config.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    App.Current.ShowTrayNotification("NPS Pilot 仍在运行", "窗口已最小化到托盘，客户端会继续保持连接。");
                }
                return;
            }

            var running = App.Current.State.IsNpcRunning;
            if (running)
            {
                var result = MessageBox.Show(this, "npc 服务仍在后台运行。退出 NPS Pilot 不会中断隧道，确定退出吗？",
                    "退出 NPS Pilot", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            App.Current.ExitApplication();
            return;
        }
        base.OnClosing(e);
    }
}
