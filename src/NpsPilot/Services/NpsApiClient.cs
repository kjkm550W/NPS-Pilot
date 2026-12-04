using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NpsPilot.Models;

namespace NpsPilot.Services;

public sealed class NpsApiException : Exception
{
    public int StatusCode { get; }
    public NpsApiException(string message, int statusCode = 0, Exception? inner = null) : base(message, inner)
        => StatusCode = statusCode;
}

public sealed class ClientListResult
{
    public List<ClientSnapshot> Rows { get; } = new();
    public int Total { get; set; }
    public string BridgeAddress { get; set; } = "";
    public int BridgePort { get; set; }
    public string BridgeType { get; set; } = "";
    public long GlobalIn { get; set; }
    public long GlobalOut { get; set; }
}

public sealed class BridgeEndpoint
{
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string Path { get; set; } = "/ws";
    public string Raw { get; set; } = "";
    public string Type { get; set; } = "";
}

public sealed class ServerLogEntry
{
    public long Seq { get; init; }
    public string Time { get; init; } = "";
    public string Level { get; init; } = "";
    public string Module { get; init; } = "";
    public string Event { get; init; } = "";
    public string Message { get; init; } = "";
    public Dictionary<string, string> Attrs { get; init; } = new();
}

public sealed class ServerLogBatch
{
    public bool Enabled { get; init; }
    public long Seq { get; init; }
    public List<ServerLogEntry> Entries { get; init; } = new();
}

public sealed partial class NpsApiClient : IDisposable
{
    private readonly object _gate = new();
    private HttpClient _http;
    private CookieContainer _cookies = new();
    private string _baseUrl = "";
    private bool _insecure;
    private string _username = "";
    private string _password = "";
    private bool _loggedIn;

    public bool IsLoggedIn => _loggedIn;
    public string BaseUrl => _baseUrl;

    public NpsApiClient()
    {
        _http = BuildClient(new CookieContainer(), false);
    }

