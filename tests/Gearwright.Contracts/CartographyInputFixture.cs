using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gearwright.Cartography;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographyInputFixture
{
    private sealed class Rig
    {
        internal readonly EntityPlayer Player = new();
        internal readonly MapPrototypeClient Client;
        internal readonly ICoreClientAPI Api;
        internal bool Grabbed = true;
        internal float Yaw = .25f, Pitch = -.2f;
        internal readonly List<GuiDialog> Dialogs = new();
        internal readonly WaypointMapLayer Markers = (WaypointMapLayer)RuntimeHelpers.GetUninitializedObject(typeof(WaypointMapLayer));
        internal readonly List<MapMarkerRequest> Requests = new();
        internal readonly List<(string Code, string Text)> Messages = new();
        internal MeshData? Uploaded;
        internal int LabelUploads, LabelDeletes, LabelDraws, HintUnregisters, LabelInk;
        internal int LeftMargin, RightMargin, LabelWidth, LabelHeight, LastLabelInk;
        internal int FrameWidth = 1280;
        internal long Now = 1000;

        internal Rig()
        {
            // Facing south, the center is (10.5, 11.33, 10.5). Look north at it.
            Player.LocalEyePos = new Vec3d(0, 0, 0);
            Player.Pos.SetPos(10.5, 11.33, 13);
            Player.Pos.Yaw = 0; Player.Pos.Pitch = 0;
            var player = Stub.Create<IClientPlayer>((m, _) => m.Name switch { "get_Entity" => Player, "get_PlayerUID" => "operator", _ => null });
            var chunk = Stub.Create<IWorldChunk>((_, _) => null);
            var blocks = Stub.Create<IBlockAccessor>((m, _) => m.Name == "GetChunkAtBlockPos" ? chunk : null);
            var world = Stub.Create<IClientWorldAccessor>((m, _) => m.Name switch {
                "get_Player" => player, "get_BlockAccessor" => blocks, "get_Config" => new TreeAttribute(), "get_ElapsedMilliseconds" => Now, _ => null });
            var input = Stub.Create<IInputAPI>((m, a) => {
                switch (m.Name)
                {
                    case "get_MouseGrabbed": return Grabbed;
                    case "get_MouseYaw": return Yaw;
                    case "get_MousePitch": return Pitch;
                    case "set_MouseYaw": Yaw = (float)a![0]!; break;
                    case "set_MousePitch": Pitch = (float)a![0]!; break;
                }
                return null;
            });
            TextTextureUtil? textTexture = null;
            var gui = Stub.Create<IGuiAPI>((m, a) => {
                if (m.Name == "LoadOrUpdateCairoTexture")
                {
                    var image = (Cairo.ImageSurface)a![0]!; var texture = (LoadedTexture)a[2]!;
                    texture.TextureId = ++LabelUploads; texture.Width = image.Width; texture.Height = image.Height;
                    image.Flush(); byte[] labelPixels = image.Data;
                    int left = image.Width, right = -1; LabelWidth = image.Width; LabelHeight = image.Height; LastLabelInk = 0;
                    for (int pixel = 0; pixel < labelPixels.Length; pixel += 4)
                        if (labelPixels[pixel] > 128 || labelPixels[pixel + 1] > 128 || labelPixels[pixel + 2] > 128)
                        { LabelInk++; LastLabelInk++; int x = pixel / 4 % image.Width; left = Math.Min(left, x); right = Math.Max(right, x); }
                    LeftMargin = left; RightMargin = image.Width - 1 - right;
                }
                if (m.Name == "DeleteTexture") LabelDeletes++;
                return m.Name switch { "get_OpenedGuis" => Dialogs, "get_TextTexture" => textTexture, _ => null };
            });
            var manager = (WorldMapManager)RuntimeHelpers.GetUninitializedObject(typeof(WorldMapManager));
            Markers.ownWaypoints = new List<Waypoint>();
            Set(manager, "MapLayers", new List<MapLayer> { Markers });
            var mods = Stub.Create<IModLoader>((m, _) => m.Name == "GetModSystem" ? manager : null);
            var events = Stub.Create<IClientEventAPI>((m, a) => {
                if (m.Name == "EnqueueMainThreadTask") ((Action)a![0]!)();
                if (m.Name == "UnregisterRenderer" && a![0] is MapMarkerHints) HintUnregisters++;
                return null;
            });
            var render = Stub.Create<IRenderAPI>((m, a) => {
                if (m.Name == "UploadMesh") Uploaded = (MeshData)a![0]!;
                if (m.Name == "Render2DTexturePremultipliedAlpha") LabelDraws++;
                return m.Name switch { "get_FrameWidth" => FrameWidth, "get_FrameHeight" => 720, _ => null };
            });
            var api = Stub.Create<ICoreClientAPI>((m, a) => {
                if (m.Name == "TriggerIngameError") Messages.Add(((string)a![1]!, (string)a[2]!));
                return m.Name switch { "get_World" => world, "get_Input" => input, "get_Gui" => gui, "get_ModLoader" => mods,
                    "get_Event" => events, "get_Render" => render, _ => null };
            });
            Api = api; textTexture = new TextTextureUtil(api);
            Set(manager, "capi", api);
            // The native minimap remains a HUD but reports a preference for an ungrabbed cursor.
            var minimap = (GuiDialogWorldMap)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogWorldMap));
            Set(minimap, "dialogType", EnumDialogType.HUD);
            Dialogs.Add(minimap);
            Dialogs.Add(new OrdinaryHud(api));
            Client = (MapPrototypeClient)RuntimeHelpers.GetUninitializedObject(typeof(MapPrototypeClient));
            Set(Client, "api", api);
            Set(Client, "channel", Stub.Create<IClientNetworkChannel>((m, a) => {
                if (m.Name == "SendPacket" && a![0] is MapMarkerRequest request) Requests.Add(request);
                return m.Name == "get_Connected" ? true : null;
            }));
            Set(Client, "markerSentAt", -1000L);
            Set(Client, "view", new MapPrototypeSnapshot { Active = true, Awake = true, X = 10, Y = 10, Z = 10, Facing = 2,
                Session = Guid.NewGuid().ToString("N"), SourceUid = "operator", SourceGeneration = 1, CenterX = 1000, CenterZ = 1000 });
        }

        internal void Invoke(string method, params object[] arguments) => typeof(MapPrototypeClient)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Client, arguments);
        internal T Field<T>(string name) => (T)typeof(MapPrototypeClient)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Client)!;
    }

    private sealed class OrdinaryHud : HudElement
    {
        internal OrdinaryHud(ICoreClientAPI api) : base(api) { }
    }

    internal static void Run(Action<bool, string> check)
    {
        var rig = new Rig();
        check(!rig.Dialogs[1].PrefersUngrabbedMouse, "The installed SDK's ordinary HUD does not prefer an ungrabbed mouse");
        check(rig.Dialogs[0].DialogType == EnumDialogType.HUD && rig.Dialogs[0].PrefersUngrabbedMouse,
            "The native minimap is a HUD that still prefers an ungrabbed mouse");
        var down = new MouseEvent(0, 0, EnumMouseButton.Left, 0);
        rig.Invoke("Down", down);
        check(down.Handled && rig.Field<bool>("dragging") && rig.Field<bool>("touchPending"),
            "An aimed left click with the native minimap consumes the event and queues a terrain-source touch");
        rig.Yaw = 1; rig.Pitch = 1;
        var move = new MouseEvent(0, 0, 35, -35);
        rig.Invoke("Move", move);
        check(move.Handled && Math.Abs(rig.Field<double>("panX") + .1) < 1e-9 &&
            Math.Abs(rig.Field<double>("panZ") - .1) < 1e-9 && rig.Yaw == .25f && rig.Pitch == -.2f,
            "Actual drag callbacks move the unmirrored map with the hand, retain vertical panning and preserve captured camera angles");
        var wheel = new MouseWheelEventArgs { deltaPrecise = 1 };
        rig.Invoke("Wheel", wheel);
        check(wheel.IsHandled && rig.Field<double>("zoom") == 1,
            "Actual wheel callbacks consume zoom while the native minimap remains open");
        var up = new MouseEvent(0, 0, EnumMouseButton.Left, 0);
        rig.Invoke("Up", up);
        check(up.Handled && !rig.Field<bool>("dragging"), "Releasing an active map drag consumes the release and ends capture");

        foreach (string condition in new[] { "ungrabbed", "away", "distant" })
        {
            var rejected = new Rig();
            if (condition == "ungrabbed") rejected.Grabbed = false;
            if (condition == "away") rejected.Player.Pos.Yaw = (float)Math.PI;
            if (condition == "distant") rejected.Player.Pos.SetPos(10.5, 11.33, 30);
            var click = new MouseEvent(0, 0, EnumMouseButton.Left, 0);
            var scroll = new MouseWheelEventArgs { delta = 1 };
            rejected.Invoke("Down", click); rejected.Invoke("Wheel", scroll);
            check(!click.Handled && !scroll.IsHandled && !rejected.Field<bool>("touchPending") && rejected.Field<double>("zoom") == 0,
                "Map input leaves ordinary events untouched when " + condition);
        }
        var remote = new Rig();
        var shared = remote.Field<MapPrototypeSnapshot>("view");
        var frame = MapPrototypePixels.Encode(shared, 7, new int[MapPrototypePixels.PixelCount]);
        remote.Player.Pos.SetPos(500, 11.33, 500);
        remote.Client.ReceivePixels(frame);
        check(remote.Field<int[]?>("incomingPixels") == null && remote.Field<long>("confirmedSequence") == 7 &&
            remote.Field<long>("shownSequence") == 0,
            "A distant source processes only its upload acknowledgement without decoding or retaining the display image");
        remote.Player.Pos.SetPos(10.5, 11.33, 13);
        remote.Client.ReceivePixels(frame);
        check(remote.Field<int[]?>("incomingPixels")?.Length == MapPrototypePixels.PixelCount,
            "Approaching again accepts the same retained image sequence without requiring a new terrain upload");
        remote.Invoke("DropDisplay");
        shared.Awake = false;
        remote.Client.ReceivePixels(frame);
        check(remote.Field<int[]?>("incomingPixels") == null,
            "A sleeping map retains no decoded image even when its player is inside render range");
        Markers(check);
        Orientation(check);
        Feedback(check);
    }

    private static void Orientation(Action<bool, string> check)
    {
        var rig = new Rig(); var view = rig.Field<MapPrototypeSnapshot>("view");
        for (int facing = 0; facing < 4; facing++)
        {
            view.Facing = facing; rig.Invoke("RebuildMesh");
            var mesh = rig.Uploaded!; var plane = MapPrototypeView.Plane(view);
            var a = new Vec3d(mesh.xyz[3] - mesh.xyz[0], mesh.xyz[4] - mesh.xyz[1], mesh.xyz[5] - mesh.xyz[2]);
            double right = a.X * plane.Normal.Z - a.Z * plane.Normal.X;
            int ia = mesh.Indices[0] * 3, ib = mesh.Indices[1] * 3, ic = mesh.Indices[2] * 3;
            var b = new Vec3d(mesh.xyz[ib] - mesh.xyz[ia], mesh.xyz[ib + 1] - mesh.xyz[ia + 1], mesh.xyz[ib + 2] - mesh.xyz[ia + 2]);
            var c = new Vec3d(mesh.xyz[ic] - mesh.xyz[ia], mesh.xyz[ic + 1] - mesh.xyz[ia + 1], mesh.xyz[ic + 2] - mesh.xyz[ia + 2]);
            double winding = (b.Y * c.Z - b.Z * c.Y) * plane.Normal.X +
                (b.Z * c.X - b.X * c.Z) * plane.Normal.Y + (b.X * c.Y - b.Y * c.X) * plane.Normal.Z;
            check(right > 0 && winding > 0 && mesh.Uv[0] == 0 && mesh.Uv[2] == 1 && mesh.Uv[1] == 1 && mesh.Uv[5] == 0,
                $"Facing {facing} uploads an unmirrored surface with front-facing triangles and the accepted vertical texture orientation");
            var mark = new MapMarkerInfo { X = view.CenterX + 16, Z = view.CenterZ };
            var p = MapMarkerOverlay.Position(view, mark);
            var target = new Vec3d(plane.Origin.X + 2 * p.U * plane.U.X + p.V * plane.V.X,
                plane.Origin.Y + p.V * plane.V.Y, plane.Origin.Z + 2 * p.U * plane.U.Z + p.V * plane.V.Z);
            check(p.U > .5 && MapPrototypeView.Hit(view, target.AddCopy(plane.Normal),
                new Vec3d(-plane.Normal.X, -plane.Normal.Y, -plane.Normal.Z), out double u, out _, out _) &&
                Math.Abs(u - p.U) < 1e-8, $"Facing {facing} draws and picks positive-X markers on the same right-hand side");
        }
    }

    private static void Markers(Action<bool, string> check)
    {
        var rig = new Rig();
        var original = new Waypoint { Guid = Guid.NewGuid().ToString(), OwningPlayerUid = "operator", Title = "Copper",
            Icon = "pickaxe", Color = unchecked((int)0xffcc5533), Position = new Vec3d(1000, 100, 1000) };
        rig.Markers.ownWaypoints.Add(original);
        rig.Invoke("RefreshSurfaceMarkers");
        check(rig.Field<MapSurfaceMarker[]>("surfaceMarkers") is [{ Registered: false }] && rig.Requests.Count == 0,
            "Native personal markers appear as private hollow previews without opening a menu or requesting other players' markers");
        Set(rig.Client, "markerDirty", false); rig.Invoke("RefreshSurfaceMarkers");
        check(!rig.Field<bool>("markerDirty"), "An unchanged native marker scan does not rebuild or reupload the map texture");
        var right = new MouseEvent(0, 0, EnumMouseButton.Right, 0); rig.Invoke("Down", right);
        check(right.Handled && rig.Requests is [{ Operation: 1 }] && rig.Requests[0].Id == original.Guid && rig.Grabbed,
            "Right-clicking a hollow marker requests registration by native ID while retaining captured mouse input");
        var table = MapMarkerInfo.From(original); table.Id = Guid.NewGuid().ToString("N");
        var own = MapMarkerInfo.From(original); own.TableId = table.Id;
        var view = rig.Field<MapPrototypeSnapshot>("view");
        rig.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Revision = 1, CanWrite = true, Personal = true,
            Ack = rig.Requests[0].Serial, Status = "applied", Table = new[] { table }, Own = new[] { own } });
        check(rig.Field<MapSurfaceMarker[]>("surfaceMarkers") is [{ Registered: true }],
            "A registration acknowledgement replaces the private hollow marker with one filled shared icon at the same position");
        rig.Now += 250; rig.Invoke("Down", new MouseEvent(0, 0, EnumMouseButton.Right, 0));
        check(rig.Requests.Count == 2 && rig.Requests[1].Operation == 2 && rig.Requests[1].Id == table.Id,
            "Right-clicking the filled marker a second time requests release from the table by its shared ID");
        rig.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Revision = 2, CanWrite = true, Personal = true,
            Ack = rig.Requests[1].Serial, Status = "applied", Own = new[] { MapMarkerInfo.From(original) } });
        check(rig.Field<MapSurfaceMarker[]>("surfaceMarkers") is [{ Registered: false }] && rig.Markers.ownWaypoints.Count == 1,
            "Releasing a shared marker restores its private hollow preview and leaves the personal original intact");
        rig.Markers.ownWaypoints.Clear(); rig.Invoke("RefreshSurfaceMarkers");
        check(rig.Field<MapSurfaceMarker[]>("surfaceMarkers").Length == 0,
            "Deleting a native personal marker removes its private preview without retaining a stale personal snapshot");

        var copy = new Rig(); view = copy.Field<MapPrototypeSnapshot>("view");
        copy.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Revision = 1, CanWrite = true, Table = new[] { table } });
        copy.Invoke("Down", new MouseEvent(0, 0, EnumMouseButton.Left, 0));
        check(copy.Requests.Count == 0, "Pressing a shared marker defers copying until release so it can still start a drag");
        copy.Invoke("Up", new MouseEvent(0, 0, EnumMouseButton.Left, 0));
        check(copy.Requests is [{ Operation: 3 }] && copy.Requests[0].Id == table.Id,
            "Left-clicking a filled marker requests a personal copy directly from the surface");
        var drag = new Rig(); view = drag.Field<MapPrototypeSnapshot>("view");
        drag.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Revision = 1, CanWrite = true, Table = new[] { table } });
        drag.Invoke("Down", new MouseEvent(0, 0, EnumMouseButton.Left, 0));
        drag.Invoke("Move", new MouseEvent(0, 0, 35, 0));
        drag.Invoke("Up", new MouseEvent(0, 0, EnumMouseButton.Left, 0));
        check(drag.Requests.Count == 0 && drag.Field<double>("panX") < 0,
            "Dragging from a filled marker pans the map without accidentally copying that marker");
        var refreshing = new Rig(); view = refreshing.Field<MapPrototypeSnapshot>("view");
        refreshing.Markers.ownWaypoints.Add(original); refreshing.Invoke("RequestMarkers", 0, "");
        refreshing.Invoke("Down", new MouseEvent(0, 0, EnumMouseButton.Right, 0));
        refreshing.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Personal = true,
            Ack = refreshing.Requests[0].Serial, Status = "snapshot", CanWrite = true });
        refreshing.Now += 250; refreshing.Invoke("TickMarkers", refreshing.Now);
        check(refreshing.Requests.Count == 2 && refreshing.Requests[1].Operation == 1 && refreshing.Requests[1].Id == original.Guid,
            "A direct marker click survives an outstanding background refresh and respects the server request interval");
    }

    private static void Feedback(Action<bool, string> check)
    {
        const string locale = "gearwright-contract-map-feedback";
        string current = Lang.CurrentLocale, fallback = Lang.DefaultLocale;
        float guiScale = RuntimeEnv.GUIScale;
        bool existed = Lang.AvailableLanguages.TryGetValue(locale, out var previous);
        Lang.AvailableLanguages[locale] = Stub.Create<ITranslationService>((m, a) => m.Name switch {
            "HasTranslation" => true, "get_LineBreakBehavior" => EnumLinebreakBehavior.AfterWord,
            "Get" => (string)a![0]! == "gearwright:cartography-copied" ? "Copied \"" + ((object[])a[1]!)[0] + "\" to your map." : (string)a[0]!,
            _ => null });
        var localeProperty = typeof(Lang).GetProperty(nameof(Lang.CurrentLocale))!;
        try
        {
            RuntimeEnv.GUIScale = 1;
            localeProperty.SetValue(null, locale); Lang.DefaultLocale = locale; FeedbackLocalized(check);
        }
        finally
        {
            RuntimeEnv.GUIScale = guiScale;
            localeProperty.SetValue(null, current); Lang.DefaultLocale = fallback;
            if (existed) Lang.AvailableLanguages[locale] = previous!; else Lang.AvailableLanguages.Remove(locale);
        }
    }
    private static void FeedbackLocalized(Action<bool, string> check)
    {
        var rig = new Rig();
        var original = new Waypoint { Guid = Guid.NewGuid().ToString(), OwningPlayerUid = "operator", Title = "Private copper",
            Icon = "pickaxe", Color = unchecked((int)0xffcc5533), Position = new Vec3d(1000, 100, 1000) };
        rig.Markers.ownWaypoints.Add(original); rig.Invoke("RefreshSurfaceMarkers");
        check(rig.Client.MarkerHints() == "Private copper", "Aiming at a hollow native marker exposes its name without clicking or opening a menu");
        rig.Grabbed = false;
        check(rig.Client.MarkerHints() == "", "Marker hover names disappear while a normal menu owns the mouse");
        rig.Grabbed = true; var view = rig.Field<MapPrototypeSnapshot>("view");
        var shifted = view.Copy(); shifted.CenterX += shifted.Scale; Set(rig.Client, "displayed", shifted);
        check(rig.Client.MarkerHints() == "", "Hover uses the displayed moving viewport rather than a stale authoritative marker position");
        Set(rig.Client, "displayed", null!);
        var table = MapMarkerInfo.From(original); table.Id = Guid.NewGuid().ToString("N"); table.Title = "Shared copper";
        rig.Client.ReceiveMarkers(new MapMarkerSnapshot { Session = view.Session, Revision = 1, Table = new[] { table } });
        check(rig.Client.MarkerHints() == "Shared copper", "A filled shared marker's name wins an overlap with its hollow personal preview");
        rig.Player.Pos.Yaw = (float)Math.PI;
        check(rig.Client.MarkerHints() == "", "Looking away immediately hides the marker name");
        rig.Player.Pos.Yaw = 0;
        rig.Invoke("RequestMarkers", 3, table.Id);
        check(rig.Messages.Count == 0, "Submitting a copy request does not announce success before the server confirms it");
        var failed = new MapMarkerSnapshot { Session = view.Session, Revision = 1, Personal = true,
            Ack = rig.Requests[0].Serial, Status = "write-failed", Table = new[] { table } };
        rig.Client.ReceiveMarkers(failed);
        check(rig.Messages is [{ Code: "cartography-write-failed" }], "A rejected native copy displays only the normal error message");
        rig.Now += 250; rig.Invoke("RequestMarkers", 3, table.Id);
        table.Title = "Copper <font color='red'> & vein";
        var applied = new MapMarkerSnapshot { Session = view.Session, Revision = 1, Personal = true,
            Ack = rig.Requests[1].Serial, Status = "applied", Table = new[] { table } };
        rig.Client.ReceiveMarkers(applied);
        check(rig.Messages.Count == 2 && rig.Messages[1].Code == "cartography-copied",
            "A confirmed copy uses the same native HUD event as errors with its own copy-specific message");
        var components = VtmlUtil.Richtextify(rig.Api, rig.Messages[1].Text, CairoFont.WhiteSmallText().WithColor(GuiStyle.ErrorTextColor), null);
        var textComponents = components.OfType<RichTextComponent>().ToArray();
        check(textComponents.Length > 0 && textComponents.All(c => c.Font.Color.Take(3).All(channel => Math.Abs(channel - 1) < .001)) &&
            string.Concat(textComponents.Select(c => c.DisplayText)) == "Copied \"" + table.Title + "\" to your map.",
            "The native error-HUD parser renders copy feedback white and preserves marker names as literal text");
        rig.Now += 500; rig.Client.ReceiveMarkers(applied);
        check(rig.Messages.Count == 2, "A duplicate acknowledgement cannot repeat the native copy notification");
        view.Awake = false;
        check(rig.Client.MarkerHints() == "", "Sleeping hides the marker-name tooltip");

        string label = "Copper <sample> & vein";
        var hints = new MapMarkerHints(rig.Api, () => label);
        hints.OnRenderFrame(.016f, EnumRenderStage.Ortho); hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        check(rig.LabelUploads == 1 && rig.LabelDraws == 2 && rig.LabelInk > 0,
            "Native Cairo hover labels use one cached texture across frames and treat marker names as plain text");
        check(rig.LeftMargin >= 6 && rig.RightMargin >= 6 && Math.Abs(rig.LeftMargin - rig.RightMargin) <= 2,
            $"Short names retain balanced left/right tooltip padding ({rig.LeftMargin}/{rig.RightMargin} pixels)");
        label = "Vegetable"; hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        using (var reference = new Cairo.ImageSurface(Cairo.Format.Argb32, 512, 96))
        using (var context = new Cairo.Context(reference))
        {
            context.SetSourceRGBA(GuiStyle.DialogStrongBgColor); context.Paint();
            var font = CairoFont.WhiteSmallText(); font.SetupContext(context);
            var metrics = context.FontExtents; var measured = context.TextExtents(label);
            double advance = Math.Max(measured.XAdvance, measured.XBearing + measured.Width) + 1;
            context.MoveTo(6 + (Math.Ceiling(advance) - advance) / 2, 6 + metrics.Ascent); context.ShowText(label);
            reference.Flush(); byte[] pixels = reference.Data; int ink = 0;
            for (int pixel = 0; pixel < pixels.Length; pixel += 4)
                if (pixels[pixel] > 128 || pixels[pixel + 1] > 128 || pixels[pixel + 2] > 128) ink++;
            check(rig.LabelHeight == (int)Math.Ceiling(metrics.Height) + 12 && rig.LastLabelInk == ink && ink > 0,
                "Vegetable stays on one line and retains every glyph from an unclipped native-font reference");
        }
        label = "Copper vein along the eastern ridge beside the old quarry and river crossing";
        hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        check(rig.LeftMargin >= 6 && rig.RightMargin >= 6,
            "Wrapped marker names retain padding outside the content width on both sides");
        RuntimeEnv.GUIScale = 2; rig.FrameWidth = 480; hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        check(rig.LeftMargin >= 12 && rig.RightMargin >= 12 && rig.LabelWidth <= rig.FrameWidth,
            "A larger GUI scale and narrow window keep the complete padded tooltip on screen");
        label = ""; hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        check(rig.LabelDeletes == 4 && rig.LabelDraws == 5, "Looking away releases the tooltip texture without drawing a stale label");
        label = "New marker"; hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        hints.Dispose(); hints.Dispose(); hints.OnRenderFrame(.016f, EnumRenderStage.Ortho);
        check(rig.LabelDeletes == 5 && rig.HintUnregisters == 1 && rig.LabelUploads == 5,
            "Disposing marker hints unregisters the HUD pass and deletes its final texture exactly once");
    }
}
