using System;
using Vintagestory.API.Common.Entities;

namespace Gearwright.Cartography;

internal sealed class MapPrototypeActivity
{
    internal const int WakeRange = 32, KeepRange = 40, RenderRange = 48, Grace = 10000;
    private long lastViewer;

    internal void Touch(long now) => lastViewer = now;

    internal bool Update(bool awake, bool nearby, long now)
    {
        if (nearby) { Touch(now); return true; }
        return awake && now - lastViewer < Grace;
    }

    internal static bool Near(MapPrototypeSnapshot view, EntityPos position, int range) => view.Active &&
        position.Dimension == 0 && double.IsFinite(position.X) && double.IsFinite(position.Y) && double.IsFinite(position.Z) &&
        position.SquareDistanceTo(view.X + .5, view.Y + 1, view.Z + .5) <= (double)range * range;
}
