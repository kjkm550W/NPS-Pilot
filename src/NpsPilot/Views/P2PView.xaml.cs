using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NpsPilot.Models;

namespace NpsPilot.Views;

public partial class P2PView : UserControl
{
    private readonly ObservableCollection<TunnelItem> _items = new();
    private readonly DispatcherTimer _stateTimer;

    public P2PView()
    {
        InitializeComponent();
        DataContext = App.Current.State;
        P2PList.ItemsSource = _items;
        _stateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _stateTimer.Tick += (_, _) => RefreshConnectionStates();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Current.State.PropertyChanged += State_PropertyChanged;
        App.Current.State.AllResources.CollectionChanged += Resources_Changed;
        _stateTimer.Start();
        await ReloadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _stateTimer.Stop();
        App.Current.State.PropertyChanged -= State_PropertyChanged;
        App.Current.State.AllResources.CollectionChanged -= Resources_Changed;
    }

    private async void State_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Services.AppState.TestCompleted) or nameof(Services.AppState.IsNpcRunning))
            await ReloadAsync();
    }

    private void Resources_Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => Reload();

    private async Task ReloadAsync()
    {
        var state = App.Current.State;
        if (!state.TestCompleted)
        {
            TestPromptPanel.Visibility = Visibility.Visible;
            ListPanel.Visibility = Visibility.Collapsed;
            return;
        }

        TestPromptPanel.Visibility = Visibility.Collapsed;
        ListPanel.Visibility = Visibility.Visible;
        ClientWarning.Visibility = state.IsNpcRunning ? Visibility.Visible : Visibility.Collapsed;

        if (state.Config.IsConfigured && !App.Current.Api.IsLoggedIn)
        {
            try { await App.Current.Connection.RefreshAsync(); }
            catch { /* the page still shows the current cache */ }
        }
        Reload();
    }

    private void Reload()
    {
        var state = App.Current.State;
        var p2p = state.AllResources.Where(item => item.TypeKey == "secret").ToList();
        foreach (var item in p2p)
        {
            item.P2PLocalPortText = state.Config.GetP2PPort(item.Id).ToString();
            item.SetP2PConnected(App.Current.P2P.IsRunning(item));
            item.SetP2PEnabled(!state.IsNpcRunning);
        }

        _items.Clear();
        foreach (var item in p2p) _items.Add(item);

        P2PCountText.Text = $"{p2p.Count} 个 P2P 隧道";
        EmptyPanel.Visibility = p2p.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClientWarning.Visibility = state.IsNpcRunning ? Visibility.Visible : Visibility.Collapsed;
        state.SetP2PConnected(App.Current.P2P.HasActive);
        RefreshConnectionStates();
    }

    private void RefreshConnectionStates()
    {
        var state = App.Current.State;
        var any = false;
        foreach (var item in _items)
        {
            var running = App.Current.P2P.IsRunning(item);
            if (item.P2PConnected != running) item.SetP2PConnected(running);
            item.SetP2PEnabled(!state.IsNpcRunning);
            any |= running;
        }
        state.SetP2PConnected(any);
    }

    private async void ToggleP2P_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.State.IsNpcRunning)
        {
            MessageBox.Show(Window.GetWindow(this), "客户端已连接，请先停止客户端后再使用 P2P 连接。",
                "P2P 连接", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (sender is not FrameworkElement { Tag: TunnelItem item }) return;
        if (!item.TryGetP2PPort(out var port))
        {
            MessageBox.Show(Window.GetWindow(this), "本地端口必须是 1–65535 之间的数字。",
                "P2P 连接", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var other = _items.FirstOrDefault(candidate =>
            candidate.Id != item.Id && candidate.P2PConnected && candidate.EffectiveP2PPort == port);
        if (other is not null && !item.P2PConnected)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"本地端口 {port} 已被 P2P 隧道“{other.Name}”使用，请修改本地端口后再连接。",
                "P2P 连接", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            if (item.P2PConnected)
            {
                if (!App.Current.P2P.Stop(item, out var stopError) && !string.IsNullOrWhiteSpace(stopError))
                    MessageBox.Show(Window.GetWindow(this), stopError, "P2P 连接", MessageBoxButton.OK,
                        MessageBoxImage.Warning);
            }
            else
            {
                var current = item;
                App.Current.State.Config.SetP2PPort(item.Id, port);
                App.Current.SettingsStore.Save(App.Current.State.Config);
                if (!current.IsActive)
                {
                    await App.Current.Api.ToggleTunnelAsync(current, true);
                    await App.Current.Connection.RefreshAsync();
                    current = App.Current.State.AllResources.FirstOrDefault(candidate => candidate.Id == item.Id) ?? current;
                    current.P2PLocalPortText = port.ToString();
                }
                if (!App.Current.P2P.Start(current, out var error))
                {
                    MessageBox.Show(Window.GetWindow(this), error, "P2P 连接失败",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    App.Current.State.AddLog($"P2P 已连接：{current.Name} → {current.P2PEndpoint}");
                }
            }
            Reload();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "P2P 连接失败",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LocalPort_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TunnelItem item }) return;
        if (!item.TryGetP2PPort(out _)) item.P2PLocalPortText = "2000";
        App.Current.State.Config.SetP2PPort(item.Id, item.EffectiveP2PPort);
        App.Current.SettingsStore.Save(App.Current.State.Config);
    }

    private void CopyEndpoint_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TunnelItem item })
        {
            try
            {
                Clipboard.SetText(item.P2PEndpoint);
                App.Current.State.AddLog("已复制 P2P 本地入口：" + item.P2PEndpoint);
            }
            catch { /* ignore clipboard busy */ }
        }
        e.Handled = true;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private void GoLaunch_Click(object sender, RoutedEventArgs e)
        => (Window.GetWindow(this) as MainWindow)?.Navigate("launch");
}
