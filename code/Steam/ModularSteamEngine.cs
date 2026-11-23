using System;
using System.Linq;
using System.Text;
using Gearwright.Hydraulics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Gearwright.Steam;

internal readonly record struct CylinderRating(double Area, double Throw, double Torque, double FreeSpeed,
    double PressureLimit, double HeatingMass, double HeatLoss)
{
    internal static CylinderRating For(string stroke, string bore, string jacket)
    {
        var (travel, torque, speed) = stroke switch
        {
            "short" => (1.8, .7, 1.4), "long" => (3.4, 1.5, .65), _ => (2.6, 1.0, 1.0)
        };
        double radius = bore switch { "narrow" => 1.55, "wide" => 2.65, _ => 2.05 };
        double area = Math.Pow(radius / 2.05, 2);
        var (limit, mass, loss) = jacket switch
        {
            "ceramic" => (320, 2.2, .025), "iron" => (320, 1.5, .085), _ => (200, 1.0, .065)
        };
        return new(area, travel, .32 * torque * area, .55 * speed, limit, mass * area, loss);
    }

    internal double WorkingRate(double speed, double pressure)
    {
        double speedFraction = Math.Clamp(Math.Abs(speed) / FreeSpeed, 0, 1);
        double admission = Math.Max(.025, 4 * speedFraction * (1-speedFraction));
        return 93.5 * Area * Throw / 2.6 * admission * (100+pressure)/300;
    }

    internal double TorqueAt(double speed, double effectivePressure) =>
        Torque * effectivePressure/200 * Math.Clamp(1-Math.Abs(speed)/FreeSpeed, 0, 1);
    internal static double PowerStroke(double turns) => 1+.18*Math.Cos(2*Math.Tau*turns);
}

public sealed class BlockCylinderFitting : Block
{
    private bool IsReceiver => Code.FirstCodePart() == "steamreceiver";
    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack,
        BlockSelection selection, ref string failureCode)
    {
        var target = selection.Position;
        // Prefer the face the player clicked when several parallel shafts are close together.
        foreach (var inlet in new[]{selection.Face}.Concat(BlockFacing.HORIZONTALS).Distinct())
        {
            if (!inlet.IsHorizontal) continue;
            var mount = target.AddCopy(inlet.Opposite);
            if (world.BlockAccessor.GetChunkAtBlockPos(mount) == null ||
                !world.Claims.TryAccess(player,mount,EnumBlockAccessFlags.BuildOrBreak) ||
                !SteamWorkshopSystem.SameClaim(world,target,mount)) continue;
            if (IsReceiver)
            {
                if (world.BlockAccessor.GetBlockEntity(mount) is not SteamCylinder lp || lp.Inlet != inlet ||
                    !SteamCylinder.CompoundPair(world,lp,out var hp) ||
                    !world.Claims.TryAccess(player,hp!.Pos,EnumBlockAccessFlags.BuildOrBreak)) continue;
            }
            else
            {
                if (world.BlockAccessor.GetBlock(mount) is not BlockSteamEngine { IsSeparateShaft:true } shaft ||
                    (shaft.Variant["rotation"] == "we") != (inlet.Axis == EnumAxis.Z) ||
                    world.BlockAccessor.GetChunkAtBlockPos(mount.AddCopy(inlet.Opposite)) == null ||
                    SteamCylinder.AtShaft(world,mount,inlet.Axis == EnumAxis.Z) != null) continue;
            }
            var selected = world.GetBlock(CodeWithVariant("side",inlet.Code));
            if (selected == null || !selected.CanPlaceBlock(world,player,selection,ref failureCode) ||
                !selected.DoPlaceBlock(world,player,selection,stack)) return false;
            var pipePos = target.AddCopy(inlet);
            if (!IsReceiver && world.Side == EnumAppSide.Server &&
                world.Claims.TryAccess(player,pipePos,EnumBlockAccessFlags.Use) &&
                SteamWorkshopSystem.SameClaim(world,target,pipePos) &&
                world.BlockAccessor.GetBlockEntity(pipePos) is BlockEntityFluidPipe { CanWriteState:true } pipe)
                pipe.EnableReciprocalPort(inlet.Opposite);
            return true;
        }
        failureCode = IsReceiver ? "gearwright-compound-pair" : "gearwright-cylinder-shaft";
        return false;
    }
}

