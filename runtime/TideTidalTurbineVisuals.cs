using UnityEngine;
using static MillersTide.TideLightningRodVisuals;

namespace MillersTide;

internal static class TideTidalTurbineVisuals
{
    internal enum Stage { Unwelded, Welded, Wired, Destroyed }
    private enum Finish { Steel, Graphite, Gunmetal, InletBlue, OutletAmber, Brass, Wreck }

    private static readonly Model[] stages = new Model[4];
    private static readonly Vector3 axle = new(0f, .654f, 0f);
    private static Model impeller;
    private static Material[] finishes;
    private static Shader fallbackShader;
    private static Model kit;
    private static Sprite kitIcon;
    private static Sprite structureIcon;

    internal static void SetFallbackShader(Shader shader) => fallbackShader = shader;

    internal static GameObject CreateStructure(Transform parent, Stage stage)
    {
        Model model = stages[(int)stage] ??= BuildStructure(stage, fixedRotor: stage != Stage.Wired);
        var body = AddRenderer(parent, $"Tidal Backup Turbine {stage}", model, castShadows: true);
        if (stage == Stage.Wired)
        {
            if (impeller == null)
            {
                var rotor = new ModelBuilder<Finish>(Palette());
                AddRotor(rotor, Vector3.zero);
                impeller = rotor.Build("Tidal Backup Turbine Impeller");
            }
            var wheel = AddRenderer(body.transform, TideTurbineImpellers.RotorName, impeller, castShadows: true);
            wheel.transform.localPosition = axle;
        }
        return body;
    }

    // The blueprint owns this mesh and offsets its vertices to the floor. Never share it with the prefab.
    internal static Mesh CreatePlacementMesh() => BuildStructure(Stage.Wired, fixedRotor: true).Mesh;

    internal static GameObject CreateKit(Transform parent)
    {
        kit ??= BuildKit();
        return AddRenderer(parent, "Tidal Backup Turbine Kit", kit, castShadows: false);
    }

    internal static Sprite KitIcon() => kitIcon ??= CreateKitIcon();
    internal static Sprite StructureIcon() => structureIcon ??= CreateStructureIcon();

    private static Model BuildStructure(Stage stage, bool fixedRotor)
    {
        var model = new ModelBuilder<Finish>(Palette());
        if (stage == Stage.Destroyed)
        {
            foreach (float rail in new[] { -.53f, .53f })
            {
                model.Box(new(0f, .08f, rail), new(1.72f, .16f, .20f), Finish.Wreck);
                foreach (float mount in new[] { -.63f, .63f })
                {
                    model.Box(new(mount, .20f, rail), new(.22f, .10f, .27f), Finish.Steel);
                    model.Tube(new(mount, .25f, rail), new(mount, .29f, rail), .048f, .048f, 6, Finish.Graphite);
                }
            }
            model.Box(new(.36f, .29f, .02f), new(.72f, .22f, .74f), Finish.Wreck, Quaternion.Euler(-7f, 22f, 17f));
            model.Ring(new(-.54f, .26f, .10f), new(-.66f, .31f, .10f), .25f, .16f, 12, Finish.Steel);
            model.Beam(new(.12f, .25f, .53f), new(.49f, .42f, .69f), .025f, Finish.Brass);
            model.Beam(new(.49f, .42f, .69f), new(.65f, .33f, .56f), .025f, Finish.Brass);
            return model.Build("Tidal Backup Turbine Wreck");
        }

        Frame(model);
        if (stage == Stage.Unwelded)
        {
            model.Tube(new(-.74f, .50f, 0f), new(.74f, .50f, 0f), .10f, .10f, 10, Finish.Graphite);
            return model.Build("Tidal Backup Turbine Frame");
        }

        Couplings(model);
        Housing(model);
        if (fixedRotor)
            AddRotor(model, axle);
        if (stage == Stage.Wired)
            Wiring(model);
        return model.Build($"Tidal Backup Turbine {stage}");
    }

