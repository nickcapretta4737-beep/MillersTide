using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static MillersTide.TideLightningRodVisuals;

namespace MillersTide;

internal static partial class TideOverflowVisuals
{
    private const string Housing = "Overflow elbow", Head = "Pop-up cap";
    private const string Water = "Overflow runoff", Gas = "Gas relief";
    private const float Lift = .027f, FlangeRadius = .165f, Bend = .132f, RunoffRadius = .186f;
    internal static readonly Vector3 LocalOutlet = new(0f, .222f, 0f);
    private enum Finish { Graphite, Bore, Steel, Inlet, Green }
    private static readonly Color32[] colors =
    {
        new(47, 52, 63, 255), new(15, 21, 26, 255), new(119, 134, 144, 255),
        new(43, 147, 195, 255), new(87, 139, 78, 255)
    };
    private static Shader fallback;
    private static Model elbow, cap;
    private static Sprite icon;

    internal static void SetFallbackShader(Shader shader) => fallback = shader;

    internal static void CreateStructure(Transform parent)
    {
        if (elbow == null)
        {
            var shader = FindShader("Standard") ?? FindShader("Legacy Shaders/Diffuse") ??
                FindShader("Sprites/Default") ?? fallback;
            if (!shader) throw new System.InvalidOperationException("No supported overflow emitter shader.");
            var finishes = new[]
            {
                Material(shader, "Graphite pipe", colors[0], .18f, .56f),
                Material(shader, "Overflow seal", colors[1], .04f, .22f),
                Material(shader, "Overflow collar", colors[2], .64f, .48f),
                Material(shader, "Liquid inlet", colors[3], .14f, .34f),
                Material(shader, "Overflow lid", colors[4], .09f, .36f)
            };
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                StampLid(finishes[(int)Finish.Green]);
            var body = new Profile();
            var lid = new Profile();
            AddElbow(body);
            AddCap(lid);
            cap = lid.Build(Head, finishes);
            elbow = body.Build(Housing, finishes);
        }
        parent.GetComponent<MeshFilter>().sharedMesh = elbow.Mesh;
        parent.GetComponent<MeshRenderer>().sharedMaterials = elbow.Materials;
        AddRenderer(parent, Head, cap, castShadows: true);
    }

    // The ghost owns one combined mesh. The installed cap moves independently.
    internal static Mesh CreatePlacementMesh()
    {
        var ghost = new Profile();
        AddElbow(ghost);
        AddCap(ghost);
        return ghost.Build("Overflow placement", null).Mesh;
    }

    internal static void SetFlow(Transform root, bool liquid, bool gas)
    {
        if (!root) return;
        var lid = root.Find(Head);
        if (lid) lid.localPosition = liquid || gas ? Vector3.up * Lift : Vector3.zero;
        var runoff = root.Find(Water);
        if (runoff) runoff.gameObject.SetActive(liquid);
        else if (liquid) CreateRunoff(root);
        var mist = root.Find(Gas);
        if (mist) mist.gameObject.SetActive(gas);
        else if (gas) CreateMist(root);
    }

    private static void AddElbow(Profile p)
    {
        // Section coordinates are (axis distance, radius), in metres. The socket
        // overlaps the mating pipe at the -Z edge of the half-metre grid cell.
        p.Trace(Finish.Bore, (.215f, .095f), (.196f, .078f), (Bend, .074f),
            (-Bend, .074f), (-.223f, .074f), (-.228f, .079f), (-.26f, .079f));
        p.Trace(Finish.Steel, (-.26f, .079f), (-.264f, .083f), (-.264f, .095f),
            (-.259f, .100f), (-.251f, .100f), (-.248f, .097f));
        p.Trace(Finish.Inlet, (-.248f, .097f), (-.232f, .097f));
        p.Trace(Finish.Steel, (-.232f, .097f), (-.229f, .100f), (-.222f, .100f), (-.22f, .098f));
        p.Trace(Finish.Graphite, (-.22f, .098f), (-.178f, .098f), (-.173f, .093f),
            (-.166f, .093f), (-.164f, .089f), (-Bend, .089f), (Bend, .089f),
            (.134f, .096f), (.139f, .101f), (.145f, .101f));
        p.Trace(Finish.Bore, (.145f, .101f), (.148f, .101f));
        p.Trace(Finish.Graphite, (.148f, .101f), (.151f, .106f), (.19f, .106f), (.193f, .112f));

        // Rolled outer lip, recessed seat and dark gasket around the moving disk.
        p.Trace(Finish.Green, (.193f, .112f), (.202f, .153f), (.207f, FlangeRadius),
            (.214f, FlangeRadius), (.219f, .159f), (.221f, .109f), (.217f, .105f));
        p.Trace(Finish.Bore, (.217f, .105f), (.215f, .095f));
    }

