using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NpsPilot.Models;

namespace NpsPilot.Services;

/// <summary>
/// Runs a short-lived visitor npc process for each active P2P tunnel. The
/// visitor opens 127.0.0.1:port and forwards through the nps server.
/// </summary>
public sealed class P2PConnector : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<int, Connection> _connections = new();
    private readonly AppState _state;
    private readonly NpcRunner _npc;

    public P2PConnector(AppState state, NpcRunner npc)
    {
        _state = state;
        _npc = npc;
    }

    public bool IsRunning(TunnelItem item)
    {
        lock (_gate) return IsAlive(item.Id);
    }

    public bool HasActive
    {
        get
        {
            lock (_gate) return _connections.Values.Any(connection => IsAlive(connection));
        }
    }

    public bool Start(TunnelItem item, out string error)
    {
        error = "";
        lock (_gate)
        {
            Prune();
            if (_state.IsNpcRunning)
            {
                error = "客户端已连接，请先停止客户端后再连接 P2P。";
                return false;
            }
            if (!item.TryGetP2PPort(out var port))
            {
                error = "本地端口必须是 1–65535 之间的数字。";
                return false;
            }
            if (_connections.Values.Any(connection =>
                    IsAlive(connection) && connection.Port == port && connection.TunnelId != item.Id))
            {
                error = $"本地端口 {port} 已被另一条正在运行的 P2P 隧道使用，请修改本地端口后再连接。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(item.AccessKey))
            {
                error = "这条 P2P 隧道没有访问密钥，无法建立连接。";
                return false;
            }
            if (string.IsNullOrWhiteSpace(item.TargetText))
            {
                error = "这条 P2P 隧道没有默认目标，请先在 nps 后台配置目标。";
                return false;
            }
            if (!CanBind(port, out var portError))
            {
                error = portError;
                return false;
            }

            var path = _npc.ResolveNpcPath();
            if (path is null)
            {
                error = "未找到 npc.exe。请将官方 npc.exe 放到程序目录的 core 文件夹，或在“关于”页下载核心。";
                return false;
            }

            string link;
            try { link = _npc.BuildLaunchLink(); }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }

            var target = item.TargetText.Replace("\r", "").Split('\n')[0].Trim();
            var local = "tcp_udp://127.0.0.1:" + port +
                        "?access=" + Uri.EscapeDataString(item.AccessKey.Trim()) +
                        "&target=" + Uri.EscapeDataString(target) +
                        "&conn_mode=auto";

            var psi = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add("-launch=" + link);
            psi.ArgumentList.Add("-L=" + local);
            psi.ArgumentList.Add("-log=off");

            try
            {
                var process = Process.Start(psi);
                if (process is null)
                {
                    error = "无法启动 P2P 连接进程。";
                    return false;
                }
                var output = new System.Text.StringBuilder();
                process.OutputDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data is not null) output.AppendLine(e.Data); };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                if (process.WaitForExit(900) && process.HasExited)
                {
                    var detail = output.ToString().Trim();
                    process.Dispose();
                    error = string.IsNullOrWhiteSpace(detail)
                        ? "P2P 连接进程启动后立即退出，请检查目标地址和本地端口。"
                        : detail;
                    return false;
                }

                _connections[item.Id] = new Connection(item.Id, port, process);
                item.SetP2PConnected(true);
                _state.SetP2PConnected(true);
                return true;
            }
            catch (Exception ex)
            {
                error = "启动 P2P 连接失败：" + ex.Message;
                return false;
            }
        }
    }

    public bool Stop(TunnelItem item, out string error)
    {
        error = "";
        lock (_gate)
        {
            if (!_connections.Remove(item.Id, out var connection)) return true;
            try
            {
                if (!connection.Process.HasExited)
                    connection.Process.Kill(entireProcessTree: true);
                connection.Process.WaitForExit(1500);
            }
            catch (Exception ex)
            {
                error = "停止 P2P 连接失败：" + ex.Message;
            }
            finally
            {
                connection.Process.Dispose();
            }

            item.SetP2PConnected(false);
            _state.SetP2PConnected(_connections.Values.Any(IsAlive));
            return error.Length == 0;
        }
    }

    public void StopAll()
    {
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
            {
                try
                {
                    if (!connection.Process.HasExited) connection.Process.Kill(entireProcessTree: true);
                    connection.Process.Dispose();
                }
                catch { /* best effort */ }
            }
            _connections.Clear();
            _state.SetP2PConnected(false);
        }
    }

    private bool IsAlive(int tunnelId)
        => _connections.TryGetValue(tunnelId, out var connection) && IsAlive(connection);

    private static bool IsAlive(Connection connection)
    {
        try { return !connection.Process.HasExited; }
        catch { return false; }
    }

    private void Prune()
    {
        foreach (var id in _connections.Where(pair => !IsAlive(pair.Value)).Select(pair => pair.Key).ToList())
        {
            if (_connections.Remove(id, out var connection)) connection.Process.Dispose();
        }
    }

    private bool CanBind(int port, out string error)
    {
        error = "";
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch
        {
            error = $"本地端口 {port} 已被其他程序占用，请修改本地端口后再连接。";
            return false;
        }
    }

    public void Dispose() => StopAll();

    private sealed record Connection(int TunnelId, int Port, Process Process);
}
