using System;
using System.Collections.Generic;
using System.Linq;
using Gearwright.Hydraulics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

internal sealed class BoilerBank
{
    private sealed record Column(SteamMachine Fire, SteamMachine[] Tanks, BoilerRating Rating);
    private readonly SteamMachine[] hearth;
    private readonly LiquidFuelBurner[] burners;
    private Gearwright.Audio.WorkshopCue ignition;
    private readonly List<Column> columns = new();
    private readonly SteamMachine[] tanks;
    private readonly Dictionary<SteamMachine,Vec3d> exhausts = new();
    private readonly HashSet<SteamMachine> covered = new();
    private static readonly AssetLocation SteamCode = new(HydraulicCodes.Steam);
    private double lastHours;
    private int fuelCursor;
    private SteamMachine? hatch;

    internal BoilerBank(BoilerRectangle floor, Dictionary<(int X, int Z), SteamMachine> map, double now)
    {
        lastHours = now;
        hearth = floor.Cells().Select(p => map[p]).ToArray();
        burners = hearth.OfType<LiquidFuelBurner>().ToArray();
        int WallMask((int X,int Z) p) => (p.Z == floor.Z ? 1 : 0) | (p.X == floor.X+floor.Width-1 ? 2 : 0) |
            (p.Z == floor.Z+floor.Depth-1 ? 4 : 0) | (p.X == floor.X ? 8 : 0);
        var stacks = new Dictionary<(int X, int Z), SteamMachine[]>();
        foreach (var p in floor.Cells())
        {
            SteamMachine fire = map[p];
            int walls = WallMask(p), fittings = fire.Fittings & 1;
            fire.Bank = this;
            var access = fire.Api.World.BlockAccessor;
            if (access.GetBlockEntity(fire.Pos.UpCopy()) is not SteamMachine { IsKettle: true, State.Writable: true } lower ||
                !SteamWorkshopSystem.SameClaim(fire.Api.World,fire.Pos,lower.Pos))
            {
                fire.Geometry(1,1,1,true,walls,fittings);
                exhausts[fire] = fire.Pos.ToVec3d().Add(.5,1.03,.5);
                continue;
            }
            fire.Geometry(1,1,1,true,walls,fittings | 4);
            var upper = access.GetBlockEntity(fire.Pos.UpCopy(2)) as SteamMachine;
            stacks.Add(p, upper is { IsKettle: true, State.Writable: true } && upper.Finish == lower.Finish &&
                SteamWorkshopSystem.SameClaim(fire.Api.World,fire.Pos,upper.Pos) ?
                new[] { lower, upper } : new[] { lower });
        }
        var separate = new HashSet<(int X,int Z)>();
        foreach (var group in stacks.GroupBy(kv => (kv.Value[0].Finish, Height:kv.Value.Length)))
        foreach (var r in BoilerLayout.Partition(group.Select(kv => kv.Key), true))
        {
            var rating = BoilerRating.For(r.Width,r.Depth,group.Key.Height,group.Key.Finish);
            var origin = map[(r.X,r.Z)].Pos.ToVec3d();
            foreach (var p in r.Cells())
            {
                var stack = stacks[p];
                if (r.Area == 1) separate.Add(p);
                else for (int i = 0; i < stack.Length; i++)
                    stack[i].Geometry(r.Width,r.Depth,stack.Length, i == 0 && p == (r.X,r.Z));
                columns.Add(new(map[p], stack, rating));
                covered.Add(map[p]);
                // The merged mesh has one flue in the center of each quarter, even on a stretched jacket.
                double x = r.Area == 1 ? .5 : r.Width * (2*(p.X-r.X)+1 < r.Width ? .25 : .75);
                double z = r.Area == 1 ? .5 : r.Depth * (2*(p.Z-r.Z)+1 < r.Depth ? .25 : .75);
                exhausts[map[p]] = origin.AddCopy(x,1.05+group.Key.Height,z);
            }
        }
        foreach (var p in separate)
        {
            var stack = stacks[p];
            int links = (separate.Contains((p.X,p.Z-1)) ? 1 : 0) | (separate.Contains((p.X-1,p.Z)) ? 8 : 0);
            for (int i = 0; i < stack.Length; i++) stack[i].Geometry(1,1,stack.Length,i == 0,15,i == 0 ? links : 0);
        }
        tanks = columns.SelectMany(c => c.Tanks).ToArray();
        double rated = columns.Sum(c => c.Rating.Rate), reserve = columns.Sum(c => c.Rating.Reserve);
        foreach (var fire in hearth) fire.ShowBankRating(columns.Count,rated,reserve);
        RefreshHatch();
    }

