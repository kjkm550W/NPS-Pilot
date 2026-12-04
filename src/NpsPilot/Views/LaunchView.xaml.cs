using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using NpsPilot.Infrastructure;
using NpsPilot.Models;

namespace NpsPilot.Views;

public partial class LaunchView : UserControl
{
    private readonly Dictionary<string, RadioButton> _modeButtons;
    private bool _syncingMode;

    public LaunchView()
    {
        InitializeComponent();
        DataContext = App.Current.State;
        _modeButtons = new Dictionary<string, RadioButton>
        {
            ["auto"] = ModeAuto,
            ["tls"] = ModeTls,
            ["wss"] = ModeWss,
            ["http"] = ModeHttp,
            ["https"] = ModeHttps,
            ["tcp"] = ModeTcp,
            ["ws"] = ModeWs,
            ["quic"] = ModeQuic
        };

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PasswordInput.Password = App.Current.State.Config.Password;
        UpdatePasswordPlaceholder();
        SyncMode();
        App.Current.State.PropertyChanged += StateOnPropertyChanged;
        App.Current.State.Config.PropertyChanged += ConfigOnPropertyChanged;
        ScrollLogToEnd();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        App.Current.State.PropertyChanged -= StateOnPropertyChanged;
        App.Current.State.Config.PropertyChanged -= ConfigOnPropertyChanged;
    }

    private void StateOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Services.AppState.LogText))
            Dispatcher.BeginInvoke(ScrollLogToEnd, DispatcherPriority.ContextIdle);
    }

    private void ScrollLogToEnd()
    {
        if (!LogBox.IsLoaded) return;
        LogBox.UpdateLayout();
        LogBox.SelectionStart = LogBox.Text.Length;
        LogBox.SelectionLength = 0;
        LogBox.ScrollToEnd();
    }
    private void ConfigOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Models.AppSettings.Mode)) SyncMode();
    }

    private void SyncMode()
    {
        _syncingMode = true;
        try
        {
            var mode = AppSettings.ModeOptions.Find(App.Current.State.Config.Mode).Key;
            if (_modeButtons.TryGetValue(mode, out var button)) button.IsChecked = true;
        }
        finally
        {
            _syncingMode = false;
        }
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingMode || sender is not RadioButton { Tag: string mode }) return;
        App.Current.State.Config.Mode = mode;
    }

    private void Password_Changed(object sender, RoutedEventArgs e)
    {
        if (App.Current?.State is null) return;
        App.Current.State.Config.Password = PasswordInput.Password;
        UpdatePasswordPlaceholder();
    }

    private void UpdatePasswordPlaceholder()
        => PasswordPlaceholder.Visibility = string.IsNullOrEmpty(PasswordInput.Password)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private async void Test_Click(object sender, RoutedEventArgs e)
        => await App.Current.Connection.TestAsync();

    private async void Connect_Click(object sender, RoutedEventArgs e)
        => await App.Current.Connection.ConnectAsync();

    private async void Stop_Click(object sender, RoutedEventArgs e)
        => await App.Current.Connection.StopAsync();

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
        => (Window.GetWindow(this) as MainWindow)?.Navigate("settings");

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.SettingsStore.Save(App.Current.State.Config))
        {
            App.Current.State.AddLog("连接设置已保存。");
            App.Current.ShowTrayNotification("NPS Pilot", "连接设置已保存。");
        }
        else
        {
            MessageBox.Show(Window.GetWindow(this), "保存设置失败，请检查程序数据目录的写入权限。", "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BrowseNpc_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 npc.exe",
            Filter = "npc 客户端 (npc.exe)|npc.exe|可执行文件 (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            App.Current.State.Config.NpcPath = dialog.FileName;
    }

    private void OpenCore_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.CoreDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{AppPaths.CoreDirectory}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "打开目录失败：" + ex.Message, "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        var text = App.Current.State.LogText;
        if (string.IsNullOrWhiteSpace(text)) return;
        try { Clipboard.SetText(text); }
        catch { /* ignored */ }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => App.Current.State.ClearLog();
}
