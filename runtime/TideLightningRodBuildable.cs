using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideLightningRodBuildable : IDisposable
{
    internal const string StructureName = "StructureMillerTideLightningRod";
    internal const string KitName = "ItemMillerTideLightningRodKit";
    private const float BaseHeight = -1f;
    private const string RodNetworkId = TidePlugin.ModId + ".rod-prefabs";
    private static readonly Vector3 PortPosition = new(0f, BaseHeight, 1f);
    private static readonly Grid3 PortDeviceCell = new(0, -10, 5);
    private readonly Harmony patches = new(RodNetworkId);

    internal TideLightningRodBuildable()
    {
        try
        {
            Patch(typeof(Thing), nameof(Thing.Awake), nameof(ResetCloneRenderers));
            Patch(typeof(Structure), nameof(Structure.GetLocalSmallGridBounds), nameof(AssignOutputCell), postfix: true);
            Patch(typeof(Structure), nameof(Structure.UpdateStateVisualizer), nameof(SyncWreckVisibility), postfix: true);
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                TideRodPlacement.Patch(patches);
            Prefab.OnPrefabsLoaded += RegisterDuringLoad;
            // LoadCorePrefabs publishes Character only after the native list has finished
            // iterating. A nonempty AllPrefabs list alone can mean LoadAll is still awaiting.
            if (Prefab.Character && Prefab.PrefabsGameObject &&
                Prefab.Character == Prefab.Find<Thing>("Character"))
                Register(afterLoad: true);
        }
        catch
        {
            Prefab.OnPrefabsLoaded -= RegisterDuringLoad;
            patches.UnpatchSelf();
            throw;
        }
    }

    private void Patch(Type owner, string methodName, string patchName, bool postfix = false)
    {
        var method = AccessTools.DeclaredMethod(owner, methodName) ?? throw new MissingMethodException(owner.FullName, methodName);
        var patch = new HarmonyMethod(typeof(TideLightningRodBuildable), patchName);
        if (postfix)
            patches.Patch(method, postfix: patch);
        else
            patches.Patch(method, prefix: patch);
    }

    internal static Vector3 Base(Structure rod) => rod.ThingTransform.TransformPoint(new Vector3(0f, BaseHeight, 0f));

    internal static Vector3 Tip(Structure rod) => rod.ThingTransform.TransformPoint(
        new Vector3(0f, BaseHeight + TideLightningRodVisuals.StrikeTipHeight, 0f));

    private static void RegisterDuringLoad() => Register(afterLoad: false);

    private static void Register(bool afterLoad)
    {
        if (Prefab.Find<Thing>(StructureName) || Prefab.Find<Thing>(KitName))
            return;

        RadioscopicThermalGenerator rod = null;
        MultiConstructor kit = null;
        try
        {
            var donor = FindSource<RadioscopicThermalGenerator>("StructureRTG");
            var frame = FindSource<Structure>("StructureFrame");
            var sourceKit = FindSource<MultiConstructor>("ItemSteelFrames");
            var mount = Prefab.PrefabsGameObject.transform;
            rod = Object.Instantiate(donor, mount);
            kit = Object.Instantiate(sourceKit, mount);
            SetIdentity(rod, StructureName);
            SetIdentity(kit, KitName);
            kit.Constructables = new List<Structure> { rod };
            kit.LastSelectedIndex = 0;

            ConfigureRod(rod, frame, kit);
            ConfigureKit(kit);
            rod.OnPrefabLoad();
            kit.OnPrefabLoad();
            Publish(rod);
            Publish(kit);
            // RegisterExisting calls OnPrefabLoad again. Preserve the authored six-metre bounds.
            rod.Bounds = new Bounds(Vector3.up * (BaseHeight + 3f), new Vector3(1.8f, 6f, 1.8f));
            rod.GridBounds = new GridBounds(rod);
            if (afterLoad)
            {
                rod.OnAllPrefabsLoaded();
                kit.OnAllPrefabsLoaded();
            }
            if (Prefab.Find<RadioscopicThermalGenerator>(StructureName) != rod || Prefab.Find<MultiConstructor>(KitName) != kit)
                throw new InvalidOperationException("Native lightning rod prefab lookup did not return the registered types.");
            Debug.Log("Miller's Tide registered the lightning rod and its Autolathe kit.");
        }
        catch (Exception error)
        {
            if (rod && !Prefab.AllPrefabs.Contains(rod)) Object.Destroy(rod.gameObject);
            if (kit && !Prefab.AllPrefabs.Contains(kit)) Object.Destroy(kit.gameObject);
            Debug.LogError($"Miller's Tide lightning rod prefab registration failed: {error}");
        }
    }

    internal static T FindSource<T>(string name) where T : Thing =>
        Prefab.AllPrefabs.OfType<T>().FirstOrDefault(prefab => prefab.PrefabName == name)
        ?? throw new InvalidOperationException($"Missing Miller's Tide prefab donor {name}.");

    internal static void SetIdentity(Thing prefab, string name)
    {
        prefab.name = prefab.PrefabName = name;
        prefab.PrefabHash = Animator.StringToHash(name);
        prefab.HideInStationpedia = false;
        AccessTools.Field(typeof(Thing), "_originalPrefab").SetValue(prefab, null);
        ClearRenderers(prefab);
    }

    internal static void Publish(Thing prefab)
    {
        // Both native registries are used, including by client Thing creation, kit menus and saves.
        prefab.IsCustomThing = false;
        Prefab.RegisterExisting(prefab);
        if (WorldManager.Instance && !WorldManager.Instance.SourcePrefabs.Contains(prefab))
            WorldManager.Instance.SourcePrefabs.Add(prefab);
    }

    private static void ConfigureRod(RadioscopicThermalGenerator rod, Structure frame, MultiConstructor kit)
    {
        rod.PowerGenerated = 0f;
        rod.HeatReleaseOnPowerUse = 0f;
        rod.UsedPower = 0f;
        rod.Indestructable = false;
        rod.structureRenderMode = StructureRenderMode.Standard;
        rod.RenderUsingTerrainLod = false;
        rod.BuildingTip = "Expose the mast to the sky and connect heavy cable at the base.";
        ConfigureGridSnapping(rod, frame);
        // Grid placement uses all three axes for the manual keys and a six-face
        // permutation for the native smart placement cycle, even with a single port.
        rod.RotationAxis = RotationAxis.All;
        rod.AllowedRotations = AllowedRotations.All;
        rod.SetConnectionType(SmartRotate.ConnectionType.Exhaustive);
        rod.SetOpenEndsPermutation(new[] { 0, 1, 2, 3, 4, 5 });
        rod.ForceGridBounds = new List<Grid3> { Grid3.zero, new(0, 20, 0), new(0, 40, 0) };

        var output = ConfigureOutput(rod);
        TideLightningRodVisuals.SetFallbackShader(StripGeneratorBody(rod));

        var visualRoot = rod.transform;
        Item wrench = FindSource<Item>("ItemWrench");
        Item grinder = FindSource<Item>("ItemAngleGrinder");
        Item screwdriver = FindSource<Item>("ItemScrewdriver");
        Item cutters = FindSource<Item>("ItemWireCutters");
        Item torch = FindSource<Item>("ItemWeldingTorch");
        Item steelSheets = FindSource<Item>("ItemSteelSheets");
        rod.BuildStates = new List<BuildState>
        {
            CreateStage(visualRoot, TideLightningRodVisuals.Stage.Unwelded, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = kit, EntryQuantity = 1, EntryTime = 1f,
                ToolExit = wrench, ExitTime = 2f
            }),
            CreateStage(visualRoot, TideLightningRodVisuals.Stage.Welded, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = torch,
                ToolEntry2 = steelSheets, EntryQuantity2 = 8, EntryTime = 4f,
                ToolExit = grinder, ExitTime = 3f
            }),
            CreateStage(visualRoot, TideLightningRodVisuals.Stage.Wired, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = screwdriver,
                ToolEntry2 = FindSource<Item>("ItemCableCoil"), EntryQuantity2 = 10, EntryTime = 3f,
                ToolExit = cutters, ExitTime = 2f
            }, output)
        };
        rod.BrokenBuildStates = new List<BrokenBuildState>
        {
            new() { BuildState = CreateStage(visualRoot, TideLightningRodVisuals.Stage.Destroyed, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolExit = grinder, ExitTime = 3f
            }) }
        };
        rod.RepairTools = new ToolBasic
        {
            ToolEntry = torch, ToolEntry2 = steelSheets,
            EntryQuantity2 = 1, EntryTime = 2f
        };
        rod.Interactables = new List<Interactable>();
        rod.Blueprint = CreateBlueprint(visualRoot, frame.Blueprint);
        rod.Wireframe = null;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            rod.Thumbnail = TideLightningRodVisuals.StructureIcon();
            rod.Thumbnails = Array.Empty<Sprite>();
            foreach (var state in rod.BuildStates)
                state.Thumbnail = rod.Thumbnail;
            rod.BrokenBuildStates[0].BuildState.Thumbnail = rod.Thumbnail;
        }
    }

    // Called only on private RTG clones, after the new ports and before our stage meshes.
    // Thing.Awake caches even inactive renderers, so hiding the donor at runtime isn't enough.
    internal static Shader StripGeneratorBody(RadioscopicThermalGenerator clone)
    {
        var renderers = clone.GetComponentsInChildren<Renderer>(true);
        var shader = renderers.SelectMany(renderer => renderer.sharedMaterials)
            .FirstOrDefault(material => material && material.shader)?.shader;
        foreach (var collider in clone.GetComponentsInChildren<Collider>(true))
            if (!clone.OpenEnds.Any(port => port.Collider == collider)) collider.enabled = false;
        foreach (var renderer in renderers)
        {
            if (clone.OpenEnds.Any(port => port.HelperRenderer == renderer)) continue;
            var filter = renderer.GetComponent<MeshFilter>();
            Object.DestroyImmediate(renderer);
            if (filter) Object.DestroyImmediate(filter);
        }
        return shader;
    }

    // Native stage selection skips damaged models on repair, and its renderer cache
    // can switch the selected wreck off again while hiding the intact structure.
    private static void SyncWreckVisibility(Structure __instance)
    {
        if (__instance is not RadioscopicThermalGenerator ||
            __instance.PrefabName is not (StructureName or TideTidalTurbineBuildable.StructureName) ||
            __instance.IsCursor) return;
        for (int i = 0; i < __instance.BrokenBuildStates.Count; i++)
        {
            var wreck = __instance.BrokenBuildStates[i].BuildState.Visualizer;
            if (!wreck) continue;
            bool selected = __instance.CurrentBuildStateIndex == -1 - i;
            if (wreck.gameObject.activeSelf != selected) wreck.gameObject.SetActive(selected);
            if (selected) wreck.enabled = true;
        }
    }

    internal static void ConfigureGridSnapping(RadioscopicThermalGenerator structure, Structure frame)
    {
        structure.tag = frame.tag;
        structure.PlacementType = frame.PlacementType;
        structure.GridSize = frame.GridSize;
        structure.GridOffset = frame.GridOffset;
        foreach (string name in new[] { "_useAxisIndependentGridSnapping", "_gridSize3d", "_gridOffset3d" })
        {
            var field = AccessTools.Field(typeof(Structure), name);
            field.SetValue(structure, field.GetValue(frame));
        }
        structure.StructureCollisionType = CollisionType.BlockGrid;
        structure.DualRegister = true;
        structure.BlueprintOrientVector = Vector3.zero;
    }

    internal static void MarkCableDirection(List<Edge> edges)
    {
        // Preview only. Both generators have their base socket on the local +Z edge.
        var tip = PortPosition + new Vector3(0f, .22f, .37f);
        var shoulder = tip + Vector3.back * .25f;
        edges.Add(new Edge { Point1 = tip + Vector3.back * .64f, Point2 = tip });
        edges.Add(new Edge { Point1 = shoulder + Vector3.left * .20f, Point2 = tip });
        edges.Add(new Edge { Point1 = shoulder + Vector3.right * .20f, Point2 = tip });
    }

    private static Connection ConfigureOutput(RadioscopicThermalGenerator rod)
    {
        var template = rod.OpenEnds.FirstOrDefault(connection => connection.Transform && connection.Collider &&
            (connection.ConnectionType & NetworkType.Power) != 0)
            ?? throw new InvalidOperationException("The native RTG has no cable output.");
        var port = CreatePort(rod, template, "LightningRodOutput", PortPosition, Vector3.back, NetworkType.Power, ConnectionRole.Output,
            reuseTemplate: true);
        rod.OpenEnds = new List<Connection> { port };
        rod.HasDataConnection = false;
        return port;
    }

    internal static Connection CreatePort(SmallGrid structure, Connection template, string name, Vector3 position,
        Vector3 inward, NetworkType network, ConnectionRole role, bool reuseTemplate = false)
    {
        var hit = new GameObject(name)
        {
            layer = template.Collider.gameObject.layer,
            tag = template.Collider.gameObject.tag
        };
        hit.transform.SetParent(structure.transform, false);
        hit.transform.localPosition = position;
        hit.transform.localRotation = Quaternion.LookRotation(inward, Vector3.up);
        var collider = hit.AddComponent<BoxCollider>();
        collider.size = new Vector3(.24f, .21f, .28f);
        collider.center = Vector3.forward * .13f;
        collider.isTrigger = template.Collider.isTrigger;
        var port = reuseTemplate ? template : new Connection(structure);
        port.Parent = structure;
        port.Transform = hit.transform;
        port.Collider = collider;
        port.ConnectionType = network;
        port.ConnectionRole = role;
        AccessTools.Field(typeof(Connection), "_isInitialized").SetValue(port, false);
        if (template.HelperRenderer && (template.ConnectionType & network) != 0)
        {
            port.HelperRenderer = Object.Instantiate(template.HelperRenderer.gameObject, hit.transform).GetComponent<Renderer>();
            port.HelperRenderer.transform.localPosition = Vector3.forward * .09f + Vector3.up * .12f;
            port.HelperRenderer.transform.localRotation = Quaternion.identity;
        }
        return port;
    }

    private static BuildState CreateStage(Transform parent, TideLightningRodVisuals.Stage stage, ToolUse tool,
        Connection output = null)
    {
        GameObject visual = TideLightningRodVisuals.CreateStructure(parent, stage);
        visual.transform.localPosition = Vector3.up * BaseHeight;
        var renderer = visual.GetComponent<MeshRenderer>();
        bool wreck = stage == TideLightningRodVisuals.Stage.Destroyed;
        // Until native stage selection runs, show only the finished model (also for cursors).
        visual.SetActive(stage == TideLightningRodVisuals.Stage.Wired);
        var foot = visual.AddComponent<BoxCollider>();
        foot.center = Vector3.up * .24f;
        foot.size = new Vector3(1.64f, .48f, 1.64f);
        var mast = visual.AddComponent<BoxCollider>();
        float mastHeight = wreck ? 1.5f : 5.52f;
        mast.center = Vector3.up * (.48f + mastHeight * .5f);
        mast.size = new Vector3(.40f, mastHeight, .40f);
        var state = new BuildState
        {
            Tool = tool, DamagedBuildState = wreck, RenderMode = BuildStateRenderMode.OnMyState,
            Visualizer = renderer, LinkedGameObjects = new List<GameObject> { visual },
            ColliderMode = BuildStateColliders.This, Colliders = new List<Collider> { foot, mast },
            TemperatureRadiationFactor = .5f
        };
        if (output != null)
        {
            state.LinkedGameObjects.Add(output.Transform.gameObject);
            state.Colliders.Add(output.Collider);
        }
        // Native Awake enumerates this array even for standard MeshRenderer stages.
        // The linked renderer owns the mesh, so no extra batched renderer is needed.
        AccessTools.Field(typeof(BuildState), "initialDrawData").SetValue(state,
            new DrawData { materials = Array.Empty<Material>() });
        return state;
    }

    private static GameObject CreateBlueprint(Transform parent, GameObject donor)
    {
        var preview = TideLightningRodVisuals.CreateStructure(parent, TideLightningRodVisuals.Stage.Preview);
        var mesh = Object.Instantiate(preview.GetComponent<MeshFilter>().sharedMesh);
        mesh.name = "Lightning rod placement mesh";
        Vector3[] positions = mesh.vertices;
        for (int i = 0; i < positions.Length; i++)
            positions[i].y += BaseHeight;
        mesh.vertices = positions;
        mesh.RecalculateBounds();
        if (!donor || !donor.GetComponent<Wireframe>())
            throw new InvalidOperationException("The native frame has no placement blueprint.");
        GameObject blueprint = Object.Instantiate(donor, Prefab.PrefabsGameObject.transform);
        blueprint.name = StructureName + "Blueprint";
        var wireframe = blueprint.GetComponent<Wireframe>();
        var filter = wireframe.BlueprintMeshFilter;
        filter.transform.SetParent(blueprint.transform, false);
        filter.transform.localPosition = Vector3.zero;
        filter.transform.localRotation = Quaternion.identity;
        filter.transform.localScale = Vector3.one;
        filter.sharedMesh = mesh;
        wireframe.BlueprintTransform = filter.transform;
        wireframe.BlueprintBounds = new Bounds(Vector3.zero, new Vector3(1.8f, 6f, 1.8f));
        wireframe.WireframeEdges = new List<Edge>();
        foreach (var (a, b) in OutlineEdges())
            wireframe.WireframeEdges.Add(new Edge { Point1 = a + Vector3.up * BaseHeight, Point2 = b + Vector3.up * BaseHeight });
        MarkCableDirection(wireframe.WireframeEdges);
        Object.DestroyImmediate(preview);
        return blueprint;
    }

    private static IEnumerable<(Vector3, Vector3)> OutlineEdges()
    {
        for (int side = 0; side < 4; side++)
        {
            float angle = side * Mathf.PI * .5f + Mathf.PI * .25f;
            float next = angle + Mathf.PI * .5f;
            Vector3 foot = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * .86f;
            Vector3 other = new Vector3(Mathf.Cos(next), 0f, Mathf.Sin(next)) * .86f;
            Vector3 head = Vector3.up * 5.5f + foot * .23f;
            yield return (foot, other);
            yield return (foot, head);
            yield return (head, Vector3.up * 6f);
        }
    }

    private static void ConfigureKit(MultiConstructor kit)
    {
        foreach (var renderer in kit.GetComponentsInChildren<Renderer>(true))
            renderer.forceRenderingOff = true;
        TideLightningRodVisuals.CreateKit(kit.transform);
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            return;
        kit.Thumbnail = TideLightningRodVisuals.KitIcon();
        kit.Thumbnails = Array.Empty<Sprite>();
    }

    private static void AssignOutputCell(Structure __instance, ref object __result)
    {
        if (__instance.PrefabName == StructureName)
            __result = new[] { PortDeviceCell };
    }

    private static void ResetCloneRenderers(Thing __instance)
    {
        if (__instance.PrefabName is StructureName or KitName)
            ClearRenderers(__instance);
    }

    internal static void ClearRenderers(Thing thing)
    {
        thing.Renderers = new List<ThingRenderer>();
        if (thing is Structure structure)
            structure.MPBRenderers = new List<Renderer>();
    }

    public void Dispose()
    {
        Prefab.OnPrefabsLoaded -= RegisterDuringLoad;
        patches.UnpatchSelf();
    }
}
