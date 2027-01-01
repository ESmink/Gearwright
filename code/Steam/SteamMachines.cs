using System;
using System.Linq;
using System.Text;
using Gearwright.Audio;
using Gearwright.Hydraulics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Steam;

public class BlockSteamMachine : Block
{
    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        if (Code.Path == "steamradiator" && selection.Face == BlockFacing.DOWN)
        {
            failureCode = "gearwright-radiator-mount";
            return false;
        }
        return base.TryPlaceBlock(world, player, stack, selection, ref failureCode);
    }

    public override bool DoPlaceBlock(IWorldAccessor world, IPlayer player, BlockSelection selection, ItemStack stack)
    {
        if (!base.DoPlaceBlock(world, player, selection, stack)) return false;
        if (world.BlockAccessor.GetBlockEntity(selection.Position) is not SteamMachine machine) return true;
        if (machine.IsFirebox)
        {
            machine.State.ConfigureFirebox();
            machine.State.HatchFace = SuggestedHVOrientation(player,selection)[0].Opposite;
            machine.State.HatchOwner = !BlockFacing.HORIZONTALS.Any(f =>
                world.BlockAccessor.GetBlockEntity(selection.Position.AddCopy(f)) is SteamMachine { IsFirebox:true } adjacent &&
                (adjacent is LiquidFuelBurner) == (machine is LiquidFuelBurner) &&
                SteamWorkshopSystem.SameClaim(world,selection.Position,selection.Position.AddCopy(f)));
            machine.MarkDirty(true);
            return true;
        }
        if (!machine.IsRadiator && machine is not SteamCooker) return true;
        var face = selection.Face.Opposite;
        if (machine.IsRadiator)
        {
            machine.State.SetRadiatorInlet(face);
            machine.MarkDirty(true);
        }
        var pipePos = selection.Position.AddCopy(face);
        if (world.Side == EnumAppSide.Server && machine.CanConnect(face) &&
            world.Claims.TryAccess(player, pipePos, EnumBlockAccessFlags.Use) &&
            SteamWorkshopSystem.SameClaim(world,selection.Position,pipePos) &&
            world.BlockAccessor.GetBlockEntity(pipePos) is BlockEntityFluidPipe { CanWriteState: true } pipe)
            pipe.EnableReciprocalPort(face.Opposite);
        return true;
    }

    public override Cuboidf[] GetCollisionBoxes(IBlockAccessor accessor, BlockPos pos) =>
        Code.Path == "steamradiator" ? RadiatorBoxes(accessor, pos) : base.GetCollisionBoxes(accessor, pos);
    public override Cuboidf[] GetSelectionBoxes(IBlockAccessor accessor, BlockPos pos)
    {
        if (Code.Path == "steamradiator") return RadiatorBoxes(accessor,pos);
        var boxes = base.GetSelectionBoxes(accessor,pos);
        if (Code.Path != "steamhotplate" || accessor.GetBlockEntity(pos) is not SteamCooker stove ||
            stove.PotBlock?.SelectionBoxes is not { Length: > 0 } pot) return boxes;
        return [.. boxes, .. pot.Select(box => new Cuboidf(box.X1,box.Y1+SteamCooker.PlateHeight,box.Z1,
            box.X2,box.Y2+SteamCooker.PlateHeight,box.Z2))];
    }

    private static Cuboidf[] RadiatorBoxes(IBlockAccessor accessor, BlockPos pos)
    {
        var face = (accessor.GetBlockEntity(pos) as SteamMachine)?.State.RadiatorInlet ?? BlockFacing.EAST;
        const float edge = .55f/16, depth = 4.84f/16;
        return [face == BlockFacing.DOWN ? new(edge,0,edge,1-edge,depth,1-edge)
            : face == BlockFacing.SOUTH ? new(edge,edge,1-depth,1-edge,1-edge,1)
            : face == BlockFacing.NORTH ? new(edge,edge,0,1-edge,1-edge,depth)
            : face == BlockFacing.WEST ? new(0,edge,edge,depth,1-edge,1-edge)
            : new(1-depth,edge,edge,1,1-edge,1-edge)];
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer player, BlockSelection sel)
    {
        if (!world.Claims.TryAccess(player, sel.Position, EnumBlockAccessFlags.Use)) return false;
        if (world.BlockAccessor.GetBlockEntity(sel.Position) is not SteamMachine machine) return false;
        return machine.Interact(player, sel);
    }
}

