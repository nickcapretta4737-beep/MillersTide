using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Sound;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.millerstide.overflowcheck", "Offline overflow kit check", "1.0.0")]
internal sealed class OverflowCheck : BaseUnityPlugin
{
    private string log;
    private void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        File.AppendAllText(log, "PASS " + description + "\n");
    }

    private void CheckBreaker(Assembly assembly)
    {
        Type visuals = assembly.GetType("MillersTide.TideVisuals", true);
        Type mist = assembly.GetType("MillersTide.TideWaveMist", true);
        using var shape = (IDisposable)Activator.CreateInstance(visuals, true);
        using var spray = (IDisposable)AccessTools.GetDeclaredConstructors(mist).Single(c => !c.IsStatic)
            .Invoke(new object[] { Shader.Find("Sprites/Default") ?? Shader.Find("Hidden/InternalErrorShader"), 2989 });
        float width = (float)AccessTools.Field(assembly.GetType("MillersTide.TideWaveLook", true), "HalfWidth").GetRawConstantValue();
        int columns = (int)AccessTools.Field(visuals, "WaveColumns").GetRawConstantValue();
        AccessTools.DeclaredMethod(visuals, "BuildWaveShape").Invoke(shape, new object[] { width, 0f, 180f });
        var points = (Vector3[])AccessTools.Field(visuals, "_waveVertices").GetValue(shape);
        var triangles = (int[])AccessTools.Field(visuals, "WaveIndices").GetValue(null);
        Require(triangles.Length > 0 && triangles.All(i => i >= 0 && i < points.Length) &&
            points.Where((_, i) => i % columns == 0 || i % columns == columns - 1).All(v => v.y < -5f),
            "both ends of the render mesh close underwater");
        var emitted = (System.Collections.Generic.List<Vector3>)AccessTools.Field(mist, "vertices").GetValue(spray);
        void Sample(float distance, Bounds? room)
        {
            emitted.Clear();
            var view = Activator.CreateInstance(AccessTools.Inner(mist, "View"),
                new object[] { new Vector3(0, 3, distance), Vector3.back, Vector3.left, Vector3.up, .1f, 0f, 0f });
            AccessTools.DeclaredMethod(mist, "AddBowFoam").Invoke(spray, new object[] {
                points, columns, Vector3.forward, Vector3.right, 0f, 0f, 0f, 50f, (byte)225, room, view });
        }
        Sample(60f, null);
        Require(emitted.Count > 80 && emitted.All(v => float.IsFinite(v.sqrMagnitude) && v.y < 6f),
            "low moving foam along the actual rendered front");
        var room = new Bounds(new Vector3(0, 1, 16), new Vector3(30, 20, 30));
        Sample(60f, room);
        Require(emitted.Count > 0 && !emitted.Any(room.Contains), "bow foam clips around sealed rooms");
        Sample(240f, null);
        Require(emitted.Count == 0, "close spray culled at distance");
        var viewer = new GameObject("Wave spray test");
        viewer.SetActive(false);
        var camera = viewer.AddComponent<Camera>();
        var coast = Activator.CreateInstance(assembly.GetType("MillersTide.TideOceanCoast", true), true);
        var draw = AccessTools.DeclaredMethod(mist, "Update");
        var hide = AccessTools.DeclaredMethod(mist, "Hide");
        try
        {
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector3 forward = Vector3.right * sign;
                viewer.transform.position = forward * 138f + Vector3.up * 3f;
                Vector3[] SampleView(float yaw)
                {
                    hide.Invoke(spray, null);
                    viewer.transform.rotation = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.LookRotation(-forward);
                    draw.Invoke(spray, new object[] { camera, 0, forward, 0f, 0f, 0f, 47f,
                        points, columns, .5f, .9f, null, 0f, 0f, coast, null, null });
                    return emitted.Where(v => Mathf.Abs(v.z) < 38f).ToArray();
                }
                Vector3[] straight = SampleView(0f);
                Vector3[] a = SampleView(55f), b = SampleView(-55f);
                File.AppendAllText(log, $"Spray {sign} samples {straight.Length}/{a.Length}/{b.Length} forward max {straight.Select(v => v.x * sign).DefaultIfEmpty().Max()}, missing {straight.Except(a).Count()}/{straight.Except(b).Count()}\n");
                Require(straight.Length > 0 && straight.All(v => v.x * sign < 21.01f) &&
                    straight.SequenceEqual(a) && straight.SequenceEqual(b),
                    $"mist and bow foam anchored at three camera angles for wave direction {sign}");
            }
        }
        finally { UnityEngine.Object.Destroy(viewer); }
    }

    private void CheckThrow(Assembly assembly)
    {
        // Use the real Human speed limit and dynamic Unity bodies without
        // starting the character lifecycle, a session or a network connection.
        var holder = new GameObject("Inactive wave test actor");
        holder.SetActive(false);
        var root = new GameObject("Wave test body");
        var segment = new GameObject("Wave test limb");
        try
        {
            var owner = holder.AddComponent<Assets.Scripts.Objects.Entities.Human>();
            owner.BackpackSlot = new Slot();
            var body = root.AddComponent<Rigidbody>();
            var limb = segment.AddComponent<Rigidbody>();
            owner.RagdollParts = new() { new RagdollPart(), new RagdollPart { Rigidbody = limb } };
            AccessTools.Field(typeof(Entity), "<IsRagdoll>k__BackingField").SetValue(owner, true);
            var motion = assembly.GetType("MillersTide.TidePlayerWaveMotion", true);
            var state = AccessTools.Inner(motion, "Surge");
            object surge = Activator.CreateInstance(state, true);
            void Set(string field, object value) => AccessTools.Field(state, field).SetValue(surge, value);
            Set("Owner", owner);
            Set("Body", body);
            var drive = AccessTools.DeclaredMethod(motion, "Drive");
            foreach (var dir in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
            {
                bool indoor = dir.z != 0f;
                Set("Indoor", indoor);
                Set("Direction", dir);
                Set("Speed", indoor ? 18f : 20f);
                Set("Lift", indoor ? 0f : 9f);
                Set("Range", indoor ? 9.9f : 96f);
                body.velocity = limb.velocity = -dir * 3f + Vector3.down;
                var expected = indoor ? dir * 18f + Vector3.down :
                    Vector3.ClampMagnitude(dir * 20f + Vector3.up * 9f, owner.MaxMovementSpeed);
                Require((bool)drive.Invoke(null, new object[] { surge, 0f }) &&
                    body.velocity == expected && limb.velocity == expected, $"native body and limb launch {expected}");
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(holder);
            UnityEngine.Object.Destroy(root);
            UnityEngine.Object.Destroy(segment);
        }
    }

    private void CheckAudioExit(Assembly assembly)
    {
        // This offline process never opens a world. Use a private two-slot
        // native pool and a scene owner whose normal lifecycle stays disabled.
        var template = new GameObject("Audio exit template");
        template.SetActive(false);
        var prefab = template.AddComponent<Sound.PooledAudioSource>();
        template.AddComponent<AudioSource>();
        var pool = new Audio.GameObjectPool<Sound.PooledAudioSource>("Audio exit test");
        pool.Initialize(2);
        for (int i = 0; i < 2; i++)
        {
            var item = pool.PopulateOnce(prefab);
            if (i == 0) UnityEngine.Object.DontDestroyOnLoad(item.transform.root.gameObject);
            item.GameObject = item.gameObject;
            item.Transform = item.transform;
            var voice = new GameAudioSource(item.GetComponent<AudioSource>()) { ParentPooledAudioSource = item };
            AccessTools.Field(item.GetType(), "gameAudioSource").SetValue(item, voice);
        }
        var batch = AccessTools.Field(typeof(GameManager), "<IsBatchMode>k__BackingField");
        var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
        var oldWorld = current.GetValue(null);
        var oldBatch = batch.GetValue(null);
        int oldThread = GameManager.MainThreadId;
        var release = AccessTools.DeclaredMethod(assembly.GetType("MillersTide.TideWorldAudio", true), "ReleaseOnExit");
        int lost = 0;
        void CheckLog(string message, string trace, LogType level)
        {
            if (message.StartsWith("error pooled AudioSource", StringComparison.Ordinal)) lost++;
        }
        Application.logMessageReceived += CheckLog;
        Application.quitting += () => Debug.Log("Offline test process quitting.");
        try
        {
            // Bypass the server-only early return for this synchronous check.
            GameManager.MainThreadId = Environment.CurrentManagedThreadId;
            batch.SetValue(null, false);
            for (int run = 0; run < 8; run++)
            {
                var holder = new GameObject("Audio exit owner");
                holder.SetActive(false);
                var owner = holder.AddComponent<FloorDrain>();
                owner.ThingTransform = holder.transform;
                owner.PooledAudioSources = new();
                owner.AudioSources = new();
                var fading = pool.Get();
                var idle = pool.Get();
                foreach (var item in new[] { fading, idle })
                {
                    item.transform.SetParent(holder.transform);
                    owner.PooledAudioSources.Add(item);
                    item.GameAudioSource.Parent = owner;
                }
                if (run == 0)
                {
                    owner.StopAllAudio(false);
                    Require(idle.transform.IsChildOf(holder.transform) && pool.Active == 2,
                        "native StopAllAudio leaves inactive borrowed sources on the outgoing owner");
                }
                fading.GameAudioSource.CurrentClips = new GameAudioClipsData
                    { FadeOut = true, FadeOutTime = 2f, ConcurrencyIds = new() };
                current.SetValue(null, new WorldSetting { Id = "Mars" });
                release.Invoke(null, null);
                Require(pool.Active == 2 && owner.PooledAudioSources.Count == 2, "other world audio unchanged");
                current.SetValue(null, new WorldSetting { Id = "MillerTide" });
                release.Invoke(null, null);
                release.Invoke(null, null);
                Require(pool.Active == 0 && pool.Available == 2 && owner.PooledAudioSources.Count == 0 &&
                    fading.GameAudioSource.CurrentClips == null && fading.GameAudioSource.Parent == null &&
                    idle.GameAudioSource.Parent == null && !fading.transform.IsChildOf(holder.transform) &&
                    !idle.transform.IsChildOf(holder.transform), $"returned fading and idle sources, exit {run + 1}");
                UnityEngine.Object.DestroyImmediate(holder);
                Require(fading && idle && pool.Available == 2 && lost == 0, "both emitters survived owner destruction");
            }
            Debug.Log("Offline audio exit checks complete. Closing probe.");
        }
        finally
        {
            Application.logMessageReceived -= CheckLog;
            current.SetValue(null, oldWorld);
            batch.SetValue(null, oldBatch);
            GameManager.MainThreadId = oldThread;
            UnityEngine.Object.Destroy(template);
        }
    }

    private void CheckSoilAndRodHooks(Assembly assembly)
    {
        var observer = new Harmony("offline.tidesoilcheck");
        var edit = AccessTools.DeclaredMethod(typeof(TerrainSystem.VoxelTerrain), "SetDensityWorldSpace",
            new[] { typeof(Vector3), typeof(float), typeof(RoomChangeSource), typeof(bool), typeof(bool), typeof(TerrainSystem.VoxelNodeType) });
        try
        {
            observer.Patch(edit, postfix: new HarmonyMethod(assembly.GetType("MillersTide.TidePlugin", true), "OnSoilEdit"));
            Require(Harmony.GetPatchInfo(edit).Owners.Contains(observer.Id), "native terrain removal hook");
        }
        finally { observer.UnpatchSelf(); }

        using var rod = (IDisposable)Activator.CreateInstance(assembly.GetType("MillersTide.TideLightningRodPower", true), true);
        var methods = Harmony.GetAllPatchedMethods().Where(m =>
            Harmony.GetPatchInfo(m).Owners.Any(id => id.EndsWith(".lightningrod.power"))).Select(m => m.Name).ToArray();
        Require(methods.Contains("GetGeneratedPower") && methods.Contains("ElectricityTick"), "native lightning rod power hooks");
    }

    private void Awake()
    {
        string root = Path.GetDirectoryName(Application.dataPath);
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-tide-overflow-check") ||
            !File.Exists(Path.Combine(root, "isolated-overflow-test.txt"))) return;
        log = Path.Combine(root, "result.txt");
        File.WriteAllText(log, "Starting overflow check\n");
        try
        {
            var source = Resources.Load<GameObject>("WorldEnvironment/WorldManager");
            Require(source != null, "WorldManager resource");
            var manager = source.GetComponent<WorldManager>();
            Require(manager && manager.SourcePrefabs.Count > 0, "game prefab catalog");
            var mount = new GameObject("~Prefabs");
            mount.SetActive(false);
            AccessTools.PropertySetter(typeof(Prefab), "PrefabsGameObject").Invoke(null, new object[] { mount });
            var register = AccessTools.DeclaredMethod(typeof(Prefab), "Register");
            foreach (var thing in manager.SourcePrefabs)
            {
                if (!thing || thing.name is not ("ItemKitPipeLiquid" or "StructureFloorDrain" or "ItemWrench" or
                    "ItemLiquidDrain" or "ItemKitInsulatedLiquidPipe") && !thing.name.StartsWith("StructurePipeLiquid")) continue;
                register.Invoke(null, new object[] { thing });
            }
            var kit = Prefab.Find<MultiConstructor>("ItemKitPipeLiquid");
            var drain = Prefab.Find<FloorDrain>("StructureFloorDrain");
            Require(kit && drain, "stock liquid kit and passive inlet");
            var original = kit.Constructables.ToArray();
            var assembly = Assembly.LoadFrom(Path.Combine(root, "MillersTide.dll"));
            Type TypeOf(string name) => assembly.GetType("MillersTide." + name, true);
            var build = TypeOf("TideOverflowBuildable");
            void Call(string name) => AccessTools.DeclaredMethod(build, name).Invoke(null, null);
            using var ocean = (IDisposable)Activator.CreateInstance(TypeOf("OceanIntakes"), true);
            using var flow = (IDisposable)Activator.CreateInstance(TypeOf("TidePipeOverflow"), true);
            bool Patched(Type type, string method, string suffix) =>
                Harmony.GetPatchInfo(AccessTools.DeclaredMethod(type, method))?.Owners
                    .Any(id => id.EndsWith(suffix, StringComparison.Ordinal)) == true;
            Require(Patched(typeof(FloorDrain), "DrainFromNextShell", ".intakes") &&
                Patched(typeof(FloorDrain), "OnAtmosphericTick", ".intakes") &&
                Patched(typeof(FloorDrain), "OnAtmosphericTick", ".pipeoverflow") &&
                Patched(typeof(Assets.Scripts.Atmospherics.AtmosphericsManager), "AtmosphericsNetworksTick", ".pipeoverflow"),
                "native inlet and relief hooks, including the final check before network damage");
            double limit = (double)AccessTools.PropertyGetter(TypeOf("TidePipeOverflow"), "ReliefKPa").Invoke(null, null);
            Require(Math.Abs(limit - 1000) < .01, "live pipe relief pressure " + limit + " kPa");
            using var swimming = (IDisposable)AccessTools.GetDeclaredConstructors(TypeOf("TideWaterMotion"))
                .Single(c => !c.IsStatic).Invoke(new object[] { null });
            Require(Patched(typeof(MovementController), "AddContacts", ".watermotion") &&
                Patched(typeof(GameManager), "FixedUpdate", ".watermotion") &&
                Patched(typeof(MovementController), "PhysicsUpdate", ".watermotion") &&
                Patched(typeof(DynamicThing), "ApplyLiquidFlowForce", ".watermotion") &&
                Patched(typeof(DynamicThing), "PhysicsUpdate", ".watermotion"), "native water, doorway and collision hooks");
            Call("Install");
            var onLoad = (Action)AccessTools.Field(typeof(Prefab), "OnPrefabsLoaded").GetValue(null);
            onLoad?.Invoke();
            var overflow = Prefab.Find<FloorDrain>("StructureMillerTidePipeOverflow");
            Require(overflow && overflow != drain, "separate emitter prefab");
            Require(overflow.PlacementType == PlacementSnap.Grid && overflow.RotationAxis == RotationAxis.All &&
                overflow.AllowedRotations == AllowedRotations.All &&
                overflow.GetConnectionType() == Assets.Scripts.Util.SmartRotate.ConnectionType.Exhaustive &&
                overflow.GetOpenEndsPermutation().SequenceEqual(Enumerable.Range(0, 6)), "three axes and all 24 inlet and cap orientations");
            Require(overflow.OpenEnds.Count == 1 && overflow.OpenEnds[0].Transform &&
                overflow.OpenEnds[0].ConnectionType == NetworkType.PipeLiquid &&
                Vector3.Distance(overflow.OpenEnds[0].Transform.localPosition, Vector3.back * .344f) < .0001f &&
                overflow.GetComponents<BoxCollider>().Length >= 3, "one liquid socket and body colliders");
            Require(overflow.BuildStates[0].Tool.ToolEntry == kit, "regular kit as construction material");
            var current = AccessTools.Field(typeof(WorldSetting), "<Current>k__BackingField");
            void Enter(string world)
            {
                current.SetValue(null, new WorldSetting { Id = world });
                Call("Tick");
                Call("Tick");
            }
            Enter("MillerTide");
            Require(kit.Constructables.SequenceEqual(original.Append(overflow)), "one appended variant on Miller's Tide");
            var instance = UnityEngine.Object.Instantiate(overflow, mount.transform);
            var visual = AccessTools.DeclaredMethod(TypeOf("TideOverflowVisuals"), "SetFlow");
            var lid = instance.transform.Find("Pop-up cap");
            Require(lid && instance.GetComponent<MeshFilter>().sharedMesh.name == "Overflow elbow",
                "cloned elbow and lid");
            float rest = lid.localPosition.y;
            visual.Invoke(null, new object[] { instance.transform, true, false });
            var runoff = instance.transform.Find("Overflow runoff");
            Require(Mathf.Abs(lid.localPosition.y - rest - .027f) < .0001f, "lid rises 27 mm");
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                Require(runoff && runoff.gameObject.activeSelf, "runoff on a rendering client");
            visual.Invoke(null, new object[] { instance.transform, false, true });
            Require(lid.localPosition.y > rest && (!runoff || !runoff.gameObject.activeSelf), "gas alone raises lid without runoff");
            visual.Invoke(null, new object[] { instance.transform, true, true });
            Require(lid.localPosition.y > rest, "combined release");
            visual.Invoke(null, new object[] { instance.transform, false, false });
            Require(lid.localPosition.y == rest && (!runoff || !runoff.gameObject.activeSelf), "cap reseated");
            Enter("Mars");
            Require(kit.Constructables.SequenceEqual(original), "stock variants on Mars");
            Enter("MillerTide");
            Require(kit.Constructables.Count == original.Length + 1, "no duplication on re-entry");
            Call("Dispose");
            Require(kit.Constructables.SequenceEqual(original), "stock variants on unload");
            CheckBreaker(assembly);
            CheckThrow(assembly);
            CheckSoilAndRodHooks(assembly);
            using var listener = (IDisposable)Activator.CreateInstance(TypeOf("TideNativeAudio"), true);
            Require(Patched(typeof(GameManager), "ClearGameAll", ".listener"), "audio cleanup before native world teardown");
            CheckAudioExit(assembly);
            File.AppendAllText(log, "PASS complete\n");
        }
        catch (Exception error) { File.AppendAllText(log, "FAIL " + error + "\n"); }
        finally { Application.Quit(); }
    }
}
