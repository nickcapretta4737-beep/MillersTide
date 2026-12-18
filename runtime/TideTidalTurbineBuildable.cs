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
using static MillersTide.TideLightningRodBuildable;

namespace MillersTide;

internal sealed class TideTidalTurbineBuildable : IDisposable
{
    internal const string StructureName = "StructureMillerTideTidalTurbine";
    internal const string KitName = "ItemMillerTideTidalTurbineKit";
    internal const int Output = 0;
    internal const int Inlet = 1;
    internal const int Outlet = 2;
    private const float FloorHeight = -1f;
    private static readonly Vector3 CableCell = new(0, FloorHeight, 1f);
    // A floor cable meets the device halfway between its cell and the facing cell.
    internal static readonly Vector3 CableContact = new(0, .035f, CableCell.z - SmallGrid.SmallGridSize * .5f);
    private static readonly Bounds Hull = new(new Vector3(0f, -.43f, 0f), new Vector3(1.8f, 1.14f, 1.6f));
    private static readonly Grid3[] PortCells =
        { new(CableCell + Vector3.back * SmallGrid.SmallGridSize), new(-5, -5, 0), new(5, -5, 0) };
    private readonly Harmony patches = new(TidePlugin.ModId + ".tidal-turbine-prefabs");

    internal TideTidalTurbineBuildable()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Awake)),
                prefix: new HarmonyMethod(typeof(TideTidalTurbineBuildable), nameof(ResetCloneRenderers)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.GetLocalSmallGridBounds)),
                postfix: new HarmonyMethod(typeof(TideTidalTurbineBuildable), nameof(AssignPortCells)));
            Prefab.OnPrefabsLoaded += RegisterDuringLoad;
            if (Prefab.Character && Prefab.PrefabsGameObject &&
                Prefab.Character == Prefab.Find<Thing>("Character"))
                Register(afterLoad: true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Prefab.OnPrefabsLoaded -= RegisterDuringLoad;
        patches.UnpatchSelf();
    }

    private static void RegisterDuringLoad() => Register(afterLoad: false);

    private static void Register(bool afterLoad)
    {
        if (Prefab.Find<Thing>(StructureName) || Prefab.Find<Thing>(KitName))
            return;

        RadioscopicThermalGenerator turbine = null;
        MultiConstructor kit = null;
        try
        {
            var donor = FindSource<RadioscopicThermalGenerator>("StructureRTG");
            var frame = FindSource<Structure>("StructureFrame");
            var sourceKit = FindSource<MultiConstructor>("ItemSteelFrames");
            var mount = Prefab.PrefabsGameObject.transform;
            turbine = Object.Instantiate(donor, mount);
            kit = Object.Instantiate(sourceKit, mount);
            SetIdentity(turbine, StructureName);
            SetIdentity(kit, KitName);
            kit.Constructables = new List<Structure> { turbine };
            kit.LastSelectedIndex = 0;
            ConfigureTurbine(turbine, frame, kit);
            ConfigureKit(kit);
            turbine.OnPrefabLoad();
            kit.OnPrefabLoad();
            Publish(turbine);
            Publish(kit);
            turbine.Bounds = Hull;
            turbine.GridBounds = new GridBounds(turbine);
            if (afterLoad)
            {
                turbine.OnAllPrefabsLoaded();
                kit.OnAllPrefabsLoaded();
            }
            if (Prefab.Find<RadioscopicThermalGenerator>(StructureName) != turbine || Prefab.Find<MultiConstructor>(KitName) != kit)
                throw new InvalidOperationException("Native tidal turbine prefab lookup did not return the registered types.");
            Debug.Log("Miller's Tide registered the tidal backup turbine and its Autolathe kit.");
        }
        catch (Exception error)
        {
            if (turbine && !Prefab.AllPrefabs.Contains(turbine)) Object.Destroy(turbine.gameObject);
            if (kit && !Prefab.AllPrefabs.Contains(kit)) Object.Destroy(kit.gameObject);
            Debug.LogError($"Miller's Tide tidal turbine prefab registration failed: {error}");
        }
    }

    private static void ConfigureTurbine(RadioscopicThermalGenerator turbine, Structure frame, MultiConstructor kit)
    {
        turbine.PowerGenerated = 0f;
        turbine.HeatReleaseOnPowerUse = 0f;
        turbine.UsedPower = 0f;
        turbine.Indestructable = false;
        turbine.structureRenderMode = StructureRenderMode.Standard;
        turbine.RenderUsingTerrainLod = false;
        turbine.BuildingTip = "Feed water through the blue inlet, route it out through the amber return, and connect the front cable output.";
        ConfigureGridSnapping(turbine, frame);
        // The turbine must stay upright. Its local +Z points along the floor.
        turbine.RotationAxis = RotationAxis.Y;
        turbine.AllowedRotations = AllowedRotations.Wall;
        turbine.SetConnectionType(SmartRotate.ConnectionType.FlatExhaustive);
        turbine.SetOpenEndsPermutation(new[] { 0, 1, 2, 3 });
        turbine.ForceGridBounds = new List<Grid3> { Grid3.zero };
        turbine.HasDataConnection = false;

        // Reuse only the native hitbox settings. Each new Connection gets its own type and role.
        var portTemplate = turbine.OpenEnds.FirstOrDefault(port => port.Transform && port.Collider &&
            (port.ConnectionType & NetworkType.Power) != 0)
            ?? throw new InvalidOperationException("The native RTG has no cable output.");
        var ports = new Connection[3];
        ports[Output] = CreatePort(turbine, portTemplate, "TidalTurbinePower", CableCell,
            Vector3.back, NetworkType.Power, ConnectionRole.Output);
        var output = ports[Output];
        Vector3 socket = Vector3.up * CableContact.y + Vector3.forward * (CableCell.z - CableContact.z);
        if (output.HelperRenderer) output.HelperRenderer.transform.localPosition = socket;
        if (output.Collider is BoxCollider socketCollider)
        {
            socketCollider.center = socket + Vector3.up * .03f + Vector3.back * .05f;
            socketCollider.size = new(.21f, .13f, .20f);
        }
        ports[Inlet] = CreatePort(turbine, portTemplate, "TidalTurbineInlet", new Vector3(-1f, -.5f, 0f),
            Vector3.right, NetworkType.PipeLiquid, ConnectionRole.Input);
        ports[Outlet] = CreatePort(turbine, portTemplate, "TidalTurbineOutlet", new Vector3(1f, -.5f, 0f),
            Vector3.left, NetworkType.PipeLiquid, ConnectionRole.Output);
        turbine.OpenEnds = new List<Connection>(ports);

        TideTidalTurbineVisuals.SetFallbackShader(StripGeneratorBody(turbine));

        Item wrench = FindSource<Item>("ItemWrench");
        Item grinder = FindSource<Item>("ItemAngleGrinder");
        Item cutters = FindSource<Item>("ItemWireCutters");
        Item torch = FindSource<Item>("ItemWeldingTorch");
        Item steelSheets = FindSource<Item>("ItemSteelSheets");
        turbine.BuildStates = new List<BuildState>
        {
            CreateStage(turbine.transform, TideTidalTurbineVisuals.Stage.Unwelded, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = kit, EntryQuantity = 1, EntryTime = 1f,
                ToolExit = wrench, ExitTime = 2f
            }),
            CreateStage(turbine.transform, TideTidalTurbineVisuals.Stage.Welded, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = torch,
                ToolEntry2 = steelSheets, EntryQuantity2 = 4, EntryTime = 4f, ToolExit = grinder, ExitTime = 3f
            }),
            CreateStage(turbine.transform, TideTidalTurbineVisuals.Stage.Wired, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = cutters,
                ToolEntry2 = FindSource<Item>("ItemCableCoil"), EntryQuantity2 = 4, EntryTime = 3f,
                ToolExit = cutters, ExitTime = 2f
            }, ports)
        };
        turbine.BrokenBuildStates = new List<BrokenBuildState>
        {
            new() { BuildState = CreateStage(turbine.transform, TideTidalTurbineVisuals.Stage.Destroyed, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolExit = grinder, ExitTime = 3f
            }) }
        };
        turbine.RepairTools = new ToolBasic
        {
            ToolEntry = torch, ToolEntry2 = steelSheets, EntryQuantity2 = 1, EntryTime = 2f
        };
        turbine.Interactables = new List<Interactable>();
        turbine.Blueprint = CreatePlacementBlueprint(frame.Blueprint);
        turbine.Wireframe = null;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            turbine.Thumbnail = TideTidalTurbineVisuals.StructureIcon();
            turbine.Thumbnails = Array.Empty<Sprite>();
            foreach (var state in turbine.BuildStates)
                state.Thumbnail = turbine.Thumbnail;
            turbine.BrokenBuildStates[0].BuildState.Thumbnail = turbine.Thumbnail;
        }
    }

    private static BuildState CreateStage(Transform parent, TideTidalTurbineVisuals.Stage stage, ToolUse tool,
        Connection[] ports = null)
    {
        GameObject model = TideTidalTurbineVisuals.CreateStructure(parent, stage);
        model.transform.localPosition = Vector3.up * FloorHeight;
        var collider = model.AddComponent<BoxCollider>();
        bool wreck = stage == TideTidalTurbineVisuals.Stage.Destroyed;
        model.SetActive(stage == TideTidalTurbineVisuals.Stage.Wired);
        collider.size = new Vector3(1.79f, wreck ? .5f : 1.12f, 1.55f);
        collider.center = Vector3.up * (collider.size.y * .5f);
        var state = new BuildState
        {
            Tool = tool, DamagedBuildState = wreck, RenderMode = BuildStateRenderMode.OnMyState,
            Visualizer = model.GetComponent<MeshRenderer>(), LinkedGameObjects = new List<GameObject> { model },
            ColliderMode = BuildStateColliders.This, Colliders = new List<Collider> { collider },
            TemperatureRadiationFactor = .5f
        };
        if (ports != null)
            foreach (Connection port in ports)
            {
                state.LinkedGameObjects.Add(port.Transform.gameObject);
                state.Colliders.Add(port.Collider);
            }
        AccessTools.Field(typeof(BuildState), "initialDrawData").SetValue(state,
            new DrawData { materials = Array.Empty<Material>() });
        return state;
    }

    private static GameObject CreatePlacementBlueprint(GameObject donor)
    {
        // Placement uses a single mesh, including the impeller that spins separately on the completed unit.
        var mesh = TideTidalTurbineVisuals.CreatePlacementMesh();
        mesh.name = "Tidal backup turbine placement mesh";
        Vector3[] positions = mesh.vertices;
        for (int index = 0; index < positions.Length; index++)
            positions[index].y += FloorHeight;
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
        wireframe.BlueprintBounds = Hull;
        wireframe.WireframeEdges = HullEdges();
        MarkCableDirection(wireframe.WireframeEdges);
        return blueprint;
    }

    private static List<Edge> HullEdges()
    {
        Vector3 min = Hull.min;
        Vector3 max = Hull.max;
        Vector3[] corners =
        {
            new(min.x, min.y, min.z), new(max.x, min.y, min.z), new(max.x, min.y, max.z), new(min.x, min.y, max.z),
            new(min.x, max.y, min.z), new(max.x, max.y, min.z), new(max.x, max.y, max.z), new(min.x, max.y, max.z)
        };
        var edges = new List<Edge>(12);
        for (int index = 0; index < 4; index++)
        {
            int next = (index + 1) % 4;
            edges.Add(new Edge { Point1 = corners[index], Point2 = corners[next] });
            edges.Add(new Edge { Point1 = corners[index + 4], Point2 = corners[next + 4] });
            edges.Add(new Edge { Point1 = corners[index], Point2 = corners[index + 4] });
        }
        return edges;
    }

    private static void ConfigureKit(MultiConstructor kit)
    {
        foreach (var renderer in kit.GetComponentsInChildren<Renderer>(true))
            renderer.forceRenderingOff = true;
        TideTidalTurbineVisuals.CreateKit(kit.transform);
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            return;
        kit.Thumbnail = TideTidalTurbineVisuals.KitIcon();
        kit.Thumbnails = Array.Empty<Sprite>();
    }

    private static void ResetCloneRenderers(Thing __instance)
    {
        if (__instance.PrefabName is StructureName or KitName)
            ClearRenderers(__instance);
    }

    private static void AssignPortCells(Structure __instance, ref object __result)
    {
        if (__instance.PrefabName == StructureName)
            __result = PortCells;
    }
}
