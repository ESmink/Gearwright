using System;
using System.IO;
using System.Linq;
using System.Threading;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Gearwright.Cartography;

internal sealed partial class MapPrototypeClient : IRenderer
{
    private readonly ICoreClientAPI api;
    private readonly IClientNetworkChannel channel;
    private readonly long tick;
    private readonly int renderThread = Environment.CurrentManagedThreadId;
    private MapPrototypeSnapshot? view;
    private MapPrototypeRequest? pending;
    private MapPrototypeRasterWorker? worker;
    private readonly MapMarkerHints? markerHints;
    private readonly MapTerrainCapture capture;
    private readonly MapSurfaceClientHub? hub;
    private LoadedTexture? texture, paperTexture;
    private MeshRef? mesh;
    private long serial, sentAt, lastSync = -5000, nextPublish, nextOpen, lastRaster = -5000;
    private long uploadSequence, sentSequence, uploadedRevision = -1, confirmedSequence, shownSequence;
    private long rasteredRevision = -1, rasteredCapture = -1;
    private int[]? lastUpload, incomingPixels, imagePixels;
    private MapPrototypePixels? incomingFrame, imageFrame;
    private MapPrototypeSnapshot? displayed, painted;
    private readonly int[] reprojected = new int[MapPrototypePixels.PixelCount];
    private bool touchPending, blankImage = true, nearDisplay;
    private double panX, panZ, zoom, focusU = .5, focusV = .5;
    private float yaw, pitch;
    private bool dragging;
    private int disposed;
    private bool IsDisposed => Volatile.Read(ref disposed) != 0;
    private string lastNotice = "";

