using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

public sealed class SteamWorkshopSystem : ModSystem
{
    private readonly Dictionary<BlockPos,SteamMachine> machines = new();
    private readonly List<BoilerBank> banks = new();
    private sealed record WarmRoom(Room Room, int Dimension, double From, double To, float Degrees);
    private volatile WarmRoom[][] climate = Array.Empty<WarmRoom[]>();
    private readonly Dictionary<BlockPos,Queue<WarmRoom>> history = new();
    private ICoreAPI? api;
    private long listener;
    private bool dirty;
    private double previousHours = double.NaN;
    public override double ExecuteOrder() => 1.1;
    public override void Start(ICoreAPI api)
    {
        this.api = api;
        api.Event.OnGetClimate += ApplyWarmth;
        listener = api.Event.RegisterGameTickListener(Tick, 1000);
    }
    internal void Add(SteamMachine node)
    {
        machines[node.Pos.Copy()] = node;
        dirty = true;
    }
    internal void Remove(SteamMachine node)
    {
        if (machines.TryGetValue(node.Pos,out var current) && ReferenceEquals(node,current))
        {
            machines.Remove(node.Pos); history.Remove(node.Pos); dirty = true;
        }
    }
    private void Tick(float seconds)
    {
        if (api?.World.Calendar == null) return;
        double now = api.World.Calendar.TotalHours, day = api.World.Calendar.HoursPerDay;
        if (dirty && api.Side == EnumAppSide.Server) Rebuild(double.IsFinite(previousHours) ? previousHours : now);
        previousHours = now;
        dirty = false;
        foreach (var bank in banks) bank.Tick(now,day);
        foreach (var m in machines.Values)
        {
            if (!m.Operational) continue;
            if (m.IsKettle || m.IsFirebox)
            {
                if (api.Side == EnumAppSide.Client) m.RefreshBoilerMesh();
                continue;
            }
            double hours = double.IsNaN(m.LastHours) ? 0 : Math.Clamp(now-m.LastHours,0,.25);
            m.LastHours = now;
            if (m.IsRadiator) HeatRoom(m,api.ModLoader.GetModSystem<RoomRegistry>().GetRoomForPosition(m.Pos),now/day,hours,day);
            else if (api.Side == EnumAppSide.Client && m is SteamCooker visibleStove) visibleStove.RefreshSocketMesh();
            else if (api.Side == EnumAppSide.Server)
            {
                if (m is SteamCooker stove && hours > 0) stove.Cook(hours,Math.Min(seconds,2));
                if (m is SteamCylinder cylinder) cylinder.Step(hours);
                if (m.IsEngine) m.Supply = hours > 0 ? m.DrawSteam(100*hours)/(100*hours) : 0;
            }
        }
        PublishClimate();
    }
    private void Rebuild(double now)
    {
        banks.Clear();
        var fires = machines.Values.Where(n => n.IsFirebox && n.Operational).ToHashSet();
        var covered = new HashSet<BlockPos>();
        while (fires.Count != 0)
        {
            var first = fires.First();
            var map = new Dictionary<(int X,int Z),SteamMachine>();
            Queue<SteamMachine> pending = new(); pending.Enqueue(first); fires.Remove(first);
            while (pending.TryDequeue(out var fire))
            {
                map[(fire.Pos.X,fire.Pos.Z)] = fire;
                for (int h=1; h<=2; h++)
                {
                    var pos = fire.Pos.UpCopy(h);
                    if (!machines.TryGetValue(pos, out var kettle) || !kettle.IsKettle || !kettle.State.Writable ||
                        !SameClaim(fire.Api.World,fire.Pos,pos)) break;
                    if (h == 2 && machines[fire.Pos.UpCopy()].Finish != kettle.Finish) break;
                    covered.Add(pos);
                }
                foreach (var face in BlockFacing.HORIZONTALS)
                    if (machines.TryGetValue(fire.Pos.AddCopy(face),out var neighbor) && fires.Contains(neighbor) &&
                        (fire is LiquidFuelBurner) == (neighbor is LiquidFuelBurner) &&
                        SameClaim(fire.Api.World,fire.Pos,neighbor.Pos)) { fires.Remove(neighbor); pending.Enqueue(neighbor); }
            }
            int x0 = map.Keys.Min(p => p.X), z0 = map.Keys.Min(p => p.Z);
            foreach (var region in map.Keys.GroupBy(p => ((p.X-x0)/8,(p.Z-z0)/8)))
                foreach (var rect in BoilerLayout.Partition(region,false)) banks.Add(new(rect,map,now));
        }
        foreach (var m in machines.Values)
            if (m.IsKettle && !covered.Contains(m.Pos)) m.Geometry(1,1,1,true);
    }
    internal static bool SameClaim(IWorldAccessor world, BlockPos first, BlockPos second)
    {
        if (world.Claims == null) return true;
        var a = world.Claims.Get(first) ?? Array.Empty<LandClaim>();
        var b = world.Claims.Get(second) ?? Array.Empty<LandClaim>();
        return a.Length == b.Length && a.All(claim => b.Contains(claim));
    }
    internal void PublishClimate() => climate = history.Values.Select(records => records.ToArray()).ToArray();
    internal void HeatRoom(SteamMachine m, Room? room, double date, double hours, double day)
    {
        bool enclosed = room is { ExitCount: 0, AnyChunkUnloaded: 0 } &&
            room.SkylightCount > room.NonSkylightCount && room.Contains(m.Pos);
        if (m.Api.Side == EnumAppSide.Server && hours > 0)
        {
            double old = m.State.Warmth;
            double demand = enclosed ? (18 + 4*(10-old))*hours : 0;
            double supplied = demand > 0 ? m.DrawSteam(demand)/demand : 0;
            if (supplied > 0)
            {
                var inlet = m.State.RadiatorInlet;
                m.VentSteam(SteamMachine.GrilleOutlet(inlet,4.2/16), SteamMachine.GrilleOutlet(inlet,11.8/16),
                    inlet.Opposite, supplied);
            }
            m.State.Warmth = Math.Clamp(old+hours*(4*supplied-2*(1-supplied)),0,10);
            if (old != m.State.Warmth) m.MarkDirty();
        }
        if (!enclosed || m.State.Warmth < .01) { history.Remove(m.Pos); return; }
        if (!history.TryGetValue(m.Pos,out var samples)) history[m.Pos] = samples = new();
        if (samples.Count > 0 && (!ReferenceEquals(samples.Last().Room,room) || samples.Last().To > date+.001)) samples.Clear();
        double start = samples.Count == 0 ? date-hours/day : samples.Last().To;
        // Keep one sample per quarter game hour; a newly lit radiator cannot heat past seasons.
        if (samples.Count == 0 || date-start >= .25/day)
            samples.Enqueue(new(room!,m.Pos.dimension,start,date,(float)m.State.Warmth));
        while (samples.Count > 192) samples.Dequeue();
    }
    private void ApplyWarmth(ref ClimateCondition condition, BlockPos pos, EnumGetClimateMode mode, double date)
    {
        if (mode == EnumGetClimateMode.WorldGenValues || condition == null) return;
        var samples = climate;
        if (samples.Length == 0) return;
        double when = mode == EnumGetClimateMode.NowValues ? api!.World.Calendar.TotalDays : date;
        float bonus = 0;
        foreach (var series in samples)
        {
            WarmRoom latest = series[^1];
            if (latest.Dimension != pos.dimension || when < series[0].From ||
                when > latest.To+.26/api!.World.Calendar.HoursPerDay) continue;
            if (!latest.Room.Contains(pos) && !(latest.Room.Location.Y1 == pos.Y+1 &&
                latest.Room.Contains(pos.UpCopy()) && api.World.BlockAccessor.GetBlock(pos).Code.Path.StartsWith("farmland-",StringComparison.Ordinal))) continue;
            int lo = 0, hi = series.Length-1;
            while (lo < hi)
            {
                int mid = (lo+hi)/2;
                if (series[mid].To < when) lo = mid+1; else hi = mid;
            }
            bonus = Math.Max(bonus,series[lo].Degrees);
        }
        condition.Temperature += bonus;
    }
    public override void Dispose()
    {
        if (api != null) { api.Event.OnGetClimate -= ApplyWarmth; api.Event.UnregisterGameTickListener(listener); }
        machines.Clear(); banks.Clear(); history.Clear(); climate = Array.Empty<WarmRoom[]>();
    }
}
