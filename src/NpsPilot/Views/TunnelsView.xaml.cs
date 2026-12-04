using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NpsPilot.Models;
using NpsPilot.Windows;

namespace NpsPilot.Views;

public partial class TunnelsView : UserControl
{
    private readonly ObservableCollection<TunnelItem> _filtered = new();
    private string _filter = "all";

    public TunnelsView()
    {
        InitializeComponent();
        DataContext = App.Current.State;
        TunnelList.ItemsSource = _filtered;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Current.State.AllResources.CollectionChanged += ResourcesOnChanged;
        App.Current.State.PropertyChanged += StateOnPropertyChanged;
        ApplyFilter();
        if (App.Current.State.Config.IsConfigured && !App.Current.Api.IsLoggedIn)
        {
            try { await App.Current.Connection.RefreshAsync(); }
            catch { /* shown by connection manager */ }
        }
        ApplyFilter();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Current.State.AllResources.CollectionChanged -= ResourcesOnChanged;
        App.Current.State.PropertyChanged -= StateOnPropertyChanged;
    }

    private void ResourcesOnChanged(object? sender, NotifyCollectionChangedEventArgs e) => ApplyFilter();

    private void StateOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Services.AppState.IsOnline) or nameof(Services.AppState.TunnelCount))
            ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ApplyFilter);
            return;
        }

        var query = App.Current.State.AllResources.AsEnumerable();
        query = _filter switch
        {
            "host" => query.Where(x => x.TypeKey == "host"),
            "tcp" => query.Where(x => x.TypeKey == "tcp"),
            "udp" => query.Where(x => x.TypeKey == "udp"),
            "mix" => query.Where(x => x.TypeKey is "mixProxy" or "httpProxy" or "socks5"),
            "secret" => query.Where(x => x.TypeKey == "secret"),
            _ => query
        };

        var search = SearchBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(x =>
                (x.Name ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (x.Endpoint ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (x.TargetText ?? "").Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.TypeLabel.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        var list = query.ToList();
        _filtered.Clear();
        foreach (var item in list) _filtered.Add(item);

        var total = App.Current.State.AllResources.Count;
        CountText.Text = $"显示 {list.Count} / {total} 条";
        OnlineCountText.Text = $"{App.Current.State.OnlineTunnelCount} 条在线";
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        var canManage = App.Current.State.Config.IsConfigured && App.Current.Api.IsLoggedIn;
        DisconnectedPanel.Visibility = !canManage ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = canManage && total == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoResultsPanel.Visibility = canManage && total > 0 && list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TableScroller.Visibility = canManage && list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !IsLoaded) return;
        _filter = tag;
        ApplyFilter();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Current.State.Config.IsConfigured)
        {
            GoLaunch();
            return;
        }

        await OpenEditor(SelectedTunnelType(), null);
    }

    public async Task CreateTunnelFromShortcut()
    {
        if (!App.Current.State.Config.IsConfigured)
        {
            GoLaunch();
            return;
        }
        await OpenEditor(SelectedTunnelType(), null);
    }

    private string SelectedTunnelType() => _filter switch
    {
        "host" => "host",
        "udp" => "udp",
        "mix" => "mixProxy",
        "secret" => "secret",
        _ => "tcp"
    };

    private void Endpoint_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TunnelItem item } &&
            !string.IsNullOrWhiteSpace(item.DisplayEndpoint))
        {
            try
            {
                Clipboard.SetText(item.DisplayEndpoint);
                App.Current.State.AddLog("已复制服务入口：" + item.DisplayEndpoint);
            }
            catch (Exception ex)
            {
                App.Current.State.AddLog("复制服务入口失败：" + ex.Message);
            }
        }
        e.Handled = true;
    }
    private void GoLaunch_Click(object sender, RoutedEventArgs e) => GoLaunch();

    private void GoLaunch() => (Window.GetWindow(this) as MainWindow)?.Navigate("launch");

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TunnelItem item })
            await OpenEditor(item.TypeKey, item);
    }

    private async void Row_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not FrameworkElement { DataContext: TunnelItem item }) return;
        await OpenEditor(item.TypeKey, item);
    }

    private void Row_RightDown(object sender, MouseButtonEventArgs e)
    {
        // Reserved for a future context menu; keep event handler so the row remains interactive.
    }

    private async Task OpenEditor(string type, TunnelItem? item)
    {
        try
        {
            if (item?.TypeKey == "service")
            {
                MessageBox.Show(Window.GetWindow(this), "虚拟后端由客户端上报，不能在桌面端编辑。",
                    "NPS Pilot", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!App.Current.Api.IsLoggedIn)
            {
                var ok = await App.Current.Connection.TestAsync();
                if (!ok) return;
            }

            string? detail = null;
            if (item is not null)
            {
                Mouse.OverrideCursor = Cursors.Wait;
                detail = item.IsHost
                    ? await App.Current.Api.GetHostDetailAsync(item.Id)
                    : await App.Current.Api.GetTunnelDetailAsync(item.Id);
            }

            var window = new TunnelEditorWindow(type, App.Current.State.Config.ClientId, item, detail)
            {
                Owner = Window.GetWindow(this)
            };
            if (window.ShowDialog() == true)
                await App.Current.Connection.RefreshAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "读取隧道详情失败：" + ex.Message, "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            ApplyFilter();
        }
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TunnelItem item }) return;
        try
        {
            var start = !item.IsActive;
            await App.Current.Api.ToggleTunnelAsync(item, start);
            await App.Current.Connection.RefreshAsync();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "操作失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: TunnelItem item }) return;
        var result = MessageBox.Show(Window.GetWindow(this),
            $"确定删除“{item.Name}”吗？该操作会立即断开使用此隧道的连接。", "删除隧道",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        try
        {
            await App.Current.Api.DeleteTunnelAsync(item);
            await App.Current.Connection.RefreshAsync();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Current.State.Config.IsConfigured)
        {
            GoLaunch();
            return;
        }
        await App.Current.Connection.RefreshAsync();
        ApplyFilter();
    }
}