    private static void Frame(ModelBuilder<Finish> m)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            float z = s * .545f;
            m.Box(new(0, .026f, z), new(1.73f, .052f, .178f), Finish.Graphite);
            m.Box(new(0, .084f, z), new(1.67f, .074f, .118f), Finish.Gunmetal);
            m.Box(new(0, .131f, z), new(1.73f, .035f, .178f), Finish.Steel);
            foreach (float x in new[] { -.762f, .762f })
            {
                m.Tube(new(x, .144f, z), new(x, .165f, z), .048f, .048f, 12, Finish.Graphite);
                m.Tube(new(x, .165f, z), new(x, .194f, z), .033f, .033f, 6, Finish.Steel);
            }
            float a = s * .49f;
            m.Box(new(a, .179f, 0), new(.188f, .064f, 1.25f), Finish.Gunmetal);
            foreach (float dir in new[] { -1f, 1f })
            {
                m.Box(new(a, .266f, .30f * dir), new(.138f, .135f, .43f), Finish.Steel, Quaternion.Euler(23 * dir, 0, 0));
                m.Box(new(a, .202f, .533f * dir), new(.218f, .10f, .166f), Finish.Steel);
                m.Tube(new(a, .241f, .546f * dir), new(a, .28f, .546f * dir), .037f, .037f, 6, Finish.Graphite);
            }
            m.Ring(new(a - .062f, .5f, 0), new(a + .062f, .5f, 0), .266f, .198f, 28, Finish.Gunmetal);
        }
        m.Box(new(0, .155f, .58f), new(.37f, .245f, .234f), Finish.Gunmetal);
        m.Box(new(0, .158f, .71f), new(.335f, .21f, .034f), Finish.Steel);
    }

    private static void Couplings(ModelBuilder<Finish> m)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            Finish stripe = s < 0 ? Finish.InletBlue : Finish.OutletAmber;
            Vector3 P(float x) => new(s * x, .50f, 0);
            m.Tube(P(.32f), P(.59f), .291f, .194f, 28, Finish.Steel);
            m.Ring(P(.79f), P(.826f), .214f, .194f, 28, Finish.Graphite);
            m.Ring(P(.54f), P(.859f), .199f, .139f, 28, Finish.Gunmetal);
            m.Ring(P(.57f), P(.61f), .232f, .192f, 28, Finish.Steel);
            m.Ring(P(.621f), P(.765f), .217f, .196f, 28, stripe);
            m.Ring(P(.768f), P(.80f), .226f, .194f, 28, Finish.Steel);
            m.Ring(P(.82f), P(.908f), .257f, .143f, 32, Finish.Steel);
            m.Ring(P(.906f), P(.926f), .189f, .139f, 32, Finish.Graphite);
            m.Ring(P(.925f), P(.935f), .172f, .143f, 32, stripe);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4;
                Vector3 offset = new(0, .219f * Mathf.Cos(angle), .219f * Mathf.Sin(angle));
                m.Tube(P(.907f) + offset, P(.935f) + offset, .023f, .023f, 6, Finish.Graphite);
            }
        }
    }

    private static void Wiring(ModelBuilder<Finish> m)
    {
        m.Box(new(0, .266f, .717f), new(.213f, .026f, .032f), Finish.OutletAmber);
        // Seat the gland on the wire at the cell boundary, before a corner cable bends away.
        var contact = TideTidalTurbineBuildable.CableContact;
        Vector3 At(float z) => contact + Vector3.forward * z;
        m.Box(At(-.037f) + Vector3.up * .03f, new(.204f, .13f, .044f), Finish.Graphite);
        m.Ring(At(-.021f), At(.012f), .035f, .026f, 20, Finish.Steel);
        m.Ring(At(.012f), At(.049f), .034f, .024f, 20, Finish.Graphite);
        m.Tube(At(-.019f), At(.051f), .023f, .023f, 12, Finish.Brass);
        foreach (float s in new[] { -1f, 1f })
        {
            Vector3 a = new(.16f * s, .207f, .62f), b = new(.304f * s, .208f, .62f);
            Vector3 c = new(.395f * s, .264f, .51f), d = new(.405f * s, .411f, .21f);
            m.Tube(a, b, .029f, .029f, 10, Finish.Brass);
            m.Tube(b, c, .029f, .029f, 10, Finish.Brass);
            m.Tube(c, d, .029f, .029f, 10, Finish.Brass);
            m.Tube(new(.40f * s, .347f, .34f), d, .040f, .040f, 10, Finish.Graphite);
            m.Tube(new(.181f * s, .207f, .62f), new(.23f * s, .207f, .62f), .044f, .044f, 8, Finish.Graphite);
        }
    }

    private static void Housing(ModelBuilder<Finish> m)
    {
        Vector3 P(float z) => axle + Vector3.forward * z;
        m.Tube(P(-.64f), P(-.511f), .265f, .345f, 32, Finish.Gunmetal);
        m.Tube(P(-.511f), P(-.13f), .345f, .345f, 32, Finish.Gunmetal);
        foreach (float z in new[] { -.526f, -.414f, -.302f, -.19f })
            m.Ring(P(z - .018f), P(z + .018f), .372f, .323f, 32, Finish.Steel);
        m.Tube(P(-.175f), P(-.08f), .365f, .449f, 36, Finish.Steel);
        m.Tube(P(-.08f), P(.195f), .449f, .449f, 36, Finish.Steel);
        m.Tube(P(.195f), P(.295f), .449f, .395f, 36, Finish.Steel);
        m.Ring(P(.02f), P(.06f), .466f, .435f, 36, Finish.Gunmetal);
        m.Tube(P(.29f), P(.309f), .402f, .402f, 36, Finish.Graphite);
        m.Ring(P(.301f), P(.39f), .435f, .335f, 36, Finish.Gunmetal);
        m.Ring(P(.383f), P(.427f), .429f, .336f, 36, Finish.Steel);
        m.Ring(P(.41f), P(.44f), .345f, .316f, 36, Finish.Graphite);
        m.Ring(P(.408f), P(.438f), .319f, .306f, 36, Finish.Brass);
        for (int i = 0; i < 12; i++)
        {
            float angle = i * Mathf.PI / 6;
            Vector3 bolt = new(.385f * Mathf.Sin(angle), .385f * Mathf.Cos(angle), 0);
            m.Tube(P(.423f) + bolt, P(.45f) + bolt, .023f, .023f, 6, Finish.Graphite);
        }
    }

    private static void AddRotor(ModelBuilder<Finish> m, Vector3 center)
    {
        Vector3 P(float z) => center + Vector3.forward * z;
        for (int i = 0; i < 9; i++)
        {
            float angle = i * Mathf.PI * 2 / 9;
            Vector3 hub = P(.356f) + new Vector3(.187f * Mathf.Cos(angle), .187f * Mathf.Sin(angle), 0);
            Quaternion blade = Quaternion.Euler(0, 0, 40 * i - 27);
            m.Box(hub, new(.24f, .077f, .04f), Finish.Steel, blade * Quaternion.Euler(31, 0, 0));
            m.Box(hub + new Vector3(.038f * Mathf.Sin(angle), -.038f * Mathf.Cos(angle), -.017f),
                new(.222f, .036f, .037f), Finish.Gunmetal, blade * Quaternion.Euler(22, 0, 0));
        }
        m.Tube(P(.307f), P(.392f), .117f, .109f, 24, Finish.Gunmetal);
        m.Tube(P(.39f), P(.428f), .11f, .079f, 24, Finish.Steel);
        m.Tube(P(.428f), P(.449f), .049f, .048f, 6, Finish.Gunmetal);
        // One index mark makes slow flow and the direction of rotation visible.
        m.Box(P(.428f) + new Vector3(.062f, 0f, 0f), new(.025f, .018f, .004f), Finish.Brass);
    }

    private static Model BuildKit()
    {
        var model = new ModelBuilder<Finish>(Palette());
        model.Box(Vector3.zero, new(.344f, .11f, .211f), Finish.Graphite);
        model.Box(new(0f, .039f, 0f), new(.337f, .055f, .218f), Finish.Gunmetal);
        foreach (float strap in new[] { -.125f, .125f })
            model.Box(new(strap, .016f, 0f), new(.031f, .131f, .230f), Finish.Steel);
        model.Box(new(-.040f, .070f, 0f), new(.058f, .019f, .093f), Finish.InletBlue);
        model.Box(new(.040f, .070f, 0f), new(.058f, .019f, .093f), Finish.OutletAmber);
        model.Beam(new(-.062f, .009f, .112f), new(-.062f, .009f, .146f), .011f, Finish.Graphite);
        model.Beam(new(.062f, .009f, .112f), new(.062f, .009f, .146f), .011f, Finish.Graphite);
        model.Beam(new(-.062f, .009f, .146f), new(.062f, .009f, .146f), .011f, Finish.Graphite);
        return model.Build("Tidal Backup Turbine Kit");
    }

    private static Sprite CreateKitIcon()
    {
        const int size = 64;
        var pixels = new Color32[size * size];
        FillIconFace(pixels, size, new(29, 39, 43, 255), new(6, 26), new(41, 15), new(59, 30), new(59, 43), new(24, 53), new(6, 39));
        FillIconFace(pixels, size, new(90, 101, 110, 255), new(8, 36), new(42, 25), new(57, 41), new(23, 51));
        FillIconFace(pixels, size, new(125, 158, 163, 255), new(11, 36), new(16, 34), new(31, 49), new(26, 50));
        FillIconFace(pixels, size, new(125, 158, 163, 255), new(35, 28), new(40, 27), new(55, 42), new(50, 44));
        FillIconFace(pixels, size, new(50, 173, 225, 255), new(24, 38), new(28, 36), new(32, 40), new(28, 44));
        FillIconFace(pixels, size, new(245, 164, 62, 255), new(32, 36), new(36, 34), new(40, 38), new(36, 42));
        return CreateIcon(pixels, size, "Tidal Backup Turbine Kit Icon");
    }

    private static Sprite CreateStructureIcon()
    {
        const int size = 64;
        var pixels = new Color32[size * size];
        Color32 graphite = new(32, 38, 44, 255);
        Color32 darkSteel = new(80, 89, 99, 255);
        Color32 steel = new(174, 181, 188, 255);
        Color32 highlight = new(223, 231, 238, 255);
        Color32 copper = new(195, 127, 63, 255);
        void Plate(int left, int bottom, int right, int top, Color32 color) =>
            FillIconFace(pixels, size, color, new(left, bottom), new(right, bottom), new(right, top), new(left, top));

        Plate(5, 10, 58, 15, graphite);
        Plate(6, 13, 57, 15, steel);
        Plate(12, 16, 51, 29, darkSteel);
        Plate(3, 26, 60, 39, graphite);
        Plate(4, 36, 59, 40, steel);
        Plate(6, 25, 15, 41, new(46, 166, 224, 255));
        Plate(48, 25, 57, 41, new(235, 159, 61, 255));
        foreach (int start in new[] { 1, 58 })
        {
            Plate(start, 24, start + 4, 42, darkSteel);
            Plate(start, 27, start + 4, 39, steel);
            Plate(start, 35, start + 4, 38, highlight);
        }

        // A front view keeps the inspection ring, vanes and both couplings legible at inventory size.
        for (int y = 15; y <= 55; y++)
        {
            for (int x = 12; x <= 52; x++)
            {
                int dx = x - 32, dy = y - 35;
                int r2 = dx * dx + dy * dy;
                if (r2 > 400) continue;
                float angle = Mathf.Atan2(dy, dx);
                Color32 color = graphite;
                if (r2 > 361) color = darkSteel;
                else if (r2 > 225)
                    color = Mathf.Cos(angle * 12) > .963f && r2 >= 256 && r2 <= 324 ? graphite
                        : dy > 7 ? highlight : dy >= -9 ? steel : darkSteel;
                else if (r2 > 196) color = copper;
                else if (r2 < 9) color = graphite;
                else if (r2 <= 25) color = steel;
                else if (r2 <= 169)
                {
                    float blade = Mathf.Cos(9f * angle + .022f * r2);
                    color = blade > .55f ? steel : blade > -.38f ? darkSteel : graphite;
                }
                pixels[y * size + x] = color;
            }
        }
        Plate(26, 8, 38, 16, darkSteel);
        Plate(28, 10, 36, 15, graphite);
        Plate(30, 11, 34, 14, copper);
        return CreateIcon(pixels, size, "Tidal Backup Turbine Icon");
    }

    private static Material[] Palette()
    {
        if (finishes != null)
            return finishes;
        Shader shader = FindShader("Standard") ?? FindShader("Legacy Shaders/Diffuse") ?? FindShader("Sprites/Default") ?? fallbackShader;
        if (!shader)
            throw new System.InvalidOperationException("No supported shader was available for the tidal backup turbine meshes.");
        finishes = new[]
        {
            Material(shader, "Turbine brushed steel", new Color32(174, 181, 188, 255), .74f, .54f),
            Material(shader, "Turbine graphite casing", new Color32(32, 38, 44, 255), .28f, .31f),
            Material(shader, "Turbine gunmetal steel", new Color32(80, 89, 99, 255), .57f, .38f),
            Material(shader, "Turbine inlet blue", new Color32(46, 166, 224, 255), .10f, .33f),
            Material(shader, "Turbine return amber", new Color32(235, 159, 61, 255), .10f, .33f),
            Material(shader, "Turbine bronze conductor", new Color32(195, 127, 63, 255), .51f, .36f),
            Material(shader, "Turbine damaged metal", new Color32(83, 75, 63, 255), .12f, .20f)
        };
        return finishes;
    }
}
