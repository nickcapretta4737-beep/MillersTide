using System;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Serialization;
using HarmonyLib;
using UnityEngine;

namespace MillersTide;

// The host owns both the clock and the set of concrete things that arrived together.
// Only stable reference IDs survive a save. Never protect an area or a whole grid.
internal static class TideArrivalProtection
{
    internal const int MaximumSnapshotLength = 262144;
    internal const double Hours = 10d;
    private const byte Format = 1;
    private static Session current;

    private sealed class Grant
    {
        internal double Until;
        internal readonly HashSet<long> Ids = new();
    }

    private sealed class Session
    {
        // Stationeers reuses the simulation object, but rebuilds the player body on every load.
        private readonly object planet = OrbitalSimulation.System.PlayerBody;
        internal bool IsCurrent => planet != null && ReferenceEquals(planet, OrbitalSimulation.System?.PlayerBody);
        internal readonly Dictionary<ulong, Grant> Grants = new();
        internal readonly HashSet<long> Protected = new();
        internal readonly HashSet<long> Shared = new();
        internal readonly List<Arrival> Loading = new();
        internal double Phase = double.NaN;
        internal double Elapsed;
        internal double NextExpiry = double.PositiveInfinity;

        internal void Attach(Arrival arrival)
        {
            if (!Grants.TryGetValue(arrival.Client, out var grant))
            {
                if (!arrival.FirstVisit)
                    return;
                grant = new Grant { Until = Elapsed + Hours };
                Grants.Add(arrival.Client, grant);
                NextExpiry = Math.Min(NextExpiry, grant.Until);
                grant.Ids.UnionWith(Shared);
                Shared.Clear();
            }
            grant.Ids.UnionWith(arrival.Ids);
            Protected.UnionWith(grant.Ids);
        }

        internal void Tick()
        {
            var sky = OrbitalSimulation.System;
            double phase = sky.SimulationTimeSeconds;
            if (!IsCurrent || !TideSchedule.IsFinite(phase))
                return;
            // Use the signed angle of a full solar day. Miller's orbit runs backwards.
            // A pause leaves phase unchanged, a clock rewind only moves our baseline.
            if (!double.IsNaN(Phase) && phase != Phase && Grants.Count != 0)
            {
                double day = OrbitalSimulation.CalculateTimeScale(sky) * sky.DayLengthSeconds;
                double hours = (phase - Phase) * 24d / day;
                if (hours > 0d && TideSchedule.IsFinite(hours))
                    Elapsed += hours;
            }
            Phase = phase;
            if (Elapsed + 1e-9 >= NextExpiry)
            {
                NextExpiry = double.PositiveInfinity;
                var expired = new List<ulong>();
                foreach (var pair in Grants)
                {
                    if (pair.Value.Until > Elapsed + 1e-9)
                        NextExpiry = Math.Min(NextExpiry, pair.Value.Until);
                    else
                    {
                        Protected.ExceptWith(pair.Value.Ids);
                        expired.Add(pair.Key);
                    }
                }
                foreach (ulong client in expired)
                    Grants.Remove(client);
            }
            foreach (var arrival in Loading)
                Attach(arrival);
            Loading.Clear();
        }
    }

    private sealed class Arrival
    {
        internal ulong Client;
        internal bool FirstVisit;
        internal HashSet<long> Ids;
    }

    private static bool Loading => GameManager.GameState is GameState.Joining or GameState.Loading;
    private static bool Multiplayer => GameManager.RunSimulation && WorldSetting.Current?.Id == TidePlugin.WorldId &&
        (GameManager.IsBatchMode || NetworkManager.IsServer || (Loading && Settings.CurrentData.StartLocalHost));

