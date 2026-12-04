using System.Text.Json;
using NpsPilot.Infrastructure;
using NpsPilot.Models;

namespace NpsPilot.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile)) return new AppSettings();
            var json = File.ReadAllText(AppPaths.SettingsFile);
            var dto = JsonSerializer.Deserialize<SettingsDto>(json, JsonOptions);
            if (dto is null) return new AppSettings();

            var settings = new AppSettings
            {
                ServerUrl = dto.ServerUrl ?? "",
                Username = dto.Username ?? "",
                Password = string.IsNullOrEmpty(dto.PasswordCipher) ? dto.Password ?? "" : SecretProtector.Unprotect(dto.PasswordCipher),
                VKey = string.IsNullOrEmpty(dto.VKeyCipher) ? dto.VKey ?? "" : SecretProtector.Unprotect(dto.VKeyCipher),
                Mode = string.IsNullOrWhiteSpace(dto.Mode) ? "auto" : dto.Mode,
                BridgeHost = dto.BridgeHost ?? "",
                BridgePort = dto.BridgePort <= 0 ? 8024 : dto.BridgePort,
                BridgePath = string.IsNullOrWhiteSpace(dto.BridgePath) ? "/ws" : dto.BridgePath,
                BridgeOverride = dto.BridgeOverride ?? "",
                ClientId = dto.ClientId,
                ClientRemark = dto.ClientRemark ?? "",
                LastTestAt = dto.LastTestAt ?? "",
                AllowInsecureTls = dto.AllowInsecureTls,
                AutoConnect = dto.AutoConnect,
                AutoStartTunnelOnBoot = dto.AutoStartTunnelOnBoot,
                CloseToTray = dto.CloseToTray,
                StartMinimized = dto.StartMinimized,
                NotifyExpiry = dto.NotifyExpiry,
                RunAtLogin = dto.RunAtLogin,
                ExpiryReminderDays = dto.ExpiryReminderDays is >= 1 and <= 5 ? dto.ExpiryReminderDays : 3,
                AutoCloseMinutes = dto.AutoCloseMinutes is >= 0 and <= 1440 ? dto.AutoCloseMinutes : 30,
                ThemeMode = string.IsNullOrWhiteSpace(dto.ThemeMode) ? "system" : dto.ThemeMode,
                NpcPath = dto.NpcPath ?? "",
                P2PLocalPorts = dto.P2PLocalPorts ?? new Dictionary<int, int>()
            };

            if (!AppSettings.Modes.Any(m => m.Key == settings.Mode)) settings.Mode = "auto";
            return settings;
        }
        catch (Exception ex)
        {
            TryBackupCorruptSettings();
            AppLog.Write("settings", "读取设置失败：" + ex.Message);
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        try
        {
            var dto = new SettingsDto
            {
                ServerUrl = settings.ServerUrl.Trim(),
                Username = settings.Username.Trim(),
                PasswordCipher = SecretProtector.Protect(settings.Password),
                VKeyCipher = SecretProtector.Protect(settings.VKey),
                Mode = settings.Mode,
                BridgeHost = settings.BridgeHost,
                BridgePort = settings.BridgePort,
                BridgePath = settings.BridgePath,
                BridgeOverride = settings.BridgeOverride,
                ClientId = settings.ClientId,
                ClientRemark = settings.ClientRemark,
                LastTestAt = settings.LastTestAt,
                AllowInsecureTls = settings.AllowInsecureTls,
                AutoConnect = settings.AutoConnect,
                AutoStartTunnelOnBoot = settings.AutoStartTunnelOnBoot,
                CloseToTray = settings.CloseToTray,
                StartMinimized = settings.StartMinimized,
                NotifyExpiry = settings.NotifyExpiry,
                RunAtLogin = settings.RunAtLogin,
                ExpiryReminderDays = settings.ExpiryReminderDays,
                AutoCloseMinutes = settings.AutoCloseMinutes,
                ThemeMode = settings.ThemeMode,
                NpcPath = settings.NpcPath,
                P2PLocalPorts = new Dictionary<int, int>(settings.P2PLocalPorts)            };

            var json = JsonSerializer.Serialize(dto, JsonOptions);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.SettingsFile, true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write("settings", "保存设置失败：" + ex.Message);
            return false;
        }
    }

    private static void TryBackupCorruptSettings()
    {
        try
        {
            if (!File.Exists(AppPaths.SettingsFile)) return;
            var backup = AppPaths.SettingsFile + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Copy(AppPaths.SettingsFile, backup, true);
        }
        catch
        {
            // ignored
        }
    }

    private sealed class SettingsDto
    {
        public string? ServerUrl { get; set; }
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string? PasswordCipher { get; set; }
        public string? VKey { get; set; }
        public string? VKeyCipher { get; set; }
        public string? Mode { get; set; }
        public string? BridgeHost { get; set; }
        public int BridgePort { get; set; }
        public string? BridgePath { get; set; }
        public string? BridgeOverride { get; set; }
        public int ClientId { get; set; }
        public string? ClientRemark { get; set; }
        public string? LastTestAt { get; set; }
        public bool AllowInsecureTls { get; set; }
        public bool AutoConnect { get; set; }
        public bool AutoStartTunnelOnBoot { get; set; }
        public bool CloseToTray { get; set; } = true;
        public bool StartMinimized { get; set; }
        public bool NotifyExpiry { get; set; } = true;
        public bool RunAtLogin { get; set; }
        public int ExpiryReminderDays { get; set; } = 3;
        public int AutoCloseMinutes { get; set; } = 30;
        public string? ThemeMode { get; set; }
        public string? NpcPath { get; set; }
        public Dictionary<int, int>? P2PLocalPorts { get; set; }
    }
}
