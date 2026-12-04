using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NpsPilot.Infrastructure;
using NpsPilot.Models;

namespace NpsPilot.Services;

public sealed class NpcException : Exception
{
    public NpcException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Controls the official npc Windows service. The app never runs npc as a
/// temporary child process: the service survives the GUI process and is
/// restored when NPS Pilot is opened again.
/// </summary>
public sealed class NpcRunner : IDisposable
{
    public const string ServiceName = "Npc";
    private readonly object _gate = new();
    private readonly object _logGate = new();
    private readonly AppState _state;
    private long _logLength;

    public NpcRunner(AppState state) => _state = state;

    public bool IsRunning => IsServiceRunning();

    public bool IsServiceInstalled => QueryService().ExitCode == 0;

    public string? ResolveNpcPath()
    {
        if (!string.IsNullOrWhiteSpace(_state.Config.NpcPath) && File.Exists(_state.Config.NpcPath))
            return _state.Config.NpcPath;
        if (File.Exists(AppPaths.BundledNpc)) return AppPaths.BundledNpc;

        var besideExe = Path.Combine(AppContext.BaseDirectory, "npc.exe");
        if (File.Exists(besideExe)) return besideExe;

        var downloaded = Path.Combine(AppPaths.DataRoot, "core", "npc.exe");
        if (File.Exists(downloaded)) return downloaded;

        var current = Path.Combine(Environment.CurrentDirectory, "npc.exe");
        return File.Exists(current) ? current : null;
    }

    public string BuildLaunchLink()
    {
        var config = _state.Config;
        if (string.IsNullOrWhiteSpace(config.VKey))
            throw new NpcException("请先填写客户端 VKey。");

        var bridge = NpsApiClient.ParseBridge(new ClientListResult
        {
            BridgeAddress = config.BridgeHost,
            BridgePort = config.BridgePort,
            BridgeType = config.Mode
        }, config.ServerUrl, config.BridgeOverride);

        var host = bridge.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            if (Uri.TryCreate(config.ServerUrl, UriKind.Absolute, out var uri)) host = uri.Host;
            else throw new NpcException("无法确定服务器桥接地址，请先测试连接或手动填写桥接地址。");
        }

        var port = bridge.Port > 0 ? bridge.Port : 8024;
        var mode = AppSettings.ModeOptions.Find(config.Mode).Key;
        var vkey = Uri.EscapeDataString(config.VKey.Trim());

        if (mode is "auto" or "ws" or "wss" or "http" or "https")
        {
            var path = string.IsNullOrWhiteSpace(bridge.Path) ? "/ws" : bridge.Path;
            if (!path.StartsWith('/')) path = "/" + path;
            return $"npc://{vkey}@{host}:{port}{path}?type={mode}&subprotocol=binary";
        }

        return $"npc://{vkey}@{host}:{port}?type={mode}";
    }

    public string BuildMaskedLink()
    {
        try
        {
            var link = BuildLaunchLink();
            var at = link.IndexOf('@');
            return at > 6 ? "npc://***" + link[at..] : "npc://***";
        }
        catch
        {
            return "npc://***";
        }
    }

    /// <summary>Called at startup so a service left running by an earlier GUI session is visible.</summary>
    public bool AttachExistingService()
    {
        var running = IsServiceRunning();
        _state.IsNpcRunning = running;
        if (running)
        {
            _state.AddLog("检测到 npc Windows 服务仍在运行，已恢复连接状态。");
            _state.SetPhase(ConnectionPhase.Connecting, "npc 服务运行中，正在同步服务端状态");
            if (!IsTraceLoggingConfigured())
            {
                try
                {
                    _state.AddLog("正在把 npc 日志级别从旧配置切换为 trace，以显示访客 IP…");
                    Stop();
                    Start();
                    running = IsServiceRunning();
                }
                catch (Exception ex)
                {
                    _state.AddLog("切换 trace 日志失败：" + ex.Message);
                    running = IsServiceRunning();
                }
            }
            OpenLogAtEnd();
        }
        return running;
    }

    private bool IsTraceLoggingConfigured()
    {
        var result = RunProcess("sc.exe", "qc", ServiceName, timeoutMs: 5000);
        return result.ExitCode == 0 &&
               result.Output.Contains("--log_level=trace", StringComparison.OrdinalIgnoreCase);
    }

