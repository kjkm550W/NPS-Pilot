using System.Collections.ObjectModel;
using System.Linq;
using System.ComponentModel;
using System.Windows;
using NpsPilot.Infrastructure;
using NpsPilot.Models;

namespace NpsPilot.Services;

public sealed class AppState : ObservableObject
{
    private const int MaxLogLines = 100;
    private readonly Queue<string> _logLines = new();
    private ClientSnapshot? _client;
    private ConnectionPhase _phase = ConnectionPhase.Disconnected;
    private string _phaseDetail = "填写服务器信息后开始连接";
    private bool _isBusy;
    private string _busyText = "";
    private string _lastError = "";
    private int? _apiLatencyMs;
    private int? _bridgeLatencyMs;
    private int? _clientRttMs;
    private DateTime? _lastRefresh;
    private bool _isNpcRunning;
    private bool _isP2PConnected;
    private bool _testCompleted;
    private bool _testRunning;
    private bool _testHttpOk;
    private bool _testLoginOk;
    private bool _testClientOk;
    private bool _testBridgeOk;
    private string _testHttpText = "尚未测试";
    private string _testLoginText = "尚未登录";
    private string _testClientText = "尚未读取客户端";
    private string _testBridgeText = "尚未探测桥接端口";
    private string _testSummary = "点击“测试连接”验证地址、账号和客户端密钥。";
    private string _logText = "";
    private int _tunnelCount;
    private int _hostCount;
    private int _onlineTunnelCount;
    private string _coreVersion = "";
    private string _serverVersion = "";

    public AppState(AppSettings config)
    {
        Config = config;
        Config.PropertyChanged += ConfigOnPropertyChanged;
        Tunnels.CollectionChanged += (_, _) => NotifyTunnelDerived();
    }

