using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using Unity.Networking.Transport;
using UnityEngine;

namespace Noraneko.Multiplayer
{
    internal static class GameConnection
    {
        private const double HandshakeTimeout = 20;

        public static ushort Listen(World server)
        {
            ushort port;
            using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                probe.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                port = (ushort)((IPEndPoint)probe.LocalEndPoint).Port;
            }

            using var query = server.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<NetworkStreamDriver>());
            ref var driver = ref query.GetSingletonRW<NetworkStreamDriver>().ValueRW;
            if (!driver.Listen(NetworkEndpoint.LoopbackIpv4.WithPort(port)))
                throw new InvalidOperationException("无法启动本地游戏监听。");
            return port;
        }

        public static Entity Connect(World client, ushort localPort)
        {
            using var query = client.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<NetworkStreamDriver>());
            ref var driver = ref query.GetSingletonRW<NetworkStreamDriver>().ValueRW;
            var connection = driver.Connect(client.EntityManager, NetworkEndpoint.LoopbackIpv4.WithPort(localPort));
            if (connection == Entity.Null)
                throw new InvalidOperationException("无法创建游戏连接。");
            return connection;
        }

        public static bool IsConnected(World client, Entity connection) =>
            client is { IsCreated: true } && connection != Entity.Null &&
            client.EntityManager.Exists(connection) && client.EntityManager.HasComponent<NetworkId>(connection);

        public static void EnterLocalPlay(World client, World server, Entity clientConnection)
        {
            var networkId = client.EntityManager.GetComponentData<NetworkId>(clientConnection).Value;
            var manager = server.EntityManager;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<NetworkId>(),
                ComponentType.ReadOnly<NetworkStreamConnection>());
            using var connections = query.ToEntityArray(Allocator.Temp);
            foreach (var connection in connections)
            {
                if (manager.GetComponentData<NetworkId>(connection).Value != networkId) continue;
                manager.AddComponent<NetworkStreamInGame>(connection);
                client.EntityManager.AddComponent<NetworkStreamInGame>(clientConnection);
                return;
            }
            throw new InvalidOperationException("本地服务器连接已断开。");
        }

        public static void DisconnectRelayedClient(World server, ushort port)
        {
            if (server is not { IsCreated: true }) return;
            var manager = server.EntityManager;
            using var drivers = manager.CreateEntityQuery(ComponentType.ReadWrite<NetworkStreamDriver>());
            ref var driver = ref drivers.GetSingletonRW<NetworkStreamDriver>().ValueRW;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<NetworkStreamConnection>(),
                ComponentType.Exclude<NetworkStreamRequestDisconnect>());
            using var connections = query.ToEntityArray(Allocator.Temp);
            var remote = NetworkEndpoint.LoopbackIpv4.WithPort(port);
            foreach (var connection in connections)
            {
                var stream = manager.GetComponentData<NetworkStreamConnection>(connection);
                if (driver.GetRemoteEndPoint(stream) != remote) continue;
                manager.AddComponent<NetworkStreamRequestDisconnect>(connection);
                return;
            }
        }

        public static async Task WaitForHandshakeAsync(World client, Entity connection, CancellationToken token,
            Func<string> transportFailure = null)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + HandshakeTimeout;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var failure = transportFailure?.Invoke();
                if (!string.IsNullOrEmpty(failure)) throw new InvalidOperationException(failure);
                if (!client.IsCreated || !client.EntityManager.Exists(connection))
                    throw new InvalidOperationException("游戏连接在握手前已断开。");
                if (IsConnected(client, connection)) return;
                if (Time.realtimeSinceStartupAsDouble >= deadline)
                    throw new TimeoutException("连接世界超时。");
                await Awaitable.NextFrameAsync(token);
            }
        }
    }
}
