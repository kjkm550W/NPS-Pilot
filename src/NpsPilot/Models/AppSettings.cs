using NpsPilot.Infrastructure;

namespace NpsPilot.Models;

public sealed class AppSettings : ObservableObject
{
    private string _serverUrl = "";
    private string _username = "";
    private string _password = "";
    private string _vKey = "";
    private string _mode = "auto";
    private string _bridgeHost = "";
    private int _bridgePort = 8024;
    private string _bridgePath = "/ws";
    private string _bridgeOverride = "";
    private int _clientId;
    private string _clientRemark = "";
    private string _lastTestAt = "";
    private bool _allowInsecureTls;
    private bool _autoConnect;
    private bool _autoStartTunnelOnBoot;
    private bool _closeToTray = true;
    private bool _startMinimized;
    private bool _notifyExpiry = true;
    private bool _runAtLogin;
    private int _expiryReminderDays = 3;
    private int _autoCloseMinutes = 30;
    private string _themeMode = "system";
    private string _npcPath = "";
    private Dictionary<int, int> _p2pLocalPorts = new();

    public string ServerUrl { get => _serverUrl; set => SetProperty(ref _serverUrl, value); }
    public string Username { get => _username; set => SetProperty(ref _username, value); }
    public string Password { get => _password; set => SetProperty(ref _password, value); }
    public string VKey { get => _vKey; set => SetProperty(ref _vKey, value); }
    public string Mode { get => _mode; set => SetProperty(ref _mode, value); }
    public string BridgeHost { get => _bridgeHost; set => SetProperty(ref _bridgeHost, value); }
    public int BridgePort { get => _bridgePort; set => SetProperty(ref _bridgePort, value); }
    public string BridgePath { get => _bridgePath; set => SetProperty(ref _bridgePath, value); }
    public string BridgeOverride { get => _bridgeOverride; set => SetProperty(ref _bridgeOverride, value); }
    public int ClientId { get => _clientId; set => SetProperty(ref _clientId, value); }
    public string ClientRemark { get => _clientRemark; set => SetProperty(ref _clientRemark, value); }
    public string LastTestAt { get => _lastTestAt; set => SetProperty(ref _lastTestAt, value); }
    public bool AllowInsecureTls { get => _allowInsecureTls; set => SetProperty(ref _allowInsecureTls, value); }
    public bool AutoConnect { get => _autoConnect; set => SetProperty(ref _autoConnect, value); }
    public bool AutoStartTunnelOnBoot { get => _autoStartTunnelOnBoot; set => SetProperty(ref _autoStartTunnelOnBoot, value); }
    public bool CloseToTray { get => _closeToTray; set => SetProperty(ref _closeToTray, value); }
    public bool StartMinimized { get => _startMinimized; set => SetProperty(ref _startMinimized, value); }
    public bool NotifyExpiry { get => _notifyExpiry; set => SetProperty(ref _notifyExpiry, value); }
    public bool RunAtLogin { get => _runAtLogin; set => SetProperty(ref _runAtLogin, value); }
    public int ExpiryReminderDays
    {
        get => _expiryReminderDays;
        set => SetProperty(ref _expiryReminderDays, Math.Clamp(value, 1, 5));
    }
    public int AutoCloseMinutes
    {
        get => _autoCloseMinutes;
        set => SetProperty(ref _autoCloseMinutes, Math.Clamp(value, 0, 1440));
    }
    public string ThemeMode
    {
        get => _themeMode;
        set => SetProperty(ref _themeMode, string.IsNullOrWhiteSpace(value) ? "system" : value);
    }
    public string NpcPath { get => _npcPath; set => SetProperty(ref _npcPath, value); }
    public Dictionary<int, int> P2PLocalPorts
    {
        get => _p2pLocalPorts;
        set => _p2pLocalPorts = value ?? new Dictionary<int, int>();
    }

    public int GetP2PPort(int id)
        => _p2pLocalPorts.TryGetValue(id, out var port) && port is >= 1 and <= 65535 ? port : 2000;

    public void SetP2PPort(int id, int port)
    {
        if (port is >= 1 and <= 65535) _p2pLocalPorts[id] = port;
        else _p2pLocalPorts.Remove(id);
    }

    public string EffectivePassword => string.IsNullOrWhiteSpace(Password) ? VKey : Password;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ServerUrl) &&
        !string.IsNullOrWhiteSpace(VKey);

    public string ModeDisplay => ModeOptions.Find(Mode).Label;
    public string ModeHint => ModeOptions.Find(Mode).Description;

    public static IReadOnlyList<ModeOption> Modes { get; } = ModeOptions.All;
    public IReadOnlyList<ModeOption> ModeList => Modes;
    public IReadOnlyList<int> ReminderDayList { get; } = new[] { 1, 2, 3, 4, 5 };
    public string ThemeLabel => ThemeMode switch
    {
        "light" => "白天模式",
        "dark" => "暗夜模式",
        _ => "跟随系统"
    };

    public static class ModeOptions
    {
        public static readonly IReadOnlyList<ModeOption> All = new List<ModeOption>
        {
            new("auto", "自动", "依次尝试 TLS / QUIC / WSS / HTTPS，推荐"),
            new("tls", "TLS", "加密 TCP，兼容性最好"),
            new("wss", "WSS", "WebSocket over TLS，可过 CDN / 反代"),
            new("http", "HTTP", "HTTP 载体，适合明文反代"),
            new("https", "HTTPS", "HTTPS / HTTP2 载体"),
            new("tcp", "TCP", "明文 TCP，速度优先"),
            new("ws", "WS", "WebSocket 明文载体"),
            new("quic", "QUIC", "UDP + QUIC，低延迟")
        };

        public static ModeOption Find(string? key)
            => All.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }
}

public sealed record ModeOption(string Key, string Label, string Description);
