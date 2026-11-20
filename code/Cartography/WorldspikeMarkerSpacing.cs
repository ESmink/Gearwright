using System.Linq;

namespace Gearwright.Cartography;

/// <summary>What this operator can already see, in horizontal map coordinates.</summary>
internal sealed class WorldspikeMarkerSpacing(MapMarkerInfo[] pins)
{
    internal readonly (double X,double Z,string? Group)[] Locations =
        pins.Select(pin => (pin.X,pin.Z,WorldspikePins.SpacingGroup(pin))).ToArray();

    internal bool Excludes(double x,double z,string? group)
    {
        foreach (var pin in Locations)
        {
            int clearance = group != null && group == pin.Group
                ? group == "clay" ? 50 : 1_000
                : WorldspikeSurvey.MarkerClearance;
            double dx=pin.X-x, dz=pin.Z-z;
            if (dx*dx+dz*dz <= clearance*clearance) return true;
        }
        return false;
    }
}