public sealed class SteamCylinder : SteamMachine
{
    private SteamEngineRenderer? renderer;
    private CylinderRating rating;
    private double effectivePressure;
    internal string Stroke => Block.Variant["stroke"];
    private string Bore => Block.Variant["bore"];
    private string Jacket => Block.Variant["jacket"];
    internal string ProfileCode => Stroke+"-"+Bore+"-"+Jacket;
    internal BlockFacing Inlet => BlockFacing.FromCode(Block.Variant["side"]);
    internal static BlockFacing RightOf(BlockFacing side) => BlockFacing.HORIZONTALS[(side.Index+3)%4];
    internal static SteamCylinder? AtShaft(IWorldAccessor world, BlockPos pos, bool alongX)
    {
        var primary = alongX ? BlockFacing.SOUTH : BlockFacing.EAST;
        foreach (var face in new[]{primary,primary.Opposite})
        {
            var other = pos.AddCopy(face);
            if (world.BlockAccessor.GetChunkAtBlockPos(other) != null &&
                world.BlockAccessor.GetBlockEntity(other) is SteamCylinder c && c.Inlet == face &&
                c.State.Writable && SteamWorkshopSystem.SameClaim(world,pos,other)) return c;
        }
        return null;
    }

    internal SteamEngineDrive? Shaft()
    {
        var pos = Pos.AddCopy(Inlet.Opposite);
        if (Api.World.BlockAccessor.GetChunkAtBlockPos(pos) == null ||
            Api.World.BlockAccessor.GetBlockEntity(pos) is not SteamMachine { State.Writable:true } m ||
            m.Block is not BlockSteamEngine { IsSeparateShaft:true } shaft ||
            (shaft.Variant["rotation"] == "we") != (Inlet.Axis == EnumAxis.Z) ||
            AtShaft(Api.World,pos,Inlet.Axis == EnumAxis.Z) != this) return null;
        return m.GetBehavior<SteamEngineDrive>();
    }

