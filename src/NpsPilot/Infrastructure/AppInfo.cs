using System.Reflection;

namespace NpsPilot.Infrastructure;

public static class AppInfo
{
    public const string Name = "NPS Pilot";
    public const string ChineseName = "NPS 内网穿透客户端";
    public const string RepoUrl = "https://github.com/djylb/nps";
    public const string ProjectUrl = "https://github.com/kjkm550W/NPS-Pilot";
    public const string DocsUrl = "https://d-jy.net/docs/nps/#/";
    public const string ReleasesUrl = "https://github.com/djylb/nps/releases";
    public const string LatestReleaseApi = "https://api.github.com/repos/djylb/nps/releases/latest";
    public const string Author = "宇梦科技";
    public const string CoreVersion = "v0.35.6";
    public const string License = "GPL-3.0";
    public const string AppReleasesUrl = "https://blog.yumeng-kj.com/";
    public const string AppUpdateManifestUrl = "https://blog.yumeng-kj.com/upload/update.json";

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "1.5.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static string BuildDate => "2026.11";
}
