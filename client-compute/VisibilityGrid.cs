using System;
using System.Threading.Tasks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Structures;
using Objects.Structures;
using UnityEngine;

namespace ComputeShaders;

// Low frequency visibility hints for animation only. The GPU classifies
// 32^3 cells in one dispatch. Unity calls and depth probes stay on the
// gameplay thread. The worker handles the entire dispatch and readback.
internal sealed class VisibilityGrid
{
    private const int MinQueries = 24;
    private const int DemandFrames = 6, FramesToPublish = 12 + 1;
    private const float MaxAge = .75f;
    private struct Pose
    {
        internal Vector3 Eye, Right, Up, Forward;
        internal float X, Y, Started;
        internal bool Matches(Pose next) =>
            next.Started - Started < MaxAge && (Eye - next.Eye).sqrMagnitude < .64f &&
            Vector3.Dot(Forward, next.Forward) > .998f && Vector3.Dot(Up, next.Up) > .998f &&
            Math.Abs(X - next.X) < .015f && Math.Abs(Y - next.Y) < .015f;
    }

    // No engine references. Never overwrite a grid while a reader uses it.
    private sealed class Job : IDisposable
    {
        private ComputeDevice gpu;
        internal readonly Vector4[] Args = new Vector4[15];
        internal byte[] Bytes = new byte[32768];
        internal Task Pending;
        internal void Run()
        {
            if (gpu == null)
            {
                gpu = new ComputeDevice();
                gpu.Open(1);
            }
            gpu.Run(60, 1, 128, 64, Args, Bytes);
        }
        public void Dispose() => gpu?.Dispose();
        internal void Finish(Task task)
        {
            _ = task.Exception;
            Dispose();
        }
    }

    private Job job;
    private byte[] front;
    private Pose survey, snapshot;
    private int requests, sustained, index, hits, lastHits, unused;
    private bool valid;
    private float demandStarted, nextSurvey, idleUntil, reportAt, retryAt;
    internal bool Active => valid && (lastHits > 0 || hits > 0);
    internal string Status => $"GPU visibility • {lastHits} hidden machine checks/s";

    internal bool Hidden(Vector3 position)
    {
        ++requests;
        if (!valid) return false;
        Vector3 p = position - snapshot.Eye;
        if (!(Math.Abs(p.x) < 64 && Math.Abs(p.y) < 64 && Math.Abs(p.z) < 64)) return false;
        int cell = (int)(p.x * .25f + 16) + 32 * (int)(p.y * .25f + 16) + 1024 * (int)(p.z * .25f + 16);
        if ((uint)cell >= front.Length || front[cell] == 0) return false;
        ++hits;
        return true;
    }

    internal void Tick(Camera camera, bool enabled)
    {
        int count = requests;
        requests = 0;
        if (!enabled)
        {
            if (job != null || sustained != 0 || retryAt != 0) Reset();
            return;
        }
        // Avoid probing or creating a device in sparse scenes. Requests come
        // from distant machine turns that native occlusion didn't handle.
        float now = Time.unscaledTime;
        if (now < retryAt) return;
        if (count < MinQueries) sustained = 0;
        else if (sustained < DemandFrames)
        {
            if (sustained == 0) demandStarted = now;
            ++sustained;
            // Twelve ray groups and the next frame's readback must fit
            // inside the lifetime of the first sample. Recheck without
            // touching the camera or device while frames stay too slow.
            if (sustained == DemandFrames &&
                (now - demandStarted) * FramesToPublish >= MaxAge * (DemandFrames - 1))
                sustained = 0;
        }
        if (sustained != DemandFrames)
        {
            valid = false;
            index = 0;
            if (job != null && now >= idleUntil) Reset();
            return;
        }
        idleUntil = now + 3;
        if (now >= reportAt)
        {
            // Stop spending CPU time on raycasts and GPU transfers if the
            // last two complete intervals yielded no useful hints.
            if (reportAt > 0 && front != null && hits == 0 && job?.Pending == null)
            {
                if (++unused >= 2)
                {
                    Reset();
                    retryAt = now + 5;
                    return;
                }
            }
            else unused = 0;
            lastHits = (int)(hits / Math.Max(1f, now - reportAt + 1f));
            reportAt = now + 1f;
            hits = 0;
        }
        var t = camera.transform;
        float half = Mathf.Tan(camera.fieldOfView * .00872664626f);
        var pose = new Pose { Eye = t.position, Forward = t.forward, Up = t.up, Right = t.right,
            Started = now, X = half * camera.aspect, Y = half };
        valid = front != null && snapshot.Matches(pose);
        if (job?.Pending != null)
        {
            if (!job.Pending.IsCompleted) return;
            job.Pending.GetAwaiter().GetResult();
            job.Pending = null;
            if (now - survey.Started >= MaxAge)
            {
                sustained = 0;
                return;
            }
            if (survey.Matches(pose))
            {
                var spare = front ?? new byte[32768];
                front = job.Bytes;
                job.Bytes = spare;
                snapshot = survey;
                valid = true;
            }
        }
        if (now < nextSurvey) return;
        if (index == 0)
        {
            survey = pose;
            index = -1;
            return;
        }
        // Discard a mixed camera sample. Avoid spending time on raycasts
        // when flying or turning too quickly for a useful prediction.
        if (!survey.Matches(pose) || !(half > 0f && pose.X > 0f))
        {
            if (now - survey.Started >= MaxAge) sustained = 0;
            index = 0;
            nextSurvey = now + .12f;
            return;
        }
        job ??= new Job();
        Vector4[] args = job.Args;
        if (index < 0)
        {
            index = 0;
            args[0] = survey.Right;
            args[0].w = survey.X;
            args[1] = survey.Up;
            args[1].w = survey.Y;
            args[2] = survey.Forward;
        }
        // One horizontal group of four per frame. Unknown hits never occlude.
        Vector4 depths = default;
        for (int i = 0; i < 4; ++i)
        {
            int x = (index + i) & 7, y = index >> 3;
            Vector3 ray = survey.Forward + survey.Right * ((x * (2f / 7) - 1) * survey.X)
                + survey.Up * ((y * .4f - 1) * survey.Y);
            if (Physics.Raycast(survey.Eye, ray, out var hit, 60, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) && Solid(hit.collider))
                depths[i] = Vector3.Dot(hit.point - survey.Eye, survey.Forward);
        }
        args[3 + index / 4] = depths;
        index += 4;
        if (index != 48) return;
        job.Pending = Task.Run(job.Run);
        index = 0;
        nextSurvey = Math.Max(now + .04f, survey.Started + .30f);
    }

    private static bool Solid(Collider hit)
    {
        if (!hit) return false;
        if (hit.gameObject.layer == (int)Layers.Terrain) return true;
        return Thing.TryFind(hit, out Thing part) && part is Structure wall &&
            !wall.IsCursor && !wall.IsBeingDestroyed && wall.IsStructureCompleted &&
            (wall is Frame || wall is Wall) && wall.PrefabName is
                ("StructureFrameIron" or "StructureFrame" or "StructureWall" or "StructureWallIron" or "StructureWallSteel");
    }

    internal void Reset()
    {
        if (job != null)
        {
            var old = job;
            job = null;
            if (old.Pending != null) old.Pending.ContinueWith(old.Finish, TaskScheduler.Default);
            else Task.Run(old.Dispose);
        }
        front = null;
        valid = false;
        requests = index = sustained = hits = lastHits = unused = 0;
        demandStarted = nextSurvey = idleUntil = reportAt = retryAt = 0;
    }
}