public class BlockBoilerFirebox : BlockSteamMachine, IIgnitable
{
    public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neighbor)
    {
        base.OnNeighbourBlockChange(world,pos,neighbor);
        if (world.Side == EnumAppSide.Server && world.BlockAccessor.GetBlockEntity(pos) is SteamMachine fire)
            fire.Bank?.RefreshHatch();
    }
    private static SteamMachine? IgnitionPoint(EntityAgent byEntity, BlockPos pos)
    {
        if (byEntity is not EntityPlayer { Player: { } player } ||
            player.CurrentBlockSelection is not { } pick || !pos.Equals(pick.Position) ||
            !Gearwright.Pneumatics.PneumaticPlacement.InReach(player,pos) ||
            !byEntity.World.Claims.TryAccess(player,pos,EnumBlockAccessFlags.Use)) return null;
        if (byEntity.World.BlockAccessor.GetBlockEntity(pos) is not SteamMachine { Operational: true } fire) return null;
        if (fire is LiquidFuelBurner)
            return pick.Face == BlockFacing.UP || pick.Face.IsHorizontal && (fire.Walls & (1 << pick.Face.Index)) != 0 ? fire : null;
        return fire.AtHatch(pick.Face) && fire.State.HatchOpen ? fire : null;
    }
    public EnumIgniteState OnTryIgniteBlock(EntityAgent byEntity, BlockPos pos, float secondsIgniting)
    {
        var fire = IgnitionPoint(byEntity,pos);
        if (fire == null || fire.BankBurning || (byEntity.World.Side == EnumAppSide.Server && fire.Bank?.CanLight != true))
            return EnumIgniteState.NotIgnitablePreventDefault;
        return secondsIgniting >= 2 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
    }
    public void OnTryIgniteBlockOver(EntityAgent byEntity, BlockPos pos, float secondsIgniting, ref EnumHandling handling)
    {
        handling = EnumHandling.PreventDefault;
        if (secondsIgniting >= 2 && byEntity.World.Side == EnumAppSide.Server && IgnitionPoint(byEntity,pos) is { } fire)
            fire.Bank?.Light(fire);
    }
    public EnumIgniteState OnTryIgniteStack(EntityAgent byEntity, BlockPos pos, ItemSlot slot, float secondsIgniting)
        => EnumIgniteState.NotIgnitable;
}

internal sealed class FireboxInventory : InventoryGeneric
{
    private readonly SteamMachine owner;
    public FireboxInventory(SteamMachine owner) : base(1, null!, null!, (_, inv) => new FuelSlot(inv))
        => this.owner = owner;
    public override ItemSlot GetAutoPushIntoSlot(BlockFacing at, ItemSlot from) =>
        owner.IsFirebox && owner is not LiquidFuelBurner && owner.Operational && FuelSlot.Accepts(from.Itemstack) &&
        SteamWorkshopSystem.SameClaim(owner.Api.World,owner.Pos,owner.Pos.AddCopy(at)) ? this[0] : null!;
    public override ItemSlot GetAutoPullFromSlot(BlockFacing at) => null!;
    internal sealed class FuelSlot : ItemSlot
    {
        public FuelSlot(InventoryBase inv) : base(inv) { }
        internal static bool Accepts(ItemStack? stack) => stack?.Collectible.Code is { Domain: "game" } code &&
            code.Path is "charcoal" or "ore-bituminouscoal" or "ore-anthracite" or "ore-lignite" or "ore-blackcoal";
        public override bool CanTakeFrom(ItemSlot source, EnumMergePriority priority = EnumMergePriority.AutoMerge) =>
            Inventory is FireboxInventory slots && slots.owner is not LiquidFuelBurner && slots.owner.Operational &&
            Accepts(source.Itemstack) && base.CanTakeFrom(source, priority);
    }
}

