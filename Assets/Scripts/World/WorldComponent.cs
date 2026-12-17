using System;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Worlds
{
    [DisallowMultipleComponent]
    public sealed class WorldComponent : GameFrameworkComponent
    {
        public World ClientWorld { get; private set; }
        public World ServerWorld { get; private set; }
        public bool IsReady => ClientWorld is { IsCreated: true } && ServerWorld is { IsCreated: true };

        public bool CreateGameWorlds()
        {
            if (IsReady) return true;

            DisposeGameWorlds();
            try
            {
                ServerWorld = ClientServerBootstrap.CreateServerWorld("Server World");
                ClientWorld = ClientServerBootstrap.CreateClientWorld("Client World");
                World.DefaultGameObjectInjectionWorld = ClientWorld;
                return true;
            }
            catch (Exception exception)
            {
                DisposeGameWorlds();
                Debug.LogException(exception, this);
                return false;
            }
        }

        public bool CreateGuestWorld()
        {
            DisposeGameWorlds();
            try
            {
                ClientWorld = ClientServerBootstrap.CreateClientWorld("Guest Client World");
                World.DefaultGameObjectInjectionWorld = ClientWorld;
                return true;
            }
            catch (Exception exception)
            {
                DisposeGameWorlds();
                Debug.LogException(exception, this);
                return false;
            }
        }

        public void DisposeGameWorlds()
        {
            var client = ClientWorld;
            var server = ServerWorld;
            ClientWorld = null;
            ServerWorld = null;
            if (client != null && World.DefaultGameObjectInjectionWorld == client)
                World.DefaultGameObjectInjectionWorld = null;

            try
            {
                DisposeWorld(client);
            }
            finally
            {
                DisposeWorld(server);
            }
        }

        private static void DisposeWorld(World world)
        {
            if (world == null || !world.IsCreated) return;

            ScriptBehaviourUpdateOrder.RemoveWorldFromCurrentPlayerLoop(world);
            world.Dispose();
        }

        private void OnDestroy()
        {
            DisposeGameWorlds();
        }
    }
}