    internal static void Register(Harmony patches)
    {
        patches.Patch(AccessTools.DeclaredMethod(typeof(Human), nameof(Human.CreateCharacter)),
            prefix: new HarmonyMethod(typeof(TideArrivalProtection), nameof(BeforeCharacter)),
            postfix: new HarmonyMethod(typeof(TideArrivalProtection), nameof(AfterCharacter)));
        patches.Patch(AccessTools.DeclaredMethod(typeof(SpawnData), nameof(SpawnData.Execute),
                new[] { typeof(Thing), typeof(Human) }),
            prefix: new HarmonyMethod(typeof(TideArrivalProtection), nameof(BeforeShared)),
            postfix: new HarmonyMethod(typeof(TideArrivalProtection), nameof(AfterShared)));
    }

    internal static void Reset() => current = null;

    private static Session World()
    {
        if (current == null || !current.IsCurrent)
            current = new Session();
        return current;
    }

    internal static void Advance()
    {
        if (current != null && current.IsCurrent &&
            (current.Grants.Count != 0 || current.Loading.Count != 0))
            current.Tick();
    }

    internal static bool Protects(Thing target)
    {
        if (current == null || (current.Protected.Count == 0 && current.Shared.Count == 0) || !target)
            return false;
        if (target is Human player)
            return RemainingHours(player.OwnerClientId, player.ReferenceId) > 0d;
        return (current.Protected.Contains(target.ReferenceId) || current.Shared.Contains(target.ReferenceId)) &&
            current.IsCurrent && Multiplayer;
    }

    // Looking at a timer must never create or renew a grant. Require both the
    // account and its actual character in this save, including after a respawn.
    internal static double RemainingHours(ulong clientId, long bodyId)
    {
        var session = current;
        if (session == null || !session.IsCurrent || !Multiplayer ||
            !session.Grants.TryGetValue(clientId, out var grant) || !grant.Ids.Contains(bodyId))
            return 0d;
        return Math.Max(0d, Math.Min(Hours, grant.Until - session.Elapsed));
    }

    // CreateCharacter registers the client after synchronously spawning the pod,
    // nested cargo and suit. Test membership before that registration.
    private static void BeforeCharacter(ulong __0, bool __3, out Arrival __state)
    {
        __state = null;
        if (!Multiplayer || OrbitalSimulation.System?.PlayerBody == null)
            return;
        bool first = !__3 && GameManager.GetClientInfo(__0) == null;
        if (!first && !Loading && !World().Grants.ContainsKey(__0))
            return;
        __state = new Arrival { Client = __0, FirstVisit = first, Ids = new HashSet<long>(ThingSpawnData.PreSpawnedThingIds) };
    }

    private static HashSet<long> SpawnedSince(HashSet<long> before)
    {
        var ids = new HashSet<long>();
        foreach (long id in ThingSpawnData.PreSpawnedThingIds)
            if (id != 0 && !before.Contains(id))
                ids.Add(id);
        return ids;
    }

    private static void AfterCharacter(Human __result, Arrival __state)
    {
        if (__state == null || !__result)
            return;
        var session = World();
        __state.Ids = SpawnedSince(__state.Ids);
        __state.Ids.Add(__result.ReferenceId);
        // A local host can spawn before either the opening night or saved clock is set.
        if (Loading)
            session.Loading.Add(__state);
        else
        {
            session.Tick();
            session.Attach(__state);
        }
    }

    private static void BeforeShared(SpawnData __instance, Thing __0, out HashSet<long> __state)
    {
        __state = null;
        if (__instance.EventType == SpawnEvent.NewWorld && __0 == null &&
            __instance.Id is "MillerTideLander" or "MillerTideStarterAutolathe" or "MillerTideBrutalCrate" or "MillerTideBrutalBrutalCrate" &&
            Multiplayer && OrbitalSimulation.System?.PlayerBody != null)
            __state = new HashSet<long>(ThingSpawnData.PreSpawnedThingIds);
    }

    private static void AfterShared(HashSet<long> __state)
    {
        if (__state == null)
            return;
        // Dedicated servers create these before the first login. A local host
        // creates them just after its first character. Only the first grant gets them.
        var session = World();
        var ids = SpawnedSince(__state);
        foreach (var grant in session.Grants.Values)
        {
            grant.Ids.UnionWith(ids);
            session.Protected.UnionWith(ids);
            return;
        }
        session.Shared.UnionWith(ids);
    }