    public void Start()
    {
        string path;
        string link;
        try
        {
            path = ResolveNpcPath() ?? throw new NpcException(
                "未找到 npc.exe。请将官方 npc.exe 放到程序目录的 core 文件夹，或在“关于”页下载核心。");
            link = BuildLaunchLink();
        }
        catch (Exception ex) when (ex is not NpcException)
        {
            throw new NpcException(ex.Message, ex);
        }

        lock (_gate)
        {
            if (IsServiceRunning())
            {
                if (IsTraceLoggingConfigured())
                {
                    _state.IsNpcRunning = true;
                    return;
                }
                _state.AddLog("检测到旧日志级别，正在重新配置 npc 为 trace 日志…");
                RunNpc(path, "stop");
                WaitForServiceStop(TimeSpan.FromSeconds(8));
            }

            _state.AddLog("正在注册 npc Windows 服务…");
            var uninstall = RunNpc(path, "uninstall");
            if (uninstall.ExitCode != 0 && !LooksLikeMissingService(uninstall.Output))
                _state.AddLog("清理旧服务：" + FirstLine(uninstall.Output));

            var logPath = AppPaths.ServiceLogFile;
            var install = RunNpc(path,
                "install",
                "-launch=" + link,
                "-log=file",
                "-log_path=" + logPath,
                "-log_level=trace",
                "-log_max_size=2",
                "-log_max_days=3",
                "-log_max_files=5",
                "-debug=false");
            if (install.ExitCode != 0)
                throw new NpcException("注册 npc 服务失败：" + FirstLine(install.Output));

            RunProcess("sc.exe", "config", ServiceName + " start= auto", 5000);
            var start = RunNpc(path, "start");
            if (start.ExitCode != 0)
                throw new NpcException("启动 npc 服务失败：" + FirstLine(start.Output));

            if (!WaitForService(TimeSpan.FromSeconds(12)))
                throw new NpcException("npc 服务已安装，但未能在 12 秒内进入运行状态。" +
                                       (string.IsNullOrWhiteSpace(start.Output) ? "" : " " + FirstLine(start.Output)));

            _logLength = 0;
            OpenLogAtEnd();
            _state.IsNpcRunning = true;
            _state.AddLog("npc 已作为 Windows 服务启动：" + BuildMaskedLink());
            _state.AddLog("服务名：" + ServiceName + " · 日志：" + logPath);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!IsServiceInstalled)
            {
                _state.IsNpcRunning = false;
                return;
            }

            _state.AddLog("正在停止 npc Windows 服务…");
            var path = ResolveNpcPath();
            if (path is not null)
            {
                var result = RunNpc(path, "stop");
                if (result.ExitCode != 0) _state.AddLog("停止服务：" + FirstLine(result.Output));
            }
            WaitForServiceStop(TimeSpan.FromSeconds(8));
            _state.IsNpcRunning = false;
            _state.AddLog("npc Windows 服务已停止。");
        }
    }

    public void UninstallService()
    {
        var path = ResolveNpcPath();
        if (path is null) return;
        RunNpc(path, "stop");
        RunNpc(path, "uninstall");
        _state.IsNpcRunning = false;
    }

    /// <summary>Called when the GUI exits; it deliberately leaves the service running.</summary>
    public void Dispose()
    {
        // Do not stop the service here. NPS Pilot is only the control surface.
    }

    /// <summary>Append newly written lines from the npc service log to the UI log.</summary>
    public void PumpServiceLog()
    {
        lock (_logGate)
        {
            PumpServiceLogCore();
        }
    }

    private void PumpServiceLogCore()
    {
        var path = AppPaths.ServiceLogFile;
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < _logLength) _logLength = 0;
            if (stream.Length == _logLength) return;
            stream.Seek(_logLength, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, leaveOpen: true);
            var text = reader.ReadToEnd();
            _logLength = stream.Position;
            var batch = text.Replace("\r", "").Split('\n')
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(200)
                .Select(FormatServiceLogLine)
                .ToArray();
            _state.AddLogs(batch);
        }
        catch
        {
            // The service log may be rotating; retry on the next poll.
        }
    }

    public void TrimWorkingSet()
    {
        MemoryOptimizer.TrimProcesses("npc");
    }

    public async Task<string?> GetInstalledVersionAsync(CancellationToken ct = default)
    {
        var path = ResolveNpcPath();
        if (path is null) return null;
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = path,
                WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            info.ArgumentList.Add("-version");
            using var process = Process.Start(info);
            if (process is null) return null;
            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { }
                return null;
            }

            var text = (await stdoutTask.ConfigureAwait(false)) + "\n" + (await stderrTask.ConfigureAwait(false));
            var match = Regex.Match(text,
                @"(?:^|\r?\n)\s*Version:\s*([^\r\n]+)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }
        catch (Exception ex)
        {
            AppLog.Write("core-version", "读取 npc 版本失败：" + ex.Message);
            return null;
        }
    }

    private bool IsServiceRunning()
    {
        var result = QueryService();
        return result.ExitCode == 0 &&
               Regex.IsMatch(result.Output, @"\bSTATE\s*:\s*\d+\s+RUNNING\b", RegexOptions.IgnoreCase);
    }

    private (int ExitCode, string Output) QueryService()
        => RunProcess("sc.exe", "query", ServiceName, timeoutMs: 5000);

    private bool WaitForService(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (IsServiceRunning()) return true;
            Thread.Sleep(400);
        }
        return false;
    }

    private void WaitForServiceStop(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (!IsServiceRunning()) return;
            Thread.Sleep(300);
        }
    }

    private (int ExitCode, string Output) RunNpc(string path, params string[] args)
    {
        var list = new[] { path }.Concat(args).ToArray();
        var info = new ProcessStartInfo
        {
            FileName = list[0],
            WorkingDirectory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        for (var i = 1; i < list.Length; i++) info.ArgumentList.Add(list[i]);
        try
        {
            using var process = Process.Start(info);
            if (process is null) return (-1, "无法启动 npc.exe。");
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(30000))
            {
                try { process.Kill(true); } catch { }
                return (-1, "npc 命令执行超时。");
            }
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private static (int ExitCode, string Output) RunProcess(string file, string arg1, string arg2, int timeoutMs)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = file,
                Arguments = arg1 + " " + arg2,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var process = Process.Start(info);
            if (process is null) return (-1, "");
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(timeoutMs)) return (-1, "服务查询超时。");
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    private void OpenLogAtEnd()
    {
        try
        {
            var file = AppPaths.ServiceLogFile;
            if (!File.Exists(file))
            {
                _logLength = 0;
                return;
            }

            var length = new FileInfo(file).Length;
            if (length > 0)
            {
                const int maxTailBytes = 96 * 1024;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                stream.Seek(Math.Max(0, length - maxTailBytes), SeekOrigin.Begin);
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                var tail = reader.ReadToEnd().Replace("\r", "").Split('\n')
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .TakeLast(100);
                _state.AddLogs(tail.Select(FormatServiceLogLine));
            }
            _logLength = length;
        }
        catch { _logLength = 0; }
    }

    private static string FormatServiceLogLine(string line)
    {
        var visitor = line.Contains("msg=\"visitor connection\"", StringComparison.OrdinalIgnoreCase) ||
                      line.Contains("msg=\"tcp connection\"", StringComparison.OrdinalIgnoreCase) ||
                      line.Contains("msg=\"udp session\"", StringComparison.OrdinalIgnoreCase) ||
                      line.Contains("msg=\"ack sent\"", StringComparison.OrdinalIgnoreCase) ||
                      (line.Contains("src_ip=", StringComparison.OrdinalIgnoreCase) &&
                       (line.Contains("module=proxy", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("module=core", StringComparison.OrdinalIgnoreCase)));
        return visitor ? "[访客] " + line : "[npc] " + line;
    }

    private static bool LooksLikeMissingService(string text)
        => text.Contains("1060", StringComparison.OrdinalIgnoreCase) ||
           text.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
           text.Contains("不存在", StringComparison.OrdinalIgnoreCase);

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Replace("\r", "").Split('\n').FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
        return line.Length > 240 ? line[..240] + "…" : line;
    }
}

internal static class MemoryOptimizer
{
    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    public static void TrimProcesses(params string[] names)
    {
        foreach (var name in names)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try { EmptyWorkingSet(process.Handle); }
                catch { }
                finally { process.Dispose(); }
            }
        }
    }

    public static void TrimCurrent()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            EmptyWorkingSet(process.Handle);
        }
        catch { }
    }
}
