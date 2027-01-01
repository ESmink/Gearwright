using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Cartography;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Gearwright.Rifts;

public sealed class RiftWorkshopSystem : ModSystem
{
    internal const int Range = 24, ForkRange = 6;
    private readonly Dictionary<BlockPos, RiftMachine> machines = new();
    private readonly Dictionary<(int, int), List<RiftMachine>> generators = new();
    private volatile Dictionary<(int, int), BlockPos[]> steam = new();
    private ICoreAPI? api;
    private ModSystemRifts? vanilla;
    private SystemTemporalStability? stability;
    private long listener;
    private const string BreachChannel = "gearwright-rift-breaches";
    private ICoreServerAPI? server;
    private IServerNetworkChannel? channel;
    private readonly Dictionary<string,BlockPos[]> visible = new();
    private RiftBreachAreas breaches = new();
    private volatile BlockPos[] centers = [];
    private bool loaded;
    private float elapsed;
    internal const string WindowShader = "gearwrightcontainedrift";
    private ICoreClientAPI? client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = api;
        api.Network.RegisterChannel(BreachChannel).RegisterMessageType<RiftBreachSnapshot>()
            .SetMessageHandler<RiftBreachSnapshot>(Receive);
        api.Event.ReloadShader += LoadWindowShader;
        LoadWindowShader();
    }

    // Natural rifts and their renderer can be disabled by world settings.
    // Keep one file shader for all the contained openings on this client.
    private bool LoadWindowShader()
    {
        var shaders = client!.Shader;
        var program = shaders.NewShaderProgram();
        program.AssetDomain = "gearwright";
        program.VertexShader = shaders.NewShader(EnumShaderType.VertexShader);
        program.FragmentShader = shaders.NewShader(EnumShaderType.FragmentShader);
        shaders.RegisterFileShaderProgram(WindowShader, program);
        if (program.Compile()) return true;
        program.Dispose();
        client.Logger.Error("[Gearwright] Could not compile the contained rift shader. Trying the natural rift effect.");
        return false;
    }

    public override void Start(ICoreAPI api)
    {
        this.api = api;
        api.RegisterBlockClass("GearwrightRiftMachine", typeof(BlockRiftMachine));
        api.RegisterBlockEntityClass("GearwrightRiftMachine", typeof(RiftMachine));
        api.RegisterBlockBehaviorClass("GearwrightRiftRing", typeof(BlockBehaviorCartographyMultiblock));
        api.RegisterBlockBehaviorClass("GearwrightRiftFork", typeof(ProcessVatFootprint));
        stability = api.ModLoader.GetModSystem<SystemTemporalStability>();
        if (stability != null) stability.OnGetTemporalStability += Stabilize;
    }

    public override void StartServerSide(ICoreServerAPI server)
    {
        this.server = server;
        channel = server.Network.RegisterChannel(BreachChannel).RegisterMessageType<RiftBreachSnapshot>();
        server.Event.SaveGameLoaded += Load;
        server.Event.SaveGameCreated += Load;
        server.Event.GameWorldSave += Save;
        server.Event.PlayerNowPlaying += Join;
        server.Event.PlayerLeave += Leave;
        vanilla = server.ModLoader.GetModSystem<ModSystemRifts>();
        if (vanilla != null) vanilla.OnTrySpawnRift += PreventNatural;
        listener = server.Event.RegisterGameTickListener(Tick, 250);
    }

    private void Load()
    {
        if (loaded) return;
        loaded = true;
        breaches = RiftBreachAreas.Read(server!.WorldManager.SaveGame.GetData(RiftBreachAreas.Key),server.Logger);
        centers = breaches.Centers;
    }

    private void Save()
    {
        if (!loaded || !breaches.Dirty || breaches.Write() is not { } bytes) return;
        server!.WorldManager.SaveGame.StoreData(RiftBreachAreas.Key,bytes);
        breaches.Saved();
    }

    private void Join(IServerPlayer player)
    {
        visible.Remove(player.PlayerUID);
        UpdatePlayer(player);
    }

    private void Leave(IServerPlayer player) => visible.Remove(player.PlayerUID);

    // Keep unrevealed workshops out of distant players' network packets.
    private void UpdatePlayer(IServerPlayer player)
    {
        if (player.Entity?.Pos is not { } pos) return;
        const double interest = RiftBreachAreas.Radius + 32;
        var nearby = centers.Where(c => c.dimension == pos.Dimension &&
            pos.SquareDistanceTo(c.X+.5,c.Y+.5,c.Z+.5) <= interest*interest).ToArray();
        if (visible.TryGetValue(player.PlayerUID,out var prior) && prior.SequenceEqual(nearby)) return;
        channel!.SendPacket(RiftBreachSnapshot.From(nearby),player);
        visible[player.PlayerUID] = nearby;
    }

    internal void Receive(RiftBreachSnapshot snapshot) => centers = snapshot.Positions();

    private void UpdatePlayers()
    {
        if (server == null) return;
        foreach (var player in server.World.AllOnlinePlayers.OfType<IServerPlayer>()) UpdatePlayer(player);
    }

    internal void Add(RiftMachine m)
    {
        if (machines.TryGetValue(m.Pos, out var previous)) Remove(previous);
        machines[m.Pos.Copy()] = m;
        if (m.Generator)
        {
            var key = (m.Pos.X >> 5, m.Pos.Z >> 5);
            if (!generators.TryGetValue(key, out var list)) generators[key] = list = new();
            list.Add(m);
        }
        else if (m.Running) PublishSteam();
    }

    internal void Remove(RiftMachine m)
    {
        if (machines.GetValueOrDefault(m.Pos) != m) return;
        machines.Remove(m.Pos);
        if (m.Generator)
        {
            var key = (m.Pos.X >> 5, m.Pos.Z >> 5);
            generators[key].Remove(m);
            if (generators[key].Count == 0) generators.Remove(key);
        }
        else if (m.Running) PublishSteam();
    }

    internal void Tick(float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0) return;
        if (breaches.Count > 0 && (elapsed += dt) >= 1)
        {
            elapsed = 0;
            AdvanceBreaches();
        }
        if (machines.Count == 0) return;
        dt = Math.Min(dt, .25f);
        bool changed = false;
        foreach (var m in machines.Values)
        {
            if (m.Generator) continue;
            bool previous = m.Running;
            m.FeedSteam(dt);
            changed |= previous != m.Running;
        }
        if (changed) PublishSteam();
        foreach (var group in generators.Values)
            foreach (var m in group)
                if (!m.Creative) m.Drive(dt, CountForks(m.Pos));
    }

    // Publish immutable snapshots for stability and natural rift queries.
    internal void PublishSteam()
    {
        steam = machines.Values.Where(m => !m.Generator && m.Running)
            .Select(m => m.Pos.Copy()).GroupBy(p => (p.X >> 4, p.Z >> 4))
            .ToDictionary(group => group.Key, group => group.ToArray());
    }

    private int CountForks(BlockPos p) => Nearby(p.X + .5, p.Y + .5, p.Z + .5, p);
    private int Nearby(double x, double y, double z, BlockPos? generator = null)
    {
        var snapshot = steam;
        if (snapshot.Count == 0) return 0;
        int count = 0;
        for (int cx = (int)Math.Floor(x - ForkRange) >> 4; cx <= (int)Math.Floor(x + ForkRange) >> 4; cx++)
        for (int cz = (int)Math.Floor(z - ForkRange) >> 4; cz <= (int)Math.Floor(z + ForkRange) >> 4; cz++)
        {
            if (!snapshot.TryGetValue((cx, cz), out var positions)) continue;
            foreach (var p in positions)
            {
                double dx = p.X + .5 - x, dy = p.Y + .5 - y, dz = p.Z + .5 - z;
                if (dx*dx + dy*dy + dz*dz > ForkRange*ForkRange) continue;
                if (generator != null && !SteamWorkshopSystem.SameClaim(api!.World, generator, p)) continue;
                if (++count >= RiftState.Required) return count;
            }
        }
        return count;
    }

    internal void PreventNatural(BlockPos pos, ref EnumHandling handling)
    {
        if (pos.dimension == 0 && Nearby(pos.X+.5, pos.Y+.5, pos.Z+.5) > 0)
            handling = EnumHandling.PreventDefault;
    }

    internal float Stabilize(float local, double x, double y, double z)
    {
        float value = Math.Max(local, Math.Min(1.5f, local + Nearby(x,y,z) * .15f));
        const int radius = RiftBreachAreas.Radius;
        double nearest = radius * radius;
        foreach (var p in centers)
        {
            double dx = x-p.X-.5, dy = y-p.Y-.5, dz = z-p.Z-.5;
            nearest = Math.Min(nearest,dx*dx + dy*dy + dz*dz);
        }
        if (nearest >= radius * radius) return value;
        // A four-fork installation cannot cancel its own breach. Fade back
        // to the local value in the outer half without boosting worse areas.
        double t = Math.Max(0, Math.Sqrt(nearest) * 2 / radius - 1);
        return (float)Math.Min(value, .05 + (value-.05)*t*t*(3-2*t));
    }

    internal RiftMachine? Source(BlockPos p)
    {
        if (p.dimension != 0 || generators.Count == 0) return null;
        RiftMachine? best = null;
        int nearest = Range * Range;
        for (int x = (p.X-Range) >> 5; x <= (p.X+Range) >> 5; x++)
        for (int z = (p.Z-Range) >> 5; z <= (p.Z+Range) >> 5; z++)
        {
            if (!generators.TryGetValue((x,z), out var group)) continue;
            foreach (var m in group)
            {
                var q = m.Pos;
                int dx = q.X-p.X, dy = q.Y-p.Y, dz = q.Z-p.Z;
                int distance = dx*dx + dy*dy + dz*dz;
                if (distance > nearest || !SteamWorkshopSystem.SameClaim(m.Api.World, p, q) || !m.Supplying) continue;
                if (distance == nearest && best != null && (q.X,q.Y,q.Z).CompareTo((best.Pos.X,best.Pos.Y,best.Pos.Z)) >= 0) continue;
                best = m;
                nearest = distance;
            }
        }
        return best;
    }

    internal void Breach(RiftMachine m)
    {
        var world = m.Api.World;
        double now = world.Calendar.TotalHours;
        double day = world.Calendar.HoursPerDay;
        if (!(day > 0) || !double.IsFinite(day)) day = 24;
        breaches.Start(m.Pos,now,now+day);
        centers = breaches.Centers;
        UpdatePlayers();
        ReleaseRifts(world,m.Pos,Range,now,now+day,m.Aperture);
    }

    private void AdvanceBreaches()
    {
        var world = api!.World;
        double now = world.Calendar.TotalHours;
        if (breaches.Expire(now)) centers = breaches.Centers;
        UpdatePlayers();
        if (breaches.TakeWave(now) is not { } wave ||
            world.BlockAccessor.GetChunkAtBlockPos(wave.Center) == null) return;
        ReleaseRifts(world,wave.Center,RiftBreachAreas.Radius,now,Math.Min(wave.Expires,now+6));
    }

    private void ReleaseRifts(IWorldAccessor world, BlockPos center, int radius, double now, double expires,
        Vec3d? aperture = null)
    {
        if (vanilla?.riftsById == null || world.Config?.GetString("temporalRifts", "visible") == "off") return;
        var positions = new List<Vec3d>();
        if (aperture != null) positions.Add(aperture);
        var origin = aperture ?? center.ToVec3d().Add(.5,.5,.5);
        int target = aperture == null ? 2 : 4;
        double phase = world.Rand.NextDouble() * Math.Tau;
        var access = world.BlockAccessor;
        for (int i = 0; i < 48 && positions.Count < target; i++)
        {
            double angle = phase + i * 2.4, distance = 4 + world.Rand.NextDouble() * (radius - 6);
            var p = center.AddCopy((int)Math.Round(Math.Cos(angle)*distance), 0, (int)Math.Round(Math.Sin(angle)*distance));
            if (access.GetChunkAtBlockPos(p) == null) continue;
            int surface = access.GetRainMapHeightAt(p) + 1;
            if (Math.Abs(surface - p.Y) <= (aperture == null ? 24 : 6)) p.Y = surface;
            if (access.GetChunkAtBlockPos(p) == null || access.GetChunkAtBlockPos(p.UpCopy()) == null ||
                access.GetBlock(p).Replaceable < 6000 || access.GetBlock(p.UpCopy()).Replaceable < 6000 ||
                !SteamWorkshopSystem.SameClaim(world, center, p)) continue;
            var point = p.ToVec3d().Add(.5, 1, .5);
            if (point.SquareDistanceTo(origin) <= radius*radius && positions.All(v => v.SquareDistanceTo(point) >= 9))
                positions.Add(point);
        }
        if (positions.Count == 0) return;
        Spawn(vanilla, positions, now, expires);
        vanilla.BroadCastRifts(null!);
    }

    private static void Spawn(ModSystemRifts rifts, IEnumerable<Vec3d> positions, double now, double expires)
    {
        // The vanilla save and broadcast use the ID index. ServerRifts is its cached snapshot.
        foreach (var position in positions)
        {
            int id = rifts.NextRiftId;
            while (rifts.riftsById.ContainsKey(id)) id = rifts.NextRiftId;
            var rift = new Rift { RiftId = id, Size = 2, Position = position, Visible = true,
                SpawnedTotalHours = now, DieAtTotalHours = expires };
            rifts.riftsById.Add(rift.RiftId, rift);
            rifts.ServerRifts?.Add(rift);
        }
    }

    public override void Dispose()
    {
        if (client != null) client.Event.ReloadShader -= LoadWindowShader;
        if (server != null)
        {
            server.Event.SaveGameLoaded -= Load;
            server.Event.SaveGameCreated -= Load;
            server.Event.GameWorldSave -= Save;
            server.Event.PlayerNowPlaying -= Join;
            server.Event.PlayerLeave -= Leave;
        }
        centers = [];
        visible.Clear();
        if (listener != 0) api?.Event.UnregisterGameTickListener(listener);
        if (stability != null) stability.OnGetTemporalStability -= Stabilize;
        if (vanilla != null) vanilla.OnTrySpawnRift -= PreventNatural;
        machines.Clear();
        generators.Clear();
        steam = new();
    }
}
