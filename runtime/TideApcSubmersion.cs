using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;
using Objects.Structures;
using UnityEngine;

namespace MillersTide;

internal sealed class TideApcSubmersion : IDisposable
{
    private const float InteriorInset = 0.005f;
    private const float SeamTolerance = 0.015f;
    private readonly Harmony patches = new(TidePlugin.ModId + ".apcSubmersion");

    internal TideApcSubmersion()
    {
        var tick = AccessTools.DeclaredMethod(typeof(ElectricalInputOutput), "OnSubmergeableTick")
            ?? throw new MissingMethodException("Stationeers' electrical submersion tick could not be found.");
        try
        {
            patches.Patch(tick, transpiler: new HarmonyMethod(typeof(TideApcSubmersion), nameof(UseRoomSidePorts)));
        }
        catch
        {
            patches.UnpatchSelf();
            throw;
        }
    }

    private static IEnumerable<CodeInstruction> UseRoomSidePorts(IEnumerable<CodeInstruction> instructions)
    {
        var nativeCheck = AccessTools.DeclaredMethod(typeof(AtmosphereHelper),
            nameof(AtmosphereHelper.IsSubmerged), new[] { typeof(Vector3) });
        var resolve = AccessTools.DeclaredMethod(typeof(TideApcSubmersion), nameof(ResolvePortPosition));
        var filter = AccessTools.DeclaredMethod(typeof(TideApcSubmersion), nameof(IsPortSubmerged));
        var input = AccessTools.DeclaredField(typeof(ElectricalInputOutput), nameof(ElectricalInputOutput.InputConnection));
        var output = AccessTools.DeclaredField(typeof(ElectricalInputOutput), nameof(ElectricalInputOutput.OutputConnection));
        if (nativeCheck == null || resolve == null || filter == null || input == null || output == null)
            throw new MissingMethodException("Stationeers' electrical port liquid check could not be found.");

        var result = new List<CodeInstruction>();
        var checkedPorts = new HashSet<FieldInfo>();
        FieldInfo port = null;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.LoadsField(input))
                port = input;
            else if (instruction.LoadsField(output))
                port = output;

            if (instruction.Calls(nativeCheck))
            {
                if (port == null || !checkedPorts.Add(port))
                    throw new InvalidOperationException("Stationeers changed the electrical terminal liquid checks.");

                var loadDevice = new CodeInstruction(OpCodes.Ldarg_0);
                loadDevice.labels.AddRange(instruction.labels);
                instruction.labels.Clear();
                result.Add(loadDevice);
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Ldfld, port));
                result.Add(new CodeInstruction(OpCodes.Call, resolve));
                // Let the native dry branch clear each terminal's counter and update the shared sparks flag.
                result.Add(instruction);
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Call, filter));
                port = null;
                continue;
            }
            result.Add(instruction);
        }

        if (checkedPorts.Count != 2)
            throw new InvalidOperationException("Stationeers changed the electrical terminal liquid checks.");
        return result;
    }

    private static bool IsPortSubmerged(bool submerged, ElectricalInputOutput device) =>
        submerged && !TideRollCover.ProtectsPort(device);

    private static Vector3 ResolvePortPosition(Vector3 position, ElectricalInputOutput device, Connection connection)
    {
        if (device is not AreaPowerControl controller || position.y >= TideSchedule.SeaLevelAt(position.x) ||
            WorldManager.CurrentWorldId != TidePlugin.WorldId || ThreadedManager.IsThread)
            return position;

        var world = GridController.World;
        var rooms = RoomController.World;
        if (world == null || rooms == null || controller.GridController != world || connection == null || !connection.Transform)
            return position;

        // The cable grid can snap to the other side of a seam. The terminal is on the APC's room-facing side.
        Vector3 facing = controller.Rotation * Vector3.forward;
        var normal = new Vector3(Mathf.Round(facing.x), Mathf.Round(facing.y), Mathf.Round(facing.z));
        if (normal.sqrMagnitude != 1f)
            return position;

        Vector3 mount = controller.Position;
        float depth = Vector3.Dot(position - mount, normal);
        if (Mathf.Abs(depth) > SmallGrid.SmallGridSize + SeamTolerance)
            return position;

        var portCell = new WorldGrid(position);
        if (rooms.GetRoom(portCell) != null)
            return position;

        Vector3 roomSide = connection.Transform.position + normal * InteriorInset;
        var room = rooms.GetRoom(new WorldGrid(roomSide));
        if (!RoomController.IsRoomValid(room) ||
            !ReferenceEquals(room, rooms.GetRoom(new WorldGrid(mount + normal * InteriorInset))))
            return position;

        if (depth < -SeamTolerance && !WaveImpact.IsIntactSeal(world.Get<Frame>(portCell)))
            return position;

        // The stock query now sees local liquid at the terminal, including genuine flooding.
        return roomSide;
    }

    public void Dispose() => patches.UnpatchSelf();
}
