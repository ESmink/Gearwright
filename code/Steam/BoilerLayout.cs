using System;
using System.Collections.Generic;
using System.Linq;

namespace Gearwright.Steam;

internal readonly record struct BoilerRectangle(int X, int Z, int Width, int Depth)
{
    public int Area => Width * Depth;
    public IEnumerable<(int X, int Z)> Cells()
    {
        for (int x = X; x < X + Width; x++)
            for (int z = Z; z < Z + Depth; z++) yield return (x, z);
    }
}

internal static class BoilerLayout
{
    // Select the largest filled rectangle, breaking ties by compactness and position.
    // A hearth can join in one dimension. A kettle needs both dimensions to share a shell.
    public static IEnumerable<BoilerRectangle> Partition(IEnumerable<(int X, int Z)> cells, bool kettles)
    {
        HashSet<(int X, int Z)> left = new(cells);
        while (left.Count > 0)
        {
            BoilerRectangle best = default;
            foreach (var (x, z) in left.OrderBy(p => p.X).ThenBy(p => p.Z))
            {
                int width = 0;
                while (left.Contains((x + width, z))) width++;
                for (int d = 1; width > 0; d++)
                {
                    if (!kettles || (width >= 2 && d >= 2))
                    {
                        var next = new BoilerRectangle(x, z, width, d);
                        if (next.Area > best.Area || (next.Area == best.Area &&
                            Math.Min(width, d) > Math.Min(best.Width, best.Depth))) best = next;
                    }
                    int row = 0;
                    while (row < width && left.Contains((x + row, z + d))) row++;
                    width = row;
                }
            }
            if (best.Area == 0)
            {
                foreach (var p in left.OrderBy(p => p.X).ThenBy(p => p.Z))
                    yield return new BoilerRectangle(p.X, p.Z, 1, 1);
                yield break;
            }
            yield return best;
            left.ExceptWith(best.Cells());
        }
    }
}

internal readonly record struct BoilerRating(double ColdHours, double Rate, double Reserve,
    double WorkCost, double BankDays, double Pressure, double ShellMass)
{
    public const double WaterPerSteam = .00075;
    private const double ColdFeedHeat = WaterPerSteam * (4.18 * 80 + 2257);
    public double CoalForHeat(double kilojoules, double dayHours) =>
        (5d / 12) * WorkCost * kilojoules / (dayHours * 100 * ColdFeedHeat);
    public static BoilerRating For(int w, int d, int levels, string finish)
    {
        bool merged = w >= 2 && d >= 2;
        double inside = merged ? 1 - 1d / w - 1d / d : 0;
        var (mass, cost, days, pressure) = finish switch
        {
            "ceramic-clad" => (2.5, .88, 18, 200),
            "riveted-iron" => (3.0, 1.12, 10, 320),
            _ => (1.0, 1.0, 12, 200)
        };
        double cold = merged ? 2 * (1 + .5 * inside) : .6;
        return new(cold * (.2 * mass + .8 * levels),
            (merged ? 100 / (1 + .2 * inside) : 125) * (1 - .25 * (levels - 1)),
            (merged ? 60 * (1 + .4 * inside) : 25) * levels * pressure / 200,
            (merged ? 1 - .15 * inside : 1.28) * (1 - .2 * (levels - 1)) * cost,
            days, pressure, .25 * mass);
    }
}
