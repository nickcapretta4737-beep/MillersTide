using Assets.Scripts.Networking;

namespace Assets.Scripts.Networking
{
    public enum NetworkRole { None, Server, Client }
    public enum ClientState { Loading, Ready }
    public class Client
    {
        public bool IsHost;
        public ClientState state;
        public readonly List<byte[]> Inbox = new();
    }
    static class NetworkManager
    {
        public static NetworkRole NetworkRole;
        private static long _hostId = 37;
        public static long Host { get => _hostId; set => _hostId = value; }
    }
    static class NetworkBase { public static readonly List<Client> Clients = new(); }
    public sealed class RocketBinaryReader(byte[] bytes) : BinaryReader(new MemoryStream(bytes));
    public sealed class RocketBinaryWriter() : BinaryWriter(new MemoryStream())
    {
        public void WriteInt64(long v) => Write(v);
        public void WriteInt32(int v) => Write(v);
        public void WriteSingle(float v) => Write(v);
        public void WriteByte(byte v) => Write(v);
        public byte[] Data => ((MemoryStream)BaseStream).ToArray();
    }
}

namespace LaunchPadBooster
{
    internal sealed class Mod
    {
        public Mod(string id, string version) { }
        internal readonly Registry Networking = new();
        internal class Registry { public void RegisterMessage<T>() { } }
    }
}
namespace LaunchPadBooster.Networking
{
    public interface INetworkMessage
    {
        void Serialize(RocketBinaryWriter writer);
        void Deserialize(RocketBinaryReader reader);
        void Process(long id);
    }
    static class Transport
    {
        public static void SendToClient(this INetworkMessage packet, Client client)
        {
            using var writer = new RocketBinaryWriter();
            packet.Serialize(writer);
            client.Inbox.Add(writer.Data);
        }
    }
}
