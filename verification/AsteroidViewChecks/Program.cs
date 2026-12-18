using Assets.Scripts;
using HarmonyLib;
using MillersTide;
using TerrainSystem;
using TerrainSystem.Lods;
using UnityEngine;

static void Check(bool test, string message)
{
    if (!test) throw new InvalidOperationException(message);
}

using var terrain = new TideAsteroidTerrain();
var view = new TideAsteroidView();
var tick = Harmony.After["Update"].CreateDelegate<Action>();
var set = Harmony.After["SetMesh"].CreateDelegate<Action<LodMeshRenderer, Mesh, MeshRenderer>>();
var activate = Harmony.After["SetShouldRender"].CreateDelegate<Action<MeshRenderer>>();
var clear = Harmony.After["Clear"].CreateDelegate<Action<MeshRenderer>>();
var checkBounds = Harmony.After["OutOfBounds"].CreateDelegate<BoundsCheck>();
var validate = Harmony.After["IsChecksumValid"].CreateDelegate<ChecksumCheck>();
bool Allowed(Vector3Int index, int size)
{
    bool outside = true;
    checkBounds(index, size, ref outside);
    return !outside;
}
bool Accepted(int[] saved)
{
    bool valid = false;
    validate(saved, ref valid);
    return valid;
}

// Legacy worlds should migrate only the known terrain or an unpopulated orbital layer.
var loaded = VoxelTerrain.ReadOnlyOctree.Octrees;
var previousChecksums = new int[loaded.Length];
Check(TideAsteroidLayout.Tiles.Length == 16 && TideAsteroidLayout.PreviousTileChecksums.All(sum => sum != 0),
    "Expected sixteen nonempty 0.1.97 orbital tiles");
for (int i = 0; i < TideAsteroidLayout.Tiles.Length; ++i)
{
    int slot = TideAsteroidLayout.Tiles[i];
    loaded[slot].CheckSum = TideAsteroidLayout.TileChecksums[i];
    previousChecksums[slot] = TideAsteroidLayout.PreviousTileChecksums[i];
}
var preMoon = loaded.Select(tile => tile.CheckSum).ToArray();
Check(TideLunarLayout.Tiles.Order().SequenceEqual(new[] {18, 19, 22, 23, 26, 30, 50, 51}) &&
    TideLunarLayout.Checksums.Length == TideLunarLayout.Tiles.Length &&
    TideLunarLayout.Checksums.All(value => value != 0), "Wrong lunar tile set.");
for (int i = 0; i < TideLunarLayout.Tiles.Length; ++i)
{
    int slot = TideLunarLayout.Tiles[i];
    Check(preMoon[slot] == 0, "Moon overwrote an existing orbital tile.");
    loaded[slot].CheckSum = TideLunarLayout.Checksums[i];
}
Check(Accepted(preMoon), "Pre-Moon save did not migrate.");
foreach (int slot in TideLunarLayout.Tiles)
{
    preMoon[slot] = 42;
    Check(!Accepted(preMoon), "Unknown saved lunar checksum accepted.");
    preMoon[slot] = 0;
    loaded[slot].CheckSum++;
    Check(!Accepted(preMoon), "Unknown installed lunar checksum accepted.");
    loaded[slot].CheckSum--;
}
Console.WriteLine("PASS migration of eight new lunar tiles, matching old saves and rejecting modified checksums");
Check(Accepted(loaded.Select(tile => tile.CheckSum).ToArray()) && Accepted(previousChecksums) &&
    Accepted(new int[loaded.Length]), "Known orbital layouts failed migration");
Check(!Accepted(null) && !Accepted(previousChecksums[1..]), "Malformed terrain header accepted");
previousChecksums[0] = 42;
Check(!Accepted(previousChecksums), "Unknown surface change accepted");
previousChecksums[0] = 0;
foreach (int slot in TideAsteroidLayout.Tiles)
{
    previousChecksums[slot]++;
    Check(!Accepted(previousChecksums), "Unknown saved asteroid checksum accepted");
    previousChecksums[slot]--;
    loaded[slot].CheckSum++;
    Check(!Accepted(previousChecksums), "Unknown installed asteroid checksum accepted");
    loaded[slot].CheckSum--;
}

