using System.Text.Json;

namespace NpsPilot.Models;

/// <summary>Editable form model. The raw form keeps settings this UI does not expose.</summary>
public sealed class TunnelDraft
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public string Type { get; set; } = "tcp";
    public string Name { get; set; } = "";
    public string ServerIp { get; set; } = "";
    public string Port { get; set; } = "";
    public string Target { get; set; } = "";
    public string Host { get; set; } = "";
    public string Scheme { get; set; } = "all";
    public string Password { get; set; } = "";
    public string Auth { get; set; } = "";
    public string AclMode { get; set; } = "0";
    public string AclRules { get; set; } = "";
    public string TimeLimit { get; set; } = "";
    public string FlowLimit { get; set; } = "";
    public string UploadLimit { get; set; } = "";
    public string DownloadLimit { get; set; } = "";
    public string MaxConn { get; set; } = "";
    public string Compress { get; set; } = "";
    public bool LocalProxy { get; set; }
    public bool NoRelay { get; set; }
    public bool EnableHttp { get; set; } = true;
    public bool EnableSocks5 { get; set; } = true;
    public string ProxyProtocol { get; set; } = "0";
    public string Location { get; set; } = "";
    public string PathRewrite { get; set; } = "";
    public string RedirectUrl { get; set; } = "";
    public string HostChange { get; set; } = "";
    public string RequestHeaders { get; set; } = "";
    public string ResponseHeaders { get; set; } = "";
    public bool TargetIsHttps { get; set; }
    public bool AutoHttps { get; set; }
    public bool AutoSsl { get; set; }
    public bool TlsOffload { get; set; }
    public bool HttpsJustProxy { get; set; }
    public bool AutoCors { get; set; }
    public bool CompatMode { get; set; }
    public string IpListPriority { get; set; } = "0";
    public string BlackIpList { get; set; } = "";
    public string WhiteIpList { get; set; } = "";
    public bool RegisteredOnly { get; set; }
    public Dictionary<string, string> RawForm { get; set; } = new();

    public bool IsNew => Id <= 0;
    public bool IsHost => Type == "host";
    public bool IsTcp => Type == "tcp";
    public bool IsUdp => Type == "udp";
    public bool IsMixed => Type is "mixProxy" or "httpProxy" or "socks5";
    public bool IsP2P => Type == "secret";
    public bool HasPort => IsTcp || IsUdp || IsMixed;
    public bool HasTarget => IsTcp || IsUdp || IsHost || IsP2P;
    public bool IsDomain => IsHost;

    public string TypeLabel => Type switch
    {
        "host" => "域名转发",
        "tcp" => "TCP 隧道",
        "udp" => "UDP 隧道",
        "mixProxy" => "混合代理",
        "secret" => "点对点访问",
        _ => Type
    };

    public static TunnelDraft CreateNew(string type, int clientId) => new()
    {
        Type = type,
        ClientId = clientId,
        Port = type is "tcp" or "udp" or "mixProxy" ? "" : ""
    };

    public static TunnelDraft FromItem(TunnelItem item, string? detailJson = null)
    {
        var draft = new TunnelDraft
        {
            Id = item.Id,
            ClientId = item.ClientId,
            Type = item.TypeKey,
            Name = item.Name,
            Host = item.IsHost ? item.Endpoint : "",
            Target = item.TargetText,
            Scheme = string.IsNullOrWhiteSpace(item.Scheme) ? "all" : item.Scheme,
            TimeLimit = item.ExpiresAt is null ? "" : item.ExpiresAt.Value.ToString("yyyy-MM-dd HH:mm:ss")
        };

        if (item.TypeKey is "tcp" or "udp" or "mixProxy")
        {
            var endpoint = item.Endpoint;
            var colon = endpoint.LastIndexOf(':');
            if (colon > 0)
            {
                draft.ServerIp = endpoint[..colon] is "0.0.0.0" ? "" : endpoint[..colon];
                draft.Port = endpoint[(colon + 1)..];
            }
        }

        if (!string.IsNullOrWhiteSpace(detailJson))
            draft.ApplyDetail(detailJson);
        return draft;
    }

    private static string If(bool condition, string value) => condition ? value : "";

    private void ApplyDetail(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        RawForm = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        ClientId = Json.Int(root, "ClientId") is var cid && cid > 0
            ? cid
            : Json.Obj(root, "Client") is { } c ? Json.Int(c, "Id") : ClientId;

        if (Type == "host") ApplyHostDetail(root);
        else ApplyTunnelDetail(root);
    }

    private void ApplyTunnelDetail(JsonElement root)
    {
        Type = Json.Str(root, "Mode", Type);
        Id = Json.Int(root, "Id", Id);
        Name = Json.Str(root, "Remark");
        ServerIp = Json.Str(root, "ServerIp");
        Port = Json.Str(root, "Ports");
        if (string.IsNullOrWhiteSpace(Port)) Port = Json.Int(root, "Port").ToString();
        Password = Json.Str(root, "Password");
        DestAclMode = Json.Int(root, "DestAclMode").ToString();
        AclRules = Json.Str(root, "DestAclRules");
        Compress = Json.Str(root, "Compress");
        MaxConn = Json.Int(root, "MaxConn").ToString();
        UploadLimit = Json.Int(root, "UploadLimit").ToString();
        DownloadLimit = Json.Int(root, "DownloadLimit").ToString();
        EnableHttp = Json.Bool(root, "HttpProxy", true);
        EnableSocks5 = Json.Bool(root, "Socks5Proxy", true);
        NoRelay = Json.Bool(root, "NoRelay");

        if (Json.Obj(root, "Target") is { } target)
        {
            Target = Json.Str(target, "TargetStr");
            LocalProxy = Json.Bool(target, "LocalProxy");
            ProxyProtocol = Json.Int(target, "ProxyProtocol").ToString();
        }

        if (Json.Obj(root, "Flow") is { } flow)
        {
            FlowLimit = Json.Long(flow, "FlowLimit") is var fl && fl > 0 ? fl.ToString() : "";
            var time = Json.Str(flow, "TimeLimit");
            if (Json.ParseTime(time) is { } parsed) TimeLimit = parsed.ToString("yyyy-MM-dd HH:mm:ss");
        }

        if (Json.Obj(root, "UserAuth") is { } auth)
            Auth = Json.Str(auth, "Content");

        if (Json.Obj(root, "HealthConfig") is { } health)
        {
            RawForm["health_check"] = Json.Bool(health, "Enabled") ? "1" : "0";
            RawForm["health_check_type"] = Json.Str(health, "Type");
            RawForm["health_check_path"] = Json.Str(health, "Path");
            RawForm["health_check_interval"] = Json.Int(health, "Interval").ToString();
            RawForm["health_check_timeout"] = Json.Int(health, "Timeout").ToString();
            RawForm["health_check_max_fail"] = Json.Int(health, "MaxFail").ToString();
        }

        IpListPriority = Json.Int(root, "IpListPriority").ToString();
        BlackIpList = JoinList(root, "BlackIpList");
        WhiteIpList = JoinList(root, "WhiteIpList");
        RegisteredOnly = Json.Bool(root, "RegisteredOnly");

        RawForm["id"] = Id.ToString();
        RawForm["client_id"] = ClientId.ToString();
        RawForm["type"] = Type;
        RawForm["server_ip"] = ServerIp;
        RawForm["port"] = Port;
        RawForm["target"] = Target;
        RawForm["password"] = Password;
        RawForm["enable_http"] = EnableHttp ? "1" : "0";
        RawForm["enable_socks5"] = EnableSocks5 ? "1" : "0";
        RawForm["dest_acl_mode"] = DestAclMode;
        RawForm["dest_acl_rules"] = AclRules;
        RawForm["auth"] = Auth;
        RawForm["proxy_protocol"] = ProxyProtocol;
        RawForm["local_proxy"] = LocalProxy ? "1" : "0";
        RawForm["no_relay"] = NoRelay ? "1" : "0";
        RawForm["remark"] = Name;
        RawForm["compress"] = Compress;
        RawForm["max_conn"] = MaxConn;
        RawForm["upload_limit"] = UploadLimit;
        RawForm["download_limit"] = DownloadLimit;
        RawForm["flow_limit"] = FlowLimit;
        RawForm["time_limit"] = TimeLimit;
        RawForm["iplistpriority"] = IpListPriority;
        RawForm["blackiplist"] = BlackIpList;
        RawForm["whiteiplist"] = WhiteIpList;
        RawForm["registered_only"] = RegisteredOnly ? "1" : "0";
    }

    private void ApplyHostDetail(JsonElement root)
    {
        Id = Json.Int(root, "Id", Id);
        Name = Json.Str(root, "Remark");
        Host = Json.Str(root, "Host");
        Scheme = Json.Str(root, "Scheme", "all");
        Location = Json.Str(root, "Location");
        PathRewrite = Json.Str(root, "PathRewrite");
        RedirectUrl = Json.Str(root, "RedirectURL");
        HostChange = Json.Str(root, "HostChange");
        RequestHeaders = Json.Str(root, "HeaderChange");
        ResponseHeaders = Json.Str(root, "RespHeaderChange");
        HttpsJustProxy = Json.Bool(root, "HttpsJustProxy");
        TlsOffload = Json.Bool(root, "TlsOffload");
        AutoSsl = Json.Bool(root, "AutoSSL");
        AutoHttps = Json.Bool(root, "AutoHttps");
        AutoCors = Json.Bool(root, "AutoCORS");
        CompatMode = Json.Bool(root, "CompatMode");
        TargetIsHttps = Json.Bool(root, "TargetIsHttps");
        Compress = Json.Str(root, "Compress");
        MaxConn = Json.Int(root, "MaxConn").ToString();
        UploadLimit = Json.Int(root, "UploadLimit").ToString();
        DownloadLimit = Json.Int(root, "DownloadLimit").ToString();
        Port = "";
        DestAclMode = Json.Int(root, "DestAclMode").ToString();
        AclRules = Json.Str(root, "DestAclRules");

        if (Json.Obj(root, "Target") is { } target)
        {
            Target = Json.Str(target, "TargetStr");
            LocalProxy = Json.Bool(target, "LocalProxy");
            ProxyProtocol = Json.Int(target, "ProxyProtocol").ToString();
        }

        if (Json.Obj(root, "Flow") is { } flow)
        {
            FlowLimit = Json.Long(flow, "FlowLimit") is var fl && fl > 0 ? fl.ToString() : "";
            var time = Json.Str(flow, "TimeLimit");
            if (Json.ParseTime(time) is { } parsed) TimeLimit = parsed.ToString("yyyy-MM-dd HH:mm:ss");
        }

        if (Json.Obj(root, "UserAuth") is { } auth)
            Auth = Json.Str(auth, "Content");

        if (Json.Obj(root, "HealthConfig") is { } health)
        {
            RawForm["health_check"] = Json.Bool(health, "Enabled") ? "1" : "0";
            RawForm["health_check_type"] = Json.Str(health, "Type");
            RawForm["health_check_path"] = Json.Str(health, "Path");
            RawForm["health_check_interval"] = Json.Int(health, "Interval").ToString();
            RawForm["health_check_timeout"] = Json.Int(health, "Timeout").ToString();
            RawForm["health_check_max_fail"] = Json.Int(health, "MaxFail").ToString();
        }

        IpListPriority = Json.Int(root, "IpListPriority").ToString();
        BlackIpList = JoinList(root, "BlackIpList");
        WhiteIpList = JoinList(root, "WhiteIpList");
        RegisteredOnly = Json.Bool(root, "RegisteredOnly");

        RawForm["id"] = Id.ToString();
        RawForm["client_id"] = ClientId.ToString();
        RawForm["host"] = Host;
        RawForm["scheme"] = Scheme;
        RawForm["target"] = Target;
        RawForm["target_is_https"] = TargetIsHttps ? "1" : "0";
        RawForm["location"] = Location;
        RawForm["path_rewrite"] = PathRewrite;
        RawForm["redirect_url"] = RedirectUrl;
        RawForm["hostchange"] = HostChange;
        RawForm["header"] = RequestHeaders;
        RawForm["resp_header"] = ResponseHeaders;
        RawForm["https_just_proxy"] = HttpsJustProxy ? "1" : "0";
        RawForm["tls_offload"] = TlsOffload ? "1" : "0";
        RawForm["auto_ssl"] = AutoSsl ? "1" : "0";
        RawForm["auto_https"] = AutoHttps ? "1" : "0";
        RawForm["auto_cors"] = AutoCors ? "1" : "0";
        RawForm["compat_mode"] = CompatMode ? "1" : "0";
        RawForm["auth"] = Auth;
        RawForm["proxy_protocol"] = ProxyProtocol;
        RawForm["local_proxy"] = LocalProxy ? "1" : "0";
        RawForm["remark"] = Name;
        RawForm["compress"] = Compress;
        RawForm["max_conn"] = MaxConn;
        RawForm["upload_limit"] = UploadLimit;
        RawForm["download_limit"] = DownloadLimit;
        RawForm["flow_limit"] = FlowLimit;
        RawForm["time_limit"] = TimeLimit;
        RawForm["dest_acl_mode"] = DestAclMode;
        RawForm["dest_acl_rules"] = AclRules;
        RawForm["iplistpriority"] = IpListPriority;
        RawForm["blackiplist"] = BlackIpList;
        RawForm["whiteiplist"] = WhiteIpList;
        RawForm["registered_only"] = RegisteredOnly ? "1" : "0";
    }

    private static string JoinList(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return "";
        return string.Join("\n", arr.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    private string DestAclMode
    {
        get => AclMode;
        set => AclMode = value;
    }

    public Dictionary<string, string> BuildForm()
    {
        var form = new Dictionary<string, string>(RawForm, StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = Id.ToString(),
            ["client_id"] = ClientId.ToString(),
            ["remark"] = Name ?? "",
            ["compress"] = Compress ?? "",
            ["max_conn"] = MaxConn ?? "",
            ["upload_limit"] = UploadLimit ?? "",
            ["download_limit"] = DownloadLimit ?? "",
            ["flow_limit"] = FlowLimit ?? "",
            ["time_limit"] = TimeLimit ?? "",
            ["flow_reset"] = "0",
            ["iplistpriority"] = IpListPriority,
            ["blackiplist"] = BlackIpList,
            ["whiteiplist"] = WhiteIpList,
            ["registered_only"] = RegisteredOnly ? "1" : "0"
        };

        if (IsHost)
        {
            form["host"] = Host.Trim();
            form["scheme"] = Scheme;
            form["target"] = Target;
            form["target_is_https"] = TargetIsHttps ? "1" : "0";
            form["location"] = Location;
            form["path_rewrite"] = PathRewrite;
            form["redirect_url"] = RedirectUrl;
            form["hostchange"] = HostChange;
            form["header"] = RequestHeaders;
            form["resp_header"] = ResponseHeaders;
            form["https_just_proxy"] = HttpsJustProxy ? "1" : "0";
            form["tls_offload"] = TlsOffload ? "1" : "0";
            form["auto_ssl"] = AutoSsl ? "1" : "0";
            form["auto_https"] = AutoHttps ? "1" : "0";
            form["auto_cors"] = AutoCors ? "1" : "0";
            form["compat_mode"] = CompatMode ? "1" : "0";
            form["auth"] = Auth;
            form["proxy_protocol"] = ProxyProtocol;
            form["local_proxy"] = LocalProxy ? "1" : "0";
            form["dest_acl_mode"] = AclMode;
            form["dest_acl_rules"] = AclRules;
            return form;
        }

        form["type"] = Type;
        form["server_ip"] = ServerIp.Trim();
        form["port"] = Port.Trim();
        form["target"] = Target;
        form["password"] = Password;
        form["enable_http"] = EnableHttp ? "1" : "0";
        form["enable_socks5"] = EnableSocks5 ? "1" : "0";
        form["auth"] = Auth;
        form["proxy_protocol"] = ProxyProtocol;
        form["local_proxy"] = LocalProxy ? "1" : "0";
        form["no_relay"] = NoRelay ? "1" : "0";
        form["dest_acl_mode"] = AclMode;
        form["dest_acl_rules"] = AclRules;
        return form;
    }
}