public class SteamMachine : BlockEntityContainer, IHydraulicNetworkNode
{
    private readonly InventoryBase inventory;
    internal SteamState State = new();
    internal int Width = 1, Depth = 1, Courses = 1, Walls = 15, Fittings;
    internal bool Anchor = true;
    internal double LastHours = double.NaN;
    internal double Supply;
    private int installedGrates;
    private int burningGrates, queuedCoal, chargeHundredths;
    internal bool BankBurning => State.Lit || burningGrates > 0;
    private LocalMachineLoop? fireSound;
    private WorkshopCue hatchCue;
    private double bankRate, bankReserve;
    internal BoilerBank? Bank;
    internal BlockFacing ServiceFace = BlockFacing.NORTH;
    private volatile int feeds;
    private readonly int[] pointerSteps = new int[4];
    internal bool AtHatch(BlockFacing face) => IsFirebox && State.Writable && (Fittings & 1) != 0 && ServiceFace == face;
    internal bool FeedAt(BlockFacing face)
    {
        if (face == BlockFacing.DOWN || (face.IsHorizontal && (Walls & (1 << face.Index)) == 0)) return false;
        var neighbor = Pos.AddCopy(face);
        return Api.World.BlockAccessor.GetBlockEntity(neighbor) is BlockEntityItemFlow flow &&
            flow.PushFaces?.Contains(face.Opposite) == true && SteamWorkshopSystem.SameClaim(Api.World,Pos,neighbor);
    }
    private SteamWorkshopSystem? workshop;
    internal bool IsFirebox => this is LiquidFuelBurner || Block?.Code.Path == "steamfirebox";
    internal virtual bool Operational => State.Writable;
    internal bool IsKettle => Block?.Variant.ContainsKey("finish") == true;
    internal bool IsRadiator => Block?.Code.Path == "steamradiator";
    internal bool IsEngine => Block?.Code.FirstCodePart() == "steamengine";
    internal string Finish => IsKettle ? Block.Variant["finish"] : "copper";
    internal BlockFacing CylinderSide => Block.Variant["rotation"] == "ns" ? BlockFacing.EAST : BlockFacing.SOUTH;
    public BlockPos Position => Pos;
    public override string InventoryClassName => "gearwrightsteam";
    public override InventoryBase Inventory => inventory;
    public SteamMachine() { inventory = new FireboxInventory(this); }
    protected SteamMachine(InventoryBase inv) { inventory = inv; }
    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (IsFirebox) State.ConfigureFirebox();
        workshop = api.ModLoader.GetModSystem<SteamWorkshopSystem>();
        workshop.Add(this);
        inventory.SlotModified += Changed;
        if (IsFirebox && api is ICoreClientAPI client)
        {
            // Only the bank's service hatch or burner inlet owns its flame voice.
            fireSound = new(client, Pos, "hearth");
            RegisterGameTickListener(dt => fireSound.Update(dt,
                Operational && AtHatch(ServiceFace) && BankBurning ? 1 : 0), 100);
        }
    }
    protected virtual void Changed(int slot) => MarkDirty(IsFirebox);
    public override void OnBlockRemoved() { fireSound?.Dispose(); workshop?.Remove(this); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { fireSound?.Dispose(); workshop?.Remove(this); base.OnBlockUnloaded(); }
    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        base.FromTreeAttributes(tree, world);
        State = SteamState.Read(tree[SteamState.Key]);
        if (IsFirebox) State.ConfigureFirebox();
        if (!State.Writable) world.Logger.Error("[Gearwright] Invalid or newer steam machine state at {0}. Original data is read-only.", Pos);
        var layout = State.Writable ? tree.GetTreeAttribute(SteamState.Key) : null;
        Width = layout?.GetInt("width",1) ?? 1; Depth = layout?.GetInt("depth",1) ?? 1;
        Courses = layout?.GetInt("courses",1) ?? 1; Walls = layout?.GetInt("walls",15) ?? 15;
        Anchor = layout?.GetBool("anchor",true) ?? true; Fittings = layout?.GetInt("fittings") ?? 0;
        ServiceFace = BlockFacing.HORIZONTALS[Math.Clamp(layout?.GetInt("serviceFace") ?? 0,0,3)];
        installedGrates = layout?.GetInt("installedGrates") ?? 0;
        burningGrates = layout?.GetInt("burningGrates") ?? 0;
        queuedCoal = layout?.GetInt("queuedCoal") ?? 0;
        chargeHundredths = layout?.GetInt("chargeHundredths") ?? 0;
        bankRate = layout?.GetDouble("bankRate") ?? 0; bankReserve = layout?.GetDouble("bankReserve") ?? 0;
    }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        var document = State.Write();
        if (State.Writable && document is ITreeAttribute layout)
        {
            layout.SetInt("width", Width); layout.SetInt("depth", Depth); layout.SetInt("courses", Courses);
            layout.SetInt("walls", Walls); layout.SetBool("anchor", Anchor); layout.SetInt("fittings", Fittings);
            if (IsFirebox)
            {
                layout.SetInt("serviceFace",ServiceFace.Index);
                layout.SetInt("burningGrates",burningGrates); layout.SetInt("queuedCoal",queuedCoal);
                layout.SetInt("chargeHundredths",chargeHundredths);
                layout.SetInt("installedGrates",installedGrates);
                layout.SetDouble("bankRate",bankRate); layout.SetDouble("bankReserve",bankReserve);
            }
        }
        tree[SteamState.Key] = document;
    }
    internal void ShowBankFuel(int lit, int queued, int charge)
    {
        if ((burningGrates,queuedCoal,chargeHundredths) == (lit,queued,charge)) return;
        (burningGrates,queuedCoal,chargeHundredths) = (lit,queued,charge);
        MarkDirty();
    }
    internal void ShowBankRating(int count, double rate, double reserve)
    {
        if ((installedGrates,bankRate,bankReserve) == (count,rate,reserve)) return;
        (installedGrates,bankRate,bankReserve) = (count,rate,reserve);
        MarkDirty();
    }
    internal void Geometry(int w, int d, int h, bool anchor, int walls = 15, int fittings = 0)
    {
        if ((Width, Depth, Courses, Anchor, Walls, Fittings) == (w, d, h, anchor, walls, fittings)) return;
        (Width, Depth, Courses, Anchor, Walls, Fittings) = (w, d, h, anchor, walls, fittings);
        MarkDirty(true);
    }
    internal int Mode(BlockFacing face) => face.IsHorizontal ? (State.Ports >> (face.Index * 2)) & 3 : 0;
    public bool CanConnect(BlockFacing face) => Operational &&
        (this is LiquidFuelBurner ? AtHatch(face) : IsKettle ? Mode(face) != 0 : IsRadiator ? face == State.RadiatorInlet :
            this is SteamCylinder cylinder ? face == cylinder.Inlet : this is SteamCooker && face != BlockFacing.UP);
    public void SetNetworkState(AssetLocation? code, double pressure, string status, BlockFacing? direction) { }
    internal virtual bool Interact(IPlayer player, BlockSelection selection)
    {
        BlockFacing face = selection.Face;
        if (!State.Writable) return false;
        var hand = player.InventoryManager.ActiveHotbarSlot;
        bool wrench = hand.Itemstack?.Collectible.Code is { Domain: "game" } tool && tool.Path.StartsWith("wrench-", StringComparison.Ordinal);
        if (IsFirebox)
        {
            if (!AtHatch(face)) return false;
            if (hand.Empty)
            {
                if (Api.Side == EnumAppSide.Server)
                {
                    State.HatchOpen = !State.HatchOpen;
                    MarkDirty(true);
                    hatchCue.Play(Api.World, Pos, "bloom-door");
                }
                return true;
            }
            if (!State.HatchOpen || !FireboxInventory.FuelSlot.Accepts(hand.Itemstack)) return false;
            if (Api.Side == EnumAppSide.Server)
                hand.TryPutInto(Api.World, Inventory[0], player.Entity.Controls.ShiftKey ? hand.StackSize : 1);
            return true;
        }
        if (IsKettle && face.IsHorizontal && wrench)
        {
            if (!Api.World.Claims.TryAccess(player, Pos, EnumBlockAccessFlags.BuildOrBreak) ||
                Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(face)) is SteamMachine { IsKettle: true }) return false;
            if (Api.Side == EnumAppSide.Server)
            {
                int shift = face.Index * 2;
                int mode = (Mode(face) + 1) % 3;
                State.Ports = (State.Ports & ~(3 << shift)) | (mode << shift);
                if (Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(face)) is BlockEntityFluidPipe pipe && mode != 0)
                    pipe.EnableReciprocalPort(face.Opposite);
                Api.World.BlockAccessor.MarkBlockDirty(Pos.AddCopy(face));
                MarkDirty(true);
            }
            return true;
        }
        return false;
    }

    internal double OutletPressure(BlockFacing face)
    {
        if (Pipe(face) is { } pipe)
            return PipeContent.IsSteam(pipe.CurrentContentCode) ?
                HydraulicMath.GasGaugePressure(pipe.ContentAmountLitres,pipe.ContentTemperatureC) : 0;
        var rating = BoilerRating.For(Width,Depth,Courses,Finish);
        return rating.Pressure * Math.Clamp(State.Steam * Courses / rating.Reserve,0,1);
    }
    internal void RefreshBoilerMesh()
    {
        bool changed = false;
        if (this is LiquidFuelBurner) return;
        if (IsFirebox)
        {
            int mask = 0;
            foreach (var face in BlockFacing.ALLFACES)
            {
                if (FeedAt(face)) mask |= 1 << face.Index;
            }
            changed = feeds != mask;
            feeds = mask;
        }
        else foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (Mode(face) != 2) continue;
            int step = (int)Math.Round(48*Math.Clamp(OutletPressure(face)/400,0,1));
            changed |= step != pointerSteps[face.Index];
            pointerSteps[face.Index] = step;
        }
        if (changed) Api.World.BlockAccessor.MarkBlockDirty(Pos);
    }
    internal BlockEntityFluidPipe? Pipe(BlockFacing face, BlockPos? origin = null)
    {
        var pos = (origin ?? Pos).AddCopy(face);
        if (Api.World.BlockAccessor.GetChunkAtBlockPos(pos) == null) return null;
        if ((IsRadiator || this is SteamCooker or SteamCylinder or LiquidFuelBurner) && !SteamWorkshopSystem.SameClaim(Api.World, Pos, pos)) return null;
        return Api.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityFluidPipe { CanWriteState: true } p &&
            p.CanConnect(face.Opposite) ? p : null;
    }
    internal static double Take(BlockEntityFluidPipe? pipe, string code, double amount, BlockFacing towards)
    {
        if (pipe?.CurrentContentCode?.ToString() != code || !pipe.HasContent || amount <= 0) return 0;
        double got = Math.Min(pipe.ContentAmountLitres, amount);
        pipe.CommitPumpTransfer(pipe.CurrentContentCode, pipe.ContentAmountLitres - got,
            pipe.ContentTemperatureC, got, towards);
        return got;
    }
    internal double DrawSteam(double want)
    {
        if (this is SteamCooker)
        {
            double paid = 0;
            foreach (var inletFace in SteamCooker.Inlets)
            {
                paid += Take(Pipe(inletFace), HydraulicCodes.Steam, want-paid, inletFace.Opposite);
                if (paid >= want) break;
            }
            return paid;
        }
        BlockFacing face = IsEngine ? CylinderSide : IsRadiator ? State.RadiatorInlet : BlockFacing.EAST;
        BlockPos inlet = Pos;
        if (IsEngine)
        {
            inlet = Pos.AddCopy(face);
            if (Api.World.BlockAccessor.GetBlock(inlet) is not BlockMultiblock part ||
                !part.GetControlBlockPos(inlet).Equals(Pos)) return 0;
        }
        var pipe = Pipe(face,inlet);
        return Take(pipe, HydraulicCodes.Steam, want, face.Opposite);
    }

    internal static Vec3d GrilleOutlet(BlockFacing inlet, double x)
    {
        const double height = 4.84/16, slot = 12.0/16;
        if (inlet == BlockFacing.DOWN) return new(x,height,slot);
        if (inlet == BlockFacing.SOUTH) return new(x,slot,1-height);
        if (inlet == BlockFacing.NORTH) return new(1-x,slot,height);
        return inlet == BlockFacing.EAST ? new(1-height,slot,1-x) : new(height,slot,x);
    }

    internal void VentSteam(Vec3d start, Vec3d end, BlockFacing direction, double fraction)
    {
        if (fraction <= 0 || Api.Side != EnumAppSide.Server) return;
        var normal = direction.Normali;
        var origin = Pos.ToVec3d();
        Vec3d low = origin.AddCopy(Math.Min(start.X,end.X), Math.Min(start.Y,end.Y), Math.Min(start.Z,end.Z));
        Vec3d high = origin.AddCopy(Math.Max(start.X,end.X), Math.Max(start.Y,end.Y), Math.Max(start.Z,end.Z));
        var steam = new SimpleParticleProperties(1, (float)(1+6*Math.Min(1,fraction)), ColorUtil.ToRgba(140,222,233,235),
            low, high, new Vec3f(normal.X*.30f-.04f, normal.Y*.22f+.08f, normal.Z*.30f-.04f),
            new Vec3f(normal.X*.30f+.04f,normal.Y*.22f+.16f,normal.Z*.30f+.04f),
            .9f, -.035f, .11f, .21f, EnumParticleModel.Quad)
        {
            OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -145),
            SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, .18f)
        };
        Api.World.SpawnParticles(steam);
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        base.GetBlockInfo(player, text);
        if (!State.Writable) { text.AppendLine(Lang.Get("gearwright:steam-protected")); return; }
        if (IsFirebox)
        {
            bool burning = (Fittings & 1) != 0 ? BankBurning : State.Lit;
            string fireStatus = !burning ? "steam-hearth-cold" : this is LiquidFuelBurner ? "burner-lit" : "steam-hearth-burning";
            text.AppendLine(Lang.Get("gearwright:" + fireStatus));
            if ((Fittings & 1) != 0 && State.HatchOpen)
                text.AppendLine(Lang.Get("gearwright:steam-hatch-inspect",burningGrates,chargeHundredths/100.0,queuedCoal));
            text.AppendLine(Lang.Get("gearwright:steam-bank-rating",installedGrates,bankRate,bankReserve));
        }
        if (IsKettle)
        {
            var r = BoilerRating.For(Width, Depth, Courses, Finish);
            text.AppendLine(Lang.Get("gearwright:steam-kettle-stats", Width, Depth, Courses, r.ColdHours, r.Rate * Width * Depth, r.Reserve * Width * Depth));
            var below = Api.World.BlockAccessor.GetBlockEntity(Pos.DownCopy()) as SteamMachine;
            if (below?.IsFirebox != true && !(below?.IsKettle == true && below.Finish == Finish &&
                Api.World.BlockAccessor.GetBlockEntity(Pos.DownCopy(2)) is SteamMachine { IsFirebox: true }))
                text.AppendLine(Lang.Get("gearwright:steam-no-hearth"));
            double day = Api.World.Calendar.HoursPerDay;
            double coalPerHour = 1/(day*r.BankDays) + r.CoalForHeat(r.Rate*BoilerRating.WaterPerSteam*(80*4.18+2257),day);
            var heatSource = below?.IsKettle == true ? Api.World.BlockAccessor.GetBlockEntity(Pos.DownCopy(2)) : below;
            if (heatSource is LiquidFuelBurner)
                text.AppendLine(Lang.Get("gearwright:burner-fuel-rating", r.Rate / (coalPerHour * LiquidFuelBurner.LitresPerCharge), r.Pressure));
            else text.AppendLine(Lang.Get("gearwright:steam-fuel-rating",r.Rate/coalPerHour,r.Pressure));
            text.AppendLine(Lang.Get("gearwright:steam-kettle-fill", State.Water, State.Temperature, State.Steam));
            if (Courses == 1 && player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible.Code is { Domain: "game" } held &&
                held.Path.StartsWith("wrench-",StringComparison.Ordinal))
            {
                var taller = BoilerRating.For(Width,Depth,2,Finish);
                text.AppendLine(Lang.Get("gearwright:steam-preview-course",Width*Depth,taller.ColdHours,
                    taller.Rate*Width*Depth,taller.Reserve*Width*Depth));
            }
            foreach (var face in BlockFacing.HORIZONTALS)
                if (Mode(face) != 0)
                {
                    text.AppendLine(Lang.Get("gearwright:steam-port-" + Mode(face), Lang.Get("game:" + face.Code)));
                    if (Mode(face) == 2) text.AppendLine(Lang.Get("gearwright:steam-gauge",OutletPressure(face)));
                }
        }
        if (IsRadiator) text.AppendLine(Lang.Get("gearwright:steam-warmth", State.Warmth));
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (Api is not ICoreClientAPI client) return base.OnTesselation(pool, tess);
        if (IsRadiator)
        {
            var mesh = client.TesselatorManager.GetDefaultBlockMesh(Block)?.Clone();
            if (mesh == null) return base.OnTesselation(pool, tess);
            var inlet = State.RadiatorInlet;
            if (inlet.IsHorizontal)
            {
                Vec3f center = new(.5f,.5f,.5f);
                mesh.Rotate(center, -GameMath.PIHALF, 0, 0);
                mesh.Rotate(center, 0, (BlockFacing.SOUTH.Index-inlet.Index)*GameMath.PIHALF, 0);
            }
            pool.AddMeshData(mesh);
            return true;
        }
        if (!IsKettle && !IsFirebox) return base.OnTesselation(pool, tess);
        void Draw(string name, float rotation = 0, float x = 1, float z = 1, float handAngle = 0)
        {
            Shape shape = Shape.TryGet(client, "gearwright:shapes/block/steam/" + name + ".json");
            if (shape == null) return;
            tess.TesselateShape(Block, shape, out var mesh, new Vec3f());
            if (handAngle != 0) mesh.Rotate(new Vec3f(.5f,13f/16,0),0,0,handAngle);
            if (x != 1 || z != 1) mesh.Scale(new Vec3f(), x, 1, z);
            if (rotation != 0) mesh.Rotate(new Vec3f(.5f,.5f,.5f), 0, rotation, 0);
            pool.AddMeshData(mesh);
        }
        if (IsFirebox)
        {
            if (this is LiquidFuelBurner)
            {
                float angle = -ServiceFace.Index * GameMath.PIHALF;
                bool front = (Walls & (1 << ServiceFace.Index)) != 0;
                bool back = (Walls & (1 << ServiceFace.Opposite.Index)) != 0;
                string ends = front ? (back ? "single" : "front") : (back ? "back" : "middle");
                Draw(ends == "single" ? "burner-base" : "burner-base-" + ends, angle);
                Draw($"burner-{ends}-{(State.Lit ? "lit" : "cold")}", angle);
                foreach (var face in BlockFacing.HORIZONTALS)
                    if ((Walls & (1 << face.Index)) != 0)
                        Draw(AtHatch(face) ? "burner-inlet" : "hearth-wall", -face.Index * GameMath.PIHALF);
                return true;
            }
            Draw(State.Lit ? "hearth-bed" : State.Fuel > 0 || !Inventory[0].Empty ? "hearth-loaded" : "hearth-cold");
            if ((feeds & (1 << BlockFacing.UP.Index)) != 0) Draw("hearth-top-feed");
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                if ((Walls & (1 << face.Index)) == 0) continue;
                string piece = (feeds & (1 << face.Index)) != 0 ? "hearth-feed" :
                    AtHatch(face) ? (State.HatchOpen ? "hearth-door-open" : "hearth-door") : "hearth-wall";
                Draw(piece,-face.Index * GameMath.PIHALF);
            }
            return true;
        }
        if (Anchor)
        {
            int size = Math.Min(Width, Depth) >= 2 ? 2 : 1;
            Draw($"kettle-{Finish}-{size}-{Courses}", 0, (float)Width / size, (float)Depth / size);
        }
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            if (Mode(face) != 0) Draw(Mode(face) == 1 ? "fitting-water" : "fitting-steam", -face.Index * GameMath.PIHALF);
            if (Mode(face) == 2) Draw("gauge-pointer",-face.Index*GameMath.PIHALF,
                handAngle: (pointerSteps[face.Index]*5-120)*GameMath.DEG2RAD);
            if ((Fittings & (1 << face.Index)) != 0) Draw("equalizer",-face.Index*GameMath.PIHALF);
        }
        return true;
    }
}
