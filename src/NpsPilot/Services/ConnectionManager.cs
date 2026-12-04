using System.Net.Http;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Windows.Threading;
using NpsPilot.Models;

namespace NpsPilot.Services;

public sealed class ConnectionManager : IDisposable
{
    private readonly AppState _state;
    private readonly NpsApiClient _api;
    private readonly NpcRunner _npc;
    private readonly SettingsStore _settings;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private DispatcherTimer? _timer;
    private bool _lastOnline;
    private int _consecutiveErrors;
    private DateTime _startedAt;
    private DateTime _lastPing = DateTime.MinValue;
    private DateTime _lastExpiryNotify = DateTime.MinValue;
    private int _tick;

    public ConnectionManager(AppState state, NpsApiClient api, NpcRunner npc, SettingsStore settings)
    {
        _state = state;
        _api = api;
        _npc = npc;
        _settings = settings;
    }

    public Action<string, string>? Notify { get; set; }

    public async Task<bool> TestAsync(CancellationToken ct = default)
    {
        if (!_state.Config.IsConfigured)
        {
            _state.SetError("请先填写管理地址和客户端 VKey。");
            return false;
        }

        _state.SetBusy(true, "连接测试中");
        _state.SetTestRunning(true);
        _state.SetError("");
        _state.SetPhase(ConnectionPhase.Testing, "正在验证管理端");
        var stage = "http";
        try
        {
            _api.Configure(_state.Config.ServerUrl, _state.Config.AllowInsecureTls);
            var apiMs = await _api.MeasureApiLatencyAsync(ct).ConfigureAwait(true);
            _state.SetLatencies(apiMs, null, null);
            _state.SetTestHttp(true, $"管理接口可用 · {apiMs} ms");

            stage = "login";
            _state.SetPhase(ConnectionPhase.Testing, "正在登录管理端");
            await _api.LoginAsync(_state.Config.Username, _state.Config.EffectivePassword, ct).ConfigureAwait(true);
            _state.SetTestLogin(true, "登录成功 · 会话已建立");

            stage = "client";
            _state.SetPhase(ConnectionPhase.Testing, "正在读取客户端");
            _state.SetServerVersion(await _api.GetServerVersionAsync(ct).ConfigureAwait(true));
            _state.SetCoreVersion(await _npc.GetInstalledVersionAsync(ct).ConfigureAwait(true));
            var clients = await _api.GetClientsAsync(ct).ConfigureAwait(true);
            var client = clients.Rows.FirstOrDefault(c =>
                string.Equals(c.VerifyKey, _state.Config.VKey.Trim(), StringComparison.Ordinal));
            if (client is null)
                throw new NpsApiException(
                    "登录成功，但当前账号看不到这个 VKey 对应的客户端。请到 nps 后台“客户端”页核对 VKey，或使用管理员账号登录。");

            _state.SetClient(client);
            _state.SetTestClient(true, $"已找到客户端 · {client.DisplayName}");

            stage = "bridge";
            var bridge = NpsApiClient.ParseBridge(clients, _state.Config.ServerUrl, _state.Config.BridgeOverride);
            _state.SetPhase(ConnectionPhase.Testing, "正在探测桥接端口");
            var bridgeMs = await ProbeTcpAsync(bridge.Host, bridge.Port, ct).ConfigureAwait(true);
            _state.SetTestBridge(true, $"桥接端口可达 · {bridge.Host}:{bridge.Port} · {bridgeMs} ms");

            _state.Config.BridgeHost = bridge.Host;
            _state.Config.BridgePort = bridge.Port;
            _state.Config.BridgePath = bridge.Path;
            _state.Config.ClientId = client.Id;
            _state.Config.ClientRemark = client.Remark;
            _state.Config.LastTestAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            int? rtt = null;
            if (client.IsOnline)
            {
                rtt = await _api.PingClientAsync(client.Id, ct).ConfigureAwait(true);
                client.RttMs = rtt;
            }

            _state.SetLatencies(apiMs, bridgeMs, rtt);
            _state.SetTestBridge(true, rtt is null
                ? $"桥接端口可达 · {bridge.Host}:{bridge.Port} · {bridgeMs} ms"
                : $"桥接端口可达 · {bridge.Host}:{bridge.Port} · {bridgeMs} ms；客户端 RTT {rtt} ms");

            _settings.Save(_state.Config);
            _state.CompleteTest(true, client.IsOnline
                ? "测试通过。客户端当前已在服务端在线。"
                : "测试通过，可以启动客户端。");
            _state.SetPhase(client.IsOnline ? ConnectionPhase.Online : ConnectionPhase.Ready,
                client.IsOnline ? "服务端显示客户端在线" : "配置校验完成，点击启动连接");
            _state.SetBusy(false);
            _lastOnline = client.IsOnline;
            StartPolling();
            return true;
        }
        catch (Exception ex)
        {
            var message = ex is NpsApiException or NpcException ? ex.Message : "测试失败：" + ex.Message;
            AppLog.WriteException("test", ex);
            if (stage == "http") _state.SetTestHttp(false, message);
            else if (stage == "login")
            {
                _state.SetTestHttp(true, _state.TestHttpText);
                _state.SetTestLogin(false, message);
            }
            else if (stage == "client")
            {
                _state.SetTestLogin(true, _state.TestLoginText);
                _state.SetTestClient(false, message);
            }
            else
            {
                _state.SetTestClient(true, _state.TestClientText);
                _state.SetTestBridge(false, message);
            }

            _state.CompleteTest(false, "测试未通过：" + message);
            _state.SetBusy(false);
            _state.SetError(message, true);
            return false;
        }
        finally
        {
            _state.SetBusy(false);
        }
    }

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        if (_state.IsP2PConnected)
        {
            _state.SetError("当前已有 P2P 连接，请先断开 P2P 连接，再启动客户端。", true);
            _state.SetPhase(ConnectionPhase.Degraded, "P2P 连接进行中，客户端启动已暂停");
            return false;
        }
        if (_state.IsNpcRunning) return true;
        if (!_state.Config.IsConfigured)
        {
            _state.SetError("请先填写管理地址和客户端 VKey。");
            return false;
        }

