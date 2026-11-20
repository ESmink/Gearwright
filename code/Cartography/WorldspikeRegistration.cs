using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace Gearwright.Cartography;

public sealed class WorldspikeRegistration : ModSystem
{
    internal WorldspikeSurvey? Survey { get; private set; }
    private readonly HashSet<BlockEntityWorldspike> loaded = new();
    internal void Track(BlockEntityWorldspike spike) => loaded.Add(spike);
    internal void Forget(BlockEntityWorldspike spike) => loaded.Remove(spike);
    internal BlockEntityWorldspike? Nearest(EntityPos pos) => loaded
        .Where(s => s.Pos.dimension == pos.Dimension)
        .OrderBy(s => pos.SquareDistanceTo(s.Pos.X + .5, s.Pos.Y + 1.5, s.Pos.Z + .5))
        .ThenBy(s => s.Pos.X).ThenBy(s => s.Pos.Y).ThenBy(s => s.Pos.Z).FirstOrDefault();

    internal static TextCommandResult DebugCharge(ICoreServerAPI api, TextCommandCallingArgs args)
    {
        var player = (IServerPlayer)args.Caller.Player;
        var spike = api.ModLoader.GetModSystem<WorldspikeRegistration>().Nearest(player.Entity.Pos);
        string result = spike?.DebugCharge(player) ?? "missing";
        string message = Lang.Get("gearwright:worldspike-debug-" + result, spike?.Pos.X, spike?.Pos.Y, spike?.Pos.Z);
        return result == "charged" ? TextCommandResult.Success(message) : TextCommandResult.Error(message, result);
    }
    public override void Start(ICoreAPI api) => api.RegisterBlockEntityClass("GearwrightWorldspike", typeof(BlockEntityWorldspike));
    public override void StartServerSide(ICoreServerAPI api)
    {
        var formations = new WorldspikeFormations(api);
        formations.Start();
        var traders=new WorldspikeTraderIndex(api);
        traders.Start();
        Survey = new WorldspikeSurvey(api, formations,traders);
    }
    public override void Dispose()
    {
        Survey?.Dispose();
        loaded.Clear();
    }
}