    internal void RefreshHatch()
    {
        var owner = hearth.FirstOrDefault(f => f.State.HatchOwner) ?? hearth[0];
        var service = (from f in hearth
                       from face in BlockFacing.HORIZONTALS
                       where (f.Walls & (1 << face.Index)) != 0
                       orderby burners.Length == 0 && f.FeedAt(face), burners.Length > 0 && face != owner.State.HatchFace,
                           Math.Abs(f.Pos.X-owner.Pos.X)+Math.Abs(f.Pos.Z-owner.Pos.Z),
                           face != owner.State.HatchFace
                       select (Fire:f, Face:face)).First();
        hatch = service.Fire;
        foreach (var f in hearth)
        {
            int fittings = (f.Fittings & ~1) | (f == service.Fire ? 1 : 0);
            bool aligned = f == service.Fire || f is LiquidFuelBurner;
            if (f.Fittings == fittings && (!aligned || f.ServiceFace == service.Face)) continue;
            var oldFace = f.ServiceFace;
            f.Fittings = fittings;
            if (aligned) f.ServiceFace = service.Face;
            f.State.HatchOpen = false;
            f.MarkDirty(true);
            if (f is LiquidFuelBurner)
            {
                f.Api.World.BlockAccessor.GetBlockEntity(f.Pos.AddCopy(oldFace))?.MarkDirty(true);
                f.Api.World.BlockAccessor.GetBlockEntity(f.Pos.AddCopy(service.Face))?.MarkDirty(true);
            }
        }
        UpdateFuelReading();
    }
    private void UpdateFuelReading()
    {
        hatch?.ShowBankFuel(hearth.Count(f => f.State.Lit), (int)Math.Min(int.MaxValue,hearth.Sum(f => (long)f.Inventory[0].StackSize)),
            (int)Math.Round(100*hearth.Sum(f => f.State.Fuel)));
        if (hatch is LiquidFuelBurner inlet) inlet.ShowReserve(burners.Sum(b => b.Portions));
    }

    private BlockEntityFluidPipe? FuelPipe() => hatch is LiquidFuelBurner inlet ? inlet.Pipe(inlet.ServiceFace) : null;
    private bool MembersAvailable(SteamMachine origin) => hearth.All(f => f.Operational && f.Bank == this &&
        f.Api.World.BlockAccessor.GetChunkAtBlockPos(f.Pos) != null && f.Api.World.BlockAccessor.GetBlockEntity(f.Pos) == f &&
        SteamWorkshopSystem.SameClaim(f.Api.World,origin.Pos,f.Pos));

    internal int TransferFuel(LiquidFuelBurner inlet, BlockLiquidContainerBase vessel, ItemStack held, bool draw)
    {
        if (inlet != hatch || inlet.Api.Side != EnumAppSide.Server || !MembersAvailable(inlet)) return 0;
        var content = vessel.GetContent(held);
        if (content != null && content.Collectible.Code.ToString() != LiquidFuelBurner.Biofuel) return 0;
        int stored = burners.Sum(b => b.Portions);
        bool withdraw = draw || content == null;
        int moved;
        if (withdraw)
        {
            if (stored == 0) return 0;
            var product = new ItemStack(inlet.Api.World.GetItem(new AssetLocation(LiquidFuelBurner.Biofuel)), stored);
            moved = vessel.TryPutLiquid(held, product, stored / 100f);
        }
        else
        {
            int room = burners.Length * LiquidFuelBurner.Capacity - stored;
            if (room == 0) return 0;
            moved = vessel.TryTakeContent(held, room)?.StackSize ?? 0;
        }
        int remaining = moved;
        foreach (var b in burners)
        {
            if (remaining <= 0) break;
            int share = Math.Min(remaining, withdraw ? b.Portions : LiquidFuelBurner.Capacity - b.Portions);
            if (share == 0) continue;
            b.ChangeReserve(withdraw ? -share : share);
            remaining -= share;
        }
        if (moved > 0) UpdateFuelReading();
        return moved;
    }

    internal bool CanLight => !hearth.Any(f => f.State.Lit) && (hearth.Any(f => f.State.Fuel > 0) ||
        (burners.Length == 0 ? hearth.Any(f => FireboxInventory.FuelSlot.Accepts(f.Inventory[0].Itemstack)) :
        burners.Any(b => b.Portions > 0) || FuelPipe() is { HasContent: true } pipe && pipe.CurrentContentCode?.ToString() == LiquidFuelBurner.Biofuel));
    internal bool Light(SteamMachine fire)
    {
        if (!CanLight || (burners.Length == 0 && !fire.State.HatchOpen) || !hearth.Contains(fire) || !MembersAvailable(fire)) return false;
        var start = hearth.FirstOrDefault(f => f.State.Fuel > 0) ?? fire;
        if (start.State.Fuel <= 0 && !LoadCharge(start)) return false;
        start.State.Lit = true;
        start.MarkDirty(true);
        UpdateFuelReading();
        ignition.Play(fire.Api.World, fire.Pos, "burner-light", 1000);
        return true;
    }

