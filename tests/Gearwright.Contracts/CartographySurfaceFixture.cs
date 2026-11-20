using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Gearwright.Cartography;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static Gearwright.Contracts.PumpRuntimeFixture;

namespace Gearwright.Contracts;

internal static class CartographySurfaceFixture
{
    internal static void Run(Action<bool, string> check)
    {
        var entity = new EntityPlayer { LocalEyePos = new Vec3d() };
        entity.Pos.SetPos(10.5, 11.33, 13); entity.Pos.Yaw = 0; entity.Pos.Pitch = 0;
        var player = Stub.Create<IClientPlayer>((m, _) => m.Name switch { "get_Entity" => entity, "get_PlayerUID" => "fixture", _ => null });
        var chunk = Stub.Create<IWorldChunk>((_, _) => null);
        var accessor = Stub.Create<IBlockAccessor>((m, _) => m.Name == "GetChunkAtBlockPos" ? chunk : null);
        long now = 100;
        var world = Stub.Create<IClientWorldAccessor>((m, _) => m.Name switch {
            "get_Player" => player, "get_BlockAccessor" => accessor, "get_ElapsedMilliseconds" => now,
            "get_Config" => new TreeAttribute(), _ => null });
        var manager = (WorldMapManager)RuntimeHelpers.GetUninitializedObject(typeof(WorldMapManager));
        var loader = Stub.Create<IModLoader>((m, _) => m.Name == "GetModSystem" ? manager : null);
        var events = Stub.Create<IClientEventAPI>((_, _) => null);
        MeshData? uploaded = null;
        var render = Stub.Create<IRenderAPI>((m, a) => { if (m.Name == "UploadMesh") uploaded = (MeshData)a![0]!; return null; });
        var input = Stub.Create<IInputAPI>((m, _) => m.Name == "get_MouseGrabbed" ? true : null);
        var api = Stub.Create<ICoreClientAPI>((m, _) => m.Name switch {
            "get_World" => world, "get_ModLoader" => loader, "get_Event" => events, "get_Render" => render, "get_Input" => input, _ => null });
        Set(manager, "capi", api);
        MapPrototypeClient Surface(int z)
        {
            var client = (MapPrototypeClient)RuntimeHelpers.GetUninitializedObject(typeof(MapPrototypeClient));
            Set(client, "api", api); Set(client, "view", new MapPrototypeSnapshot { Active = true, Awake = true,
                X = 10, Y = 10, Z = z, Facing = 2, Session = Guid.NewGuid().ToString("N") });
            return client;
        }
        var near = Surface(10); var far = Surface(9);
        var hub = MapSurfaceClientHub.Get(api);
        check(ReferenceEquals(hub, MapSurfaceClientHub.Get(api)), "Several map surfaces share exactly one native terrain observer in this world");
        hub.Add(far); hub.Add(near);
        check(!hub.Selected(far) && hub.Selected(near), "Surface input chooses the closest visible plane independently of registration order");
        Set(far, "dragging", true); now++;
        check(hub.Selected(far) && !hub.Selected(near), "A captured drag stays with its original surface until released");
        Set(far, "dragging", false); now++;
        check(hub.Selected(near), "Releasing capture restores nearest-surface selection");
        hub.Remove(far); hub.Remove(near);
        var nextHub = MapSurfaceClientHub.Get(api);
        check(!ReferenceEquals(hub, nextHub), "Retiring the final surface releases the observer and allows a clean next-world owner");
        nextHub.Dispose();

        for (int facing = 0; facing < 4; facing++)
        {
            var view = new MapPrototypeSnapshot { Active = true, Geometry = 1, Facing = facing, X = 10, Y = 10, Z = 10 };
            Set(near, "view", view);
            typeof(MapPrototypeClient).GetMethod("RebuildMesh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(near, null);
            var plane = MapPrototypeView.Plane(view);
            var point = plane.Origin.AddCopy(plane.U.X * CartographyTableGeometry.Width * .7 + plane.V.X * CartographyTableGeometry.Height * .4,
                plane.U.Y * CartographyTableGeometry.Width * .7 + plane.V.Y * CartographyTableGeometry.Height * .4,
                plane.U.Z * CartographyTableGeometry.Width * .7 + plane.V.Z * CartographyTableGeometry.Height * .4);
            check(MapPrototypeView.Hit(view, point.AddCopy(plane.Normal), new Vec3d(-plane.Normal.X, -plane.Normal.Y, -plane.Normal.Z),
                out double u, out double v, out _) && Math.Abs(u - .7) < 1e-8 && Math.Abs(v - .4) < 1e-8,
                $"Facing {facing} picks the actual drafting paper's physical width and height");
            var mesh = uploaded!;
            check(Math.Abs(mesh.xyz[6] + view.X - plane.Origin.X - plane.U.X * CartographyTableGeometry.Width - plane.V.X * CartographyTableGeometry.Height) < 1e-6 &&
                Math.Abs(mesh.xyz[7] + view.Y - plane.Origin.Y - plane.U.Y * CartographyTableGeometry.Width - plane.V.Y * CartographyTableGeometry.Height) < 1e-6 &&
                Math.Abs(mesh.xyz[8] + view.Z - plane.Origin.Z - plane.U.Z * CartographyTableGeometry.Width - plane.V.Z * CartographyTableGeometry.Height) < 1e-6,
                $"Facing {facing} uploads the same physical paper corners used by marker picking");
        }
    }
}
