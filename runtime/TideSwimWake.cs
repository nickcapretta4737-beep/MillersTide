using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

internal sealed class TideSwimWake : IDisposable
{
    private const int Swimmers = 8, PerSwimmer = TideSwimWakeGeometry.Limit / Swimmers;
    private const float Range = 24f;
    private struct Track
    {
        internal long Id;
        internal int Frame, Next;
        internal Room Room;
        internal bool FirstPerson, LeftStep;
        internal TideSwimWakeMotion Motion;
    }

    private struct Pulse
    {
        internal TideWakeKind Kind;
        internal Vector3 Source, Direction;
        internal Grid3 Cell;
        internal bool Native;
        internal float Strength;
        internal int Seed;
        internal double Start, LastWet;
    }

    private readonly Track[] tracks = new Track[Swimmers];
    private readonly Pulse[] pulses = new Pulse[TideSwimWakeGeometry.Limit];
    private readonly Dictionary<Grid3, bool> wetEdges = new(128);
    private GridController world;
    private TideSwimWakeGeometry batch;
    private Texture2D atlas;
    private Material material;
    private Mesh mesh;
    private bool unavailable;
    private int lastFrame = -1;

    internal void Update(Camera camera, int layer, TideVisuals ocean, TideLiquidMotion liquid)
    {
        if (unavailable) return;
        if (!camera || camera.orthographic || layer < 0 || GameManager.IsBatchMode ||
            GameManager.GameState != GameState.Running || WorldManager.IsGamePaused ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || GridController.World?.RoomController == null)
        {
            Hide();
            return;
        }
        try
        {
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            if (!ReferenceEquals(world, GridController.World) || frame != lastFrame + 1 || Time.deltaTime >= .25f)
                Hide();
            lastFrame = frame;
            world = GridController.World;
            double now = Time.timeAsDouble;
            Transform view = camera.transform;
            Vector3 eye = view.position;
            TideLiquidSurface surface = liquid?.WakeSurface;
            wetEdges.Clear();
            foreach (var human in Human.AllHumans)
            {
                if (!human || human.IsDead || human.IsBeingDestroyed || human.ParentSlot != null ||
                    human.GridController != world || !human.MasterCollider ||
                    !human.IsLocalPlayer && human.OrganBrain?.IsOnline == false) continue;
                Bounds body = human.MasterCollider.bounds;
                if (!(body.size.y > .1f && (body.center - eye).sqrMagnitude < Range * Range)) continue;
                int slot = Slot(human, frame);
                if (slot >= 0) SamplePlayer(human, slot, body, eye, ocean, surface, now);
            }
            for (int i = 0; i < tracks.Length; i++)
                if (tracks[i].Frame != frame) tracks[i] = default;

            bool drawing = false;
            foreach (ref Pulse pulse in pulses.AsSpan())
            {
                if (pulse.Kind == TideWakeKind.None) continue;
                float seconds = (float)(now - pulse.Start);
                float age = seconds / (pulse.Kind is TideWakeKind.Trail or TideWakeKind.Step ? .77f : 1.08f);
                Vector3 point = pulse.Source;
                bool wet = pulse.Native
                    ? surface != null && surface.WakeHeight(world, frame, pulse.Cell, point.x, point.z, out point.y)
                    : OceanHeight(ocean, ref point);
                if (!(age >= 0f && age < 1f) || (!wet && now - pulse.LastWet > .10d))
                {
                    pulse = default;
                    continue;
                }
                // Don't paint dry cells or erase a whole wake for a single
                // missed liquid draw. Age keeps advancing during that gap.
                if (!wet) continue;
                pulse.LastWet = now;
                if ((point - eye).sqrMagnitude > Range * Range) continue;
                if (!drawing)
                {
                    if (!mesh) Initialize();
                    float light = OrbitalSimulation.IsValid ? TideDayCycle.DaylightAt(OrbitalSimulation.WorldSunVector.y) : .6f;
                    batch.Begin(eye, view.right, view.up, light, Mathf.Clamp(Mathf.Abs(WorldManager.WorldGravity), 4f, 30f));
                    drawing = true;
                }
                var patch = new TideSwimWakeSurface(world, ocean, pulse.Native ? surface : null, frame,
                    pulse.Native ? pulse.Cell : OceanCell(point), point.y, wetEdges);
                batch.Add(patch, pulse.Source, pulse.Direction, pulse.Kind, pulse.Strength, seconds, age, pulse.Seed);
            }
            if (drawing && batch.IndexCount > 0) Draw(camera, layer);
        }
        catch (Exception error)
        {
            Dispose();
            Debug.LogWarning("Miller's Tide disabled swimmer wakes for this session. " + error);
        }
    }

