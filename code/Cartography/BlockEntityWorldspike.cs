using System;
using System.Linq;
using System.Text;
using Gearwright.Mechanics;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Gearwright.Cartography;

public sealed class BlockEntityWorldspike : BlockEntity
{
    private const int SelectorPacket = 1310, SelectPacket = 1311, FirePacket = 1312, StrikePacket = 1313, ImpactPacket = 1314,
        WindingPacket = 1315, ForecastPacket = 1316;
    private const int ImpactMs = 834, StrikeMs = 1334;
    private WorldspikeState state = new();
    private WorldspikeRenderer? renderer;
    private WorldspikeSelectorDialog? dialog;
    private WorldspikeSelectorState? clientState;
    private MapPrototypeSystem? lastTable;
    private (double X, double Z, string? Group)[] lastMarkerPositions = Array.Empty<(double, double, string?)>();
    private bool forecastPending;
    private long nextForecastPoll, nextForecastReply;
    private long targetsUntil, nextRequest, nextSync, nextFrameCheck, strikeStart = -1;
    private WorldspikeTarget[] targets = Array.Empty<WorldspikeTarget>();
    private WorldspikeTarget[] knownSites = Array.Empty<WorldspikeTarget>();
    private bool impact, active, visualFailed, frameLoaded;
    private int soundVariant;
    private string? operatorUid;
    private readonly WorldspikeWindingPose windingPose = new();
    private long nextWindingPacket;
    private bool wasMoving;
    private readonly MechanicalLoadTerminal windingLoad;
    private readonly WorldspikeDrivePose hoistDrive = new();
    private WorldspikeRegistration? registration;

    public BlockEntityWorldspike() => windingLoad = new(this, WorldspikeState.WindingResistance);

    internal bool IsWinding => state.Writable && state.Fitted && state.Work < WorldspikeState.WindSeconds;
    private bool Striking => strikeStart >= 0;
    internal bool HasMovingGearwork => state.Writable && (state.Fitted || Striking);
    internal bool DrawTemporal => state.Writable && !visualFailed;
    internal int SelectorIndex => WorldspikeDial.Index(state.Selection);
    internal BEBehaviorMPBase? ClientDrive { get; private set; }
    internal bool SpentGear => Striking && (impact || Now - strikeStart >= ImpactMs);
    internal bool ShowStrikeGear => HasMovingGearwork && !SpentGear;
    private string SelectedStop => WorldspikeDial.HasStop(WorldspikeDial.StopFor(state.Selection))
        ? WorldspikeDial.StopFor(state.Selection) : WorldspikeDial.Stops[0];
    private float Charge => (float)(state.Work / WorldspikeState.WindSeconds);
    private string Phase => Striking ? "striking" : state.Fitted ? IsWinding ? "winding" : "ready" : "skeleton";
    private long Now => Api.World.ElapsedMilliseconds;
    internal double VisualFrame => Striking ? Math.Clamp(260 + (Now - strikeStart) * .03, 260, 300)
        : windingPose.At(state.Work, Now) * (240 / WorldspikeState.WindSeconds);

    internal int Facing => (Block as BlockGroundSurveyor)?.Facing ?? 0;
    internal BlockFacing DriveFace => Facing switch {
        1 => BlockFacing.NORTH, 2 => BlockFacing.EAST, 3 => BlockFacing.SOUTH, _ => BlockFacing.WEST,
    };
    internal BlockPos DrivePosition => OffsetDrive(Pos, DriveFace);

