using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MillersTide;

// Tiny, fixed-format runtime data made by tools/turret/export.py. Neither
// Blender nor an FBX importer is needed in a player or server installation.
internal sealed class TideLunarDefenseMesh
{
    internal enum Stage { Frame = 1, Housing = 2, Ready = 4, Wreck = 8 }
    internal const int FinishCount = 6;
    internal readonly Vector3[] Vertices, Normals;
    internal readonly Vector2[] UV;
    private readonly (int Mask, int Finish, int[] Indices)[] groups;

    internal TideLunarDefenseMesh(string path)
    {
        using var file = new BinaryReader(File.OpenRead(path));
        if (file.ReadUInt32() != 0x3144544D) throw new InvalidDataException("Unknown turret mesh format.");
        int count = file.ReadUInt16(), sections = file.ReadUInt16();
        if (count == 0 || sections == 0 || sections > 32) throw new InvalidDataException("Invalid turret header.");
        Vertices = new Vector3[count];
        Normals = new Vector3[count];
        UV = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            Vertices[i] = new Vector3(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
            Normals[i] = new Vector3(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
            UV[i] = new Vector2(file.ReadSingle(), file.ReadSingle());
        }
        groups = new (int, int, int[])[sections];
        for (int i = 0; i < sections; i++)
        {
            int mask = file.ReadByte(), slot = file.ReadByte(), length = file.ReadInt32();
            if (mask is < 1 or > 15 || slot >= FinishCount || length is <= 0 or > 65535 || length % 3 != 0)
                throw new InvalidDataException("Invalid turret section.");
            var indices = new int[length];
            for (int j = 0; j < length; j++)
            {
                indices[j] = file.ReadUInt16();
                if (indices[j] >= count) throw new InvalidDataException("Invalid turret vertex index.");
            }
            groups[i] = (mask, slot, indices);
        }
    }

    internal List<int>[] Surfaces(Stage stage)
    {
        var surfaces = new List<int>[FinishCount];
        foreach (var group in groups)
            if ((group.Mask & (int)stage) != 0)
                (surfaces[group.Finish] ??= new List<int>()).AddRange(group.Indices);
        return surfaces;
    }
}
