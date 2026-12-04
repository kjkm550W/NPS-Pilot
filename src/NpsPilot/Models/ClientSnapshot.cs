using System.Globalization;
using System.Text.Json;

namespace NpsPilot.Models;

public sealed class ClientSnapshot
{
    public int Id { get; private set; }
    public string VerifyKey { get; private set; } = "";
    public string Remark { get; private set; } = "";
    public string Address { get; private set; } = "";
    public string LocalAddress { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string LastOnlineTime { get; private set; } = "";
    public string CreateTime { get; private set; } = "";
    public bool IsOnline { get; private set; }
    public bool Enabled { get; private set; } = true;
    public long UploadRate { get; private set; }
    public long DownloadRate { get; private set; }
    public long InletFlow { get; private set; }
    public long ExportFlow { get; private set; }
    public long FlowLimitMb { get; private set; }
    public long RateLimitKb { get; private set; }
    public int NowConnections { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public string LinkType { get; private set; } = "";
    public int? RttMs { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Remark) ? $"客户端 #{Id}" : Remark;
    public string IpText => string.IsNullOrWhiteSpace(Address) ? "—" : Address;
    public string LocalIpText => string.IsNullOrWhiteSpace(LocalAddress) ? "—" : LocalAddress;

    public string OnlineText => IsOnline ? "在线" : "离线";
    public string ExpiryText
    {
        get
        {
            if (ExpiresAt is null) return "不限时";
            var left = ExpiresAt.Value - DateTimeOffset.Now;
            if (left <= TimeSpan.Zero) return "已到期";
            if (left.TotalDays >= 1) return $"{(int)left.TotalDays} 天 {left.Hours} 小时";
            return $"{Math.Max(0, left.Hours)} 小时 {Math.Max(0, left.Minutes)} 分";
        }
    }

    public string ExpiryShort
    {
        get
        {
            if (ExpiresAt is null) return "永久";
            var left = ExpiresAt.Value - DateTimeOffset.Now;
            if (left <= TimeSpan.Zero) return "已到期";
            if (left.TotalDays >= 1) return $"{(int)Math.Floor(left.TotalDays)} 天";
            return $"{Math.Max(1, (int)Math.Ceiling(left.TotalHours))} 小时";
        }
    }

    public bool ExpiryWarning => ExpiresAt is not null && ExpiresAt.Value - DateTimeOffset.Now <= TimeSpan.FromDays(3);

    public string TrafficText => FormatBytes(InletFlow + ExportFlow);
    public string RateText => $"↑ {FormatBytes((long)UploadRate)}/s   ↓ {FormatBytes((long)DownloadRate)}/s";
    public string ConnectionsText => $"{NowConnections} 个连接";
    public string FlowLimitText => FlowLimitMb <= 0 ? "流量不限" : $"限额 {FlowLimitMb} MB";

    public static ClientSnapshot? FromJson(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var client = new ClientSnapshot
        {
            Id = Json.Int(e, "Id"),
            VerifyKey = Json.Str(e, "VerifyKey"),
            Remark = Json.Str(e, "Remark"),
            Address = Json.Str(e, "Addr"),
            LocalAddress = Json.Str(e, "LocalAddr"),
            Version = Json.Str(e, "Version"),
            LastOnlineTime = Json.Str(e, "LastOnlineTime"),
            CreateTime = Json.Str(e, "CreateTime"),
            IsOnline = Json.Bool(e, "IsConnect"),
            Enabled = Json.Bool(e, "Status", true),
            UploadRate = Json.Long(e, "UploadRate"),
            DownloadRate = Json.Long(e, "DownloadRate"),
            NowConnections = (int)Json.Long(e, "NowConn"),
            RateLimitKb = Json.Long(e, "RateLimit")
        };

        if (e.TryGetProperty("Link", out var link) && link.ValueKind == JsonValueKind.Object)
            client.LinkType = Json.Str(link, "Type");

        if (e.TryGetProperty("Flow", out var flow) && flow.ValueKind == JsonValueKind.Object)
        {
            client.InletFlow = Json.Long(flow, "InletFlow");
            client.ExportFlow = Json.Long(flow, "ExportFlow");
            client.FlowLimitMb = Json.Long(flow, "FlowLimit");
            var timeText = Json.Str(flow, "TimeLimit");
            if (DateTimeOffset.TryParse(timeText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) &&
                parsed.Year > 2000)
                client.ExpiresAt = parsed.ToLocalTime();
        }

        return client;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }
}