    internal static string Capture(XmlSaveLoad.WorldData world)
    {
        var session = current;
        if (session == null || !session.IsCurrent || !GameManager.RunSimulation)
            return null;
        session.Tick();
        if (session.Shared.Count == 0 && session.Grants.Count == 0)
            return null;
        // Stationeers rebuilds its next reference ID from the saved objects. An
        // unpacked item that was consumed before saving may have its ID reused.
        var saved = new HashSet<long>();
        foreach (var thing in world.GetThings())
            if (thing != null && (session.Protected.Contains(thing.ReferenceId) || session.Shared.Contains(thing.ReferenceId)))
                saved.Add(thing.ReferenceId);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        writer.Write(Format);
        WriteIds(writer, session.Shared, saved);
        writer.Write(checked((ushort)session.Grants.Count));
        foreach (var pair in session.Grants)
        {
            writer.Write(pair.Key);
            writer.Write(Math.Min(Hours, pair.Value.Until - session.Elapsed));
            WriteIds(writer, pair.Value.Ids, saved);
        }
        if (data.Length > MaximumSnapshotLength / 4 * 3)
            throw new InvalidDataException("Too many arrival items to save.");
        return Convert.ToBase64String(data.ToArray());
    }

    private static void WriteIds(BinaryWriter writer, HashSet<long> ids, HashSet<long> saved)
    {
        var surviving = new HashSet<long>(ids);
        surviving.IntersectWith(saved);
        writer.Write(checked((ushort)surviving.Count));
        foreach (long id in surviving)
            writer.Write(id);
    }

    private static void ReadIds(BinaryReader reader, HashSet<long> ids)
    {
        int count = reader.ReadUInt16();
        for (int i = 0; i < count; i++)
        {
            long id = reader.ReadInt64();
            if (id == 0 || !ids.Add(id))
                throw new InvalidDataException();
        }
    }

    internal static void Restore(string snapshot)
    {
        var pending = current;
        current = null;
        if (!GameManager.RunSimulation || WorldSetting.Current?.Id != TidePlugin.WorldId || OrbitalSimulation.System?.PlayerBody == null)
            return;
        var session = new Session();
        if (!string.IsNullOrEmpty(snapshot))
        {
            try
            {
                if (snapshot.Length > MaximumSnapshotLength)
                    throw new InvalidDataException();
                using var data = new MemoryStream(Convert.FromBase64String(snapshot));
                using var reader = new BinaryReader(data);
                if (reader.ReadByte() != Format)
                    throw new InvalidDataException();
                ReadIds(reader, session.Shared);
                int count = reader.ReadUInt16();
                if (count != 0 && session.Shared.Count != 0)
                    throw new InvalidDataException();
                for (int i = 0; i < count; i++)
                {
                    ulong client = reader.ReadUInt64();
                    double left = reader.ReadDouble();
                    if (!(left > 0d && left <= Hours) || session.Grants.ContainsKey(client))
                        throw new InvalidDataException();
                    var grant = new Grant { Until = left };
                    ReadIds(reader, grant.Ids);
                    if (session.Protected.Overlaps(grant.Ids))
                        throw new InvalidDataException();
                    session.Grants.Add(client, grant);
                    session.Protected.UnionWith(grant.Ids);
                    session.NextExpiry = Math.Min(session.NextExpiry, left);
                }
                if (data.Position != data.Length)
                    throw new InvalidDataException();
            }
            catch (Exception e) when (e is FormatException or InvalidDataException or EndOfStreamException)
            {
                Debug.LogWarning("Miller's Tide ignored invalid arrival protection data.");
                session = new Session();
            }
        }
        if (pending != null && pending.IsCurrent)
            session.Loading.AddRange(pending.Loading);
        session.Tick();
        current = session;
    }
}