    // Always reserve slot zero for the owner, even in a crowded airlock.
    private int Slot(Human player, int frame)
    {
        if (player.IsLocalPlayer) return 0;
        int free = -1;
        for (int i = 1; i < tracks.Length; i++)
        {
            if (tracks[i].Id == player.ReferenceId) return i;
            if (tracks[i].Frame < frame - 1) free = i;
        }
        return free;
    }

    private void SamplePlayer(Human player, int slot, Bounds body, Vector3 eye, TideVisuals ocean,
        TideLiquidSurface liquid, double now)
    {
        Vector3 center = body.center;
        var grid = new WorldGrid(center);
        if (Cell.IsInCrewModule(grid, out var cabin) && !cabin.IsOpen) return;
        var rooms = world.RoomController;
        Room room = rooms.GetRoom(grid);
        bool sameRoom = ReferenceEquals(room, rooms.GetRoom(player.WorldGrid) ?? player.Room ?? room);

        // The local camera is the point where fog clears, even when the
        // animator culls the helmet. Other players use the animated head.
        Transform bone = player.HeadBone;
        Vector3 head = bone ? bone.position + Vector3.up * .09f : default;
        bool firstPerson = player.IsLocalPlayer && !CameraController.IsThirdPerson && (eye - center).sqrMagnitude < 4f;
        ref Track track = ref tracks[slot];
        if (track.Id != player.ReferenceId || track.Frame != lastFrame - 1 || !ReferenceEquals(track.Room, room) ||
            track.FirstPerson != firstPerson)
            track = new Track { Id = player.ReferenceId, Room = room, FirstPerson = firstPerson };
        if (firstPerson)
            head = eye;
        else if (!bone || !((head - center).sqrMagnitude < body.extents.sqrMagnitude + .5f))
            head = new Vector3(center.x, body.max.y - .12f, center.z);

        float feet = body.min.y;
        float ceiling = Mathf.Max(head.y, body.max.y) + .6f;
        Vector3 point = center;
        if (!sameRoom || !TrySurface(ref point, room, feet, ceiling, ocean, liquid, out Grid3 cell, out bool native))
        {
            // Keep a stalled stride, but don't reserve scarce remote slots
            // for dry spectators standing along the shore.
            if (track.Motion.MissSurface(Time.deltaTime)) track.Frame = lastFrame;
            return;
        }
        track.Frame = lastFrame;
        if (Mathf.Abs(head.y - point.y) < .55f)
        {
            // A leaning helmet must not borrow a surface across a wall.
            var patch = new TideSwimWakeSurface(world, ocean, native ? liquid : null, lastFrame,
                native ? cell : OceanCell(point), point.y, wetEdges);
            if (patch.Sample(head.x, head.z, out float level) && Mathf.Abs(level - point.y) < .28f)
            {
                point = new Vector3(head.x, level, head.z);
                if (native) cell = new WorldGrid(new Vector3(head.x, cell.ToVector3().y, head.z)).Value;
            }
        }
        TideWakeKind kind = track.Motion.Advance(center, feet, head.y, point.y, native, Time.deltaTime,
            out Vector3 direction, out float strength);
        if (kind == TideWakeKind.None) return;
        if (kind == TideWakeKind.Step)
        {
            var patch = new TideSwimWakeSurface(world, ocean, native ? liquid : null, lastFrame,
                native ? cell : OceanCell(point), point.y, wetEdges);
            point = patch.Footfall(point, direction, track.LeftStep);
            track.LeftStep = !track.LeftStep;
            if (native) cell = new WorldGrid(new Vector3(point.x, cell.ToVector3().y, point.z)).Value;
        }
        if (!native) ocean.SampleWake(point, strength);
        int index = slot * PerSwimmer + track.Next;
        track.Next = (track.Next + 1) % PerSwimmer;
        pulses[index] = new Pulse { Kind = kind, Source = point, Cell = cell, Direction = direction,
            Strength = strength, Native = native, Start = now, LastWet = now, Seed = lastFrame ^ (int)player.ReferenceId };
    }

