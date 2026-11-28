using System.Text.RegularExpressions;

namespace CubeRadar.Core.Capture;

/// <summary>
/// Deletes old radar sessions (<c>captures\radar_yyyyMMdd_HHmmss\</c>: raw.pcapng, radar.log, …) so the captures folder
/// does not grow without end (≈ 100–700 MB per evening). Only folders the radar made itself, by their name; a
/// session's age is its newest file, so a long session counts from its end. Folders in use are skipped.
/// </summary>
public static partial class CaptureRetention
{
    public sealed record Result(int Deleted, long Bytes, int Skipped);

    [GeneratedRegex(@"^radar_\d{8}_\d{6}$")]
    private static partial Regex SessionName();

    /// <param name="keepDays">Sessions untouched for longer are deleted; 0 or less = keep everything.</param>
    /// <param name="current">The running session's folder, never deleted.</param>
    public static Result Run(string capturesDir, int keepDays, string? current, DateTime nowUtc)
    {
        if (keepDays <= 0 || !Directory.Exists(capturesDir)) return new Result(0, 0, 0);
        var cutoff = nowUtc - TimeSpan.FromDays(keepDays);
        int deleted = 0, skipped = 0;
        long bytes = 0;
        foreach (var dir in new DirectoryInfo(capturesDir).EnumerateDirectories())
        {
            if (!SessionName().IsMatch(dir.Name)) continue;
            if (current is not null && Path.GetFullPath(dir.FullName).TrimEnd('\\', '/')
                    .Equals(Path.GetFullPath(current).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var files = dir.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                var newest = files.Select(f => f.LastWriteTimeUtc).Append(dir.LastWriteTimeUtc).Max();
                if (newest >= cutoff) continue;
                var size = files.Sum(f => f.Length);
                dir.Delete(recursive: true);
                deleted++;
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++; // a file is open (Wireshark, a replay): next time
            }
        }
        return new Result(deleted, bytes, skipped);
    }
}
