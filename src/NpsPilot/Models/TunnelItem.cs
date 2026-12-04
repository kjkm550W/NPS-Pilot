using System.Text.Json;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NpsPilot.Models;

public sealed class TunnelItem : Infrastructure.ObservableObject
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public string ClientRemark { get; set; } = "";
    public string TypeKey { get; set; } = "tcp";
    public string Name { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string ServerHost { get; set; } = "";
    public string AccessKey { get; set; } = "";
    public bool P2PConnected { get; private set; }
    private string _p2pLocalPortText = "2000";

    public string P2PLocalPortText
    {
        get => _p2pLocalPortText;
        set
        {
            if (!SetProperty(ref _p2pLocalPortText, value ?? "")) return;
            Raise(nameof(P2PEndpoint));
        }
    }

    public int EffectiveP2PPort
        => int.TryParse(P2PLocalPortText?.Trim(), out var port) && port is >= 1 and <= 65535 ? port : 2000;

    public string P2PEndpoint => $"127.0.0.1:{EffectiveP2PPort}";

    public bool TryGetP2PPort(out int port)
    {
        var text = P2PLocalPortText?.Trim() ?? "";
        if (text.Length == 0)
        {
            port = 2000;
            return true;
        }
        return int.TryParse(text, out port) && port is >= 1 and <= 65535;
    }

    public void SetP2PConnected(bool connected)
    {
        if (P2PConnected == connected) return;
        P2PConnected = connected;
        Raise(nameof(P2PConnected), nameof(P2PButtonText));
    }

    public string DisplayEndpoint
    {
        get
        {
            var endpoint = Endpoint?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(ServerHost))
                return endpoint;
            var host = ServerHost.Trim();
            if (host.Contains(':') && !host.StartsWith("[")) host = "[" + host + "]";
            if (endpoint.StartsWith("0.0.0.0:", StringComparison.Ordinal))
                return host + endpoint[7..];
            if (endpoint.StartsWith("[::]:", StringComparison.Ordinal))
                return host + endpoint[4..];
            if (endpoint.StartsWith(":", StringComparison.Ordinal))
                return host + endpoint;
            return endpoint is "0.0.0.0" or "[::]" or "::" ? host : endpoint;
        }
    }
    public string TargetText { get; set; } = "";
    public string StatusText { get; set; } = "";
    public bool IsActive { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int NowConnections { get; set; }
    public long UploadRate { get; set; }
    public long DownloadRate { get; set; }
    public long TotalTraffic { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string Scheme { get; set; } = "";
    public string RawJson { get; set; } = "";
    public bool IsHost => TypeKey == "host";
    public bool P2PButtonEnabled { get; private set; } = true;
    public string P2PButtonText => P2PConnected ? "断开" : "连接";

    public void SetP2PEnabled(bool enabled)
    {
        P2PButtonEnabled = enabled;
        Raise(nameof(P2PButtonEnabled), nameof(P2PButtonText));
    }

    public void CopyFrom(TunnelItem other)
    {
        ClientId = other.ClientId;
        ClientRemark = other.ClientRemark;
        TypeKey = other.TypeKey;
        Name = other.Name;
        Endpoint = other.Endpoint;
        ServerHost = other.ServerHost;
        AccessKey = other.AccessKey;
        TargetText = other.TargetText;
        StatusText = other.StatusText;
        IsActive = other.IsActive;
        IsEnabled = other.IsEnabled;
        NowConnections = other.NowConnections;
        UploadRate = other.UploadRate;
        DownloadRate = other.DownloadRate;
        TotalTraffic = other.TotalTraffic;
        ExpiresAt = other.ExpiresAt;
        Scheme = other.Scheme;
        RawJson = other.RawJson;
        Raise(nameof(Id), nameof(ClientId), nameof(ClientRemark), nameof(TypeKey), nameof(Name), nameof(Endpoint),
            nameof(TargetText), nameof(StatusText), nameof(IsActive), nameof(IsEnabled), nameof(NowConnections),
            nameof(UploadRate), nameof(DownloadRate), nameof(TotalTraffic), nameof(ExpiresAt), nameof(Scheme),
            nameof(DisplayEndpoint), nameof(IsHost), nameof(P2PButtonText), nameof(TypeLabel), nameof(TypeBrush), nameof(TypeSoftBrush), nameof(StatusBrush),
            nameof(SpeedText), nameof(ConnectionsText), nameof(TrafficText), nameof(ExpiryText), nameof(DetailLine));
    }

    public void RefreshTheme() => Raise(nameof(TypeBrush), nameof(TypeSoftBrush));

    public string TypeLabel => TypeKey switch
    {
        "host" => "域名转发",
        "tcp" => "TCP",
        "udp" => "UDP",
        "mixProxy" => "混合代理",
        "secret" => "点对点",
        "service" => "虚拟后端",
        _ => TypeKey.ToUpperInvariant()
    };

    public Brush TypeBrush
    {
        get
        {
            var dark = Infrastructure.ThemeManager.IsDark;
            return TypeKey switch
            {
                "host" => Frozen(dark ? "#C4B5FD" : "#7C3AED"),
                "tcp" => Frozen(dark ? "#93C5FD" : "#2563EB"),
                "udp" => Frozen(dark ? "#5EEAD4" : "#0891B2"),
                "mixProxy" => Frozen(dark ? "#FBBF24" : "#D97706"),
                "secret" => Frozen(dark ? "#6EE7B7" : "#059669"),
                _ => Frozen(dark ? "#9CAFC6" : "#64748B")
            };
        }
    }

    public Brush TypeSoftBrush
    {
        get
        {
            var dark = Infrastructure.ThemeManager.IsDark;
            return TypeKey switch
            {
                "host" => Frozen(dark ? "#2A1F45" : "#F3EDFF"),
                "tcp" => Frozen(dark ? "#16294A" : "#EAF2FF"),
                "udp" => Frozen(dark ? "#0F2C2B" : "#E5F8FC"),
                "mixProxy" => Frozen(dark ? "#3A2A14" : "#FFF4E3"),
                "secret" => Frozen(dark ? "#0F2C25" : "#E7F8F1"),
                _ => Frozen(dark ? "#1B2A40" : "#F1F5F9")
            };
        }
    }

    public Brush StatusBrush => IsActive ? Frozen("#10B981") : Frozen("#94A3B8");

    public string SpeedText => UploadRate + DownloadRate <= 0
        ? "无流量"
        : $"↑ {ClientSnapshot.FormatBytes(UploadRate)}/s  ↓ {ClientSnapshot.FormatBytes(DownloadRate)}/s";

    public string ConnectionsText => $"{NowConnections} 连接";
    public string TrafficText => ClientSnapshot.FormatBytes(TotalTraffic);

    public string ExpiryText
    {
        get
        {
            if (ExpiresAt is null) return "";
            var left = ExpiresAt.Value - DateTimeOffset.Now;
            return left <= TimeSpan.Zero ? "已到期" : $"剩 {(int)Math.Ceiling(left.TotalDays)} 天";
        }
    }

    public string DetailLine
    {
        get
        {
            var target = string.IsNullOrWhiteSpace(TargetText) ? "—" : TargetText.Replace("\r", "").Split('\n')[0];
            return $"{Endpoint}  →  {target}";
        }
    }

    public static TunnelItem FromTunnel(JsonElement e)
    {
        var mode = Json.Str(e, "Mode");
        var ports = Json.Str(e, "Ports");
        var port = Json.Int(e, "Port");
        var host = Json.Str(e, "ServerIp");
        if (string.IsNullOrWhiteSpace(host)) host = "0.0.0.0";
        var endpoint = mode is "tcp" or "udp" or "mixProxy"
            ? $"{host}:{(string.IsNullOrWhiteSpace(ports) ? port.ToString() : ports)}"
            : mode == "secret" ? "P2P 专属通道" : mode;

        var target = Json.Str(e, "TargetAddr");
        if (string.IsNullOrWhiteSpace(target) && Json.Obj(e, "Target") is { } targetObj)
            target = Json.Str(targetObj, "TargetStr");

        var status = Json.Bool(e, "Status", true);
        var running = Json.Bool(e, "RunStatus");
        var flow = Json.Obj(e, "Flow");
        var client = Json.Obj(e, "Client");

        return new TunnelItem
        {
            Id = Json.Int(e, "Id"),
            ClientId = client is null ? 0 : Json.Int(client.Value, "Id"),
            ClientRemark = client is null ? "" : Json.Str(client.Value, "Remark"),
            TypeKey = string.IsNullOrWhiteSpace(mode) ? "tcp" : mode,
            Name = Json.Str(e, "Remark") is { Length: > 0 } remark ? remark : $"{mode.ToUpperInvariant()} #{Json.Int(e, "Id")}",
            Endpoint = endpoint,
            TargetText = target,
            AccessKey = mode == "secret" ? Json.Str(e, "Password") : "",
            StatusText = !status ? "已停用" : running ? "运行中" : "已停止",
            IsActive = status && running,
            IsEnabled = status,
            NowConnections = (int)Json.Long(e, "NowConn"),
            UploadRate = Json.Long(e, "UploadRate"),
            DownloadRate = Json.Long(e, "DownloadRate"),
            TotalTraffic = flow is null ? 0 : Json.Long(flow.Value, "InletFlow") + Json.Long(flow.Value, "ExportFlow"),
            ExpiresAt = flow is null ? null : Json.ParseTime(Json.Str(flow.Value, "TimeLimit")),
            Scheme = "",
            RawJson = e.GetRawText()
        };
    }

    public static TunnelItem FromHost(JsonElement e)
    {
        var target = "";
        if (Json.Obj(e, "Target") is { } targetObj) target = Json.Str(targetObj, "TargetStr");
        var flow = Json.Obj(e, "Flow");
        var client = Json.Obj(e, "Client");
        var closed = Json.Bool(e, "IsClose");
        return new TunnelItem
        {
            Id = Json.Int(e, "Id"),
            ClientId = client is null ? 0 : Json.Int(client.Value, "Id"),
            ClientRemark = client is null ? "" : Json.Str(client.Value, "Remark"),
            TypeKey = "host",
            Name = Json.Str(e, "Remark") is { Length: > 0 } remark ? remark : Json.Str(e, "Host"),
            Endpoint = Json.Str(e, "Host"),
            TargetText = target,
            Scheme = Json.Str(e, "Scheme", "all"),
            StatusText = closed ? "已停用" : "运行中",
            IsActive = !closed,
            IsEnabled = !closed,
            NowConnections = (int)Json.Long(e, "NowConn"),
            TotalTraffic = flow is null ? 0 : Json.Long(flow.Value, "InletFlow") + Json.Long(flow.Value, "ExportFlow"),
            ExpiresAt = flow is null ? null : Json.ParseTime(Json.Str(flow.Value, "TimeLimit")),
            RawJson = e.GetRawText()
        };
    }

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