    private static void AddCap(Profile p)
    {
        p.Trace(Finish.Steel, (.17f, 0), (.17f, .023f), (.197f, .023f), (.207f, .035f));
        p.Trace(Finish.Bore, (.207f, .035f), (.21f, .081f), (.212f, .091f), (.216f, .091f));
        p.Trace(Finish.Green, (.216f, .091f), (.216f, .099f), (.219f, .101f),
            (.222f, .097f), (.222f, 0));
    }

    // Sweep the same circular section around the inside and outside of the
    // quarter bend. Share normals around each ring, splitting at bevels.
    private sealed class Profile
    {
        private const int Sides = 40;
        private readonly float diameter;
        private readonly List<Vector3> points = new(), normals = new();
        private readonly List<Vector2> texcoords = new();
        private readonly List<int>[] faces = new List<int>[colors.Length];

        internal Profile(float radius = FlangeRadius) => diameter = radius * 2f;

        internal void Trace(Finish finish, params (float Axis, float Radius)[] section)
        {
            var indices = faces[(int)finish] ??= new List<int>();
            for (int j = 1; j < section.Length; j++)
            {
                var (a, ra) = section[j - 1];
                var (b, rb) = section[j];
                bool curved = a * b < 0;
                int rows = curved ? 12 : 1;
                for (int k = 0; k <= rows; k++)
                {
                    float t = k / (float)rows;
                    float axis = Mathf.Lerp(a, b, t), radius = Mathf.Lerp(ra, rb, t);
                    float angle = curved ? Mathf.InverseLerp(-Bend, Bend, axis) * Mathf.PI * .5f
                        : axis > 0 ? Mathf.PI * .5f : 0;
                    float s = Mathf.Sin(angle), c = Mathf.Cos(angle);
                    var center = curved ? new Vector3(0, Bend * (1f - c), Bend * (s - 1f))
                        : axis > 0 ? Vector3.up * axis : Vector3.forward * axis;
                    var tangent = new Vector3(0, s, c);
                    var inward = new Vector3(0, c, -s);
                    int start = points.Count;
                    for (int i = 0; i < Sides; i++)
                    {
                        float phi = 2f * Mathf.PI * i / Sides;
                        var radial = Vector3.right * Mathf.Cos(phi) + inward * Mathf.Sin(phi);
                        var vertex = center + radial * radius;
                        points.Add(vertex);
                        normals.Add((radial * (b - a) - tangent * (rb - ra)).normalized);
                        // Keep the recessed text off the back of the flange.
                        texcoords.Add(finish == Finish.Green && rb >= ra ? Vector2.zero :
                            new Vector2(vertex.x, vertex.z) / diameter + Vector2.one * .5f);
                        if (k == 0) continue;
                        int u = start + i, v = start + (i + 1) % Sides;
                        if (ra > 0) { indices.Add(u - Sides); indices.Add(v - Sides); indices.Add(u); }
                        if (rb > 0) { indices.Add(v - Sides); indices.Add(v); indices.Add(u); }
                    }
                }
            }
        }

        internal Model Build(string name, Material[] palette)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, texcoords);
            var materials = new List<Material>();
            if (palette == null)
            {
                var combined = new List<int>();
                foreach (var surface in faces)
                    if (surface != null) combined.AddRange(surface);
                mesh.subMeshCount = 1;
                mesh.SetTriangles(combined, 0, false);
            }
            else
            {
                mesh.subMeshCount = System.Array.FindAll(faces, f => f != null).Length;
                for (int i = 0; i < faces.Length; i++)
                    if (faces[i] != null)
                    {
                        mesh.SetTriangles(faces[i], materials.Count, false);
                        materials.Add(palette[i]);
                    }
            }
            mesh.RecalculateBounds();
            return new Model(mesh, materials.ToArray());
        }
    }
}
