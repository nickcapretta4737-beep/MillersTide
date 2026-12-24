using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.UI;
using Assets.Scripts.Util;
using HarmonyLib;
using Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static MillersTide.TideLightningRodBuildable;
using Stage = MillersTide.TideLunarDefenseMesh.Stage;

namespace MillersTide;

internal sealed partial class TideLunarDefense : IDisposable
{
    private readonly Harmony patches = new(TidePlugin.ModId + ".lunar-defense");
    private static readonly Bounds Hull = new(new Vector3(.09f, -.44f, 0), new Vector3(1.78f, 1.12f, 1.6f));
    private static readonly Grid3[] PortCells = { new(CableCell + Vector3.back * SmallGrid.SmallGridSize) };

    internal TideLunarDefense()
    {
        try
        {
            patches.Patch(AccessTools.DeclaredMethod(typeof(Thing), nameof(Thing.Awake)),
                prefix: new HarmonyMethod(typeof(TideLunarDefense), nameof(PrepareClone)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.GetLocalSmallGridBounds)),
                postfix: new HarmonyMethod(typeof(TideLunarDefense), nameof(SocketCell)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Structure), nameof(Structure.UpdateStateVisualizer)),
                postfix: new HarmonyMethod(typeof(TideLunarDefense), nameof(ShowWreck)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ElectronicsPrinter), nameof(ElectronicsPrinter.RefreshDynamicThings)),
                postfix: new HarmonyMethod(typeof(TideLunarDefense), nameof(FilterMenu)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Device), nameof(Device.CanConstruct)),
                prefix: new HarmonyMethod(typeof(TideLunarDefense), nameof(Preview)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(MultiConstructor), nameof(MultiConstructor.Construct),
                new[] { typeof(Grid3), typeof(Quaternion), typeof(int), typeof(Item), typeof(bool), typeof(ulong), typeof(int) }),
                prefix: new HarmonyMethod(typeof(TideLunarDefense), nameof(UseKit)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(Constructor), nameof(Constructor.SpawnConstruct)),
                prefix: new HarmonyMethod(typeof(TideLunarDefense), nameof(Spawn)));
            patches.Patch(AccessTools.DeclaredMethod(typeof(ConstructionCreationMessage), nameof(ConstructionCreationMessage.Process)),
                prefix: new HarmonyMethod(typeof(TideLunarDefense), nameof(Receive)));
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

    public void Dispose()
    {
        Prefab.OnPrefabsLoaded -= OnPrefabsLoaded;
        patches.UnpatchSelf();
    }

    // Only filter the printer's own selection after native validation. Keep
    // global recipe and prefab indices stable across saves and network joins.
    private static void FilterMenu(List<DynamicThing> ____validDynamicThings)
    {
        if (WorldManager.CurrentWorldId != TidePlugin.WorldId)
            ____validDynamicThings?.RemoveAll(item => item && item.PrefabName == KitName);
    }

    private static void PrepareClone(Thing __instance)
    {
        if (__instance.PrefabName is StructureName or KitName) ClearRenderers(__instance);
    }

    private static void SocketCell(Structure __instance, ref object __result)
    {
        if (__instance.PrefabName == StructureName) __result = PortCells;
    }

    private static void ShowWreck(Structure __instance)
    {
        if (__instance.PrefabName != StructureName || __instance.IsCursor) return;
        var wreck = __instance.BrokenBuildStates[0].BuildState.Visualizer;
        if (!wreck) return;
        bool visible = __instance.CurrentBuildStateIndex == -1;
        if (wreck.gameObject.activeSelf != visible) wreck.gameObject.SetActive(visible);
        if (visible) wreck.enabled = true;
    }

    private static void OnPrefabsLoaded() => Register(false);

    private static void Register(bool late)
    {
        if (Prefab.Find<Thing>(StructureName) || Prefab.Find<Thing>(KitName)) return;
        PassiveSpeaker laser = null;
        MultiConstructor kit = null;
        try
        {
            // This native single-input Device consumes UsedPower via AssessPower.
            // The clone exposes no speaker data/audio connection.
            var parent = Prefab.PrefabsGameObject.transform;
            laser = Object.Instantiate(FindSource<PassiveSpeaker>("PassiveSpeaker"), parent);
            kit = Object.Instantiate(FindSource<MultiConstructor>("ItemSteelFrames"), parent);
            SetIdentity(laser, StructureName);
            SetIdentity(kit, KitName);
            kit.Constructables = new List<Structure> { laser };
            kit.LastSelectedIndex = 0;
            kit.RecipeTier = MachineTier.TierOne;
            Configure(laser, kit, FindSource<Structure>("StructureFrame"));
            foreach (var renderer in kit.GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = true;
            TideLunarDefenseVisuals.Kit(kit.transform);
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                laser.Thumbnail = TideLunarDefenseVisuals.Icon(false);
                kit.Thumbnail = TideLunarDefenseVisuals.Icon(true);
                laser.Thumbnails = kit.Thumbnails = Array.Empty<Sprite>();
                foreach (var state in laser.BuildStates) state.Thumbnail = laser.Thumbnail;
                laser.BrokenBuildStates[0].BuildState.Thumbnail = laser.Thumbnail;
            }
            laser.OnPrefabLoad();
            kit.OnPrefabLoad();
            Publish(laser);
            Publish(kit);
            laser.Bounds = Hull;
            laser.GridBounds = new GridBounds(laser);
            if (late)
            {
                laser.OnAllPrefabsLoaded();
                kit.OnAllPrefabsLoaded();
            }
            if (Prefab.Find<PassiveSpeaker>(StructureName) != laser || Prefab.Find<MultiConstructor>(KitName) != kit)
                throw new InvalidOperationException("Lunar Defense Laser failed native prefab lookup.");
            Debug.Log("Miller's Tide registered the Lunar Defense Laser and its Electronics Printer kit.");
        }
        catch (Exception error)
        {
            if (laser && !Prefab.AllPrefabs.Contains(laser)) Object.Destroy(laser.gameObject);
            if (kit && !Prefab.AllPrefabs.Contains(kit)) Object.Destroy(kit.gameObject);
            Debug.LogError($"Miller's Tide lunar laser registration failed: {error}");
        }
    }

    private static void Configure(PassiveSpeaker laser, MultiConstructor kit, Structure frame)
    {
        laser.UsedPower = Watts;
        laser.Indestructable = false;
        laser.structureRenderMode = StructureRenderMode.Standard;
        laser.RenderUsingTerrainLod = false;
        laser.BuildingTip = "Snap a floor cable between the orange clips on the arrow side. Supply 500 W and press the orange switch above it. Protects 25 m on the moon.";
        laser.tag = frame.tag;
        laser.PlacementType = frame.PlacementType;
        laser.GridSize = frame.GridSize;
        laser.GridOffset = frame.GridOffset;
        foreach (string name in new[] { "_useAxisIndependentGridSnapping", "_gridSize3d", "_gridOffset3d" })
        {
            var field = AccessTools.Field(typeof(Structure), name);
            field.SetValue(laser, field.GetValue(frame));
        }
        laser.StructureCollisionType = CollisionType.BlockGrid;
        laser.DualRegister = true;
        laser.BlueprintOrientVector = Vector3.zero;
        laser.RotationAxis = RotationAxis.Y;
        laser.AllowedRotations = AllowedRotations.Wall;
        laser.SetConnectionType(SmartRotate.ConnectionType.FlatExhaustive);
        laser.SetOpenEndsPermutation(new[] { 0, 1, 2, 3 });
        laser.ForceGridBounds = new List<Grid3> { Grid3.zero };
        laser.HasDataConnection = false;

        // Clear the cloned speaker before building the three stages. No native
        // prefab, material, interaction or socket is modified.
        laser.BaseAnimator = null;
        foreach (var collider in laser.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        var renderers = laser.GetComponentsInChildren<Renderer>(true);
        TideLunarDefenseVisuals.Fallback = renderers.SelectMany(r => r.sharedMaterials)
            .FirstOrDefault(m => m && m.shader)?.shader;
        foreach (var renderer in renderers)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            Object.DestroyImmediate(renderer);
            if (filter) Object.DestroyImmediate(filter);
        }
        var port = FindSource<RadioscopicThermalGenerator>("StructureRTG").OpenEnds
            .First(p => p.Transform && p.Collider && (p.ConnectionType & NetworkType.Power) != 0);
        var input = CreatePort(laser, port, "Laser input", CableCell, Vector3.back,
            NetworkType.Power, ConnectionRole.Input);
        // Position the hint and hitbox in the port's inward-facing space.
        // Moving the Connection itself to the visible gland would break turns.
        var contact = CableContact(SmallGrid.SmallGridSize);
        var socket = new Vector3(0, contact.y - CableCell.y, CableCell.z - contact.z);
        if (input.HelperRenderer) input.HelperRenderer.transform.localPosition = socket;
        var socketHit = (BoxCollider)input.Collider;
        socketHit.center = socket + Vector3.up * .03f + Vector3.back * .045f;
        socketHit.size = new Vector3(.19f, .12f, .17f);
        laser.OpenEnds = new List<Connection> { input };
        var torch = FindSource<Item>("ItemWeldingTorch");
        var steel = FindSource<Item>("ItemSteelSheets");
        var grinder = FindSource<Item>("ItemAngleGrinder");
        var cutters = FindSource<Item>("ItemWireCutters");
        var data = TideLunarDefenseVisuals.LoadTurret();
        laser.BuildStates = new List<BuildState>
        {
            Build(laser, data, Stage.Frame, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = kit, EntryQuantity = 1, EntryTime = 1f,
                ToolExit = FindSource<Item>("ItemWrench"), ExitTime = 2f
            }),
            Build(laser, data, Stage.Housing, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = torch, ToolEntry2 = steel, EntryQuantity2 = 4,
                EntryTime = 4f, ToolExit = grinder, ExitTime = 3f
            }),
            Build(laser, data, Stage.Ready, new ToolUse
            {
                ToolUseType = ToolUseType.Construction, ToolEntry = cutters, ToolEntry2 = FindSource<Item>("ItemCableCoil"),
                EntryQuantity2 = 4, EntryTime = 3f, ToolExit = cutters, ExitTime = 2f
            })
        };
        laser.BrokenBuildStates = new List<BrokenBuildState>
        {
            new() { BuildState = Build(laser, data, Stage.Wreck, new ToolUse
                { ToolUseType = ToolUseType.Construction, ToolExit = grinder, ExitTime = 3f }) }
        };
        laser.RepairTools = new ToolBasic { ToolEntry = torch, ToolEntry2 = steel, EntryQuantity2 = 1, EntryTime = 2f };
        var ready = laser.BuildStates[2];
        if (!GameManager.IsBatchMode && !Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            TideLunarDefenseVisuals.AddIndicator(laser, ready.Visualizer);
        ready.LinkedGameObjects.Add(input.Transform.gameObject);
        ready.Colliders.Add(input.Collider);
        var button = new GameObject("Laser enable") { layer = laser.gameObject.layer };
        button.transform.SetParent(ready.Visualizer.transform, false);
        button.transform.localPosition = Switch;
        var hit = button.AddComponent<BoxCollider>();
        hit.size = new Vector3(.24f, .14f, .09f);
        ready.Colliders.Add(hit);
        laser.Interactables = new List<Interactable>
        {
            Interaction(laser, InteractableType.OnOff, hit),
            Interaction(laser, InteractableType.Powered, null)
        };
        // Replace the donor's serialized Has*State flags as well as its pointers.
        // Device.GetUsedPower checks OnOff before reserving a network load.
        laser.CacheStates(cacheInteractables: true);
        if (!laser.HasPowerState || !laser.HasOnOffState)
            throw new InvalidOperationException("Laser switch and power states did not register.");
        laser.Blueprint = Blueprint(frame.Blueprint, ready.Visualizer.GetComponent<MeshFilter>().sharedMesh);
        laser.Wireframe = null;
    }

    private static Interactable Interaction(Structure parent, InteractableType type, Collider hit)
    {
        var template = FindSource<Structure>("StructureWallLight").Interactables.First(i => i.Action == type);
        if (hit && template.Collider)
        {
            hit.gameObject.layer = template.Collider.gameObject.layer;
            hit.gameObject.tag = template.Collider.gameObject.tag;
            hit.isTrigger = template.Collider.isTrigger;
        }
        return new Interactable
        {
            Parent = parent, Action = type, Collider = hit, Layer = template.Layer,
            StringKey = template.StringKey, StringHash = template.StringHash, ActionName = template.ActionName,
            JoinInProgressSync = true, CanKeyInteract = template.CanKeyInteract, KeyMap = template.KeyMap
        };
    }

    private static BuildState Build(Structure laser, TideLunarDefenseMesh data, Stage stage, ToolUse tool)
    {
        var model = TideLunarDefenseVisuals.Create(laser.transform, stage, data);
        model.SetActive(stage == Stage.Ready);
        var colliders = new List<Collider>();
        void Box(Vector3 center, Vector3 size)
        {
            var box = model.AddComponent<BoxCollider>();
            box.size = size;
            box.center = center;
            colliders.Add(box);
        }
        // Keep the base collider behind the controls. The former full-cell
        // box intercepted clicks on the cable and switch from the front.
        Box(new(0, -.90f, 0), new(1.33f, .20f, 1.04f));
        if (stage != Stage.Wreck) Box(new(0, -.715f, 0), new(.69f, .215f, .69f));
        if (stage is Stage.Housing or Stage.Ready)
        {
            Box(new(0, -.84f, .59f), new(.34f, .32f, .18f));
            Box(new(0, -.32f, 0), new(.80f, .56f, .59f));
            Box(new(-.41f, -.17f, 0), new(.48f, .54f, 1.43f));
        }
        if (stage == Stage.Ready) Box(new(.68f, -.315f, 0), new(.57f, .26f, .30f));
        var state = new BuildState
        {
            Tool = tool, DamagedBuildState = stage == Stage.Wreck, RenderMode = BuildStateRenderMode.OnMyState,
            Visualizer = model.GetComponent<MeshRenderer>(), LinkedGameObjects = new List<GameObject> { model },
            ColliderMode = BuildStateColliders.This, Colliders = colliders, TemperatureRadiationFactor = .5f
        };
        AccessTools.Field(typeof(BuildState), "initialDrawData").SetValue(state, new DrawData { materials = Array.Empty<Material>() });
        return state;
    }

    private static GameObject Blueprint(GameObject donor, Mesh mesh)
    {
        var preview = Object.Instantiate(donor, Prefab.PrefabsGameObject.transform);
        preview.name = StructureName + "Blueprint";
        var wire = preview.GetComponent<Wireframe>();
        var filter = wire.BlueprintMeshFilter;
        filter.transform.SetParent(preview.transform, false);
        filter.transform.localPosition = Vector3.zero;
        filter.transform.localRotation = Quaternion.identity;
        filter.transform.localScale = Vector3.one;
        filter.sharedMesh = Object.Instantiate(mesh);
        wire.BlueprintTransform = filter.transform;
        wire.BlueprintBounds = Hull;
        wire.WireframeEdges = new List<Edge>();
        void Outline(Vector3 center, Vector3 half)
        {
            Vector3 Corner(int i) => center + new Vector3((i & 1) == 0 ? -half.x : half.x,
                (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
            for (int i = 0; i < 8; i++)
                for (int axis = 1; axis <= 4; axis <<= 1)
                    if ((i & axis) == 0)
                        wire.WireframeEdges.Add(new Edge { Point1 = Corner(i), Point2 = Corner(i | axis) });
        }
        Outline(new(0, -.90f, 0), new(.78f, .10f, .78f));
        Outline(new(-.13f, -.26f, 0), new(.53f, .37f, .71f));
        Outline(new(.68f, -.315f, 0), new(.285f, .13f, .15f));
        Outline(new(0, -.84f, .63f), new(.17f, .16f, .12f));
        MarkCableDirection(wire.WireframeEdges);
        return preview;
    }
}
