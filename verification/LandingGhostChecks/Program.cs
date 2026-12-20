// dotnet run --project verification/LandingGhostChecks -c Release
using Assets.Scripts.Objects;
using MillersTide;
using UnityEngine;
using static MillersTide.TideLandingGhost;

static void Check(bool ok, string error)
{
    if (!ok) throw new InvalidDataException(error);
}
static void Validate(Guide guide)
{
    Check(guide.Indices.Count > 0 && guide.Indices.Count % 3 == 0 && guide.Indices.Count < 2000 &&
        guide.Colors.Count == guide.Points.Count, "Malformed guide mesh");
    Check(guide.Colors.All(c => c.a is > 0 and < 255), "Opaque or invisible guide");
    for (int i = 0; i < guide.Indices.Count; i += 3)
    {
        Vector3 a = guide.Points[guide.Indices[i]], b = guide.Points[guide.Indices[i+1]], c = guide.Points[guide.Indices[i+2]];
        float areaSquared = Vector3.Cross(b-a, c-a).sqrMagnitude;
        Check(float.IsFinite(areaSquared) && areaSquared > 0.0000001f, "Invalid face");
    }
}
var mount = MountGuide();
var weld = WeldGuide();
Validate(mount);
Validate(weld);
Check(mount.Points.All(p => Math.Abs(p.y) < 1f && p.x*p.x + p.z*p.z is > 1.6f and < 2f),
    "Engine axis or height mismatch");
Check(weld.Points.All(p => p.z == 0 && p.sqrMagnitude > .54f * .54f), "Reticle covers the weld target");
Check(weld.Colors.Any(c => c.r == 255 && c.g > 100 && c.b < 64), "Missing amber fitting marker");
Console.WriteLine("PASS translucent seat ring below the engine, open amber fitting marker and valid triangles");
foreach (int y in new[] { 2361, 3385 })
{
    Vector3 pad = new(-715,y,-767);
    var real = pad + new Vector3(-2,0,0);
    Check(Fitting(pad, Quaternion.identity, real).Equals(real), "Failed to use stage-zero fitting");
    Check(Fitting(pad, Quaternion.identity, pad).Equals(real), "Missing renderer fallback");
    var halfTurn = new Quaternion(0,1,0,0);
    Check(Fitting(pad, halfTurn, Vector3.zero).Equals(pad + new Vector3(2,0,0)), "Rotated mount fallback");
    Check(Fitting(pad, halfTurn, real).Equals(real), "Ignored authoritative fitting transform");
}
Console.WriteLine("PASS both lunar heights, stage-zero renderer, batched fallback and rotated mount");

namespace MillersTide
{
    internal static class TideFirstLanding
    {
        internal static bool IsUnfinishedStarter(Structure structure) => throw new NotSupportedException();
    }
    internal static class TideVisuals
    {
        internal static int WorldLayer(int mask) => throw new NotSupportedException();
    }
}
