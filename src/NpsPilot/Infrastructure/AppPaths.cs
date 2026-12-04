namespace NpsPilot.Infrastructure;

public static class AppPaths
{
    /// <summary>Set NPSPILOT_DATA_DIR for portable/dev runs.</summary>
    public static string DataRoot
    {
        get
        {
            var custom = Environment.GetEnvironmentVariable("NPSPILOT_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(custom))
            {
                Directory.CreateDirectory(custom);
                return custom;
            }

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NpsPilot");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public static string LogDirectory => Path.Combine(DataRoot, "logs");

    public static string CoreDirectory => Path.Combine(AppContext.BaseDirectory, "core");
    public static string BundledNpc => Path.Combine(CoreDirectory, "npc.exe");

    public static string ServiceLogDirectory
    {
        get
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "NpsPilot", "logs");
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                // Development / unelevated runs fall back to the user data
                // directory. The installed app runs elevated and uses ProgramData.
                return EnsureLogDirectory();
            }
        }
    }

    public static string ServiceLogFile => Path.Combine(ServiceLogDirectory, "npc-service.log");

    public static string EnsureLogDirectory()
    {
        Directory.CreateDirectory(LogDirectory);
        return LogDirectory;
    }
}