    public void Tick(double now, double dayHours)
    {
        double hours = Math.Clamp(now - lastHours, 0, .25);
        lastHours = now;
        if (hours <= 0) return;
        var access = hearth[0].Api.World.BlockAccessor;
        if (burners.Length != 0 && !MembersAvailable(hearth[0])) return;
        // Pause at an unloaded boundary. A missing column must never become a second reservoir.
        foreach (var fire in hearth)
            if (access.GetChunkAtBlockPos(fire.Pos.UpCopy(2)) == null ||
                !SteamWorkshopSystem.SameClaim(fire.Api.World,hearth[0].Pos,fire.Pos) ||
                BlockFacing.HORIZONTALS.Any(face => access.GetChunkAtBlockPos(fire.Pos.AddCopy(face)) == null)) return;
        if (tanks.Any(t => !SteamWorkshopSystem.SameClaim(t.Api.World,hearth[0].Pos,t.Pos))) return;
        double space = tanks.Sum(t => Math.Max(0,1 - t.State.Water));
        double added = 0, heat = 0;
        foreach (var tank in tanks)
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (tank.Mode(face) != 1 || space <= added) continue;
            var pipe = tank.Pipe(face);
            if (pipe == null) continue;
            double temp = Math.Clamp(pipe.ContentTemperatureC,-100,100);
            double got = SteamMachine.Take(pipe, HydraulicCodes.FreshWater, Math.Min(space-added, 8*hours), face.Opposite);
            heat += got * temp; added += got;
        }
        if (added > 0)
        {
            foreach (var c in columns)
            foreach (var t in c.Tanks)
            {
                var s = t.State;
                double share = added * Math.Max(0,1 - s.Water) / space;
                double weight = s.Water + c.Rating.ShellMass / c.Tanks.Length;
                s.Temperature = (s.Temperature * weight + share * heat / added) / (weight + share);
                s.Water = Math.Min(1,s.Water + share);
            }
        }
        if (hearth.Any(f => f.State.Lit))
        {
            // An ignited liquid manifold feeds the exposed extensions too.
            foreach (var b in burners)
                if (!b.State.Lit && (b.State.Fuel > 0 || LoadCharge(b)))
                { b.State.Lit = true; b.MarkDirty(true); }
            foreach (var c in columns)
            {
                if (!c.Fire.State.Lit && burners.Length == 0 && c.Tanks.Any(t => t.State.Water > 0) &&
                    c.Tanks.Sum(t => t.State.Steam) < c.Rating.Reserve &&
                    (c.Fire.State.Fuel > 0 || LoadCharge(c.Fire)))
                { c.Fire.State.Lit = true; c.Fire.MarkDirty(true); }
                if (c.Fire.State.Lit) Fire(c,hours,dayHours);
            }
            foreach (var f in hearth)
            {
                if (!f.State.Lit) continue;
                if (!covered.Contains(f)) f.State.Fuel = Math.Max(0,f.State.Fuel-hours/(dayHours*12));
                if (f.State.Fuel <= 0 && !LoadCharge(f)) { f.State.Lit = false; f.MarkDirty(true); }
                else if (!covered.Contains(f)) f.MarkDirty();
            }
            foreach (var outlet in hearth.Where(f => f.State.Lit).Select(f => exhausts[f]).Distinct())
            {
                var smoke = new SimpleParticleProperties(1,2,ColorUtil.ToRgba(105,86,82,78),outlet,
                    outlet.AddCopy(.035,.04,.035),new Vec3f(-.04f,.27f,-.04f),new Vec3f(.04f,.44f,.04f),
                    1.6f,-.03f,.11f,.18f,EnumParticleModel.Quad) {
                    OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR,-68),
                    SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR,.22f)
                };
                hearth[0].Api.World.SpawnParticles(smoke);
            }
        }
        UpdateFuelReading();
        if (tanks.Length == 0) return;
        double available = tanks.Sum(t => t.State.Steam), sent = 0;
        double pressure = columns.Min(c => c.Rating.Pressure);
        foreach (var t in tanks)
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (t.Mode(face) != 2 || available <= sent) continue;
            var p = t.Pipe(face);
            if (p == null || (p.HasContent && !PipeContent.IsSteam(p.CurrentContentCode)) ||
                (!p.HasContent && !p.Api.ModLoader.GetModSystem<HydraulicNetworkSystem>().AcceptsSteam(p))) continue;
            double headroom = HydraulicMath.GasStandardLitresForGaugePressure(pressure,100) - p.ContentAmountLitres;
            double amount = Math.Min(available - sent, Math.Max(0, headroom));
            if (amount <= 0) continue;
            double next = p.ContentAmountLitres + amount;
            p.CommitPumpTransfer(SteamCode,next,(p.ContentTemperatureC * p.ContentAmountLitres + 100 * amount) / next,amount,face);
            sent += amount;
        }
        if (sent > 0)
            foreach (var t in tanks) t.State.Steam *= Math.Max(0, 1-sent/available);
        foreach (var t in tanks)
            if (added > 0 || sent > 0) t.MarkDirty();
    }

    private bool LoadCharge(SteamMachine fire)
    {
        if (burners.Length > 0)
        {
            const int meteredPortions = 25;
            var source = burners.FirstOrDefault(b => b.Portions > 0);
            double litres;
            if (source != null)
            {
                int moved = Math.Min(source.Portions, meteredPortions);
                source.ChangeReserve(-moved);
                litres = moved / 100d;
            }
            else litres = SteamMachine.Take(FuelPipe(), LiquidFuelBurner.Biofuel, meteredPortions / 100d, hatch!.ServiceFace.Opposite);
            if (litres <= 0) return false;
            fire.State.Fuel = litres / LiquidFuelBurner.LitresPerCharge;
            fire.MarkDirty(true);
            return true;
        }
        for (int i = 0; i < hearth.Length; i++)
        {
            var source = hearth[fuelCursor];
            fuelCursor = (fuelCursor+1) % hearth.Length;
            var slot = source.Inventory[0];
            if (!FireboxInventory.FuelSlot.Accepts(slot.Itemstack)) continue;
            slot.TakeOut(1); slot.MarkDirty();
            fire.State.Fuel = 1;
            fire.MarkDirty(true);
            return true;
        }
        return false;
    }

    private void Fire(Column c, double hours, double dayHours)
    {
        var fire = c.Fire.State;
        var r = c.Rating;
        double water = c.Tanks.Sum(t => t.State.Water), stored = c.Tanks.Sum(t => t.State.Steam);
        bool demand = water > 0 && stored < r.Reserve - .000001;
        double ember = Math.Min(fire.Fuel,hours/(dayHours*r.BankDays));
        fire.Fuel -= ember;
        if (demand && fire.Fuel > 0)
        {
            double mass = water + r.ShellMass;
            double temp = c.Tanks.Sum(t => (t.State.Water + r.ShellMass/c.Tanks.Length) * t.State.Temperature) / mass;
            double warmRate = (c.Tanks.Length+r.ShellMass)*80/r.ColdHours;
            double fuelPerKJ = r.CoalForHeat(1,dayHours);
            double warming = Math.Min(Math.Min(mass*(100-temp),warmRate*hours), fire.Fuel/(4.18*fuelPerKJ));
            warming = Math.Max(0,warming);
            double newTemp = Math.Min(100,temp+warming/mass);
            fire.Fuel = Math.Max(0, fire.Fuel-warming*4.18*fuelPerKJ);
            double boilHours = Math.Max(0,hours-warming/warmRate);
            double hotRate = r.Rate / (1-r.Rate*BoilerRating.WaterPerSteam*80/warmRate);
            double steam = newTemp >= 99.99999 ? Math.Min(r.Rate*hours, hotRate*boilHours) : 0;
            steam = Math.Min(Math.Min(steam, r.Reserve-stored),water/BoilerRating.WaterPerSteam);
            steam = Math.Min(steam, fire.Fuel/(2257*BoilerRating.WaterPerSteam*fuelPerKJ));
            fire.Fuel = Math.Max(0,fire.Fuel-steam*2257*BoilerRating.WaterPerSteam*fuelPerKJ);
            foreach (var t in c.Tanks)
            {
                t.State.Water *= Math.Max(0,1-steam*BoilerRating.WaterPerSteam/water);
                t.State.Steam += steam/c.Tanks.Length; t.State.Temperature = newTemp; t.MarkDirty();
            }
        }
        if (fire.Fuel < 1e-10) fire.Fuel = 0;
        c.Fire.MarkDirty(fire.Fuel == 0);
    }
}
