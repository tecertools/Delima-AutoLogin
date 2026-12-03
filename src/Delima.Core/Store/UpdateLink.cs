using System.Text.RegularExpressions;

namespace Delima.Core.Store;

/// <summary>
/// Validates the admin's remote-update link and turns common cloud share links into direct-download URLs.
/// </summary>
public static partial class UpdateLink
{
    /// <summary>
    /// Returns null if the link is usable (empty means "remote update off"), else a Bahasa Melayu error message.
    /// </summary>
    public static string? Validate(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        string trimmed = link.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal)) return null; // school LAN share
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) return null;
        return "Pautan mesti bermula dengan https:// (atau \\\\pelayan\\folder untuk perkongsian rangkaian sekolah).";
    }

    /// <summary>
    /// Converts Google Drive / OneDrive / Dropbox share links to direct-download links. Other links are returned trimmed.
    /// </summary>
    public static string ToDirectDownload(string link)
    {
        string url = link.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;

        if (uri.Host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase))
        {
            var m = DriveFileId().Match(url);
            if (m.Success) return $"https://drive.google.com/uc?export=download&id={m.Groups[1].Value}";
            return url;
        }

        if (uri.Host.EndsWith("dropbox.com", StringComparison.OrdinalIgnoreCase))
        {
            if (url.Contains("dl=0")) return url.Replace("dl=0", "dl=1");
            if (!url.Contains("dl=1")) return url + (uri.Query.Length > 0 ? "&dl=1" : "?dl=1");
            return url;
        }

        if (uri.Host.Equals("1drv.ms", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("sharepoint.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith("onedrive.live.com", StringComparison.OrdinalIgnoreCase))
        {
            if (!url.Contains("download=1")) return url + (uri.Query.Length > 0 ? "&download=1" : "?download=1");
        }

        return url;
    }

    [GeneratedRegex(@"(?:/file/d/|[?&]id=)([A-Za-z0-9_-]{10,})")]
    private static partial Regex DriveFileId();
}
