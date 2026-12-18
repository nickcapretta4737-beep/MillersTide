using Mono.Cecil;

namespace MillersTide;

internal static class NativeCalls
{
    // Verify the contracts the selection prefixes rely on, including the
    // server path where no local character exists when supplies are placed.
    internal static void Check()
    {
        using var game = ModuleDefinition.ReadModule(typeof(SerializedClientInfo).Assembly.Location);
        void Expect(string type, string method, params string[] sequence)
        {
            var owner = game.GetType(type);
            var code = method.StartsWith('<')
                ? owner.NestedTypes.Single(t => t.Name.StartsWith(method)).Methods.Single(m => m.Name == "MoveNext")
                : owner.Methods.Single(m => m.Name == method &&
                    (method != "Execute" || m.Parameters.Count == 2 && m.Parameters[1].ParameterType.Name == "Human"));
            int index = 0;
            foreach (var instruction in code.Body.Instructions)
                if (instruction.Operand is MemberReference member &&
                    member.DeclaringType?.Name + "." + member.Name == sequence[index] && ++index == sequence.Length)
                    return;
            throw new InvalidOperationException($"Expected {sequence[index]} in {type}.{method}.");
        }

        const string human = "Assets.Scripts.Objects.Entities.Human";
        const string world = "Assets.Scripts.Objects.World";
        const string save = "Assets.Scripts.Serialization.XmlSaveLoad";
        // Nightfall's native XML record must register the saved location hash
        // before either the host or a returning player resolves it.
        Expect("WorldSettingData", "Initialize", "WorldSettingData.StartLocationDatas", "DataCollection.Initialize");
        Expect("StartLocationData", "Initialize", "DataCollection.IsValid", "DataCollection.Register");
        // The new-world hook needs a live orbit. Loading a save restores its own phase.
        Expect(world, "<NewAsync>", "World.Initialize", "GameManager.get_IsBatchMode", "World.CreateCharacterAndTakeControl", "WorldManager.SpawnOnNewWorld");
        Expect(world, "Initialize", "WorldManager.InitializeWorldEnvironment");
        Expect("WorldManager", "InitializeWorldEnvironment", "OrbitalSimulation.Load");
        Expect("WorldManager", "<SpawnOnNewWorld>", "WorldSetting.SpawnOnNewWorld");
        Expect("OrbitalSimulation", "DeserializeSave", "OrbitSimulationSaveData.Deserialize");
        Expect("OrbitSimulationSaveData", "Deserialize", "OrbitalSimulation.SetSimulationTime");
        Expect(world, "CreateCharacterAndTakeControl", "GameManager.ClientInfo", "SerializedClientInfo.StartLocationHash", "Human.CreateCharacter");
        Expect("Assets.Scripts.Networking.RespawnMessage", "Process", "GameManager.GetClientInfo",
            "SerializedClientInfo.StartLocationHash", "SerializedClientInfo.SpawnPointReference", "Human.CreateCharacter");
        Expect(human, "CreateCharacter", "WorldSetting.StartLocationData", "StartLocationData.Get",
            "StartLocationData.GetSafePositionInRadius", "ISpawnPoint.GetSpawnPointTransform", "Human.set_StartLocation",
            "WorldSetting.OnRespawnPlayer", "WorldSetting.OnNewPlayer", "DataCollection.get_IdHash", "GameManager.AddClientInfo");
        foreach (var method in new[] { "Respawn", "RespawnFromNoParent" })
            Expect(human, method, "GameManager.GetClientInfo", "SerializedClientInfo.StartLocationHash", "Human.CreateCharacter");
        Expect("Assets.Scripts.ThingSpawnData", "Execute", "Human.get_StartLocation", "WorldSetting.StartLocationData",
            "StartLocationData.GetSpawnRadius", "StartLocationData.WorldPosition");
        Expect(save, "GetWorldData", "WorldData.StartLocation", "GameManager.ClientInfo", "WorldData.ClientInfos");
        Expect(save, "<LoadWorld>", "WorldData.StartLocation", "WorldSetting.SetCurrent", "WorldData.ClientInfos", "GameManager.AddClientInfo");
        Expect("SerializedClientInfo", "Write", "SerializedClientInfo.StartLocationHash", "RocketBinaryWriter.WriteInt32");
        Console.WriteLine("PASS installed game creation, multiplayer, placement, respawn and save call sites");
    }
}