    public static string NormalizeBaseUrl(string input)
    {
        var text = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(text)) throw new NpsApiException("请填写服务端管理地址。");
        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new NpsApiException("管理地址格式不正确，例如 http://203.0.113.10:8081。");

        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (var suffix in new[] { "/index/index", "/login/index", "/api/v1", "/app" })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^suffix.Length].TrimEnd('/');
                break;
            }
        }

        var builder = new UriBuilder(uri) { Path = path, Query = "", Fragment = "" };
        return builder.Uri.ToString().TrimEnd('/');
    }

    public void Configure(string baseUrl, bool allowInsecure)
    {
        var normalized = NormalizeBaseUrl(baseUrl);
        lock (_gate)
        {
            if (normalized == _baseUrl && allowInsecure == _insecure) return;
            _baseUrl = normalized;
            _insecure = allowInsecure;
            _cookies = new CookieContainer();
            _http.Dispose();
            _http = BuildClient(_cookies, allowInsecure);
            _loggedIn = false;
        }
    }

    private static HttpClient BuildClient(CookieContainer cookies, bool insecure)
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };
        if (insecure)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(14) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NpsPilot/1.0 (+Windows)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private string Url(string relative)
        => _baseUrl + "/" + relative.TrimStart('/');

    public async Task<int> GetServerTimeAsync(CancellationToken ct = default)
    {
        var text = await GetStringAsync("api/v1/auth/gettime", ct, false).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(text);
        return Json.Int(doc.RootElement, "time");
    }

    public async Task<int> MeasureApiLatencyAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await GetServerTimeAsync(ct).ConfigureAwait(false);
        sw.Stop();
        return (int)sw.ElapsedMilliseconds;
    }

    public async Task<string?> GetServerVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var text = await GetStringAsync("api/v1/auth/bootstrap", ct, false).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("app", out var app) ? Json.Str(app, "version") : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Reads the server's in-memory event log, which includes visitor IPs.</summary>
    public async Task<ServerLogBatch> GetServerLogsAsync(long after, int limit, CancellationToken ct = default)
    {
        await EnsureLoginAsync(ct).ConfigureAwait(false);
        var text = await GetStringAsync($"api/v1/logs/entries?after={after}&limit={Math.Clamp(limit, 1, 1000)}",
            ct, true).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var entries = new List<ServerLogEntry>();
        if (root.TryGetProperty("entries", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (row.TryGetProperty("attrs", out var attrRows) && attrRows.ValueKind == JsonValueKind.Array)
                {
                    foreach (var attr in attrRows.EnumerateArray())
                    {
                        var key = Json.Str(attr, "key");
                        if (string.IsNullOrWhiteSpace(key)) continue;
                        var value = "";
                        if (attr.TryGetProperty("value", out var valueElement))
                        {
                            value = valueElement.ValueKind switch
                            {
                                JsonValueKind.String => valueElement.GetString() ?? "",
                                JsonValueKind.Number => valueElement.GetRawText(),
                                JsonValueKind.True => "true",
                                JsonValueKind.False => "false",
                                _ => ""
                            };
                        }
                        attrs[key] = value;
                    }
                }
                entries.Add(new ServerLogEntry
                {
                    Seq = Json.Long(row, "seq"),
                    Time = Json.Str(row, "time"),
                    Level = Json.Str(row, "level"),
                    Module = Json.Str(row, "module"),
                    Event = Json.Str(row, "event"),
                    Message = Json.Str(row, "msg"),
                    Attrs = attrs
                });
            }
        }
        return new ServerLogBatch
        {
            Enabled = Json.Bool(root, "enabled", true),
            Seq = Json.Long(root, "seq"),
            Entries = entries
        };
    }

    /// <summary>Temporarily raises the proxy module to debug so successful visitor connections are logged.</summary>
    public async Task<bool> EnableVisitorDebugAsync(CancellationToken ct = default)
    {
        try
        {
            await EnsureLoginAsync(ct).ConfigureAwait(false);
            await PostFormAsync("api/v1/logs/override", new Dictionary<string, string>
            {
                ["module"] = "proxy",
                ["level"] = "debug",
                ["ttl"] = "3600"
            }, ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task LoginAsync(string username, string password, CancellationToken ct = default)
    {
        _username = username?.Trim() ?? "";
        _password = password ?? "";
        if (string.IsNullOrWhiteSpace(_username))
            throw new NpsApiException("请填写服务端用户名。若使用管理员账号，请同时填写后台密码。");

        var page = await GetStringAsync("login/index", ct, false).ConfigureAwait(false);
        var nonceMatch = LoginNonceRegex().Match(page);
        if (!nonceMatch.Success)
        {
            // Some servers with no password configured redirect straight to the console.
            var authenticated = await IsAuthenticatedAsync(ct).ConfigureAwait(false);
            if (authenticated)
            {
                _loggedIn = true;
                return;
            }
            throw new NpsApiException("无法从登录页获取 nonce，请确认填写的是 nps Web 管理地址。");
        }

        var cert = "";
        try
        {
            var certJson = await GetStringAsync("api/v1/auth/getcert", ct, false).ConfigureAwait(false);
            using var certDoc = JsonDocument.Parse(certJson);
            cert = Json.Str(certDoc.RootElement, "cert");
        }
        catch (Exception ex) when (ex is not NpsApiException)
        {
            throw new NpsApiException("读取服务端登录公钥失败：" + ex.Message, 0, ex);
        }

        if (string.IsNullOrWhiteSpace(cert))
            throw new NpsApiException("服务端没有返回登录公钥，无法安全登录。");

        var payload = JsonSerializer.Serialize(new
        {
            n = nonceMatch.Groups[1].Value,
            t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            p = _password
        });

        string cipher;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(cert);
            cipher = Convert.ToBase64String(rsa.Encrypt(Encoding.UTF8.GetBytes(payload), RSAEncryptionPadding.OaepSHA256));
        }
        catch (Exception ex)
        {
            throw new NpsApiException("登录密码加密失败：" + ex.Message, 0, ex);
        }

        var body = await PostFormRawAsync("api/v1/login/verify", new Dictionary<string, string>
        {
            ["username"] = _username,
            ["password"] = cipher
        }, ct, false).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(body);
        var status = Json.Int(doc.RootElement, "status");
        var msg = Json.Str(doc.RootElement, "msg");
        if (status != 1)
        {
            _loggedIn = false;
            throw new NpsApiException(FriendlyLoginError(msg), 401);
        }

        _loggedIn = true;
    }

    public async Task<bool> IsAuthenticatedAsync(CancellationToken ct = default)
    {
        try
        {
            var text = await GetStringAsync("api/v1/auth/bootstrap", ct, false).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(text);
            return Json.Bool(doc.RootElement.GetProperty("session"), "authenticated");
        }
        catch
        {
            return false;
        }
    }

    public async Task EnsureLoginAsync(CancellationToken ct = default)
    {
        if (_loggedIn) return;
        if (string.IsNullOrWhiteSpace(_password) && string.IsNullOrWhiteSpace(_username)) return;
        await LoginAsync(_username, _password, ct).ConfigureAwait(false);
    }

    public async Task<ClientListResult> GetClientsAsync(CancellationToken ct = default)
    {
        var body = await PostFormAsync("api/v1/client/list", new Dictionary<string, string>
        {
            ["offset"] = "0",
            ["limit"] = "500"
        }, ct).ConfigureAwait(false);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var result = new ClientListResult
        {
            Total = Json.Int(root, "total"),
            BridgeAddress = Json.Str(root, "addr"),
            BridgePort = Json.Int(root, "bridgePort"),
            BridgeType = Json.Str(root, "bridgeType")
        };

        if (root.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                var client = ClientSnapshot.FromJson(row);
                if (client is not null) result.Rows.Add(client);
            }
        }

        if (root.TryGetProperty("traffic", out var traffic) && traffic.ValueKind == JsonValueKind.Object)
        {
            result.GlobalIn = Json.Long(traffic, "in");
            result.GlobalOut = Json.Long(traffic, "out");
        }
        return result;
    }

    public async Task<ClientSnapshot?> FindClientAsync(string vKey, CancellationToken ct = default)
    {
        var result = await GetClientsAsync(ct).ConfigureAwait(false);
        return result.Rows.FirstOrDefault(c => string.Equals(c.VerifyKey, vKey, StringComparison.Ordinal));
    }

    public async Task<int?> PingClientAsync(int clientId, CancellationToken ct = default)
    {
        try
        {
            var body = await PostFormAsync("api/v1/client/pingclient", new Dictionary<string, string>
            {
                ["id"] = clientId.ToString()
            }, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (Json.Int(doc.RootElement, "code") != 1) return null;
            var rtt = Json.Int(doc.RootElement, "rtt");
            return rtt >= 0 ? rtt : null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<(List<TunnelItem> Tunnels, int Total)> GetTunnelsAsync(CancellationToken ct = default)
    {
        // The server lists tunnels per type; an empty type means "none", not "all".
        var list = new List<TunnelItem>();
        var seen = new HashSet<int>();
        foreach (var type in new[] { "tcp", "udp", "mixProxy", "secret", "service" })
        {
            var offset = 0;
            var total = 0;
            do
            {
                string body;
                try
                {
                    body = await PostFormAsync("api/v1/index/gettunnel", new Dictionary<string, string>
                    {
                        ["offset"] = offset.ToString(),
                        ["limit"] = "300",
                        ["type"] = type
                    }, ct).ConfigureAwait(false);
                }
                catch (NpsApiException) when (type == "service")
                {
                    break;
                }

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                total = Json.Int(root, "total");
                var page = 0;
                if (root.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
                {
                    foreach (var row in rows.EnumerateArray())
                    {
                        page++;
                        try
                        {
                            var item = TunnelItem.FromTunnel(row);
                            if (seen.Add(item.Id)) list.Add(item);
                        }
                        catch (Exception ex)
                        {
                            AppLog.Write("tunnel", "解析隧道失败：" + ex.Message);
                        }
                    }
                }
                if (page == 0) break;
                offset += page;
            } while (offset < total && offset < 3000);
        }

        return (list, list.Count);
    }

    public async Task<(List<TunnelItem> Hosts, int Total)> GetHostsAsync(CancellationToken ct = default)
    {
        var list = new List<TunnelItem>();
        var total = 0;
        var offset = 0;
        do
        {
            var body = await PostFormAsync("api/v1/index/hostlist", new Dictionary<string, string>
            {
                ["offset"] = offset.ToString(),
                ["limit"] = "300"
            }, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            total = Json.Int(root, "total");
            if (root.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in rows.EnumerateArray())
                {
                    try { list.Add(TunnelItem.FromHost(row)); }
                    catch (Exception ex) { AppLog.Write("host", "解析域名转发失败：" + ex.Message); }
                }
            }
            var page = root.TryGetProperty("rows", out var again) && again.ValueKind == JsonValueKind.Array
                ? again.GetArrayLength()
                : 0;
            if (page == 0) break;
            offset += page;
        } while (offset < total && offset < 3000);

        return (list, total);
    }

    public async Task<string> GetTunnelDetailAsync(int id, CancellationToken ct = default)
    {
        var body = await PostFormAsync("api/v1/index/getonetunnel", new Dictionary<string, string>
        {
            ["id"] = id.ToString()
        }, ct).ConfigureAwait(false);
        return ExtractData(body);
    }

    public async Task<string> GetHostDetailAsync(int id, CancellationToken ct = default)
    {
        var body = await PostFormAsync("api/v1/index/gethost", new Dictionary<string, string>
        {
            ["id"] = id.ToString()
        }, ct).ConfigureAwait(false);
        return ExtractData(body);
    }

    public async Task<JsonDocument> AddTunnelAsync(Dictionary<string, string> form, bool host, CancellationToken ct = default)
    {
        var body = host
            ? await PostJsonAsync("api/v1/index/addhost", form, ct).ConfigureAwait(false)
            : await PostFormAsync("api/v1/index/add", form, ct).ConfigureAwait(false);
        return ParseOperation(body);
    }

    public async Task<JsonDocument> EditTunnelAsync(Dictionary<string, string> form, bool host, CancellationToken ct = default)
    {
        var body = host
            ? await PostJsonAsync("api/v1/index/edithost", form, ct).ConfigureAwait(false)
            : await PostFormAsync("api/v1/index/edit", form, ct).ConfigureAwait(false);
        return ParseOperation(body);
    }

    public async Task<JsonDocument> ToggleTunnelAsync(TunnelItem item, bool start, CancellationToken ct = default)
    {
        var path = item.IsHost
            ? (start ? "api/v1/index/starthost" : "api/v1/index/stophost")
            : (start ? "api/v1/index/start" : "api/v1/index/stop");
        var form = new Dictionary<string, string> { ["id"] = item.Id.ToString() };
        var body = item.IsHost
            ? await PostJsonAsync(path, form, ct).ConfigureAwait(false)
            : await PostFormAsync(path, form, ct).ConfigureAwait(false);
        return ParseOperation(body);
    }

    public async Task<JsonDocument> DeleteTunnelAsync(TunnelItem item, CancellationToken ct = default)
    {
        var path = item.IsHost ? "api/v1/index/delhost" : "api/v1/index/del";
        var form = new Dictionary<string, string> { ["id"] = item.Id.ToString() };
        var body = item.IsHost
            ? await PostJsonAsync(path, form, ct).ConfigureAwait(false)
            : await PostFormAsync(path, form, ct).ConfigureAwait(false);
        return ParseOperation(body);
    }

    private static string ExtractData(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (Json.Int(root, "code") != 1)
            throw new NpsApiException("服务端没有返回详情数据。");
        return root.TryGetProperty("data", out var data) ? data.GetRawText() : "{}";
    }

    private static JsonDocument ParseOperation(string body)
    {
        var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (Json.Int(root, "status") != 1)
        {
            var msg = Json.Str(root, "msg", "操作失败");
            doc.Dispose();
            throw new NpsApiException(FriendlyServerMessage(msg));
        }
        return doc;
    }

    private async Task<string> GetStringAsync(string relative, CancellationToken ct, bool allowRelogin)
    {
        try
        {
            using var response = await _http.GetAsync(Url(relative), ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && allowRelogin && await TryReloginAsync(ct).ConfigureAwait(false))
                return await GetStringAsync(relative, ct, false).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new NpsApiException(FriendlyHttpError(response.StatusCode, text), (int)response.StatusCode);
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NpsApiException("管理端响应超时，请检查地址、端口和网络。");
        }
        catch (HttpRequestException ex)
        {
            throw new NpsApiException(FriendlyTransportError(ex), 0, ex);
        }
    }

    private async Task<string> PostFormAsync(string relative, Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            var text = await PostFormRawAsync(relative, form, ct, true).ConfigureAwait(false);
            return text;
        }
        catch (NpsApiException ex) when (ex.StatusCode == 401)
        {
            if (!await TryReloginAsync(ct).ConfigureAwait(false)) throw;
            return await PostFormRawAsync(relative, form, ct, false).ConfigureAwait(false);
        }
    }

    /// <summary>Host actions are JSON-only on current nps builds; form posts return 404 there.</summary>
    private async Task<string> PostJsonAsync(string relative, Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(form);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(Url(relative), content, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && await TryReloginAsync(ct).ConfigureAwait(false))
                return await PostJsonAsync(relative, form, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new NpsApiException(FriendlyHttpError(response.StatusCode, text), (int)response.StatusCode);
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NpsApiException("连接服务端超时，请检查管理地址和网络。");
        }
        catch (HttpRequestException ex)
        {
            throw new NpsApiException(FriendlyTransportError(ex), 0, ex);
        }
    }

    private async Task<string> PostFormRawAsync(string relative, Dictionary<string, string> form, CancellationToken ct,
        bool allowRelogin)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value ?? "")));
            using var response = await _http.PostAsync(Url(relative), content, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new NpsApiException(FriendlyHttpError(response.StatusCode, text), (int)response.StatusCode);
            return text;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NpsApiException("连接服务端超时，请检查管理地址和网络。");
        }
        catch (HttpRequestException ex)
        {
            throw new NpsApiException(FriendlyTransportError(ex), 0, ex);
        }
    }

    private async Task<bool> TryReloginAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_username)) return false;
        try
        {
            _loggedIn = false;
            await LoginAsync(_username, _password, ct).ConfigureAwait(false);
            return _loggedIn;
        }
        catch
        {
            return false;
        }
    }

    public static BridgeEndpoint ParseBridge(ClientListResult list, string adminUrl, string bridgeOverride = "")
    {
        var adminHost = "127.0.0.1";
        if (Uri.TryCreate(adminUrl, UriKind.Absolute, out var adminUri)) adminHost = adminUri.Host;

        var raw = string.IsNullOrWhiteSpace(bridgeOverride) ? list.BridgeAddress : bridgeOverride.Trim();
        if (string.IsNullOrWhiteSpace(raw)) raw = $"{adminHost}:{(list.BridgePort > 0 ? list.BridgePort : 8024)}";
        var type = list.BridgeType;
        var fallbackPort = list.BridgePort > 0 ? list.BridgePort : 8024;

        var path = "/ws";
        var withoutScheme = raw;
        var schemeIndex = withoutScheme.IndexOf("://", StringComparison.Ordinal);
        if (schemeIndex >= 0) withoutScheme = withoutScheme[(schemeIndex + 3)..];

        var slash = withoutScheme.IndexOf('/');
        if (slash >= 0)
        {
            path = withoutScheme[slash..];
            withoutScheme = withoutScheme[..slash];
        }
        if (!path.StartsWith('/')) path = "/" + path;

        var host = withoutScheme;
        var port = fallbackPort;
        if (host.StartsWith('['))
        {
            var end = host.IndexOf(']');
            if (end > 0)
            {
                var portPart = host[(end + 1)..];
                host = host[..(end + 1)];
                if (portPart.StartsWith(':') && int.TryParse(portPart[1..], out var p)) port = p;
            }
        }
        else
        {
            var colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host[(colon + 1)..], out var p))
            {
                host = host[..colon];
                if (p is > 0 and <= 65535) port = p;
            }
        }

        return new BridgeEndpoint
        {
            Host = host,
            Port = port,
            Path = string.IsNullOrWhiteSpace(path) ? "/ws" : path,
            Raw = raw,
            Type = type
        };
    }

    private static string FriendlyLoginError(string msg)
    {
        if (msg.Contains("username or password incorrect", StringComparison.OrdinalIgnoreCase))
            return "用户名或密码不正确。若使用客户端账号，密码通常就是客户端 VKey。";
        if (msg.Contains("admin login is not set up", StringComparison.OrdinalIgnoreCase))
            return "服务端尚未设置管理员账号密码，请先在 nps.conf 中配置 web_username / web_password。";
        if (msg.Contains("verification code", StringComparison.OrdinalIgnoreCase))
            return "服务端启用了登录验证码，当前桌面端暂不支持，请先在服务端关闭 open_captcha。";
        if (msg.Contains("invalid nonce", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("timestamp expired", StringComparison.OrdinalIgnoreCase))
            return "登录会话已过期，请重试。";
        if (msg.Contains("decrypt error", StringComparison.OrdinalIgnoreCase))
            return "服务端无法解密登录请求，请确认服务端版本与 HTTPS 地址是否正确。";
        return string.IsNullOrWhiteSpace(msg) ? "登录失败。" : msg;
    }

    private static string FriendlyServerMessage(string msg)
    {
        if (msg.Contains("port", StringComparison.OrdinalIgnoreCase) &&
            msg.Contains("cannot be opened", StringComparison.OrdinalIgnoreCase))
            return "端口不可用，可能已被占用或不在允许范围内。";
        if (msg.Contains("tunnel limit", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("number of tunnels exceeds", StringComparison.OrdinalIgnoreCase))
            return "隧道数量已达到服务端限制。";
        if (msg.Contains("client can not be found", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("client is not exist", StringComparison.OrdinalIgnoreCase))
            return "服务端找不到该客户端，请确认 VKey 与登录账号权限。";
        if (msg.Contains("host has exist", StringComparison.OrdinalIgnoreCase))
            return "该域名已存在，请勿重复创建。";
        return string.IsNullOrWhiteSpace(msg) ? "操作失败。" : msg;
    }

    private static string FriendlyHttpError(HttpStatusCode status, string body)
    {
        var msg = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            msg = Json.Str(doc.RootElement, "error");
            if (string.IsNullOrEmpty(msg)) msg = Json.Str(doc.RootElement, "msg");
        }
        catch
        {
            // ignored
        }

        return status switch
        {
            HttpStatusCode.Unauthorized => "登录已失效或用户名密码错误（401）。",
            HttpStatusCode.Forbidden => "当前账号没有执行此操作的权限（403）。",
            HttpStatusCode.NotFound => "管理接口不存在（404），请确认填写的是 nps Web 管理地址及正确的基础路径。",
            HttpStatusCode.TooManyRequests => "请求过于频繁，请稍后再试。",
            _ => string.IsNullOrWhiteSpace(msg) ? $"服务端返回 HTTP {(int)status}。" : msg
        };
    }

    private static string FriendlyTransportError(HttpRequestException ex)
    {
        var text = ex.Message;
        if (text.Contains("certificate", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("SSL", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("TLS", StringComparison.OrdinalIgnoreCase))
            return "HTTPS 证书验证失败。若是自签名证书，请在“高级设置”中允许不安全的 TLS 证书。";
        if (text.Contains("No such host", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Name or service not known", StringComparison.OrdinalIgnoreCase))
            return "无法解析服务器域名，请检查管理地址。";
        if (text.Contains("refused", StringComparison.OrdinalIgnoreCase))
            return "服务器拒绝连接，请检查端口是否开放、Web 服务是否启动。";
        return "无法连接管理端：" + text;
    }

    public void Dispose()
    {
        _http.Dispose();
        _cookies = new CookieContainer();
    }

    [GeneratedRegex(@"loginNonce\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LoginNonceRegex();
}
