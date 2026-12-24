using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MillersTide;

internal static class TideLightningRodVisuals
{
    internal const float StrikeTipHeight = 6f;

    internal enum Stage { Preview, Unwelded, Welded, Wired, Destroyed }

    private enum Finish { Steel, BrightSteel, Housing, Ceramic, Copper, Warning, Scorched }

    internal sealed class Model
    {
        internal readonly Mesh Mesh;
        internal readonly Material[] Materials;

        internal Model(Mesh mesh, Material[] materials)
        {
            Mesh = mesh;
            Materials = materials;
        }
    }

    private static readonly Model[] stages = new Model[5];
    private static readonly Vector3[] legs =
    {
        new(0f, 0f, -1f), new(-0.866f, 0f, 0.5f), new(0.866f, 0f, 0.5f)
    };
    private static Model kit;
    private static Material[] palette;
    private static Sprite kitIcon;
    private static Sprite structureIcon;
    private static Shader fallbackShader;

    internal static GameObject CreateStructure(Transform parent, Stage stage)
    {
        Stage modelStage = stage == Stage.Preview ? Stage.Wired : stage;
        Model model = stages[(int)modelStage] ??= BuildStructure(modelStage);
        return AddRenderer(parent, $"Lightning Rod {stage}", model, castShadows: stage != Stage.Preview);
    }

    internal static GameObject CreateKit(Transform parent)
    {
        kit ??= BuildKit();
        return AddRenderer(parent, "Lightning Rod Kit Shell", kit, castShadows: false);
    }

    internal static Sprite KitIcon() => kitIcon ??= BuildKitIcon();

    internal static Sprite StructureIcon() => structureIcon ??= BuildStructureIcon();

    internal static void SetFallbackShader(Shader shader) => fallbackShader = shader;

    internal static GameObject AddRenderer(Transform parent, string name, Model model, bool castShadows)
    {
        var display = new GameObject(name) { layer = parent.gameObject.layer };
        display.transform.SetParent(parent, false);
        display.AddComponent<MeshFilter>().sharedMesh = model.Mesh;
        var renderer = display.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = model.Materials;
        renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return display;
    }

    private static Model BuildStructure(Stage stage)
    {
        var model = new ModelBuilder<Finish>(GetPalette());
        if (stage == Stage.Destroyed)
        {
            BuildWreck(model);
            return model.Build("Lightning Rod Destroyed");
        }

        bool assembled = stage is Stage.Welded or Stage.Wired;
        BuildFoundation(model, Finish.Housing);
        BuildTruss(model, 3, Finish.Steel);
        BuildCollector(model, assembled);
        if (stage == Stage.Wired)
            BuildFloorSocket(model);

        return model.Build($"Lightning Rod {stage}");
    }

