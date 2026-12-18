using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using Assets.Scripts.Objects.Items;
using UnityEngine;

namespace UnityEngine
{
    public class Component { public static implicit operator bool(Component value) => value != null; }
    public enum ForceMode { VelocityChange }
    public class Rigidbody : Component
    {
        public Vector3 velocity;
        public bool isKinematic;
        public int Forces;
        public void AddForce(Vector3 value, ForceMode mode) { Forces++; velocity += value; }
    }
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 up => new(0, 1, 0);
        public float sqrMagnitude => Dot(this, this);
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.x+b.x, a.y+b.y, a.z+b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => a + -b;
        public static Vector3 operator -(Vector3 a) => a * -1;
        public static Vector3 operator *(Vector3 a, float n) => new(a.x*n, a.y*n, a.z*n);
        public static Vector3 ClampMagnitude(Vector3 v, float max) => v.magnitude > max ? v * (max / v.magnitude) : v;
    }
    public static class Time { public static float fixedTime; }
    public static class Mathf
    {
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Clamp(float n, float min, float max) => Math.Clamp(n, min, max);
        public static float Lerp(float a, float b, float t) => a + (b-a)*t;
        public static float InverseLerp(float a, float b, float v) => Clamp((v-a)/(b-a), 0, 1);
    }
}
namespace Assets.Scripts
{
    public enum GameState { Running, Paused }
    public static class GameManager { public static GameState GameState = GameState.Running; }
    public static class WorldManager
    {
        public static bool IsGamePaused;
        public static bool HasGravityAtHeight(float y) => y < 1000;
    }
    public class MovementController : Component
    {
        public enum Mode { Animation, Jetpack, JetpackGravity, Seated }
        public Mode ControlMode = Mode.JetpackGravity;
        public Human parentEntity;
        public Rigidbody controllingBody;
        public bool enabled = true;
    }
    public class GridController
    {
        public static GridController World = new();
        public RoomController RoomController = new();
    }
    public class RoomController
    {
        public bool Inside;
        public object GetRoom(Vector3 point) => Inside ? this : null;
        public static bool IsRoomValid(object room) => room != null;
    }
}
namespace Assets.Scripts.GridSystem
{
    public record struct WorldGrid(Vector3 Center);
    public static class Cell
    {
        public static bool IsInCrewModule(WorldGrid grid, out object cabin) { cabin = null; return false; }
    }
}
namespace Assets.Scripts.Objects { public enum EntityState { Alive, Dead } }
namespace Assets.Scripts.Objects.Entities
{
    public class Brain { public bool IsOnline; }
    public class Human : Component
    {
        public bool HasAuthority = true, IsLocalPlayer = true;
        public EntityState State = EntityState.Alive;
        public bool IsBeingDestroyed, Joint, IsBeingDragged, IsForceKinematic, Inside, Submerged, Grounded;
        public object ParentSlot;
        public Brain OrganBrain;
        public Rigidbody ActiveRigidbody = new();
        public Jetpack Pack = new();
        public bool TryGetJetpack(out Jetpack pack) { pack = Pack; return true; }
        public bool MasterCollider = true;
        public int AllButPlayerImmune;
        public bool IsGrounded(int mask) => Grounded;
        public Vector3 CenterPosition = new(0, 30, 0);
        public GridController GridController = GridController.World;
        public bool CanBeExposedToStorm() => !Inside;
        public float MaxMovementSpeed = 20;
    }
}
namespace Assets.Scripts.Objects.Items
{
    public class Jetpack : Component
    {
        public bool JetPackActivate = true, HasPropellent = true;
        public enum Emission { ClearAll = 256 }
        public int CurrentEmission = 64;
    }
}
namespace Weather { public static class WeatherManager { public static bool IsAboveStormHeight(float y) => y > 500f; } }
namespace MillersTide
{
    public static class TideDawnStorm { public static bool IsActive; }
    public static class TideWaterMotion { public static bool IsInWater(Human p, Vector3 point) => p.Submerged; }
    public static class TideWind
    {
        public static Vector3 Direction = new(1, 0, 0);
        public static bool TryGetDownwind(out Vector3 v) { v = Direction; return true; }
    }
    public static class TideTerrainShelter
    {
        public static bool Blocked;
        public static bool BlocksWave(Vector3 p, Vector3 v) => Blocked;
    }
}