    private bool TrySurface(ref Vector3 p, Room room, float feet, float ceiling, TideVisuals ocean,
        TideLiquidSurface liquid, out Grid3 cell, out bool native)
    {
        cell = default;
        native = false;
        // Keep a little dry travel above the surface to measure landing speed.
        bool sea = room == null && OceanHeight(ocean, ref p) && p.y >= feet - .5f && p.y <= ceiling;
        if (liquid == null) return sea;
        Grid3 key = new WorldGrid(new Vector3(p.x, feet + .01f, p.z)).Value;
        for (int i = 0; i < 3 && key.ToVector3().y - 1f < ceiling; ++i, key += Grid3.Up)
        {
            if (!liquid.WakeHeight(world, lastFrame, key, p.x, p.z, out float top) ||
                top < feet - .5f || top > ceiling || native && top < p.y ||
                // At a shoreline a thin film of actual liquid can flicker
                // in and out of the ocean mesh. Prefer the persistent sea
                // until that film has its own visibly raised surface.
                sea && !native && top <= p.y + .02f ||
                !ReferenceEquals(world.RoomController.GetRoom(key), room)) continue;
            p.y = top;
            cell = key;
            native = true;
        }
        return sea || native;
    }

    private static Grid3 OceanCell(Vector3 p) => new WorldGrid(p - Vector3.up * .01f).Value;

    private bool OceanHeight(TideVisuals ocean, ref Vector3 point) =>
        ocean != null && ocean.TryRainSurface(point.x, point.z, out point.y, out _) &&
        !RoomController.IsRoomValid(world.RoomController.GetRoom(OceanCell(point))) && ocean.WaveDepthAt(point) < .04f;

    private void Initialize()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing transparent sprite shader.");
        const string name = "Miller's Tide swimmer wakes";
        const int size = TideSwimWakeGeometry.Resolution;
        atlas = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear, anisoLevel = 4
        };
        atlas.SetPixels32(TideSwimWakeGeometry.CreateAtlas());
        atlas.Apply(true, true);
        material = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave,
            mainTexture = atlas, renderQueue = (int)RenderQueue.Transparent + 3 };
        mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        batch = new TideSwimWakeGeometry();
    }

    private void Draw(Camera camera, int layer)
    {
        if (mesh.vertexCount > batch.Vertices) mesh.SetTriangles(Array.Empty<int>(), 0, calculateBounds: false);
        mesh.SetVertices(batch.Points, 0, batch.Vertices, MeshUpdateFlags.DontRecalculateBounds);
        mesh.SetUVs(0, batch.UV, 0, batch.Vertices);
        mesh.SetColors(batch.Colors, 0, batch.Vertices);
        mesh.SetTriangles(batch.Indices, 0, batch.IndexCount, 0);
        Graphics.DrawMesh(mesh, Matrix4x4.identity, material, layer, camera, 0, null, ShadowCastingMode.Off,
            false, null, LightProbeUsage.Off);
    }

    internal void Hide()
    {
        if (lastFrame < 0) return;
        Array.Clear(tracks, 0, tracks.Length);
        Array.Clear(pulses, 0, pulses.Length);
        world = null;
        lastFrame = -1;
    }

    public void Dispose()
    {
        Hide();
        if (mesh) Object.Destroy(mesh);
        if (material) Object.Destroy(material);
        if (atlas) Object.Destroy(atlas);
        mesh = null;
        material = null;
        atlas = null;
        batch = null;
        unavailable = true;
    }
}
