using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NpsPilot.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (!App.Current.State.Config.IsConfigured) return;
            App.Current.Connection.StartPolling();
            await App.Current.Connection.RefreshAsync();
        };
    }

    private void Navigate(string page)
        => (Window.GetWindow(this) as MainWindow)?.Navigate(page);

    private void HeroAction_Click(object sender, RoutedEventArgs e)
        => Navigate(App.Current.State.HeroActionPage);

    private void GoLaunch_Click(object sender, RoutedEventArgs e) => Navigate("launch");
    private void GoTunnels_Click(object sender, RoutedEventArgs e) => Navigate("tunnels");

    private void TunnelRow_Click(object sender, MouseButtonEventArgs e) => Navigate("tunnels");

    private async void Refresh_Click(object sender, RoutedEventArgs e)
        => await App.Current.Connection.RefreshAsync();

    private async void Test_Click(object sender, RoutedEventArgs e)
        => await App.Current.Connection.TestAsync();

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.State.IsNpcRunning)
            await App.Current.Connection.StopAsync();
        else
            await App.Current.Connection.ConnectAsync();
    }
}
