using System.Reflection;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Networking;
using LaunchPadBooster.Networking;
using UnityEngine;

namespace UnityEngine
{
    public readonly struct Quaternion { public static Quaternion identity => default; }
}
namespace Assets.Scripts.Objects
{
    public class Thing { public static implicit operator bool(Thing t) => t != null; }
    public class Item : Thing { }
}
namespace Assets.Scripts
{
    public static class CameraController { public static Camera CurrentCamera; }
    public static class KeyManager
    {
        public static bool Down, Held;
        public static bool GetMouseDown(string action) => action == "Primary" && Down;
        public static bool GetMouse(string action) => action == "Primary" && Held;
    }
}
namespace Assets.Scripts.Inventory
{
    public class CursorManager
    {
        public static implicit operator bool(CursorManager value) => value != null;
        public static CursorManager Instance = new();
        public static Thing CursorThing;
        public static (bool collider, Vector3 point) CursorHit;
    }
    public class InventoryManager
    {
        public static InventoryManager Instance = new();
        public class Brain : Thing { public ulong ClientId; }
        public static Brain ParentBrain = new();
        internal static Func<InventoryManager, bool> Prefix;
        internal bool NormalMode(bool down, bool held)
        {
            KeyManager.Down = down;
            KeyManager.Held = held;
            return Prefix(this);
        }
        private void NormalMode() { }
    }
}
namespace HarmonyLib
{
    // Bind the production prefix selected by InstallDrill without patching the CLR.
    public static class AccessTools
    {
        public static MethodInfo DeclaredMethod(Type type, string name, Type[] parameters) =>
            type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance, null, parameters, null);
    }
    public record HarmonyMethod(Type Type, string Name);
    public class Harmony
    {
        public Harmony(string name) { }
        public void Patch(MethodInfo target, HarmonyMethod prefix)
        {
            if (target.Name != "NormalMode") throw new InvalidOperationException("Wrong drill hook");
            InventoryManager.Prefix = prefix.Type.GetMethod(prefix.Name, BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate<Func<InventoryManager, bool>>();
        }
        public void UnpatchSelf() => InventoryManager.Prefix = null;
    }
}
namespace MillersTide
{
    internal static class DrillGate
    {
        internal static void Run(Action<bool, string> check, Human player, Camera camera, Vector3 surface)
        {
            check(InventoryManager.Prefix == null, "Dedicated server installed the input hook");
            using var ice = new TideFrozenPuddles();
            CameraController.CurrentCamera = camera;
            InventoryManager.ParentBrain.ClientId = player.OwnerClientId;
            TideClimate.Update(true, 51, 0, 1000);
            Wire.Copy(new TidePuddleSnapshot { Sequence = 1, Points = [surface] }).Process(NetworkManager.HostId);
            ice.Tick(null);
            ice.Observe(camera, null);
            int requests = Wire.Mine.Count;
            bool Terrain(bool down = false, bool held = true) => InventoryManager.Instance.NormalMode(down, held);
            var drill = player.Drill;
            camera.transform.forward = Vector3.up;
            check(Terrain(true), "Press away from ice captured");
            camera.transform.forward = Vector3.up * -1;
            check(Terrain() && Terrain(held: false), "Held terrain action switched to drilling ice");
            CursorManager.CursorThing = new Item();
            CursorManager.CursorHit = (true, surface + Vector3.up * .3f);
            check(Terrain(true) && Terrain(held: false), "Nearby item lost priority");
            CursorManager.CursorThing = new Thing();
            check(Terrain(true) && Terrain(held: false), "Nearer structure lost priority");
            CursorManager.CursorHit = (true, surface - Vector3.up * .25f);
            check(!Terrain(true) && drill.Starts == 1 && drill.Target.Equals(surface) && drill.User == player.OwnerClientId,
                "Floor behind ice blocked the drill or started the wrong animation");
            Time.unscaledTime += .12f;
            check(!Terrain() && drill.Starts == 1 && Wire.Mine.Count == requests + 1,
                "Held drill repeated animation, exposed terrain or missed mining");
            TideClimate.Reset();
            ice.Tick(null);
            Time.unscaledTime += 1;
            check(!Terrain() && drill.Starts == 1 && Wire.Mine.Count == requests + 1, "Thaw leaked a held drill to terrain");
            check(Terrain(held: false) && Terrain(true), "Release after thaw failed to restore terrain");
            Console.WriteLine("PASS NormalMode prefix, held terrain, cursor priority, single drill animation and thaw during hold");
        }
    }
}