Check(TideAsteroidLayout.Fields.Length == 48, "Expected 48 asteroid fields");
Check(TideAsteroidLayout.Fields.All(b => b.min.y > 1792 && b.max.y < 2048), "Asteroid crosses the orbital layer");
// Compare the indexed terrain filter with an independent scan, including chunks
// immediately outside the playable world and above and below the orbital layer.
for (int x = -2304; x <= 2048; x += 256)
for (int z = -2304; z <= 2048; z += 256)
for (int y = 1024; y <= 4096; y += 256)
{
    var box = new Bounds(new Vector3(x + 128, y + 128, z + 128), Vector3.one * 256);
    bool occupied = TideAsteroidLayout.Fields.Any(box.Intersects) || box.Intersects(TideLunarSite.Terrain);
    Check(Allowed(new Vector3Int(x, y, z), 256) == occupied, "Incorrect 256 m cell filter");
}
void Altitude(float y)
{
    CameraController.CurrentCamera.transform.position = new(0, y, 0);
    tick();
}

// Enumerate every rendered chunk intersecting a rock, including negative coordinates.
// Different levels must project to exactly the same point on a shared seam.
Altitude(21f);
var lunarField = TideLunarSite.Terrain;
Check(lunarField.min.y > 3072 && lunarField.max.y < 3584 && lunarField.size.x >= 2000 && lunarField.size.z >= 2000,
    "Lunar terrain is outside the intended upper layer.");
// Exercise both sides of the tile seams, the central pad, and the lunar outer bounds.
foreach (int size in new[] {8, 16, 32, 64, 128, 256})
foreach (int x in new[] {-1792, -1768, -1024 - size, -1024, -768, -size, 0, 224, 256})
foreach (int z in new[] {-1792, -1768, -1024 - size, -1024, -768, -size, 0, 224, 256})
foreach (int y in new[] {2048, 2224, 2352, 3072, 3104, 3248, 3376, 3424, 3456, 3584})
{
    var where = new Vector3Int(x & -size, y & -size, z & -size);
    var box = new Bounds(new Vector3(where.x, where.y, where.z) + Vector3.one * (size * 0.5f), Vector3.one * size);
    Check(Allowed(where, size) == box.Intersects(lunarField), $"Incorrect lunar LOD at {where} size {size}");
}
var moonLod = new LodMeshRenderer();
moonLod.CacheObject.Key = new Vector3Int(-768, 3328, -768);
var moonRenderer = new MeshRenderer();
var moonOrigin = new Vector3(-767.5f, 3328.5f, -767.5f);
moonRenderer.transform.position = moonOrigin;
set(moonLod, new Mesh(), moonRenderer);
var lunarCollider = new LodMeshRendererWithCollision();
lunarCollider.CacheObject.Key = moonLod.CacheObject.Key;
var lunarBody = new MeshRenderer();
lunarBody.transform.position = moonOrigin;
set(lunarCollider, new Mesh(), lunarBody);
Check(moonRenderer.forceRenderingOff && lunarBody.forceRenderingOff, "Lunar terrain leaked before the first camera frame");
void Look(Vector3 pos, bool onMap = false)
{
    CameraController.CurrentCamera.transform.position = pos;
    tick();
    view.UpdateMoon(CameraController.CurrentCamera, onMap);
}
var endurance = new Vector3(1, 2001, 1);
int missing = TideLunarLayout.Tiles[0];
int stored = loaded[missing].CheckSum;
loaded[missing].CheckSum = 0;
Look(endurance);
Check(!TideAsteroidTerrain.LunarTerrainLoaded() && moonRenderer.forceRenderingOff &&
    lunarBody.forceRenderingOff && TideLunarGlobe.Draws == 0 && !Accepted(preMoon),
    "Missing base tile exposed partial terrain, drew a ghost Moon or accepted a partial migration");
loaded[missing].CheckSum = stored;
Look(endurance);
Check(moonRenderer.forceRenderingOff && lunarBody.forceRenderingOff && TideLunarGlobe.Draws == 1,
    "Endurance saw lunar terrain instead of one globe");
Check(moonRenderer.transform.position == moonOrigin && lunarBody.transform.position == moonOrigin &&
    lunarBody.transform.localScale == Vector3.one, "Distant Moon moved physical geometry");