    public string AppVersionText => $"v{AppInfo.Version}";
    public string CoreVersion { get => _coreVersion; private set { if (SetProperty(ref _coreVersion, value)) Raise(nameof(CoreVersionText), nameof(VersionConsistencyText), nameof(CoreVersionMatchesServer), nameof(CoreVersionDisplay)); } }
    public string ServerVersion { get => _serverVersion; private set { if (SetProperty(ref _serverVersion, value)) Raise(nameof(ServerVersionText), nameof(VersionConsistencyText), nameof(CoreVersionMatchesServer)); } }
    public string CoreVersionText => string.IsNullOrWhiteSpace(CoreVersion) ? "core 检测中" : $"core {CoreVersion}";
    public string CoreVersionDisplay => string.IsNullOrWhiteSpace(CoreVersion) ? "未检测" : CoreVersion;
    public string ServerVersionText => string.IsNullOrWhiteSpace(ServerVersion) ? "未知" : ServerVersion;
    public bool CoreVersionMatchesServer => VersionsEqual(CoreVersion, ServerVersion);
    public string VersionConsistencyText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(CoreVersion) || string.IsNullOrWhiteSpace(ServerVersion)) return "版本未知";
            return CoreVersionMatchesServer ? "版本一致" : "版本不一致";
        }
    }

    private static bool VersionsEqual(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        static string Normalize(string v)
        {
            v = v.Trim().TrimStart('v', 'V');
            var dash = v.IndexOfAny(new[] { '-', '+' });
            return dash >= 0 ? v[..dash] : v;
        }
        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
    }

    public void SetCoreVersion(string? version) => CoreVersion = version?.Trim() ?? "";
    public void SetServerVersion(string? version) => ServerVersion = version?.Trim() ?? "";

    public AppSettings Config { get; }
    public ObservableCollection<TunnelItem> Tunnels { get; } = new();
    public ObservableCollection<TunnelItem> Hosts { get; } = new();
    public ObservableCollection<TunnelItem> AllResources { get; } = new();

    public ClientSnapshot? Client
    {
        get => _client;
        private set
        {
            _client = value;
            NotifyClientDerived();
        }
    }

    public ConnectionPhase Phase
    {
        get => _phase;
        private set
        {
            if (!SetProperty(ref _phase, value)) return;
            Raise(nameof(PhaseText), nameof(PhaseDescription), nameof(IsOnline), nameof(HeroTitle),
                nameof(HeroSubtitle), nameof(HeroActionText), nameof(HeroActionPage), nameof(ClientStatusText),
                nameof(ShowConnectPrompt), nameof(ShowCreateTunnelPrompt), nameof(ShowTunnelList),
                nameof(ConnectButtonText), nameof(CanConnect));
        }
    }

    public string PhaseDetail
    {
        get => _phaseDetail;
        private set => SetProperty(ref _phaseDetail, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            Raise(nameof(TestButtonText), nameof(CanConnect), nameof(CanTest), nameof(CanStop));
        }
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public string LastError
    {
        get => _lastError;
        private set
        {
            if (!SetProperty(ref _lastError, value)) return;
            Raise(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(LastError);

    public int? ApiLatencyMs { get => _apiLatencyMs; private set { if (SetProperty(ref _apiLatencyMs, value)) Raise(nameof(LatencyText), nameof(LatencyCaption)); } }
    public int? BridgeLatencyMs { get => _bridgeLatencyMs; private set { if (SetProperty(ref _bridgeLatencyMs, value)) Raise(nameof(LatencyText), nameof(LatencyCaption)); } }
    public int? ClientRttMs { get => _clientRttMs; private set { if (SetProperty(ref _clientRttMs, value)) Raise(nameof(LatencyText), nameof(LatencyCaption)); } }

    public DateTime? LastRefresh
    {
        get => _lastRefresh;
        private set
        {
            if (!SetProperty(ref _lastRefresh, value)) return;
            Raise(nameof(LastRefreshText));
        }
    }

    public bool IsNpcRunning
    {
        get => _isNpcRunning;
        set
        {
            if (!SetProperty(ref _isNpcRunning, value)) return;
            Raise(nameof(NpcStateText), nameof(ConnectButtonText), nameof(SidebarConnectText), nameof(CanConnect),
                nameof(CanStop), nameof(CanTest), nameof(IsConfigEditable));
        }
    }

    public bool TestCompleted { get => _testCompleted; private set => SetProperty(ref _testCompleted, value); }
    public bool TestRunning { get => _testRunning; private set => SetProperty(ref _testRunning, value); }
    public bool TestHttpOk { get => _testHttpOk; private set { if (SetProperty(ref _testHttpOk, value)) Raise(nameof(TestHttpIcon)); } }
    public bool TestLoginOk { get => _testLoginOk; private set { if (SetProperty(ref _testLoginOk, value)) Raise(nameof(TestLoginIcon)); } }
    public bool TestClientOk { get => _testClientOk; private set { if (SetProperty(ref _testClientOk, value)) Raise(nameof(TestClientIcon)); } }
    public bool TestBridgeOk { get => _testBridgeOk; private set { if (SetProperty(ref _testBridgeOk, value)) Raise(nameof(TestBridgeIcon)); } }

    public string TestHttpText { get => _testHttpText; private set => SetProperty(ref _testHttpText, value); }
    public string TestLoginText { get => _testLoginText; private set => SetProperty(ref _testLoginText, value); }
    public string TestClientText { get => _testClientText; private set => SetProperty(ref _testClientText, value); }
    public string TestBridgeText { get => _testBridgeText; private set => SetProperty(ref _testBridgeText, value); }
    public string TestSummary { get => _testSummary; private set => SetProperty(ref _testSummary, value); }
    public string TestHttpIcon => TestHttpOk ? "✓" : TestRunning ? "…" : "○";
    public string TestLoginIcon => TestLoginOk ? "✓" : TestRunning ? "…" : "○";
    public string TestClientIcon => TestClientOk ? "✓" : TestRunning ? "…" : "○";
    public string TestBridgeIcon => TestBridgeOk ? "✓" : TestRunning ? "…" : "○";

    public string LogText { get => _logText; private set => SetProperty(ref _logText, value); }

    public int TunnelCount { get => _tunnelCount; private set => SetProperty(ref _tunnelCount, value); }
    public int HostCount { get => _hostCount; private set => SetProperty(ref _hostCount, value); }
    public int OnlineTunnelCount { get => _onlineTunnelCount; private set => SetProperty(ref _onlineTunnelCount, value); }

    public bool IsOnline => Client?.IsOnline == true;
    public bool IsP2PConnected => _isP2PConnected;
    public void SetP2PConnected(bool connected)
    {
        if (_isP2PConnected == connected) return;
        _isP2PConnected = connected;
        Raise(nameof(IsP2PConnected), nameof(CanConnect));
    }

    public bool HasTunnels => TunnelCount + HostCount > 0;
    public bool ShowConnectPrompt => !IsOnline;
    public bool ShowCreateTunnelPrompt => IsOnline && !HasTunnels;
    public bool ShowTunnelList => IsOnline && HasTunnels;
    public bool ExpiryWarning
    {
        get
        {
            if (Client?.ExpiresAt is not { } expiresAt) return false;
            return expiresAt - DateTimeOffset.Now <= TimeSpan.FromDays(Config.ExpiryReminderDays);
        }
    }

    public bool ShowExpiryBanner => ExpiryWarning;
    public bool IsConfigEditable => true;

    public string PhaseText => Phase switch
    {
        ConnectionPhase.Testing => "连接测试中",
        ConnectionPhase.Ready => "测试通过",
        ConnectionPhase.Connecting => "正在上线",
        ConnectionPhase.Online => "客户端在线",
        ConnectionPhase.Degraded => "连接不稳定",
        ConnectionPhase.Error => "连接异常",
        _ => IsOnline ? "客户端在线" : "未连接"
    };

    public string PhaseDescription => Phase switch
    {
        ConnectionPhase.Testing => "正在验证管理端登录与客户端信息",
        ConnectionPhase.Ready => "服务器与客户端配置校验通过",
        ConnectionPhase.Connecting => "npc 已启动，等待服务端确认上线",
        ConnectionPhase.Online => "nps 已确认客户端上线",
        ConnectionPhase.Degraded => "仍可重试，最近一次刷新失败",
        ConnectionPhase.Error => "请查看日志并重新连接",
        _ => IsOnline ? "nps 已确认客户端上线" : "填写服务器信息后开始连接"
    };

    public string ClientStatusText => IsOnline ? "在线" : Phase == ConnectionPhase.Connecting ? "上线中" : "离线";
    public string ClientNameText => Client?.DisplayName ?? "未读取客户端";
    public string ClientIpText => Client?.IpText ?? "—";
    public string ClientVersionText => string.IsNullOrWhiteSpace(Client?.Version) ? "—" : Client!.Version;
    public string ClientLocalIpText => Client?.LocalIpText ?? "—";
    public string ConnectionsText => Client?.ConnectionsText ?? "0 个连接";
    public string TrafficText => Client?.TrafficText ?? "0 B";
    public string FlowLimitText => Client?.FlowLimitText ?? "流量不限";
    public string UploadSpeedText => Client is null ? "0 B/s" : ClientSnapshot.FormatBytes((long)Client.UploadRate) + "/s";
    public string DownloadSpeedText => Client is null ? "0 B/s" : ClientSnapshot.FormatBytes((long)Client.DownloadRate) + "/s";
    public string SpeedCombinedText => Client is null
        ? "↑ 0 B/s   ↓ 0 B/s"
        : $"↑ {ClientSnapshot.FormatBytes((long)Client.UploadRate)}/s   ↓ {ClientSnapshot.FormatBytes((long)Client.DownloadRate)}/s";
    public string ExpiryText => Client?.ExpiryText ?? "连接后显示";
    public string ExpiryShort => Client?.ExpiryShort ?? "—";
    public string ExpiryBannerText
    {
        get
        {
            if (Client?.ExpiresAt is not { } expiresAt) return "";
            return expiresAt <= DateTimeOffset.Now
                ? "客户端已经到期，请及时续期。"
                : $"客户端将在 {Client.ExpiryText} 后到期（提前 {Config.ExpiryReminderDays} 天提醒），请及时续期。";
        }
    }
    public string NpcStateText => IsNpcRunning ? (IsOnline ? "客户端服务运行中" : "客户端服务启动中") : "客户端服务未启动";

    public string LatencyText
    {
        get
        {
            if (ClientRttMs is not null) return $"{ClientRttMs} ms";
            if (BridgeLatencyMs is not null) return $"{BridgeLatencyMs} ms";
            if (ApiLatencyMs is not null) return $"{ApiLatencyMs} ms";
            return "—";
        }
    }

    public string LatencyCaption => ClientRttMs is not null ? "服务端 → 客户端"
        : BridgeLatencyMs is not null ? "本机 → 桥接端口"
        : ApiLatencyMs is not null ? "本机 → 管理接口" : "尚未测量";

    public int ResourceCount => TunnelCount + HostCount;
    public string TunnelCountText => ResourceCount.ToString();
    public string OnlineTunnelText => $"{OnlineTunnelCount} 条在线";
    public string TunnelSummaryText
    {
        get
        {
            if (!HasTunnels) return "还没有隧道";
            return $"共 {ResourceCount} 条隧道 / 转发 · {OnlineTunnelCount} 条在线";
        }
    }

    public string LastRefreshText => LastRefresh is null ? "尚未刷新" : $"更新于 {LastRefresh:HH:mm:ss}";

    public string BridgeEndpointText => string.IsNullOrWhiteSpace(Config.BridgeHost)
        ? "尚未解析"
        : $"{Config.BridgeHost}:{Config.BridgePort}{Config.BridgePath}";

    public string ModeHint => Config.ModeHint;

    public string VKeyMasked
    {
        get
        {
            var key = Config.VKey;
            if (string.IsNullOrWhiteSpace(key)) return "未填写";
            if (key.Length <= 8) return new string('•', key.Length);
            return key[..3] + new string('•', Math.Min(12, key.Length - 6)) + key[^3..];
        }
    }

    public string ServerDisplay => string.IsNullOrWhiteSpace(Config.ServerUrl) ? "尚未配置服务器" : Config.ServerUrl;

    public string ConnectButtonText
    {
        get
        {
            if (IsNpcRunning) return IsOnline ? "已连接" : "正在上线…";
            return "启动连接";
        }
    }

    public string SidebarConnectText => IsNpcRunning ? "停止客户端" : "启动客户端";
    public string TestButtonText => TestRunning ? "测试中…" : "测试连接";
    public bool CanConnect => !IsBusy && !IsNpcRunning && !IsP2PConnected && Config.IsConfigured;
    public bool CanTest => !IsBusy && !TestRunning && Config.IsConfigured;
    public bool CanStop => IsNpcRunning || IsOnline;

    public string HeroTitle
    {
        get
        {
            if (IsOnline && HasTunnels) return "一切运行正常";
            if (IsOnline) return "客户端已成功上线";
            if (Phase is ConnectionPhase.Connecting or ConnectionPhase.Testing) return "正在连接服务器…";
            if (Phase == ConnectionPhase.Error) return "连接需要处理";
            if (Phase == ConnectionPhase.Ready) return "连接配置已就绪";
            return "开始连接你的 nps 服务器";
        }
    }

    public string HeroSubtitle
    {
        get
        {
            if (IsOnline && HasTunnels)
                return $"客户端在线，{OnlineTunnelCount} 个隧道 / 转发正在工作。所有数据已与服务端同步。";
            if (IsOnline)
                return "客户端已连接服务器，但还没有隧道。创建一条隧道，把内网服务发布出去。";
            if (Phase is ConnectionPhase.Connecting or ConnectionPhase.Testing)
                return "客户端进程已经启动，正在等待服务端确认上线状态。";
            if (Phase == ConnectionPhase.Error)
                return string.IsNullOrWhiteSpace(LastError) ? "连接失败，请到启动页查看详细日志。" : LastError;
            if (Phase == ConnectionPhase.Ready)
                return "地址、账号和 VKey 均已验证通过，点击启动即可让客户端上线。";
            return "填写管理地址与客户端 VKey，即可建立稳定、加密的内网穿透连接。";
        }
    }

    public string HeroActionText
    {
        get
        {
            if (IsOnline && HasTunnels) return "管理隧道";
            if (IsOnline) return "创建第一条隧道";
            if (Phase is ConnectionPhase.Connecting or ConnectionPhase.Testing or ConnectionPhase.Error) return "查看启动详情";
            return "去连接服务器";
        }
    }

    public string HeroActionPage
        => IsOnline && HasTunnels ? "tunnels" : IsOnline ? "tunnels" : "launch";

    public void SetPhase(ConnectionPhase phase, string? detail = null)
    {
        Phase = phase;
        if (detail is not null) PhaseDetail = detail;
    }

    public void SetBusy(bool busy, string text = "")
    {
        IsBusy = busy;
        BusyText = text;
    }

    public void SetError(string? error, bool phaseError = false)
    {
        LastError = error ?? "";
        if (phaseError) SetPhase(ConnectionPhase.Error, error ?? "连接异常");
    }

    public void SetClient(ClientSnapshot? client)
    {
        Client = client;
        if (client is not null) LastError = "";
        Raise(nameof(ShowExpiryBanner), nameof(ExpiryBannerText), nameof(ClientNameText));
    }

    public void SetLatencies(int? api, int? bridge, int? client)
    {
        ApiLatencyMs = api;
        BridgeLatencyMs = bridge;
        ClientRttMs = client;
    }

    public void SetTestRunning(bool running)
    {
        TestRunning = running;
        if (running)
        {
            TestCompleted = false;
            TestHttpOk = TestLoginOk = TestClientOk = TestBridgeOk = false;
            TestHttpText = "正在连接…";
            TestLoginText = "等待登录…";
            TestClientText = "等待读取客户端…";
            TestBridgeText = "等待探测桥接端口…";
            TestSummary = "正在验证服务器与客户端…";
            Raise(nameof(TestButtonText), nameof(CanTest), nameof(TestHttpIcon), nameof(TestLoginIcon),
                nameof(TestClientIcon), nameof(TestBridgeIcon));
        }
    }

    public void SetTestHttp(bool ok, string text)
    {
        TestHttpOk = ok; TestHttpText = text; Raise(nameof(TestHttpIcon));
    }

    public void SetTestLogin(bool ok, string text)
    {
        TestLoginOk = ok; TestLoginText = text; Raise(nameof(TestLoginIcon));
    }

    public void SetTestClient(bool ok, string text)
    {
        TestClientOk = ok; TestClientText = text; Raise(nameof(TestClientIcon));
    }

    public void SetTestBridge(bool ok, string text)
    {
        TestBridgeOk = ok; TestBridgeText = text; Raise(nameof(TestBridgeIcon));
    }

    public void CompleteTest(bool success, string summary)
    {
        TestRunning = false;
        TestCompleted = success;
        TestSummary = summary;
        Raise(nameof(TestButtonText), nameof(CanTest));
    }

    public void SetOnlineSummary(string summary) => TestSummary = summary;

    public void RefreshThemeBrushes()
    {
        foreach (var item in AllResources) item.RefreshTheme();
        Raise(nameof(IsOnline), nameof(PhaseText), nameof(PhaseDetail));
    }
    public void SetTunnels(IEnumerable<TunnelItem> tunnels, IEnumerable<TunnelItem> hosts)
    {
        var tunnelList = tunnels.ToList();
        var hostList = hosts.ToList();
        var serverHost = ExtractServerHost(Config.ServerUrl);
        foreach (var item in tunnelList.Concat(hostList)) item.ServerHost = serverHost;
        SyncCollection(Tunnels, tunnelList);
        SyncCollection(Hosts, hostList);
        SyncCollection(AllResources, tunnelList.Concat(hostList).ToList());
        NotifyTunnelDerived();
        Raise(nameof(IsP2PConnected), nameof(CanConnect));
    }

    private static string ExtractServerHost(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "";

    private static void SyncCollection(ObservableCollection<TunnelItem> target, IReadOnlyList<TunnelItem> desired)
    {
        var sameShape = target.Count == desired.Count;
        if (sameShape)
        {
            for (var i = 0; i < desired.Count; i++)
            {
                if (target[i].Id != desired[i].Id || target[i].TypeKey != desired[i].TypeKey)
                {
                    sameShape = false;
                    break;
                }
            }
        }

        if (sameShape)
        {
            for (var i = 0; i < desired.Count; i++)
                target[i].CopyFrom(desired[i]);
            return;
        }

        target.Clear();
        foreach (var item in desired) target.Add(item);
    }

    private void NotifyTunnelDerived()
    {
        TunnelCount = Tunnels.Count;
        HostCount = Hosts.Count;
        OnlineTunnelCount = Tunnels.Count(t => t.IsActive) + Hosts.Count(h => h.IsActive);
        Raise(nameof(HasTunnels), nameof(ShowConnectPrompt), nameof(ShowCreateTunnelPrompt), nameof(ShowTunnelList),
            nameof(ResourceCount), nameof(TunnelCountText), nameof(OnlineTunnelText), nameof(TunnelSummaryText),
            nameof(HeroTitle), nameof(HeroSubtitle), nameof(HeroActionText), nameof(HeroActionPage));
    }

    private void NotifyClientDerived()
    {
        Raise(nameof(IsOnline), nameof(ClientStatusText), nameof(ClientNameText), nameof(ClientIpText),
            nameof(ClientVersionText), nameof(ClientLocalIpText), nameof(ConnectionsText), nameof(TrafficText),
            nameof(FlowLimitText), nameof(UploadSpeedText), nameof(DownloadSpeedText), nameof(SpeedCombinedText),
            nameof(ExpiryText), nameof(ExpiryShort), nameof(ExpiryWarning), nameof(ExpiryBannerText),
            nameof(ShowExpiryBanner), nameof(ShowConnectPrompt), nameof(ShowCreateTunnelPrompt),
            nameof(ShowTunnelList), nameof(HeroTitle), nameof(HeroSubtitle), nameof(HeroActionText),
            nameof(HeroActionPage), nameof(CanStop), nameof(CanConnect), nameof(NpcStateText));
    }

    private void ConfigOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.ServerUrl) or nameof(AppSettings.Username) or
            nameof(AppSettings.Password) or nameof(AppSettings.VKey) or nameof(AppSettings.Mode) or
            nameof(AppSettings.BridgeOverride) or nameof(AppSettings.AllowInsecureTls))
        {
            TestCompleted = false;
            if (!TestRunning) TestSummary = "连接信息已更改，请重新测试。";
        }

        if (e.PropertyName == nameof(AppSettings.ExpiryReminderDays))
            Raise(nameof(ExpiryWarning), nameof(ShowExpiryBanner), nameof(ExpiryBannerText));

        Raise(nameof(CanConnect), nameof(CanTest), nameof(HeroTitle), nameof(HeroSubtitle),
            nameof(BridgeEndpointText), nameof(ModeHint), nameof(VKeyMasked), nameof(ServerDisplay));
    }

    public void SetLastRefresh(DateTime time) => LastRefresh = time;

    public void AddLog(string line) => AddLogs(new[] { line });

    public void AddLogs(IEnumerable<string> lines)
    {
        var app = Application.Current;
        var batch = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        if (batch.Length == 0) return;
        if (app is not null && !app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => AddLogs(batch));
            return;
        }

        var stamped = new List<string>(batch.Length);
        foreach (var line in batch)
        {
            var text = $"[{DateTime.Now:HH:mm:ss}] {line.TrimEnd()}";
            stamped.Add(text);
            _logLines.Enqueue(text);
            while (_logLines.Count > MaxLogLines) _logLines.Dequeue();
        }
        AppLog.WriteLines("ui", stamped);
        LogText = string.Join(Environment.NewLine, _logLines);
    }

    public void ClearLog()
    {
        _logLines.Clear();
        LogText = "";
    }
}
