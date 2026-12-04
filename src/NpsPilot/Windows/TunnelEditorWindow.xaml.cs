using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using NpsPilot.Infrastructure;
using NpsPilot.Models;
using NpsPilot.Services;

namespace NpsPilot.Windows;

public partial class TunnelEditorWindow : Window
{
    private readonly TunnelItem? _item;
    private readonly bool _loading = true;

    public TunnelDraft Draft { get; }

    public TunnelEditorWindow(string type, int clientId, TunnelItem? item, string? detailJson)
    {
        InitializeComponent();
        WindowCorners.Attach(this, 14);
        var work = SystemParameters.WorkArea;
        Width = Math.Min(810, Math.Max(680, work.Width - 60));
        Height = Math.Min(790, Math.Max(560, work.Height - 60));
        MinWidth = Math.Min(680, Width);
        MinHeight = Math.Min(560, Height);

        _item = item;
        Draft = item is null ? TunnelDraft.CreateNew(type, clientId) : TunnelDraft.FromItem(item, detailJson);

        var choices = new List<TypeChoice>
        {
            new("host", "域名转发"),
            new("tcp", "TCP 隧道"),
            new("udp", "UDP 隧道"),
            new("mixProxy", "混合代理"),
            new("secret", "点对点访问")
        };
        if (!choices.Any(c => c.Tag == Draft.Type))
            choices.Add(new TypeChoice(Draft.Type, Draft.TypeLabel));

        TypeCombo.ItemsSource = choices;
        DataContext = Draft;
        TypeCombo.SelectedValue = Draft.Type;
        TypeCombo.IsEnabled = item is null;
        ClientText.Text = $"#{Draft.ClientId}  {App.Current.State.Config.ClientRemark}".Trim();

        _loading = false;
        ApplyType();
        Loaded += (_, _) => HookFirstClickCaret();
    }

    private bool IsNew => _item is null;

    private void HookFirstClickCaret()
    {
        foreach (var box in FindVisualChildren<System.Windows.Controls.TextBox>(this))
        {
            box.PreviewMouseLeftButtonDown -= FirstClickCaret;
            box.PreviewMouseLeftButtonDown += FirstClickCaret;
        }
    }