moonRenderer.forceRenderingOff = false;
activate(moonRenderer);
Check(moonRenderer.forceRenderingOff, "Reactivated distant terrain leaked.");
var external = new MeshRenderer { forceRenderingOff = true };
set(moonLod, new Mesh(), external);
var plateau = TideLunarSite.Spawn;
Look(plateau + new Vector3(1150, -140, 0));
Check(moonRenderer.forceRenderingOff && lunarBody.forceRenderingOff && TideLunarGlobe.Draws == 2,
    "The edge of the plateau appeared before transfer");
var main = CameraController.CurrentCamera;
view.UpdateMoon(new Camera(), true);
main.orthographic = true;
view.UpdateMoon(main, true);
main.orthographic = false;
main.cullingMask = 0;
view.UpdateMoon(main, true);
main.cullingMask = -1;
Check(moonRenderer.forceRenderingOff && TideLunarGlobe.Draws == 2, "Auxiliary camera exposed the lunar map");
Look(plateau + Vector3.up * 3, true);
Check(!moonRenderer.forceRenderingOff && !lunarBody.forceRenderingOff && external.forceRenderingOff &&
    TideLunarGlobe.Draws == 2, "Landing site obscured or changed another mod's hidden renderer");
Look(plateau + new Vector3(1150, -140, 0), true);
Check(!moonRenderer.forceRenderingOff && TideLunarGlobe.Draws == 2, "Chase camera overrode the local traveller");
Look(plateau + Vector3.up * 3);
Check(moonRenderer.forceRenderingOff && TideLunarGlobe.Draws == 3, "A stale camera frame exposed the departed map");

// A pooled mesh can change owners before either renderer's postfix releases it.
foreach (bool planetFirst in new[]{true, false})
{
    var pooled = new MeshRenderer();
    TideTerrainMask.Surface.Hide(pooled);
    if (planetFirst) TideTerrainMask.Surface.Release(pooled);
    set(moonLod, new Mesh(), pooled);
    if (!planetFirst) TideTerrainMask.Surface.Release(pooled);
    Check(pooled.forceRenderingOff, "Miller to lunar pool reuse exposed the disc");
    if (planetFirst) TideTerrainMask.Surface.Hide(pooled);
    set(new LodMeshRenderer(), new Mesh(), pooled);
    if (!planetFirst) TideTerrainMask.Surface.Hide(pooled);
    Check(pooled.forceRenderingOff, "Lunar to Miller pool reuse exposed the planet");
    TideTerrainMask.Surface.ReleaseAll();
    Check(!pooled.forceRenderingOff && !pooled.HasProperties, "Pooled renderer retained a hide flag or material override");
}
Look(endurance);
clear(moonRenderer);
clear(lunarBody);
clear(external);
Check(!moonRenderer.forceRenderingOff && !lunarBody.forceRenderingOff && external.forceRenderingOff &&
    !moonRenderer.HasProperties && !lunarBody.HasProperties, "Lunar display state survived renderer reuse.");

