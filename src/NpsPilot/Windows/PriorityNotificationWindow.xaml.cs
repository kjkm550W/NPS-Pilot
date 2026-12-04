using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace NpsPilot.Windows;

public partial class PriorityNotificationWindow : Window
{
    private readonly DispatcherTimer _timer;

    public PriorityNotificationWindow(string title, string message)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _timer.Tick += (_, _) => Close();
        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 18;
            Top = work.Bottom - ActualHeight - 18;
            _timer.Start();
        };
    }

    private void Notification_Click(object sender, MouseButtonEventArgs e)
    {
        if (FindButton(e.OriginalSource as DependencyObject) is not null) return;
        App.Current.ShowMainWindow();
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        Close();
    }

    private static Button? FindButton(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is Button button) return button;
            if (element is FrameworkContentElement content) element = content.Parent;
            else if (element is Visual || element is Visual3D) element = VisualTreeHelper.GetParent(element);
            else return null;
        }
        return null;
    }
}
