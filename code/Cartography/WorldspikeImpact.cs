using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Gearwright.Cartography;

internal static class WorldspikeImpact
{
    internal static void Show(ICoreClientAPI api, BlockPos pos)
    {
        var origin = new Vec3d(pos.X + .5, pos.Y + .18, pos.Z + .5);
        var player = api.World.Player?.Entity;
        if (player == null || player.Pos.Dimension != pos.dimension) return;
        double distance = Math.Sqrt(player.Pos.SquareDistanceTo(origin));
        if (distance < 12) api.World.AddCameraShake((float)(.55 * Math.Pow(1 - distance / 12, 1.35)));
        if (distance > 36) return;

        // A low expanding ring, with a second slower cloud in its wake.
        for (int i = 0; i < 16; i++)
        {
            double angle = i * Math.PI / 8;
            float x = (float)Math.Cos(angle), z = (float)Math.Sin(angle);
            var inner = origin.AddCopy(x * .32, 0, z * .32);
            var outer = origin.AddCopy(x * .6, .28, z * .6);
            var min = new Vec3d(Math.Min(inner.X, outer.X), inner.Y, Math.Min(inner.Z, outer.Z));
            var max = new Vec3d(Math.Max(inner.X, outer.X), outer.Y, Math.Max(inner.Z, outer.Z));
            api.World.SpawnParticles(4, ColorUtil.ToRgba(195, 133, 111, 82), min, max,
                new Vec3f(x * 2.6f - .35f, .25f, z * 2.6f - .35f),
                new Vec3f(x * 2.6f + .35f, .9f, z * 2.6f + .35f), .82f, .08f, .26f, EnumParticleModel.Quad);
            api.World.SpawnParticles(4, ColorUtil.ToRgba(154, 166, 142, 105), min, max,
                new Vec3f(x * .9f - .3f, 2.8f, z * .9f - .3f),
                new Vec3f(x * .9f + .3f, 4.4f, z * .9f + .3f), 1.25f, .07f, .52f, EnumParticleModel.Quad);
        }
        api.World.SpawnParticles(24, ColorUtil.ToRgba(172, 155, 132, 98),
            origin.AddCopy(-.48, .12, -.48), origin.AddCopy(.48, .65, .48),
            new Vec3f(-1.1f, 2.5f, -1.1f), new Vec3f(1.1f, 4.8f, 1.1f),
            1.35f, .06f, .62f, EnumParticleModel.Quad);
    }
}
