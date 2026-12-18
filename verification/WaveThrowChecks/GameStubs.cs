using Assets.Scripts.Networking;
using Assets.Scripts.Objects.Entities;
using MillersTide;
using UnityEngine;

namespace UnityEngine
{
    public class Component { public static implicit operator bool(Component c) => c != null; }
    public enum ForceMode { VelocityChange }
    public class Rigidbody : Component
    {
        public bool isKinematic;
        public bool detectCollisions = true;
        public Vector3 velocity, position;
        public void AddForce(Vector3 change, ForceMode mode) => velocity += change;
    }
    public record struct ContactPoint(Vector3 normal);
    public class Collision(params Vector3[] normals)
    {
        public Vector3 relativeVelocity;
        public int contactCount => normals.Length;
        public ContactPoint GetContact(int i) => new(normals[i]);
    }
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 up => new(0, 1, 0);
        public static Vector3 right => new(1, 0, 0);
        public static Vector3 left => new(-1, 0, 0);
        public float sqrMagnitude => Dot(this, this);
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => a + b * -1;
        public static Vector3 operator *(Vector3 a, float n) => new(a.x*n, a.y*n, a.z*n);
        public static Vector3 ClampMagnitude(Vector3 v, float m) => v.magnitude > m ? v * (m / v.magnitude) : v;
    }
    public static class Time { public static float fixedTime, fixedDeltaTime = 0.02f; }
    public static class Mathf
    {
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Sqrt(float n) => MathF.Sqrt(n);
        public static float Clamp01(float n) => Math.Clamp(n, 0, 1);
        public static float Lerp(float a, float b, float t) => a + (b-a)*t;
    }
}
namespace Assets.Scripts
{
    public enum GameState { Running, Paused }
    public static class GameManager { public static GameState GameState; public static bool RunSimulation = true; }
    public static class WorldManager { public static string CurrentWorldId = TidePlugin.WorldId; public static bool IsGamePaused; }
    public class MovementController : Component
    {
        public enum Mode { Animation, Jetpack, JetpackGravity, Seated, CryoTube, Grab, Ladder }
        public Mode ControlMode;
        public Human parentEntity;
        public Rigidbody controllingBody;
        public bool enabled = true;
    }
    public class GridController { public static GridController World = new(); public RoomController RoomController = new(); }
    public class RoomController
    {
        public GridSystem.WorldGrid? Interior;
        public object GetRoom(GridSystem.WorldGrid cell) => cell == Interior ? this : null;
        public static bool IsRoomValid(object room) => room != null;
    }
}
namespace Assets.Scripts.GridSystem
{
    public record struct Grid3(int x, int y, int z);
    public record struct WorldGrid(Vector3 Center)
    {
        public Grid3 Value => new((int)Center.x, (int)Center.y, (int)Center.z);
    }
    public record struct Cabin(bool IsOpen);
    public static class Cell
    {
        public static WorldGrid? CabinCell;
        public static bool CabinOpen;
        public static bool IsInCrewModule(WorldGrid grid, out Cabin cabin) { cabin = new(CabinOpen); return grid == CabinCell; }
    }
}
namespace Assets.Scripts.Objects
{
    public class RagdollPart { public Rigidbody Rigidbody = new(); }
    public enum ChangeDamageType { Increment }
    public enum DamageUpdateType { Brute }
    public class State
    {
        public bool Indestructable, Defend;
        public float MaxDamage = 100f, Brute;
        public void Damage(ChangeDamageType type, float amount, DamageUpdateType update) => Brute += amount;
    }
    public class Thing : Component
    {
        public bool IsBeingDestroyed, Protected;
        public State DamageState = new();
    }
    public class Slot
    {
        public Clothing.ISuit Suit = new();
        public T Get<T>() where T : class => Suit as T;
    }
}
namespace Assets.Scripts.Objects.Items
{
    public class AtmosphericItem : Thing { public List<int> LeakReferences = [1]; }
}
namespace Assets.Scripts.Objects.Clothing
{
    public class ISuit
    {
        public Thing AsThing = new Items.AtmosphericItem();
        public bool Indestructable;
        public float LeakRatio;
    }
}
namespace Assets.Scripts.Objects.Clothing.Suits { public class HARMSuit : ISuit { } }
namespace Assets.Scripts.Objects.Entities
{
    public class Brain { public bool IsOnline = true; }
    public class Human : Component
    {
        public Slot SuitSlot = new();
        public float Invulnerability;
        public State DamageState = new();
        public static Human LocalHuman;
        public static List<Human> AllHumans = new();
        public Brain OrganBrain = new();
        public bool Protected;
        public bool HasAuthority = true, IsLocalPlayer = true;
        public bool IsRagdoll;
        public List<RagdollPart> RagdollParts = new();
        public bool IsDead, IsBeingDestroyed, Joint, IsBeingDragged, IsForceKinematic;
        public object ParentSlot;
        public long ReferenceId = 42;
        public ulong OwnerClientId = 89;
        public Rigidbody ActiveRigidbody = new();
        public Vector3 CenterPosition => ActiveRigidbody.position;
        public object Room;
        public Vector3 GridOffset;
        public GridSystem.WorldGrid WorldGrid => new(CenterPosition + GridOffset);
        public GridController GridController = GridController.World;
        public float MaxMovementSpeed = 20f;
        public MovementController MovementController;
        public Human() => MovementController = new() { parentEntity = this, controllingBody = ActiveRigidbody };
    }
}
namespace Assets.Scripts.Networking
{
    public enum NetworkRole { Server, Client }
    public enum ClientState { Ready, Joining }
    public class Client
    {
        public bool IsHost;
        public ClientState state;
        public ulong ClientId;
        public static Client Find(long sender) => NetworkBase.Clients.FirstOrDefault(c => (long)c.ClientId == sender);
    }
    public static class NetworkBase { public static List<Client> Clients = new(); }
    public static class NetworkManager
    {
        public static NetworkRole NetworkRole;
        private static long _hostId = 7;
        public static long HostId => _hostId;
    }
    public class RocketBinaryWriter
    {
        public readonly Queue<object> Payload = new();
        public void WriteInt64(long value) => Payload.Enqueue(value);
        public void WriteInt32(int value) => Payload.Enqueue(value);
        public void WriteSingle(float value) => Payload.Enqueue(value);
    }
    public class RocketBinaryReader(RocketBinaryWriter writer)
    {
        public long ReadInt64() => (long)writer.Payload.Dequeue();
        public int ReadInt32() => (int)writer.Payload.Dequeue();
        public float ReadSingle() => (float)writer.Payload.Dequeue();
    }
}
namespace LaunchPadBooster
{
    public class Mod { public Mod(string name, string version) {} public Networking.Relay Networking = new(); }
}
namespace LaunchPadBooster.Networking
{
    public interface INetworkMessage {}
    public class Relay { public void RegisterMessage<T>() {} }
    public static class Messages
    {
        public static List<(TidePlayerWaveMessage Hit, Client Client)> Sent = new();
        public static List<(TideBreachPushMessage Push, Client Client)> Pushes = new();
        public static List<TideThrowImpactMessage> Contacts = new();
        public static void SendToHost(this TideThrowImpactMessage hit) => Contacts.Add(hit);
        public static void SendToClient(this TidePlayerWaveMessage hit, Client client) => Sent.Add((hit,client));
        public static void SendToClient(this TideBreachPushMessage hit, Client client) => Pushes.Add((hit,client));
    }
}
namespace MillersTide
{
    internal static class TidePlugin { public const string ModId = "test", WorldId = "MillerTide"; }
    internal static class TideArrivalProtection
    {
        internal static bool Protects(Human player) => player.Protected;
        internal static bool Protects(Assets.Scripts.Objects.Thing item) => item.Protected;
    }
    internal sealed partial class WaveImpact
    {
        internal readonly HashSet<long> _playersHit = new();
        private static void LogImpactTargetFailure(Exception exception) => throw new Exception("Unexpected impact error", exception);
    }
}
