using Networks;
using Objects.Rockets;
using UnityEngine;

internal sealed class GridBounds(params Grid3[] offsets)
{
    public readonly Grid3[] _grids = offsets;
    public Grid3[] _gridsSmall;
    public Grid3[] GetLocalSmallGrid(Vector3 position, Quaternion rotation) => _gridsSmall;
    public void GetLocalGrids(Vector3 position, Quaternion rotation, Span<Grid3> cells)
    {
        for (int i = 0; i < _grids.Length; i++)
            cells[i] = new WorldGrid(position + rotation * _grids[i].ToVector3()).Value;
    }
}

namespace Networks
{
    internal interface INetworkedRocketPart { RocketNetwork RocketNetwork { get; } }
    internal sealed class RocketNetwork
    {
        public bool BeingDestroyed, IsDeregistered;
        public readonly List<IRocketInternals> Internals = [];
        public readonly List<INetworkedRocketPart> StructureList = [];
        public Rocket Rocket;
        public RocketNetwork(RocketState state = RocketState.OnLaunchMount)
        {
            Rocket = new Rocket(this) { RocketState = state };
            Rocket.AllRockets.Add(Rocket);
        }
        public void DestroyAllInternalsAndStructures()
        {
            if (BeingDestroyed) throw new Exception("Network removed twice");
            BeingDestroyed = true;
            foreach (var member in Internals.Cast<Thing>().Concat(StructureList.Cast<Thing>()))
            {
                // The game's KillOccupants runs before destroying any parts.
                if (member.Slots.Any(s => s.Get() is Entity))
                    throw new Exception("Passenger still seated during native rocket abandonment");
                OnServer.Destroy(member);
            }
            IsDeregistered = true;
            Rocket.AllRockets.Remove(Rocket);
        }
    }
}

namespace Objects.Rockets
{
    internal enum RocketState { None, OnLaunchMount, Launching, InSpace, Landing }
    internal sealed class Rocket(RocketNetwork network)
    {
        public static readonly List<Rocket> AllRockets = [];
        public RocketState RocketState;
        public object CurrentNode;
        public bool BeingDestroyed;
        public void SetCurrentNode(object node) => CurrentNode = node;
        public void AbandonRocket()
        {
            BeingDestroyed = true;
            network.DestroyAllInternalsAndStructures();
            RocketState = RocketState.None;
        }
    }
    internal sealed class LaunchMount : Structure
    {
        public readonly object SpaceMapNode = new();
        public void OnDestroy()
        {
            if (Rocket.AllRockets.Any(r => r.CurrentNode == SpaceMapNode && !r.BeingDestroyed &&
                r.RocketState is RocketState.None or RocketState.OnLaunchMount))
                throw new Exception("Native mount teardown would explode a parked ship");
        }
    }
    internal interface IRocketInternals
    {
        bool StrictlyInternal { get; }
        RocketNetwork RocketNetwork { get; set; }
    }
    internal interface IRocketEngine : IRocketInternals;
    internal interface IUmbilical;
    internal sealed class Umbilical : Structure, IUmbilical;
    internal sealed class RocketCrewUmbilicalDoor : Wall;
    internal sealed class Hull : Structure, INetworkedRocketPart
    {
        public RocketNetwork RocketNetwork { get; set; }
    }
    internal class Fitting(bool dedicated = false) : Structure, IRocketInternals
    {
        public bool StrictlyInternal => dedicated;
        public RocketNetwork RocketNetwork { get; set; }
    }
    internal sealed class Engine : Fitting, IRocketEngine;
    internal sealed class CrewModuleChair() : Fitting(true)
    {
        public bool Blocked;
        public void Exit(Human pilot)
        {
            if (!Blocked)
                OnServer.MoveToWorld(pilot, CenterPosition, Rotation);
        }
    }
}

namespace Assets.Scripts.Objects
{
    namespace Electrical
    {
        internal sealed class Computer : Structure;
        internal sealed class RocketManufactory : Structure;
    }
    namespace Motherboards { internal sealed class RocketMotherboard : Item; }
    namespace Pipes { internal sealed class RocketDataLink : Structure; }
    namespace Structures { internal sealed class Stairs : Structure { public bool RequiresFrame = true; } }
}
namespace Objects.Structures { internal sealed class RocketTower : Frame; }
namespace Objects.Pipes { internal sealed class AccessBridge : Structure; }
