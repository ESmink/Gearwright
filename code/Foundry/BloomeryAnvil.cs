using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Foundry;

/// <summary>Coordinate a helve and the rake facing its anvil, including player-loaded blooms.</summary>
public sealed class BloomeryAnvil : ModSystem
{
    private const string Id = "gearwright.opening-bloomery";
    internal const string Marker = "gearwrightBloomJobV1";
    private static readonly object Gate = new();
    private static readonly ConditionalWeakTable<BlockEntityAnvil, OpeningBloomery> Holds = new();
    private static readonly AccessTools.FieldRef<BlockEntityAnvil, ItemStack> Work =
        AccessTools.FieldRefAccess<BlockEntityAnvil, ItemStack>("workItemStack");
    private static readonly AccessTools.FieldRef<BEHelveHammer, BEBehaviorMPToggle> Toggle =
        AccessTools.FieldRefAccess<BEHelveHammer, BEBehaviorMPToggle>("mptoggle");
    private static readonly AccessTools.FieldRef<BEHelveHammer, BlockEntityAnvil> Target =
        AccessTools.FieldRefAccess<BEHelveHammer, BlockEntityAnvil>("targetAnvil");
    private static readonly AccessTools.FieldRef<BEHelveHammer, bool> Obstructed =
        AccessTools.FieldRefAccess<BEHelveHammer, bool>("obstructed");
    private static readonly System.Func<BlockEntityAnvil,bool> Matches =
        AccessTools.Method(typeof(BlockEntityAnvil),"MatchesRecipe").CreateDelegate<System.Func<BlockEntityAnvil,bool>>();
    private static readonly Action<BlockEntityAnvil> Clear =
        AccessTools.Method(typeof(BlockEntityAnvil),"clearWorkSpace").CreateDelegate<Action<BlockEntityAnvil>>();
    private static readonly Action<BlockEntityAnvil> Refresh =
        AccessTools.Method(typeof(BlockEntityAnvil),"RegenMeshAndSelectionBoxes").CreateDelegate<Action<BlockEntityAnvil>>();
    private static Harmony? patches;
    private static int users;
    private bool started;

    public override void Start(ICoreAPI api)
    {
        lock (Gate)
        {
            if (users == 0)
            {
                var h = new Harmony(Id);
                try
                {
                    h.Patch(AccessTools.Method(typeof(BlockEntityAnvil),nameof(BlockEntityAnvil.CheckIfFinished)),
                        prefix:new HarmonyMethod(typeof(BloomeryAnvil),nameof(Finish)));
                    h.Patch(AccessTools.Method(typeof(BlockEntityAnvil),nameof(BlockEntityAnvil.OnHelveHammerHit)),
                        prefix:new HarmonyMethod(typeof(BloomeryAnvil),nameof(AllowStroke)));
                    h.Patch(AccessTools.PropertyGetter(typeof(BEHelveHammer),"Angle"),
                        prefix:new HarmonyMethod(typeof(BloomeryAnvil),nameof(Raised)));
                    patches = h;
                }
                catch { h.UnpatchAll(Id); throw; }
            }
            users++;
            started = true;
        }
    }

    public override void Dispose()
    {
        lock (Gate)
        {
            if (started && --users == 0) { patches?.UnpatchAll(Id); patches = null; Holds.Clear(); }
            started = false;
        }
        base.Dispose();
    }

    internal static bool Running(BEHelveHammer hammer, BlockEntityAnvil anvil)
    {
        var toggle = Toggle(hammer);
        return hammer.HammerStack != null && Target(hammer) == anvil && !Obstructed(hammer) &&
            toggle?.Network is { Valid:true } network && Math.Abs(network.Speed * toggle.GearedRatio) > .0001f;
    }

    internal static bool Available(BlockEntityAnvil anvil, OpeningBloomery owner) =>
        !Holds.TryGetValue(anvil,out var other) || other == owner;

    internal static bool Hold(BlockEntityAnvil anvil, OpeningBloomery owner) =>
        Holds.GetValue(anvil,_ => owner) == owner;

    internal static void Release(BlockEntityAnvil? anvil, OpeningBloomery owner)
    {
        if (anvil != null && Holds.TryGetValue(anvil,out var current) && current == owner) Holds.Remove(anvil);
    }

    // Let the helve keep validating its toggle, obstruction and shaft speed during a transfer.
    private static bool AllowStroke(BlockEntityAnvil __instance) => !Holds.TryGetValue(__instance,out _);

    private static bool Raised(BEHelveHammer __instance, ref float __result)
    {
        if (Target(__instance) is not { } anvil || AllowStroke(anvil)) return true;
        __result = .192f;
        return false;
    }

    internal static bool Place(BlockEntityAnvil anvil, ItemStack bloom, string job)
    {
        if (anvil.WorkItemStack != null || bloom.Item is not ItemIronBloom iron ||
            anvil.OwnMetalTier < iron.GetRequiredAnvilTier(bloom)) return false;
        var recipe = iron.GetMatchingRecipes(bloom).FirstOrDefault(r =>
            r.Enabled && r.Output.ResolvedItemstack?.Item?.Code.ToString() == "game:ingot-iron" &&
            r.Output.ResolvedItemstack.StackSize == 1);
        if (recipe == null || iron.TryPlaceOn(bloom,anvil) is not { } work) return false;
        work.Attributes.SetString(Marker,job);
        Work(anvil) = work;
        anvil.rotation = 0;
        anvil.SelectedRecipeId = recipe.RecipeId;
        Refresh(anvil);
        anvil.MarkDirty(true);
        return true;
    }

    // Keep hand hammering and every other recipe on the vanilla completion path.
    internal static bool Finish(BlockEntityAnvil __instance, IPlayer? __0)
    {
        var anvil = __instance;
        if (__0 != null || anvil.Api?.Side != EnumAppSide.Server ||
            anvil.WorkItemStack is not { Item:ItemIronBloom } work ||
            anvil.SelectedRecipe?.Output.ResolvedItemstack is not { StackSize:1 } result ||
            result.Item?.Code.ToString() != "game:ingot-iron" || !Matches(anvil)) return true;
        var world = anvil.Api.World;
        var job = work.Attributes.GetString(Marker);
        OpeningBloomery? receiver = null;
        foreach (var face in BlockFacing.HORIZONTALS)
        {
            var pos = anvil.Pos.AddCopy(face);
            if (world.BlockAccessor.GetChunkAtBlockPos(pos) == null ||
                world.BlockAccessor.GetBlockEntity(pos) is not OpeningBloomery hearth ||
                !hearth.CanCollect(anvil)) continue;
            if (hearth.Owns(job)) { receiver = hearth; break; }
            // Reheated or hand-placed work may no longer have its original marker.
            receiver ??= hearth;
        }
        if (receiver==null) return true;
        var output = result.Clone();
        output.Collectible.SetTemperature(world,output,work.Collectible.GetTemperature(world,work));
        if (!receiver.AcceptIngot(output,anvil)) return true;
        Clear(anvil);
        anvil.MarkDirty(true);
        return false;
    }
}
