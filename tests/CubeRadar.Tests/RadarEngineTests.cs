using System.Text.Json;
using CubeRadar.Core.Radar;

namespace CubeRadar.Tests;

public class RadarEngineTests
{
    private static List<(long T, ushort Op, byte[] Body)> CubeFrames()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "cubes", "2026-10-13_verteron_two_cubes.json")));
        return doc.RootElement.GetProperty("frames").EnumerateArray().Select(f => (
            f.GetProperty("t").GetInt64(),
            Convert.ToUInt16(f.GetProperty("op").GetString(), 16),
            Convert.FromHexString(f.GetProperty("hex").GetString()!))).ToList();
    }

    [Fact]
    public void Real_cube_lifecycle_ends_opened_by_us_and_is_stored()
    {
        using var store = new SqliteRadarStore(":memory:", "test");
        var engine = new RadarEngine(new RadarConfig { KeepGoneSeconds = 3600 }, store);
        var appeared = new List<uint>();
        engine.CubeAppeared += c => appeared.Add(c.ObjectId);
        foreach (var (t, op, body) in CubeFrames()) engine.OnFrame(t, op, body);

        Assert.Equal(new uint[] { 65509, 34438 }, appeared);
        Assert.Equal(9180u, engine.SelfId);
        var s = engine.Snapshot();
        Assert.Equal(2, s.Cubes.Count);
        Assert.All(s.Cubes, c =>
        {
            Assert.Equal(nameof(CubeStatus.Opened), c.Status);
            Assert.True(c.OpenedBySelf);
            Assert.Equal("Verteron", c.Zone);
        });
        Assert.NotNull(s.Self);

        var csv = store.Export(json: false).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, csv.Length); // header + 2 sightings
        Assert.Contains(csv, l => l.Contains(",65509,1200039,Verteron,") && l.Contains(",Opened,"));
    }

    [Fact]
    public void Out_of_view_cube_that_is_not_sent_again_when_we_come_close_is_gone()
    {
        var frames = CubeFrames();
        var engine = new RadarEngine(new RadarConfig());
        var spawn = frames.First(f => f.Op == 0x3436);                                // cube 65509
        var fixes = frames.Where(f => f.Op == 0x2A38).ToList();
        var near = fixes.Single(f => f.T == 1791884830559);                           // 195 units from cube 65509

        foreach (var f in fixes.Take(4)) engine.OnFrame(f.T - 100_000, f.Op, f.Body); // votes: we are 9180
        engine.OnFrame(spawn.T, spawn.Op, spawn.Body);
        engine.OnFrame(spawn.T + 1_000, 0x3536, [0xE5, 0xFF, 0x03, 0x01, 0x01, 0x00]); // left view (reason 01)
        Assert.Equal(nameof(CubeStatus.OutOfView), engine.Snapshot().Cubes.Single().Status);

        engine.OnFrame(spawn.T + 60_000, near.Op, near.Body);                         // back next to it, no 34 36
        engine.OnFrame(spawn.T + 62_000, 0x0036, new byte[8]);
        Assert.Equal(nameof(CubeStatus.OutOfView), engine.Snapshot().Cubes.Single().Status);
        engine.OnFrame(spawn.T + 63_100, 0x0036, new byte[8]);
        Assert.Equal(nameof(CubeStatus.Gone), engine.Snapshot().Cubes.Single().Status);
    }

    [Fact]
    public void Cube_sent_again_is_visible_again()
    {
        var frames = CubeFrames();
        var engine = new RadarEngine(new RadarConfig());
        var spawn = frames.First(f => f.Op == 0x3436);
        engine.OnFrame(spawn.T, spawn.Op, spawn.Body);
        engine.OnFrame(spawn.T + 1_000, 0x3536, [0xE5, 0xFF, 0x03, 0x01, 0x01, 0x00]);
        engine.OnFrame(spawn.T + 9_000, spawn.Op, spawn.Body);
        var c = engine.Snapshot().Cubes.Single();
        Assert.Equal(nameof(CubeStatus.Visible), c.Status);
        Assert.Equal(spawn.T + 9_000, c.LastSeenMs);
    }

    [Fact]
    public void Unknown_template_opened_with_the_key_item_is_learned_as_a_cube()
    {
        var frames = CubeFrames();
        var engine = new RadarEngine(new RadarConfig { CubeTemplates = new(), KeepGoneSeconds = 3600 }); // knows no cube template
        var learned = new List<uint>();
        engine.TemplateLearned += t => learned.Add(t.Template);
        foreach (var (t, op, body) in frames) engine.OnFrame(t, op, body);
        Assert.Equal(new uint[] { 1200039 }, learned);
        Assert.Equal(2, engine.Snapshot().Cubes.Count);
    }

    private static readonly byte[] LeftView65509 = [0xE5, 0xFF, 0x03, 0x01, 0x01, 0x00];
    private static readonly byte[] LeftView34438 = [0x86, 0x8D, 0x02, 0x01, 0x01, 0x00];
    private const long Minute = 60_000;

    private static void Tick(RadarEngine engine, long t) => engine.OnFrame(t, 0x0036, new byte[8]); // heartbeat: time goes on

    [Fact]
    public void Hidden_cube_is_left_out_stays_hidden_when_sent_again_and_comes_back_on_unhide()
    {
        var spawn = CubeFrames().First(f => f.Op == 0x3436); // cube 65509
        var engine = new RadarEngine(new RadarConfig());
        var appeared = 0;
        engine.CubeAppeared += _ => appeared++;
        engine.OnFrame(spawn.T, spawn.Op, spawn.Body);

        Assert.True(engine.Hide(65509));
        Assert.False(engine.Hide(65509));  // already hidden
        Assert.False(engine.Hide(12345));  // unknown
        var s = engine.Snapshot();
        Assert.Empty(s.Cubes);
        Assert.Equal(1, s.HiddenCubes);
        Assert.Null(s.Target());

        engine.OnFrame(spawn.T + 1_000, 0x3536, LeftView65509);
        engine.OnFrame(spawn.T + 9_000, spawn.Op, spawn.Body); // back in view: no sound, still hidden
        Assert.Equal(1, appeared);
        Assert.Empty(engine.Snapshot().Cubes);

        Assert.Equal(1, engine.UnhideAll());
        s = engine.Snapshot();
        Assert.Equal(nameof(CubeStatus.Visible), s.Cubes.Single().Status);
        Assert.Equal(0, s.HiddenCubes);
    }

    [Fact]
    public void Cube_without_news_expires_and_shows_up_as_new_when_sent_again()
    {
        var spawn = CubeFrames().First(f => f.Op == 0x3436);
        var engine = new RadarEngine(new RadarConfig());
        engine.SetExpireMinutes(10);
        var appeared = 0;
        var expired = new List<uint>();
        engine.CubeAppeared += _ => appeared++;
        engine.CubeExpired += c => expired.Add(c.ObjectId);
        var t = spawn.T;
        engine.OnFrame(t, spawn.Op, spawn.Body);

        Tick(engine, t + 9 * Minute);
        Assert.Single(engine.Snapshot().Cubes);
        engine.OnFrame(t + 9 * Minute, 0x3536, LeftView65509); // leaving view is news: the 10 minutes start again
        Tick(engine, t + 19 * Minute);
        Assert.Equal(nameof(CubeStatus.OutOfView), engine.Snapshot().Cubes.Single().Status);
        Assert.Empty(expired);

        Tick(engine, t + 19 * Minute + 1_000);
        Assert.Empty(engine.Snapshot().Cubes);
        Assert.Equal(new uint[] { 65509 }, expired);

        engine.OnFrame(t + 25 * Minute, spawn.Op, spawn.Body); // still there after all: a new sighting (sound)
        Assert.Equal(2, appeared);
        Assert.Equal(nameof(CubeStatus.Visible), engine.Snapshot().Cubes.Single().Status);
    }

    [Fact]
    public void Without_expiry_a_visible_cube_stays()
    {
        var spawn = CubeFrames().First(f => f.Op == 0x3436);
        var engine = new RadarEngine(new RadarConfig()); // the engine's default: no expiry
        engine.OnFrame(spawn.T, spawn.Op, spawn.Body);
        Tick(engine, spawn.T + 120 * Minute);
        Assert.Single(engine.Snapshot().Cubes);
    }

    [Fact]
    public void Hidden_cube_dropped_by_expiry_stays_hidden_and_silent_when_sent_again()
    {
        var spawn = CubeFrames().First(f => f.Op == 0x3436);
        var engine = new RadarEngine(new RadarConfig());
        engine.SetExpireMinutes(10);
        var appeared = 0;
        engine.CubeAppeared += _ => appeared++;
        engine.OnFrame(spawn.T, spawn.Op, spawn.Body);
        engine.Hide(65509);

        Tick(engine, spawn.T + 11 * Minute);
        Assert.Equal(0, engine.Snapshot().HiddenCubes); // dropped
        engine.OnFrame(spawn.T + 12 * Minute, spawn.Op, spawn.Body);
        var s = engine.Snapshot();
        Assert.Empty(s.Cubes);
        Assert.Equal(1, s.HiddenCubes);
        Assert.Equal(1, appeared);
    }

    [Fact]
    public void Target_is_the_nearest_visible_cube_and_HideTarget_moves_on_to_the_next()
    {
        var frames = CubeFrames();
        var spawns = frames.Where(f => f.Op == 0x3436).Take(2).ToList(); // 65509, 34438 (≈ 84 m apart)
        var fixes = frames.Where(f => f.Op == 0x2A38).ToList();
        var near = fixes.Single(f => f.T == 1791884830559);              // 195 units from cube 65509
        var engine = new RadarEngine(new RadarConfig());
        foreach (var f in fixes.Take(4)) engine.OnFrame(f.T - 100_000, f.Op, f.Body); // votes: we are 9180
        var t = spawns[1].T;
        foreach (var f in spawns) engine.OnFrame(t, f.Op, f.Body);
        engine.OnFrame(t, near.Op, near.Body);

        Assert.Equal(65509u, engine.Snapshot().Target()?.ObjectId);
        Assert.Equal(65509u, engine.HideTarget());
        Assert.Equal(34438u, engine.Snapshot().Target()?.ObjectId);

        engine.OnFrame(t + 1_000, 0x3536, LeftView34438); // out of view: still the target, as nothing visible is left
        Assert.Equal(34438u, engine.Snapshot().Target()?.ObjectId);
        Assert.Equal(34438u, engine.HideTarget());
        Assert.Null(engine.HideTarget());
        Assert.Equal(2, engine.Snapshot().HiddenCubes);
    }

    [Fact]
    public void Bearing_follows_the_configured_north()
    {
        var north = Orientation.Parse("-y");
        Assert.Equal(0, north.Bearing(0, 0, 0, -100), 3);   // −Y = north
        Assert.Equal(90, north.Bearing(0, 0, 100, 0), 3);   // +X = east
        Assert.Equal(180, north.Bearing(0, 0, 0, 100), 3);
        Assert.Equal("SW", Orientation.Compass(225));
    }
}
