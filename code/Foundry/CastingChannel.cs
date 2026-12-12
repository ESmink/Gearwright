using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gearwright.Steam;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Foundry;

public sealed class CastingChannel : FoundryEntity
{
    internal override string Key => "gearwrightCastingChannel";
    private int closedGates, flow;
    private long lastPour;
    private bool Fork => Block.Variant["style"] == "fork";
    internal override bool PackOnDrop => closedGates != 0 || Template.Any(entry => entry.Key is not ("schemaVersion" or "closedGates"));
    // Bits are relative to the facing so gates keep their settings when the block is moved.
    private int GateBit(BlockFacing face) => 1 << ((face.Index - Front.Index + 4) % 4);
    internal bool IsGate(BlockFacing face) => face == Front || Fork && face != Front.Opposite;
    internal bool Accepts(BlockFacing face) => Fork ? face == Front.Opposite : face.Axis != Front.Axis;
    private bool Open(BlockFacing face) => (closedGates & GateBit(face)) == 0;
    internal override bool Read(ITreeAttribute doc, IWorldAccessor world)
    {
        if (doc["closedGates"] is not IntAttribute { value: >= 0 and <= 15 } mask) return false;
        closedGates = mask.value;
        return true;
    }
    internal override void Write(ITreeAttribute doc) => doc.SetInt("closedGates", closedGates);
    protected override void ReadDisplay(ITreeAttribute tree, IWorldAccessor world)
    {
        if (world.Side == EnumAppSide.Client) flow = tree.GetInt("castingFlow");
    }
    protected override void WriteDisplay(ITreeAttribute tree) => tree.SetInt("castingFlow", flow);
    internal override bool Interact(IPlayer player, BlockSelection selection)
    {
        if (!player.InventoryManager.ActiveHotbarSlot.Empty) return false;
        var hit = selection.HitPosition;
        var side = selection.Face;
        if (side.IsVertical)
        {
            double x = hit.X - .5, z = hit.Z - .5;
            side = Math.Abs(x) > Math.Abs(z) ? (x > 0 ? BlockFacing.EAST : BlockFacing.WEST) :
                (z > 0 ? BlockFacing.SOUTH : BlockFacing.NORTH);
        }
        if (!IsGate(side)) return false;
        if (Api.Side == EnumAppSide.Server) { closedGates ^= GateBit(side); MarkDirty(true); }
        return true;
    }
    private void ShowFlow(BlockFacing inlet, BlockFacing outlet)
    {
        int next = (1 << inlet.Index) | (1 << outlet.Index);
        lastPour = Api.World.ElapsedMilliseconds;
        if (flow == next) return;
        bool start = flow == 0;
        flow = next;
        MarkDirty(true);
        if (start) RegisterDelayedCallback(ClearFlow, 1600);
    }
    private void ClearFlow(float dt)
    {
        int remaining = (int)Math.Clamp(1500 - (Api.World.ElapsedMilliseconds - lastPour), 0, 1500);
        if (remaining > 0) { RegisterDelayedCallback(ClearFlow, remaining); return; }
        flow = 0;
        MarkDirty(true);
    }
    private sealed record Step(CastingChannel Channel, BlockFacing Inlet, Step? Previous);
    internal static int Pour(IWorldAccessor world, BlockPos furnace, BlockFacing emission, ItemStack metal, int budget, float temperature)
    {
        var accessor = world.BlockAccessor;
        bool Accessible(BlockPos at) => accessor.GetChunkAtBlockPos(at) != null && SteamWorkshopSystem.SameClaim(world, furnace, at);
        var start = furnace.AddCopy(emission);
        if (!Accessible(start) || accessor.GetBlockEntity(start) is not CastingChannel { Writable: true } first ||
            !first.Accepts(emission.Opposite)) return 0;
        var visited = new HashSet<BlockPos> { start };
        var work = new Queue<Step>();
        work.Enqueue(new(first, emission.Opposite, null));
        while (work.TryDequeue(out var step))
        {
            var channel = step.Channel;
            foreach (var face in new[] { channel.Front, channel.Front.GetCW(), channel.Front.GetCCW() })
            {
                if (face == step.Inlet || !channel.Open(face)) continue;
                var at = channel.Pos.AddCopy(face);
                if (!Accessible(at)) continue;
                var next = accessor.GetBlockEntity(at);
                if (next is CastingChannel { Writable: true } more)
                {
                    if (visited.Count < 64 && more.Accepts(face.Opposite) && visited.Add(at))
                        work.Enqueue(new(more, face.Opposite, step));
                    continue;
                }
                if (!channel.IsGate(face) || next == null || !MoldSeat.Supports(next.Block)) continue;
                int moved = Fill(next, metal, budget, temperature);
                if (moved <= 0) continue;
                var outlet = face;
                for (Step? path = step; path != null; path = path.Previous)
                {
                    path.Channel.ShowFlow(path.Inlet, outlet);
                    outlet = path.Inlet.Opposite;
                }
                return moved;
            }
        }
        return 0;
    }
    internal static int Fill(BlockEntity mold, ItemStack metal, int amount, float temperature)
    {
        if (amount <= 0 || mold is not ILiquidMetalSink sink || !sink.CanReceive(metal)) return 0;
        int left = amount;
        if (mold is BlockEntityIngotMold ingots && !ingots.BeingChiseled)
        {
            bool original = ingots.IsRightSideSelected;
            try
            {
                for (int i = 0; i < Math.Min(ingots.QuantityMolds, 2) && left > 0; i++)
                {
                    ingots.IsRightSideSelected = i == 1;
                    if (ingots.SelectedMold != null && !ingots.SelectedShattered && !ingots.SelectedIsFull)
                        sink.ReceiveLiquidMetal(metal, ref left, temperature);
                }
            }
            finally { ingots.IsRightSideSelected = original; }
        }
        else if (mold is BlockEntityToolMold { BeingChiseled: false, Shattered: false, IsFull: false })
        {
            sink.BeginFill(new Vec3d(.5, .5, .5));
            sink.ReceiveLiquidMetal(metal, ref left, temperature);
        }
        if (left < amount) { sink.OnPourOver(); mold.MarkDirty(true); }
        return amount - left;
    }
    public override bool OnTesselation(ITerrainMeshPool pool, ITesselatorAPI tess)
    {
        if (Api is not ICoreClientAPI client) return false;
        string style = Block.Variant["style"];
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            bool wet = (flow & (1 << face.Index)) != 0;
            if (wet) Mesh(client, Block, pool, tess, "stream", face);
            if (!IsGate(face)) continue;
            Mesh(client, Block, pool, tess, style + (Open(face) ? "-open" : "-closed"), face);
            if (!MoldSeat.Supports(client.World.BlockAccessor.GetBlock(Pos.AddCopy(face)))) continue;
            Mesh(client, Block, pool, tess, "mold-lip", face);
            if (wet) Mesh(client, Block, pool, tess, "mold-stream", face);
        }
        if (flow != 0) Mesh(client, Block, pool, tess, "pool", Front);
        return false;
    }
    public override void GetBlockInfo(IPlayer player, StringBuilder text)
    {
        if (!Writable) { text.AppendLine(Lang.Get("gearwright:foundry-readonly")); return; }
        foreach (var face in BlockFacing.HORIZONTALS)
            if (IsGate(face)) text.AppendLine(Lang.Get(Open(face) ? "gearwright:channel-open" : "gearwright:channel-closed",
                Lang.Get("game:facing-" + face.Code)));
    }
}
