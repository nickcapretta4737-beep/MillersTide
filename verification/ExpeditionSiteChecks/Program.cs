// dotnet run --project verification/ExpeditionSiteChecks -c Release
using System.Xml.Linq;
using Assets.Scripts.GridSystem;
using MillersTide;
using UnityEngine;
using static MillersTide.TideExpeditionSites;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
static Vector3 Normal(int yaw) => yaw switch
{
    0 => new(0, 0, 1), 90 => new(1, 0, 0), 180 => new(0, 0, -1), 270 => new(-1, 0, 0),
    _ => throw new ArgumentOutOfRangeException(nameof(yaw))
};
static bool Odd(float x) => Math.Abs(x % 2) == 1;
static bool CellCenter(Vector3 p) => Odd(p.x) && Odd(p.y) && Odd(p.z);

// Measured native prefab extents with the mounting flanges excluded. Railing
// and grating edges share a seam at the side of each walkway, as in-game.
static (Vector3 center, Vector3 extent) Volume(Part piece)
{
    Vector3 p = piece.Offset, n = Normal(piece.Yaw);
    bool turned = n.x != 0;
    return piece.Id switch
    {
        "StructureFrameIron" => (p, Vector3.one),
        "StructureSolarPanel1x5" => (p + n * .67f, turned ? new(.66f, 4.86f, .86f) : new(.86f, 4.86f, .66f)),
        "StructureSatelliteDish" => (p + Vector3.up * .5f, new(1.94f, 1.5f, 1.94f)),
        "StructureCompositeFloorGrating" => (p + Vector3.up * .065f, new(.96f, .065f, .96f)),
        "StructureRailing" => (p - Vector3.up * .5f, turned ? new(.035f, .5f, .96f) : new(.96f, .5f, .035f)),
        _ => throw new InvalidOperationException("Unexpected prefab " + piece.Id)
    };
}

var shapes = new HashSet<string>();
for (int index = 0; index < TideExpeditionLayout.Count; ++index)
{
    string id = TideExpeditionLayout.Id(index);
    var plan = Layout(index);
    Vector3 origin = TideExpeditionLayout.Landmark(index);
    Check(CellCenter(origin) && origin.y >= 2900, id + " anchor");
    Check(plan.Count is >= 12 and <= 48 && plan.Select(p => p.Offset).Distinct().Count() == plan.Count, id + " part budget or duplicate");
    Check(plan.Count(p => p.Id == "StructureCompositeFloorGrating") == 2 &&
        plan.Count(p => p.Id == "StructureRailing") == 4 &&
        plan.Any(p => p.Id == "StructureSatelliteDish" && p.Label != null), id + " approach or receiver");
    if (index == 0)
        Check(plan.Count(p => p.Id == "StructureSolarPanel1x5") == 6, "Mann lost a solar wing");

    var frames = plan.Where(p => p.Id == "StructureFrameIron").Select(p => p.Offset).ToHashSet();
    var joined = new HashSet<Vector3> { frames.First() };
    while (frames.Any(p => !joined.Contains(p) && joined.Any(f => (p - f).sqrMagnitude == 4f)))
        joined.Add(frames.First(p => !joined.Contains(p) && joined.Any(f => (p - f).sqrMagnitude == 4f)));
    Check(joined.Count == frames.Count, id + " detached frame");
    Check(shapes.Add(string.Join("|", frames.Select(p => (p.x, p.y, p.z)).Order())), id + " reused hull");
    var volumes = new List<(Vector3 center, Vector3 extent)>();
    foreach (Part part in plan)
    {
        Vector3 position = origin + part.Offset;
        Check(!new WorldGrid(position).OutOfBounds(), id + " outside world grid");
        Check(TideExpeditionLayout.At(position) == index, id + " wrong region");
        Vector3 n = Normal(part.Yaw);
        switch (part.Id)
        {
            case "StructureFrameIron":
                Check(CellCenter(position), id + " frame alignment");
                break;
            case "StructureSolarPanel1x5":
                Check(frames.Contains(part.Offset - n), id + " unmounted array");
                break;
            case "StructureSatelliteDish":
                Check(CellCenter(position) && frames.Contains(part.Offset - 2 * Vector3.up), id + " unsupported dish");
                break;
            case "StructureCompositeFloorGrating":
                Check(part.Pitch == -90 && CellCenter(position + Vector3.up), id + " grating orientation");
                break;
            case "StructureRailing":
                Check(plan.Any(p => p.Id == "StructureCompositeFloorGrating" &&
                    p.Offset.Equals(part.Offset + n - Vector3.up)), id + " unsupported railing");
                break;
        }
        var (center, extent) = Volume(part);
        Check(Math.Abs(center.x) + extent.x <= Clearance && Math.Abs(center.y) + extent.y <= 12 &&
            Math.Abs(center.z) + extent.z <= Clearance, id + " clearance");
        foreach ((Vector3 p, Vector3 e) in volumes)
        {
            Vector3 delta = p - center, size = e + extent;
            Check(Math.Abs(delta.x) >= size.x - .001f || Math.Abs(delta.y) >= size.y - .001f ||
                Math.Abs(delta.z) >= size.z - .001f, id + " intersects " + part.Id);
        }
        volumes.Add((center, extent));
    }
    foreach (bool survey in new[] { false, true })
    {
        Vector3 dock = TideExpeditionLayout.Dock(index, survey);
        Vector3 delta = origin - dock;
        Check(TideExpeditionLayout.Clear(dock) && Math.Max(Math.Abs(delta.x), Math.Abs(delta.z)) > Clearance + 15,
            id + " dock conflict");
    }
    Console.WriteLine($"PASS {id} with {plan.Count} connected native parts, valid faces and clear approaches");
}

var map = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Nodes.xml")).Descendants("SpaceMap").Single();
var stops = map.Descendants().Where(n => n.Name.LocalName is "Entry" or "LowOrbitHub" or "Node" or "Site")
    .Select(n => (string)n.Attribute("Id")).ToArray();
Check(stops.Count(s => Pending(s, 0) >= 0) == 13, "Unexpected distant nodes");
foreach (string node in stops.Append("Unknown").Append(null))
{
    int index = TideExpeditionLayout.Index(node);
    for (int mask = 0; mask <= All; ++mask)
    {
        int result = Pending(node, mask);
        bool expected = index >= 0 && (mask & (1 << index)) == 0;
        Check(result == (expected ? index : -1), "Incorrect saved receipt");
        if (expected) Check(Pending(TideExpeditionLayout.Id(index), mask | (1 << result)) < 0, "Duplicate survey site");
    }
}
Console.WriteLine("PASS all 256 save masks, parent and survey arrivals, local nodes and unknown nodes");

namespace MillersTide
{
    internal static class TidePlugin { internal const string WorldId = "MillerTide"; }
}