    private static void BuildFoundation(ModelBuilder<Finish> model, Finish finish)
    {
        model.Tube(new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.18f, 0f), 0.86f, 0.75f, 8, finish);
        foreach (Vector3 leg in legs)
        {
            Vector3 foot = leg * 0.62f;
            model.Tube(foot + Vector3.up * 0.15f, foot + Vector3.up * 0.28f, 0.16f, 0.12f, 6, Finish.BrightSteel);
        }
    }

    private static Vector3 LegJoint(int leg, int level) => legs[leg] * (0.62f - level * 0.115f) +
        Vector3.up * (0.21f + (1.46f * level));

    private static void BuildTruss(ModelBuilder<Finish> model, int sections, Finish finish)
    {
        for (int level = 0; level < sections; level++)
        {
            for (int leg = 0; leg < legs.Length; leg++)
            {
                int next = (leg + 1) % legs.Length;
                Vector3 low = LegJoint(leg, level);
                Vector3 high = LegJoint(leg, level + 1);
                model.Beam(low, high, 0.076f, finish);
                model.Beam(high, LegJoint(next, level + 1), 0.045f, finish);
                bool forwardBrace = (level & 1) == 0;
                model.Beam(forwardBrace ? low : LegJoint(next, level),
                    forwardBrace ? LegJoint(next, level + 1) : high, 0.036f, finish);
            }
        }
    }

    private static void BuildCollector(ModelBuilder<Finish> model, bool assembled)
    {
        const float insulatorBase = 4.59f;
        model.Tube(Vector3.up * insulatorBase, Vector3.up * 4.79f, 0.29f, 0.24f, 8, Finish.Housing);
        model.Tube(Vector3.up * 4.74f, Vector3.up * StrikeTipHeight, 0.095f, 0.012f, 8,
            assembled ? Finish.BrightSteel : Finish.Steel);
        if (!assembled)
            return;

        for (int ring = 0; ring < 4; ring++)
        {
            float height = 4.80f + ring * 0.12f;
            model.Tube(Vector3.up * height, Vector3.up * (height + 0.055f), 0.21f, 0.18f, 8, Finish.Ceramic);
        }

        // Three offset collector tines make the silhouette readable against a stormy sky.
        foreach (Vector3 leg in legs)
        {
            Vector3 knee = leg * 0.40f + Vector3.up * 5.48f;
            Vector3 leaf = leg * 0.29f + Vector3.up * 5.82f;
            model.Tube(leg * 0.10f + Vector3.up * 5.25f, knee, 0.055f, 0.041f, 6, Finish.Copper);
            model.Tube(knee, leaf, 0.041f, 0.008f, 6, Finish.Copper);
        }
    }

    private static void BuildFloorSocket(ModelBuilder<Finish> model)
    {
        model.Box(new Vector3(0f, 0.06f, 0.85f), new Vector3(0.22f, 0.12f, 0.21f), Finish.Housing);
        model.Ring(new Vector3(0f, 0.06f, 0.94f), new Vector3(0f, 0.06f, 0.975f),
            0.059f, 0.040f, 10, Finish.Ceramic);
        model.Tube(new Vector3(0f, 0.06f, 0.95f), new Vector3(0f, 0.06f, 0.971f),
            0.022f, 0.022f, 8, Finish.Copper);
    }

    private static void BuildWreck(ModelBuilder<Finish> model)
    {
        BuildFoundation(model, Finish.Scorched);
        BuildTruss(model, 1, Finish.Scorched);
        Vector3 bent = new(0.64f, 2.36f, -0.11f);
        model.Beam(LegJoint(2, 1), bent, 0.076f, Finish.Scorched);
        model.Beam(bent, new Vector3(0.84f, 2.65f, 0.05f), 0.06f, Finish.Steel);
        model.Beam(LegJoint(0, 1), new Vector3(-0.23f, 1.95f, -0.45f), 0.075f, Finish.Scorched);
    }

    private static Model BuildKit()
    {
        var model = new ModelBuilder<Finish>(GetPalette());
        model.Box(Vector3.zero, new Vector3(0.35f, 0.12f, 0.20f), Finish.Housing);
        model.Box(new Vector3(0f, 0.03f, 0f), new Vector3(0.34f, 0.095f, 0.209f), Finish.Warning);
        foreach (float strap in new[] { -0.10f, 0.10f })
            model.Box(new Vector3(strap, 0.015f, 0f), new Vector3(0.035f, 0.14f, 0.22f), Finish.Steel);
        model.Tube(new Vector3(-0.154f, 0.086f, 0.002f), new Vector3(0.154f, 0.086f, 0.002f),
            0.023f, 0.023f, 8, Finish.Copper);
        model.Tube(new Vector3(-0.068f, 0.086f, 0.002f), new Vector3(0.068f, 0.086f, 0.002f),
            0.029f, 0.029f, 8, Finish.Ceramic);
        model.Beam(new Vector3(-0.065f, 0.01f, 0.109f), new Vector3(-0.065f, 0.01f, 0.139f), 0.014f, Finish.Housing);
        model.Beam(new Vector3(0.065f, 0.01f, 0.109f), new Vector3(0.065f, 0.01f, 0.139f), 0.014f, Finish.Housing);
        model.Beam(new Vector3(-0.065f, 0.01f, 0.139f), new Vector3(0.065f, 0.01f, 0.139f), 0.014f, Finish.Housing);
        return model.Build("Lightning Rod Kit");
    }

    private static Sprite BuildKitIcon()
    {
        const int size = 64;
        var image = new Color32[size * size];
        var graphite = new Color32(42, 51, 59, 255);
        var lightSteel = new Color32(162, 182, 191, 255);
        var darkSteel = new Color32(92, 110, 119, 255);
        var copper = new Color32(214, 119, 65, 255);
        FillIconFace(image, size, graphite, new(7, 23), new(44, 15), new(60, 28), new(60, 43), new(24, 50), new(7, 36));
        FillIconFace(image, size, new Color32(222, 132, 39, 255), new(9, 27), new(43, 20), new(43, 29), new(9, 36));
        FillIconFace(image, size, new Color32(150, 79, 27, 255), new(45, 20), new(58, 30), new(58, 41), new(45, 30));
        FillIconFace(image, size, new Color32(250, 173, 59, 255), new(9, 37), new(44, 30), new(58, 42), new(24, 48));
        FillIconFace(image, size, lightSteel, new(13, 36), new(18, 35), new(33, 46), new(28, 47));
        FillIconFace(image, size, lightSteel, new(34, 32), new(39, 31), new(54, 42), new(49, 43));
        FillIconFace(image, size, darkSteel, new(13, 25), new(18, 24), new(18, 35), new(13, 36));
        FillIconFace(image, size, darkSteel, new(34, 21), new(39, 20), new(39, 31), new(34, 32));
        FillIconFace(image, size, graphite, new(19, 38), new(47, 32), new(51, 36), new(24, 43));
        FillIconFace(image, size, copper, new(21, 39), new(47, 34), new(49, 36), new(24, 41));
        FillIconFace(image, size, new Color32(231, 222, 192, 255), new(29, 37), new(39, 35), new(42, 38), new(32, 40));
        FillIconFace(image, size, graphite, new(20, 27), new(31, 25), new(31, 28), new(20, 30));

        return CreateIcon(image, size, "Lightning Rod Kit Icon");
    }

    private static Sprite BuildStructureIcon()
    {
        const int size = 64;
        var image = new Color32[size * size];
        var steel = new Color32(137, 159, 172, 255);
        var lightSteel = new Color32(191, 204, 210, 255);
        var graphite = new Color32(39, 52, 61, 255);
        var copper = new Color32(226, 137, 74, 255);
        var porcelain = new Color32(237, 223, 188, 255);
        FillIconFace(image, size, graphite, new(18, 7), new(35, 4), new(47, 8), new(44, 13), new(27, 16), new(18, 12));
        FillIconFace(image, size, steel, new(20, 12), new(27, 15), new(44, 12), new(35, 9));
        FillIconFace(image, size, lightSteel, new(24, 12), new(28, 11), new(34, 47), new(31, 48));
        FillIconFace(image, size, steel, new(36, 10), new(40, 10), new(36, 48), new(33, 47));
        FillIconFace(image, size, steel, new(26, 13), new(28, 12), new(39, 23), new(39, 26));
        FillIconFace(image, size, steel, new(36, 24), new(39, 24), new(29, 37), new(28, 34));
        FillIconFace(image, size, steel, new(29, 34), new(31, 33), new(37, 45), new(36, 47));
        FillIconFace(image, size, copper, new(33, 8), new(38, 8), new(38, 10), new(33, 10));
        FillIconFace(image, size, lightSteel, new(32, 46), new(36, 46), new(34, 61));
        FillIconFace(image, size, copper, new(31, 50), new(34, 51), new(27, 58), new(26, 54));
        FillIconFace(image, size, copper, new(35, 51), new(37, 50), new(42, 55), new(41, 58));
        FillIconFace(image, size, porcelain, new(29, 45), new(39, 45), new(39, 48), new(29, 48));
        FillIconFace(image, size, porcelain, new(30, 49), new(38, 49), new(38, 51), new(30, 51));
        return CreateIcon(image, size, "Lightning Rod Icon");
    }

    internal static Sprite CreateIcon(Color32[] image, int size, string name)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false) { name = name };
        texture.SetPixels32(image);
        texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
        sprite.name = texture.name;
        return sprite;
    }

    internal static void FillIconFace(Color32[] image, int size, Color32 color, params Vector2Int[] corners)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int side = 0;
                for (int index = 0; index < corners.Length; index++)
                {
                    Vector2Int from = corners[index];
                    Vector2Int to = corners[(index + 1) % corners.Length];
                    int cross = (to.x - from.x) * (y - from.y) - (to.y - from.y) * (x - from.x);
                    int direction = System.Math.Sign(cross);
                    if (direction == 0)
                        continue;
                    if (side != 0 && side != direction)
                    {
                        side = 0;
                        break;
                    }
                    side = direction;
                }
                if (side != 0)
                    image[y * size + x] = color;
            }
        }
    }

    private static Material[] GetPalette()
    {
        if (palette != null)
            return palette;
        Shader shader = FindShader("Standard") ?? FindShader("Legacy Shaders/Diffuse") ?? FindShader("Sprites/Default") ?? fallbackShader;
        if (!shader)
            throw new System.InvalidOperationException("No supported shader was available for the Lightning Rod meshes.");
        palette = new[]
        {
            Material(shader, "Galvanized steel", new Color32(110, 130, 140, 255), 0.42f, 0.34f),
            Material(shader, "Brushed steel", new Color32(180, 189, 184, 255), 0.53f, 0.48f),
            Material(shader, "Graphite housing", new Color32(47, 51, 54, 255), 0.18f, 0.29f),
            Material(shader, "Ceramic isolator", new Color32(230, 220, 186, 255), 0.05f, 0.48f),
            Material(shader, "Copper conductor", new Color32(210, 115, 62, 255), 0.49f, 0.41f),
            Material(shader, "Safety orange", new Color32(249, 166, 48, 255), 0.03f, 0.28f),
            Material(shader, "Scorched metal", new Color32(83, 61, 52, 255), 0.13f, 0.17f)
        };
        return palette;
    }

    internal static Shader FindShader(string name)
    {
        Shader shader = Shader.Find(name);
        return shader && (shader.isSupported || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) ? shader : null;
    }

    internal static Material Material(Shader shader, string name, Color color, float metallic, float smoothness)
    {
        var material = new Material(shader) { name = $"Miller’s Tide {name}", color = color };
        // Rods, overflow outlets and turbines share their stage meshes and
        // finishes. Let Unity batch repeated Standard surfaces at busy bases.
        if (SystemInfo.supportsInstancing && shader.name == "Standard")
            material.enableInstancing = true;
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Glossiness"))
            material.SetFloat("_Glossiness", smoothness);
        return material;
    }

    internal sealed class ModelBuilder<TFinish> where TFinish : System.Enum
    {
        private readonly List<Vector3> points = new();
        private readonly List<Vector3> normals = new();
        private readonly List<int>[] surfaces;
        private readonly Material[] finishes;

        internal ModelBuilder(Material[] finishes)
        {
            this.finishes = finishes;
            surfaces = new List<int>[finishes.Length];
            for (int index = 0; index < surfaces.Length; index++)
                surfaces[index] = new List<int>();
        }

        internal void Box(Vector3 center, Vector3 size, TFinish finish, Quaternion rotation = default)
        {
            if (rotation.Equals(default(Quaternion)))
                rotation = Quaternion.identity;
            Vector3 x = rotation * Vector3.right * (size.x * 0.5f);
            Vector3 y = rotation * Vector3.up * (size.y * 0.5f);
            Vector3 z = rotation * Vector3.forward * (size.z * 0.5f);
            Face(center + x, y, z, finish);
            Face(center - x, -y, z, finish);
            Face(center + y, z, x, finish);
            Face(center - y, -z, x, finish);
            Face(center + z, x, y, finish);
            Face(center - z, -x, y, finish);
        }

        internal void Beam(Vector3 start, Vector3 end, float radius, TFinish finish) =>
            Tube(start, end, radius, radius, 4, finish);

        internal void Tube(Vector3 start, Vector3 end, float rootRadius, float endRadius, int sides, TFinish finish)
        {
            Vector3 axis = (end - start).normalized;
            Vector3 reference = Mathf.Abs(axis.y) > 0.92f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(axis, reference).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            Vector3 first = u;
            for (int side = 1; side <= sides; side++)
            {
                float angle = 2f * Mathf.PI * side / sides;
                Vector3 second = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                Vector3 a = start + first * rootRadius;
                Vector3 b = start + second * rootRadius;
                Vector3 c = end + second * endRadius;
                Vector3 d = end + first * endRadius;
                Quad(a, b, c, d, finish);
                Triangle(start, b, a, finish);
                Triangle(end, d, c, finish);
                first = second;
            }
        }

        internal void Ring(Vector3 start, Vector3 end, float outerRadius, float innerRadius, int sides, TFinish finish)
        {
            Vector3 axis = (end - start).normalized;
            Vector3 reference = Mathf.Abs(axis.y) > .92f ? Vector3.right : Vector3.up;
            Vector3 u = Vector3.Cross(axis, reference).normalized;
            Vector3 v = Vector3.Cross(axis, u);
            Vector3 first = u;
            for (int side = 1; side <= sides; side++)
            {
                float angle = 2f * Mathf.PI * side / sides;
                Vector3 next = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
                Vector3 a = first * outerRadius;
                Vector3 b = next * outerRadius;
                Vector3 c = next * innerRadius;
                Vector3 d = first * innerRadius;
                Quad(start + a, start + b, end + b, end + a, finish);
                Quad(start + d, end + d, end + c, start + c, finish);
                Quad(start + a, start + d, start + c, start + b, finish);
                Quad(end + a, end + b, end + c, end + d, finish);
                first = next;
            }
        }

        private void Face(Vector3 center, Vector3 u, Vector3 v, TFinish finish) =>
            Quad(center - u - v, center + u - v, center + u + v, center - u + v, finish);

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, TFinish finish)
        {
            int start = points.Count;
            Triangle(a, b, c, finish);
            points.Add(d);
            normals.Add(normals[start]);
            List<int> output = surfaces[System.Convert.ToInt32(finish)];
            output.Add(start);
            output.Add(start + 2);
            output.Add(start + 3);
        }

        private void Triangle(Vector3 a, Vector3 b, Vector3 c, TFinish finish)
        {
            int start = points.Count;
            Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
            points.Add(a);
            points.Add(b);
            points.Add(c);
            normals.Add(normal);
            normals.Add(normal);
            normals.Add(normal);
            List<int> output = surfaces[System.Convert.ToInt32(finish)];
            output.Add(start);
            output.Add(start + 1);
            output.Add(start + 2);
        }

        internal Model Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            var materials = new List<Material>(surfaces.Length);
            int submeshCount = 0;
            foreach (List<int> surface in surfaces)
            {
                if (surface.Count != 0)
                    submeshCount++;
            }
            mesh.subMeshCount = submeshCount;
            for (int index = 0; index < surfaces.Length; index++)
            {
                List<int> surface = surfaces[index];
                if (surface.Count == 0)
                    continue;
                mesh.SetTriangles(surface, materials.Count, calculateBounds: false);
                materials.Add(finishes[index]);
            }
            mesh.RecalculateBounds();
            return new Model(mesh, materials.ToArray());
        }
    }
}
