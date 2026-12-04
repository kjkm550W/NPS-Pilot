using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using NpsPilot.Infrastructure;
using NpsPilot.Models;
using NpsPilot.Services;

namespace NpsPilot.Views;

public partial class SettingsView : UserControl
{
    private bool _loading = true;

    public SettingsView()
    {
        InitializeComponent();
        DataContext = App.Current.State;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            LoadSettings();
        };
        Unloaded += (_, _) => { ThemeManager.ThemeChanged -= OnThemeChanged; Save(); };
    }

    private void LoadSettings()
    {
        _loading = true;
        try
        {
            var config = App.Current.State.Config;

            // Keep the Run key in sync with the saved preference, including moved installations.
            if (config.RunAtLogin && !StartupService.IsEnabled())
                StartupService.SetEnabled(true, out _);

            RunAtLoginToggle.IsChecked = config.RunAtLogin;
            AutoStartTunnelToggle.IsChecked = config.AutoStartTunnelOnBoot;
            AutoConnectToggle.IsChecked = config.AutoConnect;
            StartMinimizedToggle.IsChecked = config.StartMinimized;
            CloseToTrayToggle.IsChecked = config.CloseToTray;
            NotifyExpiryToggle.IsChecked = config.NotifyExpiry;
            SelectAutoClose(config.AutoCloseMinutes);

            ReminderDaysBox.ItemsSource = config.ReminderDayList;
            ReminderDaysBox.SelectedItem = config.ExpiryReminderDays;

            ThemeLight.IsChecked = config.ThemeMode == "light";
            ThemeDark.IsChecked = config.ThemeMode == "dark";
            ThemeSystem.IsChecked = config.ThemeMode is not ("light" or "dark");
            UpdateEffectiveThemeText();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnThemeChanged()
    {
        if (Dispatcher.CheckAccess()) UpdateEffectiveThemeText();
        else Dispatcher.BeginInvoke(UpdateEffectiveThemeText);
    }

    private void UpdateEffectiveThemeText()
    {
        var config = App.Current.State.Config;
        var effective = ThemeManager.IsDark ? "暗夜模式" : "白天模式";
        EffectiveThemeText.Text = config.ThemeMode == "system"
            ? $"当前生效：{effective}（跟随 Windows 系统设置）"
            : $"当前生效：{effective}";
    }

    private void RunAtLogin_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var config = App.Current.State.Config;
        var enabled = RunAtLoginToggle.IsChecked == true;
        if (!StartupService.SetEnabled(enabled, out var error))
        {
            _loading = true;
            RunAtLoginToggle.IsChecked = config.RunAtLogin;
            _loading = false;
            MessageBox.Show(Window.GetWindow(this), "设置开机自启动失败：" + error, "NPS Pilot",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        config.RunAtLogin = enabled;
        Save();
    }

    private void SettingToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var config = App.Current.State.Config;
        if (ReferenceEquals(sender, AutoStartTunnelToggle)) config.AutoStartTunnelOnBoot = AutoStartTunnelToggle.IsChecked == true;
        else if (ReferenceEquals(sender, AutoConnectToggle)) config.AutoConnect = AutoConnectToggle.IsChecked == true;
        else if (ReferenceEquals(sender, StartMinimizedToggle)) config.StartMinimized = StartMinimizedToggle.IsChecked == true;
        else if (ReferenceEquals(sender, CloseToTrayToggle)) config.CloseToTray = CloseToTrayToggle.IsChecked == true;
        else if (ReferenceEquals(sender, NotifyExpiryToggle)) config.NotifyExpiry = NotifyExpiryToggle.IsChecked == true;
        Save();
    }

    private void SelectAutoClose(int minutes)
    {
        foreach (System.Windows.Controls.ComboBoxItem item in AutoCloseBox.Items)
        {
            if (string.Equals(item.Tag as string, minutes.ToString(), StringComparison.Ordinal))
            {
                AutoCloseBox.SelectedItem = item;
                return;
            }
        }
        AutoCloseBox.SelectedIndex = 2;
    }

    private void AutoClose_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AutoCloseBox.SelectedItem is not System.Windows.Controls.ComboBoxItem { Tag: string tag }) return;
        if (!int.TryParse(tag, out var minutes)) return;
        App.Current.State.Config.AutoCloseMinutes = minutes;
        Save();
    }

    private void ReminderDays_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ReminderDaysBox.SelectedItem is not int days) return;
        App.Current.State.Config.ExpiryReminderDays = days;
        Save();
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string mode }) return;
        var config = App.Current.State.Config;
        if (string.Equals(config.ThemeMode, mode, StringComparison.OrdinalIgnoreCase)) return;
        config.ThemeMode = mode;
        Save();
        UpdateEffectiveThemeText();
        App.Current.ApplyTheme(rebuildWindow: false);
    }

    private void TestNotification_Click(object sender, RoutedEventArgs e)
    {
        App.Current.ShowTrayNotification("NPS Pilot 测试通知",
            $"如果客户端剩余时间低于 {App.Current.State.Config.ExpiryReminderDays} 天，将以这种形式提醒你。");
    }

    private void GoAbout_Click(object sender, RoutedEventArgs e)
        => (Window.GetWindow(this) as MainWindow)?.Navigate("about");

    private void OpenInstallDir_Click(object sender, RoutedEventArgs e) => OpenFolder(AppContext.BaseDirectory);

    private void OpenData_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.DataRoot);

    private void OpenCore_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.CoreDirectory);
        OpenFolder(AppPaths.CoreDirectory);
    }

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

    private static void Save() => App.Current.SettingsStore.Save(App.Current.State.Config);
}
