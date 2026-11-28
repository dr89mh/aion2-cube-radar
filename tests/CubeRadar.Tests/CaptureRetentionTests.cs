using CubeRadar.Core.Capture;

namespace CubeRadar.Tests;

public class CaptureRetentionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cuberadar_retention_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    public CaptureRetentionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>A session folder whose files (and the folder) were last written <paramref name="daysAgo"/> days before Now.</summary>
    private string Session(string name, double daysAgo, int bytes = 100)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "raw.pcapng");
        File.WriteAllBytes(file, new byte[bytes]);
        var t = Now - TimeSpan.FromDays(daysAgo);
        File.SetLastWriteTimeUtc(file, t);
        Directory.SetLastWriteTimeUtc(dir, t);
        return dir;
    }

    [Fact]
    public void Deletes_only_radar_sessions_older_than_the_limit()
    {
        var old = Session("radar_20261101_190000", 27, bytes: 1234);
        var recent = Session("radar_20261125_164525", 3);
        var research = Session("20261013_114345", 40);       // not a radar session: never touched
        var other = Session("arrowcheck_20261107_160057", 21);

        var r = CaptureRetention.Run(_root, 7, current: null, Now);

        Assert.Equal(1, r.Deleted);
        Assert.Equal(1234, r.Bytes);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
        Assert.True(Directory.Exists(research));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void A_long_session_counts_from_its_newest_file()
    {
        var dir = Session("radar_20261110_184929", 10);
        var log = Path.Combine(dir, "radar.log");
        File.WriteAllText(log, "still written");
        File.SetLastWriteTimeUtc(log, Now - TimeSpan.FromDays(2));
        Directory.SetLastWriteTimeUtc(dir, Now - TimeSpan.FromDays(10)); // only the log is recent

        Assert.Equal(0, CaptureRetention.Run(_root, 7, current: null, Now).Deleted);
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void Keeps_the_running_session_and_everything_when_switched_off()
    {
        var current = Session("radar_20261101_190000", 30);
        Assert.Equal(0, CaptureRetention.Run(_root, 7, current + Path.DirectorySeparatorChar, Now).Deleted);
        Assert.Equal(0, CaptureRetention.Run(_root, 0, current: null, Now).Deleted);
        Assert.True(Directory.Exists(current));
        Assert.Equal(0, CaptureRetention.Run(Path.Combine(_root, "missing"), 7, null, Now).Deleted);
    }
}
