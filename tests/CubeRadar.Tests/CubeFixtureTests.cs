using System.Text.Json;
using CubeRadar.Core.Protocol;
using CubeRadar.Core.Radar;

namespace CubeRadar.Tests;

/// <summary>Real Hidden Cube lifecycles (fixtures/cubes/*.json): spawn → open start → open done → loot → removal.</summary>
public class CubeFixtureTests
{
    private const uint KeyItem = 0x259AC523;

    private static (JsonElement Root, List<(long T, ushort Op, byte[] Body)> Frames) Load(string name)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "cubes", name)));
        var frames = doc.RootElement.GetProperty("frames").EnumerateArray().Select(f => (
            f.GetProperty("t").GetInt64(),
            Convert.ToUInt16(f.GetProperty("op").GetString(), 16),
            Convert.FromHexString(f.GetProperty("hex").GetString()!))).ToList();
        return (doc.RootElement, frames);
    }

    [Fact]
    public void Two_verteron_cubes_are_spawned_opened_and_removed()
    {
        var (root, frames) = Load("2026-10-13_verteron_two_cubes.json");
        var self = root.GetProperty("self_id").GetUInt32();

        foreach (var cube in root.GetProperty("cubes").EnumerateArray())
        {
            var id = cube.GetProperty("id").GetUInt32();

            var spawns = frames.Where(f => f.Op == ObjectMessages.Spawn)
                .Select(f => ObjectMessages.TryParseSpawn(f.Body, out var s) ? s : default).Where(s => s.Id == id).ToList();
            var spawn = Assert.Single(spawns);
            Assert.Equal(cube.GetProperty("template").GetUInt32(), spawn.Template);
            Assert.Equal(1200039u, spawn.Template);
            Assert.Equal(cube.GetProperty("x").GetSingle(), spawn.X, 0.01f);
            Assert.Equal(cube.GetProperty("y").GetSingle(), spawn.Y, 0.01f);
            Assert.Equal(cube.GetProperty("z").GetSingle(), spawn.Z, 0.01f);
            var spawnTime = frames.First(f => f.Op == ObjectMessages.Spawn && ObjectMessages.TryParseSpawn(f.Body, out var s) && s.Id == id).T;
            Assert.InRange(spawnTime - spawn.CreatedMs, 0, 10 * 60_000); // created before it was seen

            var interactions = frames.Where(f => f.Op is ObjectMessages.OpenStart or ObjectMessages.OpenDone)
                .Select(f => ObjectMessages.TryParseInteraction(f.Body, f.Op == ObjectMessages.OpenDone, out var i) ? i : default)
                .Where(i => i.ObjectId == id).ToList();
            Assert.Equal(2, interactions.Count);
            Assert.False(interactions[0].Done);
            Assert.True(interactions[1].Done);
            Assert.All(interactions, i => Assert.Equal(self, i.ActorId));
            Assert.Equal((1u, KeyItem), (interactions[1].Count, interactions[1].Item));

            var removed = frames.Where(f => f.Op == ObjectMessages.Removed)
                .Select(f => ObjectMessages.TryParseRemoved(f.Body, out var r) ? r : default).Single(r => r.Id == id);
            Assert.Equal(ObjectMessages.ReasonDestroyed, removed.Reason);

            // Own position at the moment of opening: within a few metres of the cube.
            var openT = frames.First(f => f.Op == ObjectMessages.OpenStart && ObjectMessages.TryParseInteraction(f.Body, false, out var i) && i.ObjectId == id).T;
            var fix = frames.Where(f => f.T <= openT)
                .Select(f => PositionMessages.TryParse(f.Op, f.Body, out var p) ? p : default).Last(p => p.EntityId == self);
            var d = MathF.Sqrt(MathF.Pow(fix.X - spawn.X, 2) + MathF.Pow(fix.Y - spawn.Y, 2) + MathF.Pow(fix.Z - spawn.Z, 2));
            Assert.InRange(d, 0, 500);
        }
    }

    [Fact]
    public void New_template_1201756_and_1200040_cubes_show_up_when_they_spawn()
    {
        var (root, frames) = Load("2026-12-02_verteron_1201756_new_spots.json");
        var cubes = root.GetProperty("cubes").EnumerateArray().ToList();
        Assert.Equal([1200040u, 1201756u, 1201756u], cubes.Select(c => c.GetProperty("template").GetUInt32()));
        // The new type stands where the th.gl spot list has no cube, so it cannot be learned from a spot hit.
        Assert.All(cubes.Where(c => c.GetProperty("template").GetUInt32() == 1201756),
            c => Assert.True(c.GetProperty("nearest_thgl_spot_units").GetInt32() > 1_000));

        var engine = new RadarEngine(new RadarConfig { KeepGoneSeconds = 3600 });
        var learned = new List<uint>();
        engine.TemplateLearned += t => learned.Add(t.Template);
        var appeared = new List<(CubeState Cube, long T)>();
        long now = 0;
        engine.CubeAppeared += c => appeared.Add((c, now));
        foreach (var (t, op, body) in frames)
        {
            now = t;
            engine.OnFrame(t, op, body);
        }

        Assert.Empty(learned); // both are configured now
        Assert.Equal(cubes.Count, appeared.Count);
        foreach (var (expected, (cube, t)) in cubes.Zip(appeared))
        {
            Assert.Equal(expected.GetProperty("id").GetUInt32(), cube.ObjectId);
            Assert.Equal(expected.GetProperty("template").GetUInt32(), cube.Template);
            Assert.Equal("Verteron", cube.Zone);
            Assert.Null(cube.Learned);
            var spawnT = frames.First(f => f.Op == ObjectMessages.Spawn && ObjectMessages.TryParseSpawn(f.Body, out var s) && s.Id == cube.ObjectId).T;
            Assert.Equal(spawnT, t); // shown at the spawn, not only once somebody opens it
            Assert.Equal(CubeStatus.Opened, cube.Status);
            Assert.Equal(expected.GetProperty("opened_by").GetUInt32(), cube.OpenedBy);

            var done = frames.Where(f => f.Op == ObjectMessages.OpenDone)
                .Select(f => ObjectMessages.TryParseInteraction(f.Body, true, out var i) ? i : default).Single(i => i.ObjectId == cube.ObjectId);
            Assert.Equal((1u, KeyItem), (done.Count, done.Item));
        }
    }

    [Fact]
    public void Without_the_new_template_the_cube_only_shows_up_when_somebody_opens_it()
    {
        var (_, frames) = Load("2026-12-02_verteron_1201756_new_spots.json");
        var engine = new RadarEngine(new RadarConfig
        {
            KeepGoneSeconds = 3600,
            CubeTemplates = new() { [1200040] = new CubeTemplate(1200040, "Verteron", "verified") }, // as in 0.11.0 (no 1201756)
        });
        var appeared = new List<(uint Template, long T)>();
        long now = 0;
        engine.CubeAppeared += c => appeared.Add((c.Template, now));
        foreach (var (t, op, body) in frames)
        {
            now = t;
            engine.OnFrame(t, op, body);
        }

        var firstDone = frames.First(f => f.Op == ObjectMessages.OpenDone && f.Body.AsSpan().StartsWith(new byte[] { 0xC1, 0xC0, 0x01 })).T;
        Assert.Contains((1201756u, firstDone), appeared); // learned via the key item: 72 s after it was sent to us
    }
}
