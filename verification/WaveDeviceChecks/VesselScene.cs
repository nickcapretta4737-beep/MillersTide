using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using UnityEngine;

internal class Slot(Thing parent)
{
    public Thing Parent = parent;
    public DynamicThing Occupant;
    public bool Blocked;
    public DynamicThing Get() => Occupant;
    public T Get<T>() where T : class => Occupant as T;
    public void Insert(DynamicThing child)
    {
        Occupant = child;
        child.ParentSlot = this;
        child.ThingTransform.parent = Parent.ThingTransform;
    }
}

internal class DynamicThing : Thing
{
    public bool IsBeingDragged;
    public Slot ParentSlot;
    public Atmosphere InternalAtmosphere = new();
    public void GetComponentsInChildren(bool includeInactive, List<Entity> attached) => attached.Clear();

    // Emulate the native first burst, which queues a pressure release and reset,
    // then leaves a spent shell. A second call would be a separate damage event.
    public int Bursts, Releases;
    public void OnDamageDestroyed()
    {
        if (!GameManager.RunSimulation || ++Bursts > 1 || IsBeingDestroyed)
            throw new Exception("Duplicate, deleted or client burst");
        if (InternalAtmosphere.PressureGassesAndLiquids > 0)
        {
            Releases++;
            InternalAtmosphere.IsAwaitingEvent = true;
        }
    }
    public void CompleteReset()
    {
        InternalAtmosphere.PressureGassesAndLiquids = 0;
        InternalAtmosphere.IsAwaitingEvent = false;
    }
}

internal readonly record struct Bounds(Vector3 center, Vector3 extents = default);
internal static class PressurekPa { public const float Zero = 0; }
internal class Item : DynamicThing;
internal class Container : DynamicThing;
internal class PortableAtmospherics : DynamicThing;
internal class DynamicGenerator : DynamicThing;
internal class PortableGenerator : DynamicThing;
internal class DynamicComposter : DynamicThing;
internal class RocketPayload : DynamicThing;
internal class PlayloadDeliveryContainer : DynamicThing;
internal class Lander : DynamicThing;
internal class LanderCapsuleDoor : DynamicThing;
internal class LanderCapsule : DynamicThing
{
    public void Exit(Human player) => OnServer.MoveToWorld(player, CenterPosition, Rotation);
}
internal class Entity : DynamicThing;
internal class Human : Entity
{
    public static IEnumerable<Human> AllHumans => OcclusionManager.AllThings.Items.OfType<Human>();
    public Slot SuitSlot;
    public bool IsLocalPlayer, IsDead;
    public Brain OrganBrain;
    public sealed class Brain { public bool IsOnline; }
}

namespace Assets.Scripts.Objects.Clothing
{
    internal interface ISuit
    {
        Thing AsThing { get; }
        float LeakRatio { get; set; }
    }
    namespace Suits
    {
        internal class TestSuit : AtmosphericItem, ISuit
        {
            public Thing AsThing => this;
            public float LeakRatio { get; set; }
        }
        internal class HardSuit : TestSuit;
        internal class HARMSuit : TestSuit;
        internal class NormalSuit : TestSuit;
        internal class SpaceSuit : TestSuit;
    }
}

namespace Assets.Scripts
{
    internal class DynamicBodyBag : DynamicThing { public bool PlayerHasRespawned = true; }
    internal interface IPortablesConnector { Slot TankSlot { get; } }
    namespace Objects
    {
        internal class DynamicGasCanister : PortableAtmospherics
        {
            public DynamicGasCanister() => Slots.Add(new(this));
            public Slot GasCanisterSlot => Slots[0];
            public bool HasBlown => Bursts > 0;
        }
        namespace Items
        {
            internal class AtmosphericItem : Item { public readonly List<int> LeakReferences = [1]; }
            internal class Stackable : Item { public int Quantity; }
            internal class GasCanister : Item;
            internal class CardboardBox : Item;
        }
        namespace Structures
        {
            internal class Locker : Structure;
            internal class CrateMount : Structure
            {
                public CrateMount() => Slots.Add(new(this));
                public Slot ContainerSlot => Slots[0];
            }
        }
        namespace Pipes { internal class GasTankStorage : global::Objects.Rockets.Fitting; }
    }
}

internal class GasCanisterWithDisplay : GasCanister;
internal class TankConnector : Structure, IPortablesConnector
{
    public TankConnector() => Slots.Add(new(this));
    public Slot TankSlot => Slots[0];
}

internal static class Explosion
{
    public static readonly List<Vector3> EmptyEffects = [];
    public static void Explode(float force, Vector3 pos, float radius, float maxDamage, bool mineTerrain)
    {
        if (!GameManager.RunSimulation || force != 0 || maxDamage != 0 || mineTerrain || radius <= 0)
            throw new Exception("Empty vessel caused damage or client-side effects");
        EmptyEffects.Add(pos);
    }
}
