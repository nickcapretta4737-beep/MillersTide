using Assets.Scripts;
using Networks;
using Objects.Electrical;
using UnityEngine;

namespace Networks { internal interface INetworkedLandingPad; }
namespace Trading.Waypoints { internal class Waypoint : Structure; }
namespace Assets.Scripts
{
    internal class TraderContact
    {
        public bool CurrentlyTrading;
        public LandingPadCenter ConnectedPad;
    }
    namespace Networking
    {
        internal enum ClientState { Joining, Ready }
        internal class Client { public bool IsHost; public ClientState state; }
        internal static class NetworkBase { public static readonly List<Client> Clients = []; }
    }
    namespace UI { internal static class CommsTerminal { public static TraderContact CurrentContact; } }
}

namespace TraderUI
{
    internal class TraderCanvas
    {
        public static TraderCanvas Instance = new();
        public bool IsVisible;
        public void Hide() => IsVisible = false;
        public static implicit operator bool(TraderCanvas t) => t != null;
    }
}

internal class TraderShuttle : MonoBehaviour
{
    public class Animation
    {
        public bool WaitingForAnimation;
        public static implicit operator bool(Animation a) => a != null;
    }
    public Animation AnimationHandler = new();
    public bool IsBeingDestroyed;
    public LandingPadCenter LandingPadCenter;
    public Transform ShuttleCenter;
    public Vector3 Position;
    public static implicit operator bool(TraderShuttle s) => s != null;
}

namespace Objects.Electrical
{
    internal enum ContactStatus { Moving = 1, Landed = 4 }
    internal class LandingPadTile : Structure, INetworkedLandingPad;
    internal class LandingPadTaxiTile : LandingPadTile;
    internal class LandingPadTaxiThreshold : Structure, INetworkedLandingPad;
    internal class LandingPadGas : DeviceInputOutput, INetworkedLandingPad;
    internal class LandingPadCenter : Structure, INetworkedLandingPad
    {
        public bool IsTraderReady;
        public int Mode = (int)ContactStatus.Landed;
        public TraderContact CurrentTradingContact;
        public TraderShuttle Shuttle;
        public ushort NetworkUpdateFlags;
        public int Removals;
        public TraderShuttle Visit(Vector3 point)
        {
            CurrentTradingContact = new() { ConnectedPad = this, CurrentlyTrading = true };
            return Shuttle = new() { LandingPadCenter = this, Position = point, ShuttleCenter = new() { position = point } };
        }
        public void ShuttleDepartImmediate()
        {
            if (IsBeingDestroyed || !Shuttle) throw new Exception("Trade cleared out of order");
            Removals++;
            if (CurrentTradingContact != null) CurrentTradingContact.CurrentlyTrading = false;
            Shuttle.LandingPadCenter = null;
            Shuttle.IsBeingDestroyed = true;
            Shuttle = null;
            CurrentTradingContact = null;
            Mode = 0;
            if (NetworkManager.IsServer) NetworkUpdateFlags |= 16384;
        }
    }
}