static float Length(Vector3 v) => MathF.Sqrt(v.x*v.x + v.y*v.y + v.z*v.z);
void SwapLayoutTiles()
{
    foreach (int slot in TideLunarLayout.Tiles)
        (loaded[slot], loaded[slot ^ 2]) = (loaded[slot ^ 2], loaded[slot]);
}
foreach(bool legacy in new[]{false, true})
{
    TideLunarSite.SelectLayout(legacy);
    if (legacy) SwapLayoutTiles();
    Check(TideAsteroidTerrain.LunarTerrainLoaded(), "Lunar data missing in the arrival fixture");
    lunarCollider.CacheObject.Key = TideLunarSite.WorldRoot(moonLod.CacheObject.Key);
    lunarBody.transform.position = TideLunarSite.Spawn;
    set(lunarCollider, new Mesh(), lunarBody);
    var cruise = TideLunarProjection.From(endurance);
    Check(!cruise.ShowTerrain && cruise.Opacity == 1f && cruise.Center == new Vector3(1152f, 2592f, -1152f) &&
        cruise.Radius == 320f && Length(cruise.Center - TideLunarSite.Center) > TideLunarSite.Radius + cruise.Radius,
        "Orbital Moon moved with the saved terrain layout or overlapped it");
    Check(MathF.Abs(Length(TideLunarSite.Spawn-endurance) - (legacy ? 1145.2f : 1759.4f)) < 4,
        "Unexpected distance to Endurance");
    for (int angle = -90; angle <= 90; angle += 3)
    {
        float a = angle * MathF.PI / 180;
        Vector3 dir = new Vector3(MathF.Cos(a), MathF.Sin(a), 0);
        float previousOpacity = TideLunarProjection.From(cruise.Center + dir * 2201).Opacity;
        for(int d=2200; d>=0; d--)
        {
            Vector3 pos = cruise.Center + dir * d;
            var v = TideLunarProjection.From(pos);
            Check(v.Center == cruise.Center && v.Radius == cruise.Radius,
                "Lunar center or radius changed with camera position");
            Check(!v.ShowTerrain, "Camera proximity revealed the plateau before transfer");
            Check(v.Opacity >= 0 && v.Opacity <= 1 && (pos.y <= 1640 || v.Opacity > 0) &&
                MathF.Abs(v.Opacity-previousOpacity)<0.04f, "Blank approach or sharp fade");
            previousOpacity=v.Opacity;
        }
    }
    // Recreate the reported kilometre and half-kilometre approaches while
    // the shuttle is still in flight, with actual lunar collider LODs loaded.
    foreach (float distance in new[]{1012f, 478f, 476f})
    {
        var eye = TideLunarSite.Spawn + (endurance - TideLunarSite.Spawn).normalized * distance;
        int before = TideLunarGlobe.Draws;
        Look(eye);
        Check(lunarBody.forceRenderingOff && TideLunarGlobe.Draws == before + 1,
            $"Visible disc at {distance} m in legacy={legacy}");
    }
    int beforeTransfer = TideLunarGlobe.Draws;
    Look(TideLunarSite.Spawn + Vector3.up * 3f, true);
    Check(!lunarBody.forceRenderingOff && TideLunarGlobe.Draws == beforeTransfer &&
        lunarBody.transform.position == TideLunarSite.Spawn, "Transfer did not uncover the native surface");
    Look(endurance);
    Check(lunarBody.forceRenderingOff && TideLunarGlobe.Draws == beforeTransfer + 1,
        "Return to orbit did not hide the native surface");
    clear(lunarBody);
    if (legacy) SwapLayoutTiles();
    for (int step=0; step<=1000; step++)
    {
        var eye = Vector3.Lerp(endurance, TideLunarSite.Spawn, step/1000f);
        var v = TideLunarProjection.From(eye);
        var arrival = TideLunarProjection.From(eye, true);
        Check(v.Center == cruise.Center && v.Radius == cruise.Radius && !v.ShowTerrain && v.Opacity == 1f &&
            arrival.ShowTerrain && arrival.Opacity == 0f, "Globe and terrain visibility were not exclusive");
    }
    var sampleRoot = TideLunarLayout.OrePatches[0].Root;
    var actual = TideLunarSite.WorldRoot(sampleRoot);
    Check(actual.y == sampleRoot.y - (legacy ? 1024 : 0) && TideLunarSite.LayoutRoot(actual) == sampleRoot,
        "Coal and ore root mapping failed");
}
TideLunarSite.SelectLayout(false);
Altitude(21f);
Console.WriteLine("PASS 122 inbound paths, 1012/478 m approaches, both layouts, camera isolation, terrain handoff and pool reuse");
var cells = new List<(LodMeshRenderer Lod, MeshRenderer Renderer, Vector3 Origin)>();
int collisionCount = 0;
foreach (Bounds rock in TideAsteroidLayout.Fields)
for (int size = 8; size <= 256; size *= 2)
{
    int First(float coordinate) => (int)MathF.Ceiling(coordinate / size) * size - size;
    for (int x = First(rock.min.x); x <= rock.max.x; x += size)
    for (int y = First(rock.min.y); y <= rock.max.y; y += size)
    for (int z = First(rock.min.z); z <= rock.max.z; z += size)
    {
        var index = new Vector3Int(x, y, z);
        Check(Allowed(index, size), "Missing render or collision terrain");
        if (size == 8)
        {
            collisionCount++;
            continue;
        }
        var lod = new LodMeshRenderer();
        lod.CacheObject.Key = index;
        var renderer = new MeshRenderer();
        var origin = new Vector3(x + 0.499f, y + 0.499f + size / 64f, z + 0.499f);
        renderer.transform.position = origin;
        set(lod, new Mesh(), renderer);
        Check(renderer.transform.localScale == Vector3.one * 0.18f, "Surface diameter");
        Check(renderer.transform.position == rock.center + (origin - rock.center) * 0.18f,
            $"Chunks of {rock.center} must use the same pivot even across signed coordinates");
        cells.Add((lod, renderer, origin));
    }
}