    internal static bool CompoundPair(IWorldAccessor world, SteamCylinder low, out SteamCylinder? high)
    {
        var pos = low.Pos.AddCopy(RightOf(low.Inlet).Opposite);
        high = world.BlockAccessor.GetBlockEntity(pos) as SteamCylinder;
        return high != null && high.Inlet == low.Inlet && low.State.Writable && high.State.Writable &&
            low.rating.Area > high.rating.Area && low.Shaft() != null && high.Shaft() != null &&
            SteamWorkshopSystem.SameClaim(world,low.Pos,high.Pos);
    }
    private SteamReceiver? Receiver(SteamCylinder low)
    {
        var pos = low.Pos.AddCopy(low.Inlet);
        return Api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null &&
            Api.World.BlockAccessor.GetBlockEntity(pos) is SteamReceiver { State.Writable:true } r &&
            r.Block.Variant["side"] == low.Inlet.Code && SteamWorkshopSystem.SameClaim(Api.World,low.Pos,pos) &&
            CompoundPair(Api.World,low,out _) ? r : null;
    }
    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        rating = CylinderRating.For(Stroke,Bore,Jacket);
        if (api is ICoreClientAPI client)
        {
            void RefreshRenderer()
            {
                if (client.World.BlockAccessor.GetBlockEntity(Pos) != this) return;
                if (renderer == null)
                {
                    renderer = new SteamEngineRenderer(this,client);
                    client.Event.RegisterRenderer(renderer,EnumRenderStage.Opaque,"gearwright-cylinder");
                }
                else renderer.UpdateShape();
            }
            client.Event.EnqueueMainThreadTask(RefreshRenderer,"gearwright-steam-cylinder");
            RegisterGameTickListener(_ => RefreshRenderer(),500);
        }
    }
    public override bool OnTesselation(ITerrainMeshPool mesh, ITesselatorAPI tess) => true;
    public override void OnBlockRemoved() { renderer?.Dispose(); renderer=null; base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { renderer?.Dispose(); renderer=null; base.OnBlockUnloaded(); }
    internal double DeliveredTorque(double speed) => rating.TorqueAt(speed,effectivePressure);
    internal void Step(double hours)
    {
        effectivePressure = 0;
        if (!State.Writable || hours <= 0) return;
        var drive = Shaft();
        double previous = State.Temperature;
        // Only the heat actually drawn can replace jacket losses or raise the cylinder temperature.
        double warm = Math.Clamp((previous-20)/80,0,1);
        warm *= Math.Exp(-rating.HeatLoss*hours/rating.HeatingMass);
        if (drive != null)
        {
            var source = Receiver(this);
            var adjacent = Pos.AddCopy(RightOf(Inlet));
            var next = Api.World.BlockAccessor.GetBlockEntity(adjacent) as SteamCylinder;
            var exhaust = source == null && next?.Inlet == Inlet ? Receiver(next) : null;
            var pipe = source == null ? Pipe(Inlet) : null;
            double pressure = source?.Pressure ?? (pipe?.CurrentContentCode?.ToString() == HydraulicCodes.Steam ?
                HydraulicMath.GasGaugePressure(pipe.ContentAmountLitres,pipe.ContentTemperatureC) : 0);
            pressure = Math.Clamp(pressure,0,rating.PressureLimit);
            if (pressure > 0)
            {
                double speed = (drive.Network?.Speed ?? 0)*drive.GearedRatio;
                double heatCost = (1-warm)*100*rating.HeatingMass;
                double warming = Math.Min(heatCost,100*hours);
                double work = rating.WorkingRate(speed,pressure)*hours;
                double backPressure = exhaust?.Pressure ?? 0;
                if (exhaust != null) work = Math.Min(work,exhaust.Headroom(pressure*.35));
                double wanted = warming+work;
                double paid = source?.Withdraw(wanted) ?? Take(pipe,HydraulicCodes.Steam,
                    Math.Min(wanted, pipe == null ? 0 : HydraulicMath.GasVentableStandardLitres(
                        pipe.ContentAmountLitres,pipe.ContentTemperatureC)),Inlet.Opposite);
                double fraction = wanted > 0 ? paid/wanted : 0;
                warm = Math.Min(1,warm+warming*fraction/(100*rating.HeatingMass));
                double spent = work*fraction;
                effectivePressure = Math.Max(0,pressure-backPressure)*warm*spent/
                    Math.Max(.0000001,rating.WorkingRate(speed,pressure)*hours);
                if (exhaust != null) exhaust.Deposit(spent);
                else if (spent > 0)
                {
                    var vent = new Vec3d(.5,12.65/16,.5);
                    vent.Add(RightOf(Inlet).Normali.X*5.45/16,0,RightOf(Inlet).Normali.Z*5.45/16);
                    vent.Add(Inlet.Normali.X*(-3.45/16),0,Inlet.Normali.Z*(-3.45/16));
                    VentSteam(vent,vent,BlockFacing.UP,Math.Min(1,spent/(100*hours)));
                }
            }
        }
        State.Temperature = 20+80*warm;
        if (State.Temperature != previous) MarkDirty();
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        base.GetBlockInfo(player,text);
        if (State.Writable) text.AppendLine(Lang.Get("gearwright:cylinder-info",rating.PressureLimit,
            State.Temperature,Lang.Get("game:"+Inlet.Code)));
    }
}

public sealed class SteamReceiver : SteamMachine
{
    private const double Volume = 8;
    internal double Pressure => Math.Max(0, HydraulicMath.GasGaugePressureForVolume(State.Steam,100,Volume));
    private static double LitresAt(double pressure) =>
        HydraulicMath.GasStandardLitresForGaugePressure(pressure,100)*Volume/HydraulicMath.PipeCapacityLitres;
    internal double Headroom(double pressure) => Math.Max(0,LitresAt(pressure)-State.Steam);
    internal void Deposit(double amount)
    {
        if (amount <= 0) return;
        State.Steam += amount;
        MarkDirty();
    }
    internal double Withdraw(double wanted)
    {
        double paid = Math.Min(wanted,Math.Max(0,State.Steam-LitresAt(0)));
        if (paid > 0) { State.Steam -= paid; MarkDirty(); }
        return paid;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        base.GetBlockInfo(player,text);
        if (State.Writable) text.AppendLine(Lang.Get("gearwright:receiver-info",State.Steam,Pressure));
    }
}
