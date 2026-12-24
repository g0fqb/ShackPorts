using System.Diagnostics;
using System.Text.Json;

namespace ShackPorts;

/// <summary>Asks GitHub which release is the newest. Nothing is downloaded or installed: the user is told, and a button
/// opens the download page. No details of the user or the devices are sent.</summary>
static class Updates
{
    public const string DownloadPage = "https://github.com/g0fqb/ShackPorts/releases/latest";
    internal static string Api = "https://api.github.com/repos/g0fqb/ShackPorts/releases/latest";
    internal static Version Current = Normal(typeof(Updates).Assembly.GetName().Version!);

    static readonly HttpClient Http = MakeClient();
    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("ShackPorts");   // GitHub refuses requests without one
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>"v1.6.0" or "1.6" to a version; null if it is anything else.</summary>
    internal static Version? Parse(string? tag) =>
        Version.TryParse((tag ?? "").Trim().TrimStart('v', 'V'), out var v) ? Normal(v) : null;

    /// <summary>The newest published version, or null if GitHub could not be reached or gave an odd answer.</summary>
    public static async Task<Version?> Latest()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(Api));
            return Parse(doc.RootElement.GetProperty("tag_name").GetString());
        }
        catch { return null; }
    }

    public static void OpenDownloadPage() => Process.Start(new ProcessStartInfo(DownloadPage) { UseShellExecute = true });
}
