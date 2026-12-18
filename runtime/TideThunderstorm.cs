using System;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using UnityEngine;

namespace MillersTide;

internal sealed class TideThunderstorm : IDisposable
{
    private const float MinimumStrikeDistance = 125f;
    private const float MaximumStrikeDistance = 335f;
    private const float SoundSpeed = 343f;
    private const float ShakeRadius = 55f;
    private const float ShakeDuration = 0.7f;
    private const float PeakShake = 0.95f;
    private const int PendingThunderLimit = 8;
    private const float MaximumAudioDelay = 4f;

    private readonly System.Random random = new();
    private readonly PendingThunder[] pendingThunder = new PendingThunder[PendingThunderLimit];
    private TideLightningVisuals lightning;
    private TideGaleLightning galeLightning;
    private Vector3 galeCenter;
    private int galeIndex = -1;
    private int galeSeed;
    private float galeAge = float.PositiveInfinity;
    private bool electricalArcs;
    private bool galeVisualsFailed;
    private TideLightningFireVisual fire;
    private TideThunderAudio thunder;
    private Vector3 strike;
    private Vector3 impactNormal;
    private TideBackdropLightning backdrop;
    private int seed;
    private float nextStrike;
    private float lastStrike = float.NegativeInfinity;
    private int pendingThunderCount;
    private bool groundedImpact;
    private bool suppressImpactFire;
    private bool listenerImpact;
    private bool active;
    private bool wasRaining;
    private bool lightningFailed;
    private bool thunderFailed;
    private bool fireFailed;
    private bool fireStarted;

    internal void Tick(Camera camera, bool raining, bool gale = false)
    {
        float now = Time.time;
        if (raining && !wasRaining)
        {
            active = true;
            nextStrike = Mathf.Max(nextStrike, now + Range(4f, 8f));
        }
        wasRaining = raining;

        Vector3 observer = camera.transform.position;
        bool electrical = raining && TideWeatherFront.Current.Electrical;
        if (electrical != electricalArcs)
        {
            electricalArcs = electrical;
            galeIndex = -1;
        }
        if ((gale || electrical) && !camera.orthographic)
            UpdateGaleLightning(camera, observer, now);
        else
        {
            galeIndex = -1;
            galeAge = float.PositiveInfinity;
        }
        TickThunder(observer, now, raining || gale);

        if (!raining || electrical || now < nextStrike)
            return;

        groundedImpact = false;
        suppressImpactFire = false;
        listenerImpact = false;
        strike = FindBackdropStrike(camera, observer);
        impactNormal = Vector3.up;
        seed = random.Next();
        backdrop = TideBackdropLightning.FromSeed(seed);
        lastStrike = now;
        QueueThunder(observer, strike, now, backdrop.ThunderGain);
        nextStrike = now + Range(18f, 42f);
    }