    private static BlockPos OffsetDrive(BlockPos pos, BlockFacing face) =>
        pos.AddCopy(2 * face.Normali.X, 1, 2 * face.Normali.Z);

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        active = true;
        if (api is ICoreServerAPI)
        {
            registration = api.ModLoader.GetModSystem<WorldspikeRegistration>();
            registration.Track(this);
        }
        RegisterGameTickListener(api.Side == EnumAppSide.Server ? TickServer : TickClient, 100);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        base.FromTreeAttributes(tree, world);
        var previous = state;
        state = new WorldspikeState(tree[WorldspikeState.Key]);
        if (!IsWinding) windingLoad.LeaveNetwork();
        if (!state.Fitted || !previous.Fitted || state.Work < previous.Work) windingPose.Reset();
        if (!state.Writable) world.Logger.Error("[Gearwright] Unsupported or malformed Worldspike state at {0}; its data is read-only.", Pos);
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        state.Write(tree);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator) =>
        DrawTemporal || base.OnTesselation(mesher, tesselator);

    internal void Interact(IServerPlayer player)
    {
        if (!BlockGroundSurveyor.CanUse(Api.World, Pos, player) || !CheckRequest(160)) return;
        string status = "";
        var slot = player.InventoryManager.ActiveHotbarSlot;
        bool gear = slot.Itemstack?.Collectible.Code == new AssetLocation("game:gear-temporal");
        if (!state.Writable) status = "read-only";
        else if (!Striking && state.Report != null) status = Deliver(player);
        else if (!state.Fitted && !Striking && gear)
        {
            if (!BlockGroundSurveyor.Cells().All(cell =>
                Api.World.Claims.TryAccess(player, Pos.AddCopy(cell), EnumBlockAccessFlags.BuildOrBreak)))
                status = "fit-claimed";
            else
            {
                if (player.WorldData.CurrentGameMode != EnumGameMode.Creative)
                {
                    slot.TakeOut(1);
                    slot.MarkDirty();
                }
                state.Fitted = true;
                MarkDirty(true);
                Sound("release", 5, .28f);
            }
        }
        SendSelector(player, status);
    }

    public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
    {
        if (packetid is not (SelectPacket or FirePacket or ForecastPacket))
        {
            base.OnReceivedClientPacket(fromPlayer, packetid, data);
            return;
        }
        data ??= Array.Empty<byte>();
        if (fromPlayer is not IServerPlayer player || data.Length > 180 ||
            !BlockGroundSurveyor.CanUse(Api.World, Pos, player)) return;
        if (packetid == ForecastPacket)
        {
            if (data.Length == 0 && Now >= nextForecastReply)
            {
                nextForecastReply = Now + 120;
                SendSelector(player, "", poll: true);
            }
            return;
        }
        if (!CheckRequest(120)) { SendSelector(player, "cooldown"); return; }
        string status = "";
        if (state.Writable && state.Fitted && !Striking)
        {
            if (packetid == SelectPacket)
            {
                string code = Encoding.UTF8.GetString(data);
                if (WorldspikeDial.HasStop(code))
                {
                    state.Selection = code;
                    MarkDirty();
                }
            }
            else
                status = IsWinding ? "winding" : Encoding.UTF8.GetString(data) != SelectedStop ? "changed" : Fire(player);
        }
        SendSelector(player, status);
    }

    private bool CheckRequest(int interval)
    {
        long now = Now;
        if (now < nextRequest) return false;
        nextRequest = now + interval;
        return true;
    }

    private WorldspikeTarget[] GetTargets(IServerPlayer player, out MapPrototypeSystem? table, bool refresh = false)
    {
        table = Api.ModLoader.GetModSystem<CartographyTableSystem>().SurveyorTable(Pos, player);
        if (table == null) { forecastPending=false; lastTable=null; return Array.Empty<WorldspikeTarget>(); }
        var survey = registration!.Survey!;
        bool pending = !survey.TryPredictions(Pos, out var predictions);
        var markers = new WorldspikeMarkerSpacing(table.SurveyorMarkersFor(player));
        if (refresh || !ReferenceEquals(table,lastTable) || Now >= targetsUntil ||
            !markers.Locations.SequenceEqual(lastMarkerPositions))
        {
            knownSites = survey.FindKnownSites(Pos, markers);
            lastTable = table;
            lastMarkerPositions = markers.Locations;
            targetsUntil = Now + 30000;
        }
        else if (forecastPending == pending) return targets;
        forecastPending = pending;
        targets = pending ? knownSites.Where(t => !WorldspikeSurvey.IsOrdinary(t.Stop)).ToArray()
            : survey.WithPredictions(Pos, markers, knownSites, predictions);
        return targets;
    }

    private void SendSelector(IServerPlayer player, string status,bool poll=false)
    {
        WorldspikeTarget[] available = Array.Empty<WorldspikeTarget>();
        if (state.Fitted)
        {
            available = GetTargets(player, out var table);
            if (status == "") status = table == null ? "no-table" :
                forecastPending && WorldspikeSurvey.IsOrdinary(SelectedStop) ? "predicting" :
                !available.Any(t => t.Stop == SelectedStop) ? "no-targets" : "";
        }
        var snapshot = new WorldspikeSelectorState(Phase, Charge, SelectedStop,
            available.Select(t => t.Stop).ToArray(), status == "" ? "" : "gearwright:worldspike-status-" + status,
            state.Fitted && forecastPending);
        ((ICoreServerAPI)Api).Network.SendBlockEntityPacket(player, Pos, poll ? ForecastPacket : SelectorPacket,
            Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(snapshot)));
    }

    private string Fire(IServerPlayer player)
    {
        var available = GetTargets(player, out var table, refresh: true);
        if (table == null) return "no-table";
        if (forecastPending && WorldspikeSurvey.IsOrdinary(SelectedStop)) return "predicting";
        string check = table.SurveyorCanDeliver(player);
        if (check != "applied") return check;
        var target = available.FirstOrDefault(value => value.Stop == SelectedStop);
        if (target == null) return "no-targets";
        if (table.Rifts != null)
        {
            var source = table.Rifts.Source(Pos);
            if (source == null) return "no-rift";
            source.Draw(Pos);
        }
        state.Report = new(table.SurveyorDestination, target, Guid.NewGuid().ToString("N"));
        state.Fitted = false;
        state.Work = 0;
        strikeStart = Now;
        operatorUid = player.PlayerUID;
        impact = false;
        Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
        ((ICoreServerAPI)Api).Network.BroadcastBlockEntityPacket(Pos, StrikePacket, Array.Empty<byte>());
        Sound("release", 5, .34f);
        return "";
    }

    private string Deliver(IServerPlayer player)
    {
        var report = state.Report;
        if (report == null) return "";
        var table = Api.ModLoader.GetModSystem<CartographyTableSystem>().SurveyorTable(Pos, player, report.Table);
        if (table == null) return "report-waiting";
        var target = report.Target;
        var marker = WorldspikePins.Create(target, report.Id);
        string status = table.TableMachineMarker(player, WorldspikePins.Producer, marker);
        if (status is not ("applied" or "unchanged" or "already-marked")) return status;
        state.Report = null;
        MarkDirty();
        return status == "already-marked" ? status : "applied";
    }

    private void TickServer(float seconds)
    {
        if (Striking)
        {
            var api = (ICoreServerAPI)Api;
            long age = Now - strikeStart;
            if (age < ImpactMs) lastTable?.Rifts?.Source(Pos)?.Draw(Pos);
            if (!impact && age >= ImpactMs)
            {
                impact = true;
                api.Network.BroadcastBlockEntityPacket(Pos, ImpactPacket, Array.Empty<byte>());
                Sound("impact", 20, .55f);
                if (operatorUid != null && api.World.PlayerByUid(operatorUid) is IServerPlayer player)
                {
                    string result = Deliver(player);
                    player.SendMessage(GlobalConstants.GeneralChatGroup,
                        Lang.Get("gearwright:worldspike-status-" + result), EnumChatType.Notification);
                }
            }
            if (age >= StrikeMs)
            {
                strikeStart = -1;
                operatorUid = null;
                MarkDirty(true);
            }
            return;
        }
        if (!IsWinding) return;
        double previous = state.Work;
        Wind(seconds);
        bool advanced = state.Work > previous;
        bool moving = advanced && IsWinding;
        bool transition = wasMoving != moving;
        if (transition || (advanced && (Now >= nextWindingPacket || !moving)))
        {
            SendWinding(moving);
            nextWindingPacket = Now + WorldspikeWindingPose.IntervalMs;
        }
        wasMoving = moving;
        if ((advanced && Now >= nextSync) || (!moving && (transition || advanced)))
        {
            nextSync = Now + 4000;
            MarkDirty();
        }
    }

    private void SendWinding(bool moving)
    {
        byte[] data = new byte[9];
        BitConverter.TryWriteBytes(data.AsSpan(0, 8), state.Work);
        data[8] = moving ? (byte)1 : (byte)0;
        ((ICoreServerAPI)Api).Network.BroadcastBlockEntityPacket(Pos, WindingPacket, data);
    }

    internal string DebugCharge(IServerPlayer player)
    {
        if (!BlockGroundSurveyor.CanAccessFrame(Api.World, Pos, player, EnumBlockAccessFlags.BuildOrBreak)) return "access";
        if (!state.Writable) return "read-only";
        if (Striking || state.Report != null) return "busy";
        state.Fitted = true;
        state.Work = WorldspikeState.WindSeconds * .995;
        wasMoving = false;
        nextWindingPacket = 0;
        MarkDirty();
        SendWinding(false);
        return "charged";
    }

    internal BEBehaviorMPBase? InputDrive()
    {
        var position = DrivePosition;
        var accessor = Api.World.BlockAccessor;
        if (accessor.GetChunkAtBlockPos(position) == null || accessor.GetBlock(position) is not BlockAxle axle ||
            !axle.IsOrientedTo(DriveFace.Opposite)) return null;
        var drive = accessor.GetBlockEntity(position)?.GetBehavior<BEBehaviorMPBase>();
        return drive is BEBehaviorMPAxle or BEBehaviorMPLateralCrank ? drive : null;
    }

    internal void Wind(float seconds)
    {
        var position = DrivePosition;
        var accessor = Api.World.BlockAccessor;
        if (Now >= nextFrameCheck)
        {
            nextFrameCheck = Now + 1000;
            frameLoaded = BlockGroundSurveyor.Cells().All(cell => {
                var partPos = Pos.AddCopy(cell);
                return accessor.GetChunkAtBlockPos(partPos) != null &&
                    (partPos.Equals(Pos) || accessor.GetBlock(partPos) is BlockMultiblock part && part.GetControlBlockPos(partPos).Equals(Pos));
            });
        }
        var drive = frameLoaded ? InputDrive() : null;
        float ratio = Math.Abs(drive?.GearedRatio ?? 0);
        if (drive == null ||
            drive.Network is not { Valid: true, fullyLoaded: true } network ||
            !network.nodes.TryGetValue(position, out var node) || !ReferenceEquals(node, drive) ||
            !float.IsFinite(ratio) || ratio < .0001f || !IsWinding)
        {
            hoistDrive.Read(null, DriveFace.Opposite);
            windingLoad.LeaveNetwork();
            return;
        }
        windingLoad.GearedRatio = ratio;
        if (!windingLoad.Attach(network)) return;
        hoistDrive.Read(drive, DriveFace.Opposite);
        bool toothPassed = hoistDrive.PassedWormTooth;
        double previous = state.Work;
        state.Work = WorldspikeState.AddWork(previous, seconds, Math.Abs(network.Speed) * ratio,
            Math.Abs(network.NetworkTorque) / ratio);
        if (!IsWinding)
        {
            windingLoad.LeaveNetwork();
            hoistDrive.Read(null, DriveFace.Opposite);
        }
        if (state.Work == previous) return;
        if (toothPassed)
            Sound("hoist", 2, .34f);
    }

    public override void OnReceivedServerPacket(int packetid, byte[] data)
    {
        if (Api is not ICoreClientAPI client) return;
        if (packetid is not (SelectorPacket or StrikePacket or ImpactPacket or WindingPacket or ForecastPacket))
        {
            base.OnReceivedServerPacket(packetid, data);
            return;
        }
        client.Event.EnqueueMainThreadTask(() =>
        {
            if (!active) return;
            if (packetid == WindingPacket)
            {
                if (data is { Length: 9 } && data[8] <= 1 && state.Fitted && state.Writable && !Striking)
                    windingPose.Receive(BitConverter.ToDouble(data, 0), data[8] != 0, state.Work, Now);
            }
            else if (packetid == StrikePacket)
            {
                windingPose.Reset();
                impact = false;
                strikeStart = Now;
                RefreshVisual();
            }
            else if (packetid == ImpactPacket) { impact = true; WorldspikeImpact.Show(client, Pos); }
            else if (data.Length <= 18000 && (packetid!=ForecastPacket || dialog?.IsOpened()==true))
                ReceiveSelector(client,data,packetid!=ForecastPacket);
        }, "gearwright-worldspike-packet");
    }

    private void ReceiveSelector(ICoreClientAPI client, byte[] data,bool acknowledged)
    {
        var snapshot = JsonConvert.DeserializeObject<WorldspikeSelectorState>(Encoding.UTF8.GetString(data));
        if (snapshot == null) return;
        clientState = snapshot with { Status = snapshot.Status == "" ? "" : Lang.Get(snapshot.Status) };
        if (dialog?.IsOpened() == true) dialog.Update(clientState,acknowledged);
        else
        {
            dialog?.Dispose();
            dialog = new(client, clientState,
                selection => client.Network.SendBlockEntityPacket(Pos, SelectPacket, Encoding.UTF8.GetBytes(selection)),
                () => client.Network.SendBlockEntityPacket(Pos, FirePacket,
                    Encoding.UTF8.GetBytes(clientState?.Selected ?? "")));
            dialog.TryOpen();
        }
    }

    private void TickClient(float seconds)
    {
        ClientDrive = InputDrive();
        if (Striking && Now - strikeStart >= StrikeMs) strikeStart = -1;
        RefreshVisual();
        if (dialog?.IsOpened() != true || clientState == null || Api is not ICoreClientAPI client) return;
        if (client.World.Player?.Entity?.Pos.SquareDistanceTo(Pos.X + .5, Pos.Y + 1.5, Pos.Z + .5) > 64)
        {
            dialog.TryClose();
            return;
        }
        if (clientState.Predicting && Now>=nextForecastPoll)
        {
            nextForecastPoll=Now+1000;
            client.Network.SendBlockEntityPacket(Pos,ForecastPacket,Array.Empty<byte>());
        }
        if (clientState.Phase == Phase && clientState.Charge == Charge) return;
        clientState = clientState with { Phase = Phase, Charge = Charge };
        dialog.Update(clientState, acknowledged: false);
    }

    private void RefreshVisual()
    {
        if (DrawTemporal == (renderer != null) || Api is not ICoreClientAPI client) return;
        if (DrawTemporal)
        {
            try
            {
                var rig = new WorldspikeRenderer(this, client);
                rig.SetVisible(false);
                renderer = rig;
                // Wait for the terrain mesh to retire the skeleton before showing the fitted rig.
                client.World.BlockAccessor.MarkBlockDirty(Pos, () => client.Event.EnqueueMainThreadTask(() =>
                {
                    if (active && DrawTemporal && ReferenceEquals(renderer, rig)) rig.SetVisible(true);
                }, "gearwright-worldspike-show"));
                return;
            }
            catch (Exception exception)
            {
                renderer?.Dispose();
                renderer = null;
                visualFailed = true;
                client.Logger.Error("[Gearwright] Worldspike visual could not load: {0}", exception);
            }
        }
        else
        {
            renderer?.Dispose();
            renderer = null;
        }
        client.World.BlockAccessor.MarkBlockDirty(Pos);
    }

    private void Sound(string cue, float range, float volume)
    {
        int variant = soundVariant++ & 3;
        Api.World.PlaySoundAt(new AssetLocation("gearwright:sounds/machines/worldspike-" + cue +
            (variant == 0 ? "" : "-" + (variant + 1)) + ".ogg"), Pos, .65, null,
            randomizePitch: false, range: range, volume: volume);
    }

    private void Shutdown()
    {
        active = false;
        registration?.Forget(this);
        registration = null;
        ClientDrive = null;
        windingLoad.LeaveNetwork();
        windingPose.Reset();
        renderer?.Dispose();
        renderer = null;
        dialog?.Dispose();
        dialog = null;
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder description)
    {
        base.GetBlockInfo(forPlayer, description);
        description.AppendLine(Lang.Get("gearwright:worldspike-selector-phase-" + Phase));
        if (IsWinding) description.AppendLine(Lang.Get("gearwright:worldspike-selector-charge", Charge * 100));
    }

    public override void OnBlockUnloaded() { Shutdown(); base.OnBlockUnloaded(); }
    public override void OnBlockRemoved() { Shutdown(); base.OnBlockRemoved(); }
}