var sample = cells[0];
var projected = sample.Renderer.transform.position;
set(sample.Lod, new Mesh(), sample.Renderer);
Check(sample.Renderer.transform.position == projected, "Regenerating a mesh must not compound its scale");
sample.Renderer.transform.position = sample.Origin;
activate(sample.Renderer);
Check(sample.Renderer.transform.position == projected, "Reactivating a cached mesh lost its projection");

var collider = new LodMeshRendererWithCollision();
collider.CacheObject.Key = sample.Lod.CacheObject.Key;
var physical = new MeshRenderer();
physical.transform.position = sample.Origin;
set(collider, new Mesh(), physical);
Check(physical.transform.localScale == Vector3.one && physical.transform.position == sample.Origin,
    "A collision mesh was moved");

// Keep only a representative set of chunks for the transit sweep.
foreach (var cell in cells.Skip(100))
{
    clear(cell.Renderer);
    Check(!cell.Renderer.HasProperties && cell.Renderer.transform.position == cell.Origin &&
        cell.Renderer.transform.localScale == Vector3.one, "Cleared mesh retained an override");
}
float previous = 0.18f;
for (int y = 250; y <= 1000; ++y)
{
    Altitude(y);
    float scale = sample.Renderer.transform.localScale.x;
    Check(scale >= previous && scale - previous < 0.0017f, "Abrupt change on ascent");
    previous = scale;
}
Altitude(1930f);
foreach (var cell in cells.Take(100))
    Check(cell.Renderer.transform.position == cell.Origin && cell.Renderer.transform.localScale == Vector3.one,
        "Orbital geometry changed");
Altitude(21f);
Check(sample.Renderer.transform.position == projected, "Descent changed the surface silhouette");

sample.Lod.CacheObject.Key = new Vector3Int(0, 0, 0);
sample.Renderer.transform.position = default;
set(sample.Lod, new Mesh(), sample.Renderer);
Check(!sample.Renderer.HasProperties && sample.Renderer.transform.localScale == Vector3.one &&
    sample.Renderer.transform.position == default, "Reused surface renderer retained a projection");
Look(endurance);
set(moonLod, new Mesh(), moonRenderer);
Check(moonRenderer.forceRenderingOff, "No lunar suppression before fallback");
TideLunarGlobe.Broken = true;
Look(endurance);
Check(moonRenderer.forceRenderingOff, "Failed globe exposed the lunar disc");
Look(plateau, true);
Check(!moonRenderer.forceRenderingOff, "Failed globe blocked the playable map after transfer");
Look(endurance);
Check(moonRenderer.forceRenderingOff, "Failed globe exposed the lunar disc after departure");
clear(moonRenderer);
WorldSetting.Current.Id = "OtherWorld";
Check(!Allowed(cells[1].Lod.CacheObject.Key, 16) && !Accepted(previousChecksums),
    "Changed bounds or migration on another map");
var foreign = new MeshRenderer();
set(cells[1].Lod, new Mesh(), foreign);
Check(!foreign.HasProperties && foreign.transform.localScale == Vector3.one, "Other map changed");
view.Dispose();
Check(cells.All(c => c.Renderer.transform.localScale == Vector3.one && !c.Renderer.HasProperties),
    "Unloading retained renderer overrides");

WorldSetting.Current.Id = TidePlugin.WorldId;
GameManager.IsBatchMode = true;
using var headless = new TideAsteroidView();
Check(!Harmony.After.ContainsKey("Update") && !Harmony.After.ContainsKey("SetShouldRender"),
    "Server registered camera or projection updates");
Console.WriteLine($"Verified {TideAsteroidLayout.Fields.Length} asteroids, {cells.Count:N0} visual and " +
    $"{collisionCount:N0} collision chunk positions, ascent, descent, renderer reuse, world isolation, " +
    "orbital checksums (empty, 0.1.97, current and invalid) and cleanup.");

delegate void BoundsCheck(Vector3Int index, int size, ref bool outside);
delegate void ChecksumCheck(int[] saved, ref bool valid);