    private void UpdateGaleLightning(Camera camera, Vector3 observer, float now)
    {
        // Every observer sees the same discharge timing and branching. Anchor
        // its midpoint once, so turning away leaves the channel in the sky.
        var front = TideWeatherFront.Current;
        // Superstorm arcs travel the full channel every 3–6 seconds. Scale
        // the sampling clock back to seconds to preserve the echo and decay.
        double speed = electricalArcs ? 1.5d : 1d;
        TideGaleWind.LatestArc(electricalArcs ? -front.Seconds * speed : TideGaleWind.Elapsed,
            electricalArcs ? front.Seed : WorldManager.Seed, out int index, out int visualSeed, out float age);
        age /= (float)speed;
        if (index < galeIndex)
        {
            // A correction to the shared event clock must not freeze a lit
            // channel on screen or trigger another peal for the same arc.
            galeAge = float.PositiveInfinity;
            return;
        }
        galeAge = age;
        if (index == galeIndex || age >= TideGaleLightning.Duration)
            return;
        galeIndex = index;
        galeSeed = visualSeed;
        Vector3 heading = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
        if (heading.sqrMagnitude < 0.5f) heading = Vector3.forward;
        float angle = ((visualSeed >> 8) & 255) * (46f / 255f) - 23f;
        heading = Quaternion.AngleAxis(angle, Vector3.up) * heading;
        float elevation = Mathf.Lerp(23f, 32f, (visualSeed & 255) / 255f) * Mathf.Deg2Rad;
        float range = Mathf.Min(0.48f * camera.farClipPlane, 225f + ((visualSeed >> 16) & 63));
        galeCenter = observer + (heading * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation)) * range;
        QueueThunder(observer, galeCenter, now - age, 1.95f);
    }

    internal void PlayNearbyStrike(Vector3 observer, Vector3 point, Vector3 normal, int visualSeed,
        bool hitPlayer = false, bool hitListener = false, bool hitRod = false)
    {
        float now = Time.time;
        QueueThunder(observer, point, now, hitListener ? 1.15f : 1f);
        if (now == lastStrike && listenerImpact && !hitListener)
            return;
        active = true;
        groundedImpact = true;
        suppressImpactFire = hitPlayer || hitRod;
        listenerImpact = hitListener;
        strike = point;
        impactNormal = normal;
        seed = visualSeed;
        lastStrike = now;
        nextStrike = Mathf.Max(nextStrike, now + TideLightningFireVisual.Duration);
        fireStarted = false;
    }

    private void QueueThunder(Vector3 observer, Vector3 point, float now, float gain)
    {
        if (thunderFailed || TideSound.Vacuum)
            return;

        float arrival = now + Vector3.Distance(observer, point) / SoundSpeed;
        int index = pendingThunderCount;
        if (index == pendingThunder.Length)
        {
            index--;
            if (pendingThunder[index].Arrival <= arrival)
                return;
        }
        else
        {
            pendingThunderCount++;
        }

        while (index > 0 && pendingThunder[index - 1].Arrival > arrival)
        {
            pendingThunder[index] = pendingThunder[index - 1];
            index--;
        }
        pendingThunder[index] = new PendingThunder(point, arrival, gain);
    }

    private void TickThunder(Vector3 observer, float now, bool raining)
    {
        if (TideSound.Vacuum)
        {
            pendingThunderCount = 0;
            if (thunder?.IsPlaying == true)
                thunder.Stop();
            return;
        }
        if (thunderFailed || (!raining && pendingThunderCount == 0 && thunder?.IsPlaying != true))
            return;

        try
        {
            thunder ??= new TideThunderAudio();
            thunder.Poll();
            if (pendingThunderCount == 0 || now < pendingThunder[0].Arrival || !thunder.Ready)
                return;

            bool sheltered = Sheltered(observer);
            int due = 0;
            while (due < pendingThunderCount && now >= pendingThunder[due].Arrival)
            {
                PendingThunder sound = pendingThunder[due++];
                if (now - sound.Arrival <= MaximumAudioDelay)
                    thunder.Play(sound.Point, sheltered, random, Vector3.Distance(observer, sound.Point), sound.Gain);
            }

            pendingThunderCount -= due;
            Array.Copy(pendingThunder, due, pendingThunder, 0, pendingThunderCount);
        }
        catch (Exception error)
        {
            thunderFailed = true;
            pendingThunderCount = 0;
            thunder?.Dispose();
            thunder = null;
            Debug.LogWarning($"Miller's Tide thunder audio could not play. {error.Message}");
        }
    }

    internal float ShakeAt(Vector3 observer)
    {
        float age = Time.time - lastStrike;
        if (!active || !groundedImpact || age >= ShakeDuration)
            return 0f;

        float proximity = 1f - Vector3.Distance(observer, strike) / ShakeRadius;
        if (proximity <= 0f)
            return 0f;

        float decay = 1f - age / ShakeDuration;
        return PeakShake * proximity * decay * decay;
    }

    internal float SkyFlashAt(Vector3 observer, out Vector3 strikePoint)
    {
        // A close bolt and the moving cloud arc can overlap. Let the brighter
        // flash illuminate the clouds instead of hiding a fresh ground strike.
        float cloudFlash = galeAge < TideGaleLightning.Duration
            ? TideGaleLightning.EvaluateSkyFlash(galeAge, galeSeed) : 0f;
        float localFlash = 0f;
        if (active)
        {
            float duration = groundedImpact ? TideLightningVisuals.Duration : backdrop.Duration;
            float envelope = TideLightningVisuals.EvaluateSkyFlash(Time.time - lastStrike, duration, groundedImpact);
            float distance = Vector3.Distance(observer, strike);
            localFlash = envelope * Mathf.Lerp(1f, 0.72f, Mathf.InverseLerp(65f, 360f, distance));
        }
        strikePoint = cloudFlash > localFlash ? galeCenter : strike;
        return Mathf.Max(cloudFlash, localFlash);
    }

    internal void Render(Camera camera, int layer)
    {
        if (galeAge < TideGaleLightning.Duration && !galeVisualsFailed && layer >= 0)
        {
            try
            {
                galeLightning ??= new TideGaleLightning();
                galeLightning.Show(camera, layer, galeCenter, galeSeed, galeAge, electricalArcs);
            }
            catch (Exception error)
            {
                galeVisualsFailed = true;
                galeLightning?.Dispose();
                galeLightning = null;
                Debug.LogWarning($"Miller's Tide cloud lightning could not be drawn. {error.Message}");
            }
        }
        else
            galeLightning?.Hide();

        float age = Time.time - lastStrike;
        RenderStrikeFire(layer, age);
        float duration = groundedImpact ? TideLightningVisuals.Duration : backdrop.Duration;
        if (!active || lightningFailed || layer < 0 || age >= duration)
        {
            lightning?.Hide();
            return;
        }

        try
        {
            lightning ??= new TideLightningVisuals();
            lightning.Update(camera, layer, strike, seed, age, groundedImpact, impactNormal, duration);
        }
        catch (Exception error)
        {
            lightningFailed = true;
            lightning?.Dispose();
            lightning = null;
            Debug.LogWarning($"Miller's Tide lightning could not be drawn. {error.Message}");
        }
    }

    private void RenderStrikeFire(int layer, float age)
    {
        if (!active || !groundedImpact || suppressImpactFire || layer < 0 || !(age >= 0f && age < TideLightningFireVisual.Duration))
        {
            fire?.Hide();
            fireStarted = false;
            return;
        }
        if (fireStarted || fireFailed)
            return;

        try
        {
            fire ??= new TideLightningFireVisual();
            fire.Start(strike, impactNormal, seed, layer, age);
            fireStarted = true;
        }
        catch (Exception exception)
        {
            fireFailed = true;
            fire?.Dispose();
            fire = null;
            Debug.LogWarning($"Miller's Tide strike flames could not be drawn. {exception.Message}");
        }
    }

    private Vector3 FindBackdropStrike(Camera camera, Vector3 observer)
    {
        Vector3 direction = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
        if (direction.sqrMagnitude < 0.5f)
            direction = Vector3.forward;
        direction = Quaternion.AngleAxis(Range(-30f, 30f), Vector3.up) * direction;
        float reach = Mathf.Min(camera.farClipPlane * 0.7f, MaximumStrikeDistance);
        float near = Mathf.Min(MinimumStrikeDistance, reach * 0.72f);
        Vector3 origin = observer + direction * Range(near, reach);
        origin.y = Mathf.Max(observer.y + 40f, TideSchedule.SeaLevel + 220f);
        float sea = TideSchedule.SeaLevelAt(origin.x);
        // Backdrop bolts are local scenery, so they never resolve rod coverage.
        // Keep them in the sky. Only host-confirmed bolts can touch a roof.
        float surface = Physics.Raycast(origin, Vector3.down, out RaycastHit ground, origin.y - sea,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? ground.point.y : sea;
        origin.y = Mathf.Max(surface + 45f, observer.y + 18f);
        return origin;
    }

    private static bool Sheltered(Vector3 position)
    {
        var grid = GridController.World;
        return RoomController.IsRoomValid(grid?.RoomController?.GetRoom(position)) ||
            (grid != null && Cell.IsInCrewModule(new WorldGrid(position), out var cabin) && !cabin.IsOpen);
    }

    private float Range(float min, float max) => min + (max - min) * (float)random.NextDouble();

    internal void Stop()
    {
        galeIndex = -1;
        galeAge = float.PositiveInfinity;
        galeLightning?.Hide();
        active = false;
        wasRaining = false;
        nextStrike = 0f;
        lastStrike = float.NegativeInfinity;
        pendingThunderCount = 0;
        lightning?.Hide();
        fire?.Hide();
        fireStarted = false;
        thunder?.Stop();
    }

    public void Dispose()
    {
        Stop();
        galeLightning?.Dispose();
        lightning?.Dispose();
        fire?.Dispose();
        thunder?.Dispose();
    }

    private readonly struct PendingThunder
    {
        internal readonly Vector3 Point;
        internal readonly float Arrival;
        internal readonly float Gain;

        internal PendingThunder(Vector3 point, float arrival, float gain)
        {
            Point = point;
            Arrival = arrival;
            Gain = gain;
        }
    }
}
