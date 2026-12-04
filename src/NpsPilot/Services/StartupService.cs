using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace NpsPilot.Services;

public static class StartupService
{
    private const string TaskName = "NpsPilot";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "NpsPilot";

    public static string LaunchCommand()
    {
        var processPath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
        if (string.IsNullOrWhiteSpace(processPath)) return "";

        // Development runs through dotnet.exe; register the assembly instead.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = Assembly.GetEntryAssembly()?.Location;
            return string.IsNullOrWhiteSpace(assembly)
                ? ""
                : $"\"{processPath}\" \"{assembly}\" --autostart";
        }

        return $"\"{processPath}\" --autostart";
    }

    public static bool IsEnabled()
    {
        try
        {
            var result = Run("schtasks.exe", "/Query", "/TN", TaskName);
            return result.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled, out string error)
    {
        error = "";
        RemoveLegacyRunValue();
        try
        {
            if (enabled)
            {
                var command = LaunchCommand();
                if (string.IsNullOrWhiteSpace(command))
                {
                    error = "无法确定当前程序路径。";
                    return false;
                }

                // /RL HIGHEST makes the logon task elevated too, matching the
                // requireAdministrator manifest of NpsPilot.exe without a UAC
                // prompt at every logon.
                var result = Run("schtasks.exe", "/Create", "/TN", TaskName, "/TR", command,
                    "/SC", "ONLOGON", "/RL", "HIGHEST", "/F");
                if (result.ExitCode != 0)
                {
                    error = Clean(result.Output);
                    return false;
                }
            }
            else
            {
                var result = Run("schtasks.exe", "/Delete", "/TN", TaskName, "/F");
                // Deleting a missing task is fine.
                if (result.ExitCode != 0 && !result.Output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
                    && !result.Output.Contains("找不到", StringComparison.OrdinalIgnoreCase))
                {
                    error = Clean(result.Output);
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string RegisteredCommand()
    {
        try
        {
            var result = Run("schtasks.exe", "/Query", "/TN", TaskName, "/V", "/FO", "LIST");
            return result.ExitCode == 0 ? result.Output : "";
        }
        catch
        {
            return "";
        }
    }

    private static void RemoveLegacyRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(LegacyValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Migration cleanup is best effort.
        }
    }

    private static (int ExitCode, string Output) Run(string file, params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = file,

            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动任务计划程序。");
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, output);
    }

    private static string Clean(string text)
    {
        text = text.Replace("\r", "").Trim();
        return string.IsNullOrWhiteSpace(text) ? "创建开机启动任务失败。" : text;
    }
}
