using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static MillersTide.TideLightningRodBuildable;

namespace MillersTide;

internal static class TideOverflowBuildable
{
    internal const string StructureName = "StructureMillerTidePipeOverflow";
    internal const string KitName = "ItemKitPipeLiquid";
    private static Harmony patches;
    private static FloorDrain emitter;
    private static MultiMergeConstructor pipeKit;
    private static bool? optionEnabled;

    internal static bool IsEmitter(Thing thing) => thing?.PrefabName == StructureName;

    internal static void Install()
    {
        if (patches != null) return;
        patches = new Harmony(TidePlugin.ModId + ".overflow-prefab");
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Awake)),
                prefix: new HarmonyMethod(typeof(TideOverflowBuildable), nameof(PrepareClone)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ConstructionPanel), nameof(ConstructionPanel.Assign)),
                prefix: new HarmonyMethod(typeof(TideOverflowBuildable), nameof(PreparePanel)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(MultiMergeConstructor), nameof(MultiMergeConstructor.Construct)),
                prefix: new HarmonyMethod(typeof(TideOverflowBuildable), nameof(PrepareBuild)));
            if (!Application.isBatchMode)
                patches.Patch(AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.GetWorldGrid), new[] { typeof(Vector3) }),
                    postfix: new HarmonyMethod(typeof(TideOverflowPlacement), nameof(TideOverflowPlacement.Aim)));
            Prefab.OnPrefabsLoaded += OnPrefabsLoaded;
            if (Prefab.Character && Prefab.PrefabsGameObject && Prefab.Character == Prefab.Find<Thing>("Character"))
                Register(true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static void Dispose()
    {
        Prefab.OnPrefabsLoaded -= OnPrefabsLoaded;
        if (pipeKit) SetOption(pipeKit, null);
        if (emitter) emitter.HideInStationpedia = true;
        pipeKit = null;
        emitter = null;
        optionEnabled = null;
        TideOverflowPlacement.Reset();
        patches?.UnpatchSelf();
        patches = null;
    }

    private static void OnPrefabsLoaded() => Register(false);

    private static void Register(bool late)
    {
        FloorDrain drain = null;
        try
        {
            var kit = FindSource<MultiMergeConstructor>(KitName);
            drain = Prefab.Find<FloorDrain>(StructureName);
            if (!drain)
            {
                var donor = FindSource<FloorDrain>("StructureFloorDrain");
                drain = Object.Instantiate(donor, Prefab.PrefabsGameObject.transform);
                SetIdentity(drain, StructureName);
                Configure(drain, kit);
                drain.OnPrefabLoad();
                Publish(drain);
                // The prefab parent is inactive during registration. Use the authored
                // mesh bounds even if Unity hasn't updated the renderer's bounds yet.
                drain.Bounds = drain.Blueprint.GetComponent<Wireframe>().BlueprintMeshFilter.sharedMesh.bounds;
                drain.GridBounds = new GridBounds(drain);
                if (late) drain.OnAllPrefabsLoaded();
                if (Prefab.Find<FloorDrain>(StructureName) != drain)
                    throw new InvalidOperationException("Overflow drain prefab lookup failed.");
            }
            emitter = drain;
            pipeKit = kit;
            optionEnabled = null;
            Tick();
            Debug.Log("Miller's Tide registered Pop-up Overflow for the regular liquid pipe kit.");
        }
        catch (Exception error)
        {
            if (drain && !Prefab.AllPrefabs.Contains(drain)) Object.Destroy(drain.gameObject);
            Debug.LogError($"Miller's Tide overflow drain registration failed: {error}");
        }
    }

    // Keep the prefab available for loading saves and creating construction cursors.
    // Only the kit's list of choices changes when switching worlds.
    internal static void Tick()
    {
        TideOverflowPlacement.ClearInactive();
        bool enabled = WorldManager.CurrentWorldId == TidePlugin.WorldId;
        if (enabled == optionEnabled || !emitter || !pipeKit) return;
        SetOption(pipeKit, enabled ? emitter : null);
        emitter.HideInStationpedia = !enabled;
        optionEnabled = enabled;
    }

    private static void PrepareClone(Thing __instance)
    {
        if (IsEmitter(__instance)) ClearRenderers(__instance);
    }

    // A kit stack may have been cloned before the world was selected. The server
    // receives only the variant index, so its stack needs the same choice as the UI.
    private static void PreparePanel(MultiConstructor __0)
    {
        if (__0?.PrefabName == KitName)
            SetOption(__0, WorldManager.CurrentWorldId == TidePlugin.WorldId ? emitter : null);
    }

    private static bool PrepareBuild(MultiMergeConstructor __instance, int __2)
    {
        if (__instance.PrefabName != KitName) return true;
        PreparePanel(__instance);
        return (uint)__2 < (uint)__instance.Constructables.Count;
    }

    private static void SetOption(MultiConstructor kit, FloorDrain option)
    {
        if (kit?.PrefabName != KitName || kit.Constructables == null) return;
        var options = kit.Constructables;
        int index = options.FindIndex(IsEmitter);
        if (option is not null)
        {
            if (index < 0) options.Add(option);
            else if (!ReferenceEquals(options[index], option)) options[index] = option;
        }
        else if (index >= 0)
        {
            options.RemoveAt(index);
            if (kit.LastSelectedIndex == index) kit.LastSelectedIndex = 0;
            else if (kit.LastSelectedIndex > index) kit.LastSelectedIndex--;
        }
    }

    private static void Configure(FloorDrain drain, MultiMergeConstructor kit)
    {
        if (drain.OpenEnds.Count != 1 || drain.OpenEnds[0].ConnectionType != NetworkType.PipeLiquid ||
            !drain.OpenEnds[0].Transform || drain.BuildStates.Count != 1 || !kit.ToolExit)
            throw new InvalidOperationException("Expected one passive liquid inlet port and a regular pipe kit with a removal tool.");

        ConfigurePlacement(drain);
        drain.BuildingTip = "Aim at the empty cell beside an open liquid pipe. Use smart rotation to turn the cap around the inlet.";
        var port = drain.OpenEnds[0];
        port.Parent = drain;
        // Like the rear socket of a straight pipe, the marker sits inside the
        // neighbouring half-metre cell and faces back into this fitting.
        port.Transform.localPosition = Vector3.back * .344f;
        port.Transform.localRotation = Quaternion.identity;

        var stage = drain.BuildStates[0];
        stage.Tool = new ToolUse
        {
            ToolUseType = ToolUseType.Construction, ToolEntry = kit, EntryQuantity = 1,
            EntryTime = .5f, ToolExit = kit.ToolExit, ExitTime = .5f, ExitQuantity = 1
        };
        var pipe = drain.GetComponent<BoxCollider>();
        pipe.center = Vector3.back * .10f;
        pipe.size = new Vector3(.20f, .20f, .32f);
        var riser = drain.gameObject.AddComponent<BoxCollider>();
        riser.center = Vector3.up * .09f;
        riser.size = new Vector3(.21f, .22f, .21f);
        var flange = drain.gameObject.AddComponent<BoxCollider>();
        flange.center = Vector3.up * .205f;
        flange.size = new Vector3(.32f, .04f, .32f);

        var renderer = drain.GetComponent<MeshRenderer>();
        TideOverflowVisuals.SetFallbackShader(renderer.sharedMaterial ? renderer.sharedMaterial.shader : null);
        TideOverflowVisuals.CreateStructure(drain.transform);
        renderer.enabled = true;
        drain.structureRenderMode = StructureRenderMode.Standard;
        stage.Visualizer = renderer;
        drain.Blueprint = CreateBlueprint(drain.Blueprint);
        drain.Wireframe = null;
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            drain.Thumbnail = stage.Thumbnail = TideOverflowVisuals.StructureIcon();
            drain.Thumbnails = Array.Empty<Sprite>();
        }
    }

    private static void ConfigurePlacement(FloorDrain drain)
    {
        // The elbow is asymmetric. All four cap orientations around each
        // inlet face need to be distinct to the native smart rotation cycle.
        drain.PlacementType = PlacementSnap.Grid;
        drain.GridSize = SmallGrid.SmallGridSize;
        drain.GridOffset = SmallGrid.SmallGridOffset;
        drain.RotationAxis = RotationAxis.All;
        drain.AllowedRotations = AllowedRotations.All;
        drain.SetConnectionType(SmartRotate.ConnectionType.Exhaustive);
        drain.SetOpenEndsPermutation(new[] { 0, 1, 2, 3, 4, 5 });
        drain.BoundsGridRatio = .5f;
    }

    private static GameObject CreateBlueprint(GameObject donor)
    {
        var mesh = TideOverflowVisuals.CreatePlacementMesh();
        GameObject blueprint = Object.Instantiate(donor, Prefab.PrefabsGameObject.transform);
        blueprint.name = StructureName + "Blueprint";
        var wire = blueprint.GetComponent<Wireframe>();
        wire.BlueprintMeshFilter.sharedMesh = mesh;
        wire.BlueprintBounds = new Bounds(Vector3.zero, Vector3.one * SmallGrid.SmallGridSize);
        wire.WireframeEdges = new List<Edge>();
        // Outline the cap and the actual connection so the inlet is visible
        // from above as well as when viewed end-on.
        for (int i = 0; i < 16; i++)
        {
            float a = i * Mathf.PI / 8f, b = (i + 1) * Mathf.PI / 8f;
            Vector3 p = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Vector3 q = new(Mathf.Cos(b), Mathf.Sin(b), 0f);
            Vector3 socket = Vector3.back * .25f;
            wire.WireframeEdges.Add(new Edge { Point1 = socket + p * .1f, Point2 = socket + q * .1f });
            wire.WireframeEdges.Add(new Edge
            {
                Point1 = new Vector3(p.x * .165f, .21f, p.y * .165f),
                Point2 = new Vector3(q.x * .165f, .21f, q.y * .165f)
            });
            if (i % 4 == 0)
                wire.WireframeEdges.Add(new Edge { Point1 = socket + p * .1f, Point2 = p * .1f });
        }
        return blueprint;
    }
}