    internal MapPrototypeClient(ICoreClientAPI api, IClientNetworkChannel channel)
    {
        this.api = api; this.channel = channel;
        hub = MapSurfaceClientHub.Get(api); capture = hub.Capture; hub.Add(this);
        api.Event.MouseDown += Down; api.Event.MouseUp += Up; api.Event.MouseMove += Move; api.Event.MouseWheelMove += Wheel;
        api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "gearwright-map-prototype");
        markerHints = new MapMarkerHints(api, MarkerHints);
        tick = api.Event.RegisterGameTickListener(Tick, 50);
        api.Event.LeaveWorld += Dispose;
    }

    public double RenderOrder => .6;
    public int RenderRange => MapPrototypeActivity.RenderRange;
    internal MapPrototypeSnapshot? CurrentView => view?.Copy();
    internal bool IsDragging => dragging;

    internal void Receive(MapPrototypeSnapshot packet)
    {
        if (!packet.Valid || IsDisposed) return;
        api.Event.EnqueueMainThreadTask(() => Accept(packet), "gearwright-map-prototype-snapshot");
    }

    internal void ReceivePixels(MapPrototypePixels packet)
    {
        if (!packet.Valid || IsDisposed) return;
        api.Event.EnqueueMainThreadTask(() => {
            if (IsDisposed || view == null || !packet.ForSource(view) || packet.Revision > view.Revision) return;
            if (packet.SourceUid == api.World.Player?.PlayerUID)
            {
                uploadSequence = Math.Max(uploadSequence, packet.Sequence);
                confirmedSequence = Math.Max(confirmedSequence, packet.Sequence);
            }
            // The distant source only needs its acknowledgement. No decode or display allocation there.
            if (!CanDisplay() || packet.Sequence <= shownSequence || !packet.Decode(out var pixels)) return;
            if (!packet.HasViewport)
            {
                packet = packet.Copy(); packet.CenterX = view.CenterX; packet.CenterZ = view.CenterZ; packet.Scale = view.Scale;
            }
            shownSequence = packet.Sequence; incomingPixels = pixels; incomingFrame = packet;
        }, "gearwright-map-prototype-image");
    }

    private void Accept(MapPrototypeSnapshot packet)
    {
        if (IsDisposed) return;
        if (view == null || packet.Session != view.Session || packet.Revision >= view.Revision)
        {
            bool geometryChanged = view == null || view.Active != packet.Active || view.X != packet.X ||
                view.Y != packet.Y || view.Z != packet.Z || view.Facing != packet.Facing || view.Geometry != packet.Geometry;
            bool sourceChanged = view == null || view.Session != packet.Session || view.SourceGeneration != packet.SourceGeneration;
            if (view?.Session != packet.Session)
            { dragging = false; panX = panZ = zoom = 0; pending = null; touchPending = false; ClearMarkers(); }
            if (sourceChanged)
            {
                DropDisplay(); lastUpload = null;
                uploadedRevision = -1; confirmedSequence = sentSequence = 0; nextPublish = 0;
                worker?.Dispose(); worker = null; rasteredRevision = rasteredCapture = -1; lastRaster = -5000; nextOpen = 0;
            }
            view = packet.Copy();
            if (geometryChanged) RebuildMesh();
        }
        if (pending != null && pending.Serial == packet.Ack)
        {
            if (packet.Status == "stale")
            {
                if (pending.Operation == 1) { panX += pending.DeltaX; panZ += pending.DeltaY; }
                else if (pending.Operation == 2) zoom += pending.DeltaX;
                else touchPending = true;
            }
            else if (packet.Status != "applied" && packet.Status != "unchanged") { panX = panZ = zoom = 0; touchPending = false; }
            pending = null;
        }
    }

    private bool Allowed() => api.World.Player?.Entity != null && api.World.Player.Entity.Pos.Dimension == 0 &&
        api.ModLoader.GetModSystem<WorldMapManager>()?.mapAllowedClient() == true;

    private bool CanDisplay() => view?.Awake == true && Allowed() &&
        MapPrototypeActivity.Near(view, api.World.Player.Entity.Pos, RenderRange) && TablePresent;
    private bool TablePresent => view?.Geometry != 1 ||
        api.World.BlockAccessor.GetBlockEntity(new BlockPos(view.X, view.Y, view.Z)) is BlockEntityCartographyTable;

    private void DropDisplay()
    {
        texture?.Dispose(); texture = null;
        imagePixels = incomingPixels = null; imageFrame = incomingFrame = null;
        displayed = painted = null; shownSequence = 0; blankImage = true;
        markerOverlay?.Clear(); markerDirty = true;
    }

    private void SuspendPublisher()
    {
        worker?.Dispose(); worker = null; lastUpload = null; uploadedRevision = -1;
        rasteredRevision = rasteredCapture = -1; lastRaster = -5000; nextOpen = nextPublish = 0;
    }

    private bool Aim(out double u, out double v)
    {
        if (!RawAim(out u, out v, out _)) return false;
        return hub == null || hub.Selected(this);
    }

    internal bool RawAim(out double u, out double v, out double distance)
    {
        u = v = 0; distance = double.MaxValue;
        // The native minimap reports PrefersUngrabbedMouse even in HUD mode.
        if (IsDisposed || view?.Active != true || !Allowed() || !api.Input.MouseGrabbed) return false;
        if (!TablePresent) return false;
        if (api.World.BlockAccessor.GetChunkAtBlockPos(new BlockPos(view.X, view.Y, view.Z)) == null) return false;
        var player = api.World.Player.Entity;
        var eye = player.Pos.XYZ.AddCopy(player.LocalEyePos);
        bool hit = MapPrototypeSystem.VisibleHit(api.World, view, eye, player.Pos.GetViewVector(), out u, out v,
            view.Geometry == 1 ? (position, _) => BlockCartographyTable.IsOwnedPart(api.World.BlockAccessor, position,
                new BlockPos(view.X, view.Y, view.Z)) : null);
        if (!hit) return false;
        var plane = MapPrototypeView.Plane(view);
        var point = plane.Origin.AddCopy(plane.U.X * u * MapPrototypeView.Width(view) + plane.V.X * v * MapPrototypeView.Height(view),
            plane.U.Y * u * MapPrototypeView.Width(view) + plane.V.Y * v * MapPrototypeView.Height(view),
            plane.U.Z * u * MapPrototypeView.Width(view) + plane.V.Z * v * MapPrototypeView.Height(view));
        distance = point.SquareDistanceTo(eye); return true;
    }

    private void Down(MouseEvent e)
    {
        if (e.Handled || (e.Button != EnumMouseButton.Left && e.Button != EnumMouseButton.Right) || !Aim(out focusU, out focusV)) return;
        RefreshSurfaceMarkers();
        var marker = MapMarkerOverlay.Pick(displayed ?? view!, focusU, focusV, surfaceMarkers);
        if (e.Button == EnumMouseButton.Right)
        {
            if (marker != null) RequestMarkers(marker.Registered || marker.Info.TableId != "" ? 2 : 1,
                marker.Registered ? marker.Info.Id : marker.Info.TableId != "" ? marker.Info.TableId : marker.Info.Id);
            e.Handled = true; return;
        }
        pressedMarker = marker?.Registered == true ? marker.Info.Id : ""; dragDistance = 0;
        dragging = true; touchPending = true; yaw = api.Input.MouseYaw; pitch = api.Input.MousePitch; e.Handled = true;
    }

    private void Up(MouseEvent e)
    {
        if (e.Button == EnumMouseButton.Left && dragging)
        {
            dragging = false; e.Handled = true;
            if (dragDistance <= 4 && pressedMarker != "" && Aim(out double u, out double v) &&
                MapMarkerOverlay.Pick(displayed ?? view!, u, v, surfaceMarkers)?.Info.Id == pressedMarker)
                RequestMarkers(3, pressedMarker);
            pressedMarker = "";
        }
    }

    private void Move(MouseEvent e)
    {
        if (!dragging) return;
        api.Input.MouseYaw = yaw; api.Input.MousePitch = pitch;
        if (!Aim(out _, out _)) { dragging = false; return; }
        dragDistance += Math.Abs(e.DeltaX) + Math.Abs(e.DeltaY);
        if (dragDistance > 4)
        {
            panX = Math.Clamp(panX - e.DeltaX / 350.0, -2, 2);
            panZ = Math.Clamp(panZ - e.DeltaY / 350.0, -2, 2);
        }
        e.Handled = true;
    }

    private void Wheel(MouseWheelEventArgs e)
    {
        if (e.IsHandled || !Aim(out focusU, out focusV)) return;
        pressedMarker = "";
        double amount = e.deltaPrecise != 0 ? e.deltaPrecise : e.delta;
        zoom = Math.Clamp(zoom + amount, -8, 8); e.SetHandled(true);
    }

    private void Tick(float deltaTime)
    {
        if (IsDisposed || api.World.Player?.Entity == null) return;
        long now = api.World.ElapsedMilliseconds;
        bool nearby = CanDisplay();
        if (nearby && !nearDisplay) lastSync = -5000;
        nearDisplay = nearby;
        if (!nearby) DropDisplay();
        TickMarkers(now);
        if (view?.Active != true || !view.Awake || view.SourceUid != api.World.Player.PlayerUID || !Allowed()) SuspendPublisher();
        if (!channel.Connected) return;
        if (pending != null && now - sentAt > 1500) { pending = null; panX = panZ = zoom = 0; lastSync = -5000; }
        if ((view == null || now - lastSync > 10000) && now - lastSync > 1000 && pending == null &&
            now - sentAt >= 110 && panX == 0 && panZ == 0 && zoom == 0 && !touchPending)
        {
            channel.SendPacket(new MapPrototypeRequest()); lastSync = now; sentAt = now; return;
        }
        Publish(now);
        if (!Aim(out _, out _)) { dragging = false; touchPending = false; panX = panZ = zoom = 0; return; }
        if (pending != null || view?.Active != true || now - sentAt < 110) return;
        if (panX != 0 || panZ != 0 || zoom != 0 || touchPending)
        {
            var request = new MapPrototypeRequest { Session = view.Session, Revision = view.Revision, Serial = ++serial, U = focusU, V = focusV };
            if (zoom != 0) { request.Operation = 2; request.DeltaX = Math.Clamp(zoom, -2, 2); zoom -= request.DeltaX; }
            else if (panX != 0 || panZ != 0) { request.Operation = 1; request.DeltaX = Math.Clamp(panX, -.5, .5); request.DeltaY = Math.Clamp(panZ, -.5, .5);
                panX -= request.DeltaX; panZ -= request.DeltaY; }
            else request.Operation = 3;
            touchPending = false;
            pending = request; sentAt = now; channel.SendPacket(request);
        }
    }

    private void RebuildMesh()
    {
        mesh?.Dispose(); mesh = null;
        if (view?.Active != true) return;
        var plane = MapPrototypeView.Plane(view);
        double width = MapPrototypeView.Width(view), height = MapPrototypeView.Height(view);
        var data = new MeshData(4, 6, withNormals: false, withUv: true, withRgba: true, withFlags: true);
        int flags = VertexFlags.PackNormal(plane.Normal.X, plane.Normal.Y, plane.Normal.Z);
        foreach (var (u, v) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
            data.AddVertexWithFlags((float)(plane.Origin.X - view.X + width * u * plane.U.X + height * v * plane.V.X),
                (float)(plane.Origin.Y - view.Y + width * u * plane.U.Y + height * v * plane.V.Y),
                (float)(plane.Origin.Z - view.Z + width * u * plane.U.Z + height * v * plane.V.Z), u, 1 - v, -1, flags);
        foreach (int index in new[] { 0, 1, 2, 0, 2, 3 }) data.AddIndex(index);
        mesh = api.Render.UploadMesh(data);
    }

    private void Notice(string code)
    {
        if (lastNotice == code) return;
        lastNotice = code;
        api.Logger.Warning("[Gearwright] Map prototype: {0}", code);
        api.ShowChatMessage(Lang.Get(code == "open-world-map-to-create-cache" ?
            "gearwright:map-prototype-cache-empty" : "gearwright:map-prototype-cache-error"));
    }

    private void Publish(long now)
    {
        if (view?.Active != true || !view.Awake || view.SourceUid != api.World.Player.PlayerUID || !Allowed()) return;
        if (worker == null && now >= nextOpen)
        {
            nextOpen = now + 2000;
            var layer = api.ModLoader.GetModSystem<WorldMapManager>()?.MapLayers.OfType<ChunkMapLayer>().FirstOrDefault();
            if (layer == null) { Notice("map-layer-unavailable"); return; }
            string path = layer.getMapDbFilePath();
            if (!File.Exists(path)) { Notice("open-world-map-to-create-cache"); return; }
            worker = new MapPrototypeRasterWorker(path, (x, z) => capture.TryGet(x, z, out var live) ? live : null);
        }
        if (worker == null) return;
        if (now >= nextPublish && worker.TryTake(out var result))
        {
            if (result!.Frame is { } frame && result.Pixels is { } pixels && frame.ForSource(view) && frame.Revision <= view.Revision)
            {
                if (uploadedRevision != frame.Revision || confirmedSequence < sentSequence ||
                    lastUpload == null || !pixels.AsSpan().SequenceEqual(lastUpload))
                {
                    channel.SendPacket(frame); nextPublish = now + MapPrototypeImageRelay.Interval;
                    sentSequence = frame.Sequence; lastUpload = pixels; uploadedRevision = frame.Revision;
                }
            }
            if (result.Status != "ready" && result.Status != "canceled") Notice(result.Status);
        }
        long version = capture.Version;
        if (uploadSequence == long.MaxValue || now - lastRaster < MapPrototypeImageRelay.Interval) return;
        if (view.Revision == rasteredRevision && version == rasteredCapture && now - lastRaster < 5000 &&
            (sentSequence <= confirmedSequence || now - lastRaster < 1000)) return;
        if (worker.TryStart(view, uploadSequence + 1, now))
        {
            uploadSequence++; lastRaster = now; rasteredRevision = view.Revision; rasteredCapture = version;
        }
    }

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
    {
        if (IsDisposed || view?.Active != true || mesh == null || !Allowed() || !TablePresent) return;
        var player = api.World.Player.Entity;
        if (!MapPrototypeActivity.Near(view, player.Pos, RenderRange) ||
            api.World.BlockAccessor.GetChunkAtBlockPos(new BlockPos(view.X, view.Y, view.Z)) == null) return;
        if (!view.Awake) DropDisplay();
        bool dirty = texture?.TextureId is not > 0 || blankImage;
        if (incomingPixels != null)
        {
            imagePixels = incomingPixels; imageFrame = incomingFrame;
            incomingPixels = null; incomingFrame = null; dirty = true;
        }
        var target = MapPrototypeView.Preview(view, pending, panX, panZ, zoom, focusU, focusV);
        if (displayed != null && !dragging && pending == null && panX == 0 && panZ == 0 && zoom == 0)
        {
            double weight = Math.Clamp(deltaTime * 25, 0, 1);
            target.CenterX = Ease(displayed.CenterX, target.CenterX, weight);
            target.CenterZ = Ease(displayed.CenterZ, target.CenterZ, weight);
            target.Scale = Ease(displayed.Scale, target.Scale, weight);
        }
        displayed = target;
        bool annotate = view.Awake && surfaceMarkers.Length > 0;
        if ((imagePixels != null && imageFrame != null || annotate) && (dirty || markerDirty || painted == null ||
            target.CenterX != painted.CenterX || target.CenterZ != painted.CenterZ || target.Scale != painted.Scale))
        {
            texture ??= new LoadedTexture(api) { Width = ExploredMapCache.Width, Height = ExploredMapCache.Height };
            if (imagePixels != null && imageFrame != null) imageFrame.Reproject(target, imagePixels, reprojected);
            else Array.Fill(reprojected, ExploredMapCache.Blank);
            if (annotate) (markerOverlay ??= new MapMarkerOverlay(api)).Draw(target, reprojected, surfaceMarkers);
            api.Render.LoadOrUpdateTextureFromRgba(reprojected, false, 0, ref texture); painted = target.Copy();
        }
        if (imagePixels == null && !annotate) { texture?.Dispose(); texture = null; }
        markerDirty = false;
        int textureId = texture?.TextureId ?? 0;
        if (textureId <= 0)
        {
            paperTexture ??= new LoadedTexture(api) { Width = 1, Height = 1 };
            if (paperTexture.TextureId <= 0)
                api.Render.LoadOrUpdateTextureFromRgba(new[] { ExploredMapCache.Blank }, false, 0, ref paperTexture);
            textureId = paperTexture.TextureId;
        }
        blankImage = false;
        if (textureId <= 0) return;
        var camera = player.CameraPos;
        var shader = api.Render.PreparedStandardShader(view.X, view.Y, view.Z, new Vec4f(1, 1, 1, 1));
        try
        {
            shader.Tex2D = textureId; shader.AlphaTest = 0;
            shader.ViewMatrix = api.Render.CameraMatrixOriginf; shader.ProjectionMatrix = api.Render.CurrentProjectionMatrix;
            shader.ModelMatrix = new Matrixf().Identity().Translate(view.X - camera.X, view.Y - camera.Y, view.Z - camera.Z).Values;
            api.Render.RenderMesh(mesh);
        }
        finally { shader.Stop(); }
    }

    private static double Ease(double from, double to, double weight) => Math.Abs(from - to) < .001 ? to : from + (to - from) * weight;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        dragging = false;
        if (Environment.CurrentManagedThreadId == renderThread) Release();
        else api.Event.EnqueueMainThreadTask(Release, "gearwright-map-prototype-dispose");
    }

    private void Release()
    {
        api.Event.LeaveWorld -= Dispose;
        api.Event.MouseDown -= Down; api.Event.MouseUp -= Up; api.Event.MouseMove -= Move; api.Event.MouseWheelMove -= Wheel;
        api.Event.UnregisterGameTickListener(tick); api.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
        ClearMarkers(); markerOverlay?.Clear();
        markerHints?.Dispose();
        mesh?.Dispose(); texture?.Dispose(); paperTexture?.Dispose(); worker?.Dispose(); hub?.Remove(this);
    }
}
