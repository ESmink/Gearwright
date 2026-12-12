using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Cartography;
using Gearwright.Steam;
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

    public override void Start(ICoreAPI api)
    {
        this.api = api;
        api.RegisterBlockClass("GearwrightRiftMachine", typeof(BlockRiftMachine));
        api.RegisterBlockEntityClass("GearwrightRiftMachine", typeof(RiftMachine));
        api.RegisterBlockBehaviorClass("GearwrightRiftRing", typeof(BlockBehaviorCartographyMultiblock));
        api.RegisterBlockBehaviorClass("GearwrightRiftFork", typeof(ProcessVatFootprint));
        api.Event.OnGetClimate += Humidify;
        stability = api.ModLoader.GetModSystem<SystemTemporalStability>();
        if (stability != null) stability.OnGetTemporalStability += Stabilize;
    }

    public override void StartServerSide(ICoreServerAPI server)
    {
        vanilla = server.ModLoader.GetModSystem<ModSystemRifts>();
        if (vanilla != null) vanilla.OnTrySpawnRift += PreventNatural;
        listener = server.Event.RegisterGameTickListener(Tick, 250);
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
        if (machines.Count == 0 || !float.IsFinite(dt) || dt <= 0) return;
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
                m.Drive(dt, CountForks(m.Pos));
    }

    // Climate queries can run off-thread. Only publish immutable position snapshots.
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

    internal float Stabilize(float local, double x, double y, double z) =>
        Math.Max(local, Math.Min(1.5f, local + Nearby(x,y,z) * .15f));

    internal void Humidify(ref ClimateCondition condition, BlockPos pos, EnumGetClimateMode mode, double date)
    {
        if (condition == null || pos.dimension != 0 || mode != EnumGetClimateMode.NowValues) return;
        int count = Nearby(pos.X+.5, pos.Y+.5, pos.Z+.5);
        if (count > 0) condition.Rainfall = Math.Max(condition.Rainfall, Math.Min(1, condition.Rainfall + .1f * count));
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
                if (!m.Supplying) continue;
                var q = m.Pos;
                int dx = q.X-p.X, dy = q.Y-p.Y, dz = q.Z-p.Z;
                int distance = dx*dx + dy*dy + dz*dz;
                if (distance > nearest || !SteamWorkshopSystem.SameClaim(m.Api.World, p, q)) continue;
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
        if (vanilla?.riftsById == null || world.Config?.GetString("temporalRifts", "visible") == "off") return;
        var positions = new List<Vec3d> { m.Aperture };
        double phase = world.Rand.NextDouble() * Math.Tau;
        for (int i = 0; i < 48 && positions.Count < 4; i++)
        {
            double angle = phase + i * 2.4, radius = 4 + world.Rand.NextDouble() * (Range - 6);
            var p = m.Pos.AddCopy((int)Math.Round(Math.Cos(angle)*radius), 0, (int)Math.Round(Math.Sin(angle)*radius));
            var access = world.BlockAccessor;
            if (access.GetChunkAtBlockPos(p) == null) continue;
            int surface = access.GetRainMapHeightAt(p) + 1;
            if (Math.Abs(surface - p.Y) <= 6) p.Y = surface;
            if (access.GetChunkAtBlockPos(p) == null || access.GetChunkAtBlockPos(p.UpCopy()) == null ||
                access.GetBlock(p).Replaceable < 6000 || access.GetBlock(p.UpCopy()).Replaceable < 6000 ||
                !SteamWorkshopSystem.SameClaim(world, m.Pos, p)) continue;
            var point = p.ToVec3d().Add(.5, 1, .5);
            if (point.SquareDistanceTo(m.Aperture) <= Range*Range && positions.All(v => v.SquareDistanceTo(point) >= 9))
                positions.Add(point);
        }
        Spawn(vanilla, positions, world.Calendar.TotalHours);
        vanilla.BroadCastRifts(null!);
    }

    internal static void Spawn(ModSystemRifts rifts, IEnumerable<Vec3d> positions, double now)
    {
        // The vanilla save and broadcast use the ID index. ServerRifts is its cached snapshot.
        foreach (var position in positions)
        {
            int id = rifts.NextRiftId;
            while (rifts.riftsById.ContainsKey(id)) id = rifts.NextRiftId;
            var rift = new Rift { RiftId = id, Size = 2, Position = position, Visible = true,
                SpawnedTotalHours = now, DieAtTotalHours = now + 48 };
            rifts.riftsById.Add(rift.RiftId, rift);
            rifts.ServerRifts?.Add(rift);
        }
    }

    public override void Dispose()
    {
        if (api != null)
        {
            api.Event.OnGetClimate -= Humidify;
            if (listener != 0) api.Event.UnregisterGameTickListener(listener);
        }
        if (stability != null) stability.OnGetTemporalStability -= Stabilize;
        if (vanilla != null) vanilla.OnTrySpawnRift -= PreventNatural;
        machines.Clear();
        generators.Clear();
        steam = new();
    }
}
