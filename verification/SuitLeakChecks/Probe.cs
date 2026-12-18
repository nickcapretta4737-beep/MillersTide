// Compile separately against the game and BepInEx references in obj/compile.rsp.
// Load beside MillersTide.dll in a disposable -batchmode -nographics -tide-suit-test profile.
using System;
using System.Linq;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Clothing;
using Assets.Scripts.Objects.Clothing.Suits;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.millerstide.suitcheck", "Suit leak verification", "1.0.0")]
public sealed class SuitLeakProbe : BaseUnityPlugin
{
    private static int fallbacks, effects;

    private void Awake()
    {
        if (!Application.isBatchMode || !Environment.GetCommandLineArgs().Contains("-tide-suit-test"))
            return;
        WorldManager.OnGameDataLoaded += Run;
        Invoke(nameof(Exit), 120f);
    }

    private void Exit() => Application.Quit();

    // Count calls at the async boundaries. Avoid starting a timer in the control
    // case or playing audio in the headless test. EnableLeak itself runs normally.
    private static bool ObserveWait() { fallbacks++; return false; }
    private static bool ObserveEffect() { effects++; return false; }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static T Component<T>() where T : Component
    {
        var go = new GameObject("Leak test");
        go.SetActive(false);
        return go.AddComponent<T>();
    }

    private static void Test(AtmosphericItem suit)
    {
        var wearer = Component<Human>();
        var visual = new GameObject("Leak");
        visual.SetActive(false);
        var effect = new LeakReference { Visualizer = visual, Transform = visual.transform };
        wearer.LeakReferences = new() { effect };
        suit.LeakReferences = new();
        // Deserializing into a non-suit slot can increase the leak ratio before
        // a visualizer exists. Exercise the actual atmospheric item setter.
        suit.ParentSlot = new Slot { Parent = wearer, Type = Slot.Class.Back };
        suit.LeakRatio = 0.25f;
        suit.ParentSlot = null;
        for (int i = 0; i < 16; ++i)
            suit.EnableLeak(0);
        suit.ParentSlot = new Slot { Parent = wearer, Type = Slot.Class.Suit };
        suit.EnableLeak(0);
        suit.LeakReferences = wearer.LeakReferences;
        suit.EnableLeak(-1);
        suit.EnableLeak(1);
        effect.Visualizer = null;
        suit.EnableLeak(0);
        effect.Visualizer = visual;
        effect.Transform = null;
        suit.EnableLeak(0);
        effect.Transform = visual.transform;
        suit.ParentSlot = null;
        suit.EnableLeak(0);
        suit.ParentSlot = new Slot { Parent = wearer, Type = Slot.Class.Suit };
        suit.LeakReferences = new() { effect };
        suit.EnableLeak(0);
        Check(fallbacks == 0 && effects == 0 && !visual.activeSelf, "invalid leak request escaped");
        Check(suit.LeakRatio == 0.25f, "lost leak state");

        // Same binding and retry as SetWearableVisibility(true).
        suit.LeakReferences = wearer.LeakReferences;
        suit.EnableLeak(0);
        Check(visual.activeSelf && effects == 1 && fallbacks == 0, "equipped effect missing");
        suit.EnableLeak(0);
        Check(effects == 1 && suit.LeakRatio == 0.25f, "duplicate effect or changed leak");
        effect.Cancel();
        visual.SetActive(false);
        suit.LeakRatio = 0.5f;
        Check(effects == 2 && visual.activeSelf && suit.LeakRatio == 0.5f, "new worn leak missing");
        effect.Cancel();
        effects = 0;
        Debug.Log("SUIT_TEST PASS " + suit.GetType().Name);
    }

    private void Run()
    {
        try
        {
            var observer = new Harmony("local.millerstide.suitcheck");
            foreach (var type in new[] { typeof(Suit), typeof(SuitBase) })
            {
                observer.Patch(AccessTools.DeclaredMethod(type, "WaitForEntity"),
                    prefix: new HarmonyMethod(typeof(SuitLeakProbe), nameof(ObserveWait)));
                observer.Patch(AccessTools.DeclaredMethod(type, "LeakEffects"),
                    prefix: new HarmonyMethod(typeof(SuitLeakProbe), nameof(ObserveEffect)));
            }
            Check(WorldManager.CurrentWorldId != "MillerTide", "expected empty test profile");
            var legacy = Component<Suit>();
            var modern = Component<HardSuit>();
            legacy.LeakReferences = new();
            modern.LeakReferences = new();
            legacy.EnableLeak(0);
            modern.EnableLeak(0);
            Check(fallbacks == 2, "non-Miller behavior changed");
            fallbacks = 0;
            WorldSetting.SetCurrent(WorldSetting.Find("MillerTide"));
            Test(legacy);
            Test(modern);
            Debug.Log("SUIT_TEST SUCCESS");
        }
        catch (Exception error) { Debug.LogError("SUIT_TEST FAILED " + error); }
        finally { Exit(); }
    }
}
