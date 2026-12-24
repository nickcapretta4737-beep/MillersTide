using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Motherboards;
using Assets.Scripts.Objects.Pipes;
using Assets.Scripts.Objects.Structures;
using Networks;
using Objects.Pipes;
using Objects.Rockets;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed partial class WaveImpact
{
    private readonly Dictionary<Structure, RocketNetwork> _rocketContacts = new();

    // Ordinary station batteries, cables, pipes and vents implement IRocketInternals too.
    // The native StrictlyInternal flag selects dedicated variants such as the capsule tanks.
    private static bool IsRocketHardware(Structure part, out RocketNetwork network)
    {
        network = part switch
        {
            INetworkedRocketPart hull => hull.RocketNetwork,
            IRocketInternals component => component.RocketNetwork,
            _ => null
        };
        return network != null || part is INetworkedRocketPart or IRocketInternals { StrictlyInternal: true } or
            IRocketEngine or IUmbilical or RocketCrewUmbilicalDoor or LaunchMount or RocketTower or
            RocketManufactory or RocketDataLink ||
            part.PrefabName is "StructureCrewModuleCableConnectorA" or "StructureCrewModuleCableConnectorB" or
                "StructureRocketEngine" or "StructureRocketEngineSmall" or "StructureRocketEngineTiny" ||
            IsLaunchAccess(part);
    }

    private static bool IsLaunchAccess(Structure part)
    {
        // Match the game's small-grid rear attachment and stairwell support footprint.
        if (part is AccessBridge)
            return GridController.World.Get<Structure>(new WorldGrid(part.Position - part.ThingTransform.forward))
                is RocketTower or LaunchMount;
        if (part is not Stairs { RequiresFrame: true } || part.GridBounds?._grids is not { Length: > 0 } footprint)
            return false;

        Span<Grid3> cells = stackalloc Grid3[footprint.Length];
        part.GridBounds.GetLocalGrids(part.Position - part.ThingTransform.up * part.GridSize, part.Rotation, cells);
        foreach (Grid3 cell in cells)
            if (GridController.World.Get<Structure>(new WorldGrid(cell)) is RocketTower or LaunchMount)
                return true;
        return false;
    }

    private static bool CanHitRocketHardware(Structure part, RocketNetwork network) =>
        part && !part.IsCursor && !part.IsBeingDestroyed && part.GridController == GridController.World &&
        !TideFirstLanding.IsGhost(part) &&
        !part.Indestructable && part.DamageState is not ({ Indestructable: true } or { Defend: true }) &&
        network is not ({ IsDeregistered: true } or { BeingDestroyed: true } or
            { Rocket: { BeingDestroyed: true } or { RocketState: RocketState.InSpace } });

    private bool CollectRocketContact(Structure part, Vector3 normal, float start, float end, float crestTop, bool kingTide)
    {
        if (!IsRocketHardware(part, out var network))
            return false;
        if (!CanHitRocketHardware(part, network))
            return true;

        // The grid position can still be at the mount while the craft is in flight.
        Vector3 point = network?.Rocket?.RocketState is RocketState.Launching or RocketState.Landing
            ? part.ThingTransform.TransformPoint(part.Bounds.center) : part.CenterPosition;
        float distance = Vector3.Dot(point, normal);
        if (distance > start && distance <= end && point.y < crestTop)
        {
            _rocketContacts[part] = network;
            _sweepTargets.Add((part, distance, part.ReferenceId, point));
        }
        if (part is RocketManufactory && _floodedCells.Count > 0)
            TideFloodPrinterDamage.Apply(part, GridController.World, _floodDamagedPrinterIds, kingTide);
        return true;
    }

    private void ApplyRocketHit(Structure part, RocketNetwork network, Vector3 point)
    {
        if (!CanHitRocketHardware(part, network)) return;
        // The foot is one metre below the placement pivot. Mesh centers
        // differ between mounts. Check the live earth at the central 2 m
        // cell before touching the node, crew or docked ship. A ship's hull
        // and adjacent towers still take their own contacts.
        if (part is LaunchMount && TideSoil.GroundAtFloor(new WorldGrid(part.Position)))
            return;
        if (InClosedHangar(point)) return;

        if (network != null)
        {
            // Native abandonment kills remaining seat occupants. Release them first,
            // leaving any ordinary wave injury to the player contact calculation.
            foreach (var component in network.Internals)
                if (component is Thing device && !ReleaseRocketOccupants(device))
                    return;
            foreach (var section in network.StructureList)
                if (section is Thing hull && !ReleaseRocketOccupants(hull))
                    return;

            // This suppresses network splitting, removes mounted internals and
            // deregisters the rocket on the host and peers as its last section goes.
            if (network.Rocket != null)
                network.Rocket.AbandonRocket();
            else
                network.DestroyAllInternalsAndStructures();
            return;
        }

        if (!ReleaseRocketOccupants(part))
            return;
        if (part is LaunchMount mount && mount.SpaceMapNode != null)
        {
            // Destroying a mount normally explodes a parked ship, including a dry one.
            // Let the wave test the hull independently. Flying ships retain the game's
            // launch or landing diversion when this node disappears.
            foreach (Rocket rocket in Rocket.AllRockets)
            {
                if (rocket.BeingDestroyed || rocket.CurrentNode != mount.SpaceMapNode ||
                    rocket.RocketState is not (RocketState.None or RocketState.OnLaunchMount))
                    continue;
                rocket.SetCurrentNode(null);
                rocket.RocketState = RocketState.None;
            }
        }
        OnServer.Destroy(part);
    }

    private bool ReleaseRocketOccupants(Thing member)
    {
        // Abandoning a surface rocket also tears down its installed suit lockers.
        if (member is Structure locker && TideWaveDevices.IsLocker(locker) && !TrySpillLocker(locker))
            return false;
        foreach (Slot slot in member.Slots)
        {
            if (slot.Get() is not Entity passenger)
                continue;
            if (passenger.ParentSlot != slot)
                return false;
            if (member is CrewModuleChair chair && passenger is Human pilot)
                chair.Exit(pilot);
            else
                OnServer.MoveToWorld(passenger, passenger.ThingTransform.position, passenger.ThingTransform.rotation);
            if (slot.Get() == passenger || passenger.ParentSlot != null ||
                passenger.ThingTransform.IsChildOf(member.ThingTransform))
                return false;
        }
        // Native destruction recursively deletes transform children, including
        // passengers inside nested cargo that do not occupy a direct seat slot.
        return !member.GetComponentInChildren<Entity>(true);
    }

    private static bool IsRocketConsoleBoard(DynamicThing board) =>
        board is RocketMotherboard && board.ParentSlot?.Parent is Computer computer &&
        board.ParentSlot.Get() == board && !board.IsCursor && !board.IsBeingDestroyed && CanAffectStructure(computer);

    private bool CollectRocketConsoleContact(DynamicThing board, Vector3 normal, float start, float end, float crestTop)
    {
        if (!IsRocketConsoleBoard(board))
            return false;
        Vector3 point = board.ParentSlot.Parent.CenterPosition;
        float distance = Vector3.Dot(point, normal);
        if (distance > start && distance <= end && point.y < crestTop)
            _sweepTargets.Add((board, distance, board.ReferenceId, point));
        return true;
    }

    private void ApplyRocketConsoleHit(DynamicThing board, Vector3 point)
    {
        if (InClosedHangar(point))
            return;
        OnServer.MoveToWorld(board, point, board.ThingTransform.rotation);
        if (board.ParentSlot == null)
            OnServer.Destroy(board);
    }
}