        if (!_state.TestCompleted || _state.LastError.Length > 0)
        {
            if (!await TestAsync(ct).ConfigureAwait(true)) return false;
        }

        try
        {
            _state.SetBusy(true, "正在启动服务");
            _state.SetError("");
            _state.SetPhase(ConnectionPhase.Connecting, "正在安装 / 启动 npc 服务");
            _npc.Start();
            _startedAt = DateTime.Now;
            _consecutiveErrors = 0;
            _state.SetPhase(ConnectionPhase.Connecting, "npc 服务已启动，等待服务端确认上线");
            StartPolling();
            _ = RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            var message = ex is NpcException ? ex.Message : "启动客户端失败：" + ex.Message;
            AppLog.WriteException("start", ex);
            _state.SetError(message, true);
            _state.SetPhase(ConnectionPhase.Error, message);
            return false;
        }
        finally
        {
            _state.SetBusy(false);
        }
    }

    public async Task StopAsync()
    {
        _state.SetBusy(true, "正在停止 npc 服务");
        try
        {
            _npc.Stop();
            _state.SetClient(null);
            _state.SetPhase(ConnectionPhase.Disconnected, "客户端已停止");
            _state.SetLatencies(_state.ApiLatencyMs, _state.BridgeLatencyMs, null);
            _state.SetError("");
            StopPolling();
            await Task.CompletedTask;
        }
        finally
        {
            _state.SetBusy(false);
        }
    }

    public void StartPolling()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _timer.Tick += async (_, _) => await RefreshAsync().ConfigureAwait(true);
        }
        if (!_timer.IsEnabled) _timer.Start();
    }

    public void StopPolling()
    {
        if (_timer is { IsEnabled: true }) _timer.Stop();
    }

    public async Task RefreshAsync(bool includeTunnels = true)
    {
        if (!_state.Config.IsConfigured) return;
        _npc.PumpServiceLog();
        if (_state.IsNpcRunning && !_npc.IsRunning)
        {
            _state.IsNpcRunning = false;
            if (_state.Phase == ConnectionPhase.Online || _state.Phase == ConnectionPhase.Connecting)
                _state.SetPhase(ConnectionPhase.Degraded, "npc 服务已停止，请重新启动客户端");
        }
        if (!await _refreshGate.WaitAsync(0).ConfigureAwait(true)) return;
        try
        {
            _api.Configure(_state.Config.ServerUrl, _state.Config.AllowInsecureTls);
            if (!_api.IsLoggedIn)
            {
                await _api.LoginAsync(_state.Config.Username, _state.Config.EffectivePassword).ConfigureAwait(true);
            }

            var clients = await _api.GetClientsAsync().ConfigureAwait(true);
            var client = clients.Rows.FirstOrDefault(c =>
                string.Equals(c.VerifyKey, _state.Config.VKey.Trim(), StringComparison.Ordinal));

            if (client is not null)
            {
                _state.SetClient(client);
                _consecutiveErrors = 0;

                if (client.IsOnline)
                {
                    if (_state.Phase != ConnectionPhase.Online)
                        _state.SetPhase(ConnectionPhase.Online, "nps 已确认客户端上线");
                    if (!_lastOnline)
                    {
                        _state.AddLog("服务端已确认客户端上线。");
                        _state.SetOnlineSummary("客户端已上线，连接运行中。");
                        Notify?.Invoke("NPS Pilot", $"客户端“{client.DisplayName}”已成功上线。");
                    }

                    if (DateTime.Now - _lastPing > TimeSpan.FromSeconds(8))
                    {
                        _lastPing = DateTime.Now;
                        var rtt = await _api.PingClientAsync(client.Id).ConfigureAwait(true);
                        if (rtt is not null)
                        {
                            client.RttMs = rtt;
                            _state.SetLatencies(_state.ApiLatencyMs, _state.BridgeLatencyMs, rtt);
                        }
                    }

                    CheckExpiry(client);
                }
                else if (_state.IsNpcRunning)
                {
                    if (DateTime.Now - _startedAt < TimeSpan.FromSeconds(20))
                        _state.SetPhase(ConnectionPhase.Connecting, "npc 服务已启动，等待服务端确认上线");
                    else
                    {
                        _state.SetPhase(ConnectionPhase.Degraded, "npc 正在运行，但服务端尚未确认上线");
                        _state.SetError("客户端进程已启动，但服务端没有显示上线。请检查 VKey、连接模式和桥接端口。");
                    }
                }
                else if (_state.Phase == ConnectionPhase.Online)
                {
                    _state.SetPhase(ConnectionPhase.Ready, "服务器记录客户端当前离线");
                }

                _lastOnline = client.IsOnline;
            }
            else
            {
                _state.SetError("服务端找不到当前 VKey 对应的客户端。");
                _state.SetPhase(ConnectionPhase.Degraded, "VKey 对应的客户端已不存在");
            }

            _tick++;
            if (includeTunnels && (_tick == 1 || _tick % 2 == 0))
            {
                var tunnels = await _api.GetTunnelsAsync().ConfigureAwait(true);
                var hosts = await _api.GetHostsAsync().ConfigureAwait(true);
                _state.SetTunnels(tunnels.Tunnels, hosts.Hosts);
            }

            _state.SetLastRefresh(DateTime.Now);
        }
        catch (Exception ex)
        {
            _consecutiveErrors++;
            AppLog.WriteException("refresh", ex);
            var message = ex is NpsApiException ? ex.Message : "刷新状态失败：" + ex.Message;
            _state.SetError(message);
            if (_consecutiveErrors >= 2)
            {
                _state.SetPhase(ConnectionPhase.Degraded,
                    _state.IsNpcRunning ? "连接不稳定，npc 正在自动重连" : "无法读取服务端状态");
                if (_consecutiveErrors == 2)
                    _state.AddLog("刷新状态失败：" + message);
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void CheckExpiry(ClientSnapshot client)
    {
        if (!_state.Config.NotifyExpiry || !_state.ExpiryWarning) return;
        if (DateTime.Now - _lastExpiryNotify < TimeSpan.FromHours(6)) return;
        _lastExpiryNotify = DateTime.Now;
        var message = client.ExpiresAt <= DateTimeOffset.Now
            ? $"“{client.DisplayName}”已经到期，请及时续期。"
            : $"“{client.DisplayName}”还剩 {client.ExpiryText}（提前 {_state.Config.ExpiryReminderDays} 天提醒），请及时续期。";
        Notify?.Invoke("客户端即将到期", message);
    }

    public static async Task<int> ProbeTcpAsync(string host, int port, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host) || port is <= 0 or > 65535)
            throw new NpsApiException("桥接地址无效，请检查端口。");
        var cleanHost = host.Trim().TrimStart('[').TrimEnd(']');
        using var tcp = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var sw = Stopwatch.StartNew();
        try
        {
            await tcp.ConnectAsync(cleanHost, port, timeout.Token).ConfigureAwait(false);
            sw.Stop();
            return (int)sw.ElapsedMilliseconds;
        }
        catch (OperationCanceledException)
        {
            throw new NpsApiException($"桥接端口 {host}:{port} 连接超时，请检查防火墙或端口配置。");
        }
        catch (SocketException ex)
        {
            throw new NpsApiException($"桥接端口 {host}:{port} 不可达：{ex.SocketErrorCode}。请检查服务器端口和桥接地址。");
        }
    }

    public void Dispose()
    {
        StopPolling();
        _refreshGate.Dispose();
    }
}