    private static void FirstClickCaret(object sender, MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox box || box.IsKeyboardFocusWithin) return;
        var index = box.GetCharacterIndexFromPoint(e.GetPosition(box), true);
        if (index < 0) index = box.Text.Length;
        box.Focus();
        box.CaretIndex = Math.Clamp(index, 0, box.Text.Length);
        box.SelectionLength = 0;
        e.Handled = true;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualChildren<T>(child)) yield return nested;
        }
    }

    private void ApplyType()
    {
        var host = Draft.IsHost;
        var port = Draft.IsTcp || Draft.IsUdp;
        var mixed = Draft.IsMixed;
        var p2p = Draft.IsP2P;

        DomainPanel.Visibility = host ? Visibility.Visible : Visibility.Collapsed;
        PortPanel.Visibility = port ? Visibility.Visible : Visibility.Collapsed;
        MixedPanel.Visibility = mixed ? Visibility.Visible : Visibility.Collapsed;
        P2PPanel.Visibility = p2p ? Visibility.Visible : Visibility.Collapsed;
        PortPanelTitle.Text = Draft.IsUdp ? "UDP 隧道" : "TCP 隧道";
        PortBox.IsEnabled = !IsNew;
        MixedPortBox.IsEnabled = !IsNew;
        var portHint = IsNew ? "创建时由服务端自动分配，保存后可在编辑中修改。" : "编辑时可以修改服务端端口。";
        PortBox.ToolTip = portHint;
        MixedPortBox.ToolTip = portHint;

        TitleText.Text = IsNew ? "新建 " + Draft.TypeLabel : "编辑 " + Draft.TypeLabel;
        SubtitleText.Text = IsNew ? "填写参数并保存到 nps 服务端" : $"隧道 #{Draft.Id} · 修改后立即下发";
    }

    private void Type_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loading || TypeCombo.SelectedValue is not string type) return;
        Draft.Type = type;
        ApplyType();
    }

    private void GeneratePassword_Click(object sender, RoutedEventArgs e)
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(24);
        Draft.Password = new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
        OnPropertyChanged(nameof(Draft.Password));
    }

    private void OnPropertyChanged(string name)
    {
        // TunnelDraft is intentionally a plain form model; re-apply the binding source.
        var binding = System.Windows.Data.BindingOperations.GetBindingExpression(
            FindPasswordBox(), System.Windows.Controls.TextBox.TextProperty);
        binding?.UpdateTarget();
    }

    private System.Windows.Controls.TextBox? FindPasswordBox()
        => FindVisualChild<System.Windows.Controls.TextBox>(this, tb => tb.Tag as string == "自动生成");

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match && predicate(match)) return match;
            var nested = FindVisualChild(child, predicate);
            if (nested is not null) return nested;
        }
        return null;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = "";
        if (!Validate(out var error))
        {
            ErrorText.Text = error;
            return;
        }

        SaveButton.IsEnabled = false;
        SaveButton.Content = "保存中…";
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var form = Draft.BuildForm();
            if (Draft.ClientId <= 0)
                throw new InvalidOperationException("客户端 ID 无效，请先在启动页完成连接测试。");

            if (Draft.IsP2P && string.IsNullOrWhiteSpace(Draft.Password))
            {
                Draft.Password = Guid.NewGuid().ToString("N")[..24];
                form["password"] = Draft.Password;
            }

            var document = IsNew
                ? await App.Current.Api.AddTunnelAsync(form, Draft.IsHost)
                : await App.Current.Api.EditTunnelAsync(form, Draft.IsHost);
            document.Dispose();
            App.Current.State.AddLog($"{(IsNew ? "创建" : "修改")}隧道成功：{Draft.TypeLabel} / {Draft.Name}");
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            AppLog.WriteException("tunnel-save", ex);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            SaveButton.IsEnabled = true;
            SaveButton.Content = "保存隧道";
        }
    }

    private bool Validate(out string error)
    {
        error = "";
        if (Draft.ClientId <= 0)
        {
            error = "客户端 ID 无效，请重新连接服务器。";
            return false;
        }

        if (Draft.IsHost)
        {
            if (string.IsNullOrWhiteSpace(Draft.Host))
            {
                error = "请填写访问域名。";
                return false;
            }
            if (Draft.Host.Contains("://", StringComparison.Ordinal) || Draft.Host.Contains('/'))
            {
                error = "访问域名只填写主机名，例如 nas.example.com。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(Draft.Target))
            {
                error = "请填写内网目标地址。";
                return false;
            }
            return true;
        }

        if (Draft.IsTcp || Draft.IsUdp)
        {
            if (string.IsNullOrWhiteSpace(Draft.Target))
            {
                error = "请填写内网目标地址。";
                return false;
            }
            if (!ValidatePort(Draft.Port, allowRange: true, out error)) return false;
        }

        if (Draft.IsMixed)
        {
            if (!Draft.EnableHttp && !Draft.EnableSocks5)
            {
                error = "混合代理至少需要启用 HTTP 或 SOCKS5 其中一项。";
                return false;
            }
            if (!ValidatePort(Draft.Port, allowRange: false, out error)) return false;
            if (!string.IsNullOrWhiteSpace(Draft.Auth) &&
                Draft.Auth.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Any(line => !line.Contains('=')))
            {
                error = "代理认证格式应为每行“账号=密码”。";
                return false;
            }
        }

        if (Draft.IsP2P && !string.IsNullOrWhiteSpace(Draft.Target))
        {
            // A default target is optional; keep free-form but avoid obvious typos.
            if (!Draft.Target.Contains(':') && !int.TryParse(Draft.Target, out _))
            {
                error = "点对点默认目标应写成 ip:端口，或留空由访问端指定。";
                return false;
            }
        }

        foreach (var (value, label) in new[]
                 {
                     (Draft.FlowLimit, "流量限制"),
                     (Draft.UploadLimit, "上行限速"),
                     (Draft.DownloadLimit, "下行限速"),
                     (Draft.MaxConn, "最大连接数")
                 })
        {
            if (!string.IsNullOrWhiteSpace(value) && (!long.TryParse(value, out var number) || number < 0))
            {
                error = $"{label}必须是非负整数。";
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(Draft.AclMode) && !new[] { "0", "1", "2" }.Contains(Draft.AclMode))
        {
            error = "目标访问控制取值无效。";
            return false;
        }

        return true;
    }

    private static bool ValidatePort(string port, bool allowRange, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(port)) return true;
        if (allowRange && Regex.IsMatch(port, @"^\s*\d{1,5}(-\d{1,5})?(\s*,\s*\d{1,5}(-\d{1,5})?)*\s*$"))
        {
            foreach (var single in port.Split(','))
            {
                var part = single.Trim();
                if (part.Contains('-'))
                {
                    var bounds = part.Split('-');
                    if (!int.TryParse(bounds[0], out var low) || !int.TryParse(bounds[1], out var high) ||
                        low < 0 || high > 65535 || low > high)
                    {
                        error = "端口范围无效。";
                        return false;
                    }
                }
                else if (!int.TryParse(part, out var value) || value > 65535)
                {
                    error = "端口无效，应在 0-65535 之间。";
                    return false;
                }
            }
            return true;
        }

        if (!allowRange && int.TryParse(port.Trim(), out var singlePort) && singlePort is >= 0 and <= 65535)
            return true;

        error = allowRange
            ? "端口格式应为 8080、8000-8100 或逗号分隔的组合。"
            : "端口应为 0-65535 的整数（0 表示自动分配）。";
        return false;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private sealed record TypeChoice(string Tag, string Label)
    {
        public override string ToString() => Label;
    }
}
