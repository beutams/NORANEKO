#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX || (!UNITY_EDITOR && UNITY_STANDALONE && !UNITY_SERVER)
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Steamworks;
using UnityEngine;

namespace Noraneko.Platform
{
    // The NetCode listener keeps its local endpoint for the lifetime of the world.
    // Each accepted Steam member gets a separate loopback socket on that listener.
    internal sealed class SteamWorldRelay : IWorldRelay
    {
        private const int DatagramLimit = 8192;
        private const int BatchSize = 16;
        private const int GuestLimit = 15;
        private readonly byte[] buffer = new byte[DatagramLimit];
        private readonly IntPtr[] messages = new IntPtr[BatchSize];
        private readonly Dictionary<HSteamNetConnection, Peer> peers = new();
        private readonly List<HSteamNetConnection> handles = new();
        private readonly Queue<ushort> closedPeers = new();
        private readonly Callback<SteamNetConnectionStatusChangedCallback_t> connectionChanged;
        private readonly Func<CSteamID, bool> authorize;
        private HSteamListenSocket listener;
        private HSteamNetConnection guestConnection;
        private bool disposed;

        private SteamWorldRelay(ushort serverPort, Func<CSteamID, bool> authorize)
        {
            this.authorize = authorize;
            LocalPort = serverPort;
            connectionChanged = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionChanged);
        }

        public ushort LocalPort { get; private set; }
        public bool IsConnected => peers.TryGetValue(guestConnection, out var peer) && peer.Connected;
        public string Failure { get; private set; }

        public static SteamWorldRelay OpenHost(ushort serverPort, int virtualPort, Func<CSteamID, bool> authorize)
        {
            SteamNetworkingUtils.InitRelayNetworkAccess();
            var relay = new SteamWorldRelay(serverPort, authorize);
            try
            {
                relay.listener = SteamNetworkingSockets.CreateListenSocketP2P(virtualPort, 0, null);
                if (relay.listener == HSteamListenSocket.Invalid)
                    throw new InvalidOperationException("无法启动 Steam 联机监听。");
                return relay;
            }
            catch
            {
                relay.Dispose();
                throw;
            }
        }

        public static SteamWorldRelay ConnectGuest(CSteamID host, int virtualPort)
        {
            SteamNetworkingUtils.InitRelayNetworkAccess();
            var relay = new SteamWorldRelay(0, null);
            Socket socket = null;
            try
            {
                socket = CreateLoopbackSocket();
                relay.LocalPort = (ushort)((IPEndPoint)socket.LocalEndPoint).Port;
                var identity = new SteamNetworkingIdentity();
                identity.SetSteamID(host);
                relay.guestConnection = SteamNetworkingSockets.ConnectP2P(ref identity, virtualPort, 0, null);
                if (relay.guestConnection == HSteamNetConnection.Invalid)
                    throw new InvalidOperationException("无法发起 Steam 联机连接。");
                relay.peers.Add(relay.guestConnection, new Peer(host) { Socket = socket });
                return relay;
            }
            catch
            {
                socket?.Dispose();
                if (relay.guestConnection != HSteamNetConnection.Invalid && !relay.peers.ContainsKey(relay.guestConnection))
                    SteamNetworkingSockets.CloseConnection(relay.guestConnection, 0, "Steam connection setup failed", false);
                relay.Dispose();
                throw;
            }
        }

        public void Tick()
        {
            if (disposed) return;
            handles.Clear();
            handles.AddRange(peers.Keys);
            foreach (var handle in handles)
            {
                var peer = peers[handle];
                try
                {
                    if (peer.Socket == null) TryAccept(handle, peer);
                    else if (peer.Connected) Pump(handle, peer);
                }
                catch (Exception ex)
                {
                    Drop(handle, ex.Message);
                }
            }
        }

        public bool TryTakeClosedPeer(out ushort port) => closedPeers.TryDequeue(out port);

        private void OnConnectionChanged(SteamNetConnectionStatusChangedCallback_t message)
        {
            if (disposed) return;
            var handle = message.m_hConn;
            var state = message.m_info.m_eState;
            if (peers.TryGetValue(handle, out var existing))
            {
                if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
                    existing.Connected = true;
                else if (state is ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer or
                    ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
                    Drop(handle, "与房主的 Steam 连接已断开。");
                return;
            }

            if (listener == HSteamListenSocket.Invalid || message.m_info.m_hListenSocket != listener ||
                state != ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting) return;
            var id = message.m_info.m_identityRemote.GetSteamID();
            var isDuplicate = false;
            foreach (var value in peers.Values) isDuplicate |= value.Id == id;
            if (!id.IsValid() || isDuplicate || peers.Count >= GuestLimit)
            {
                SteamNetworkingSockets.CloseConnection(handle, 0, "Guest rejected", false);
                return;
            }

            // Membership updates on the host can arrive after the connection request.
            peers.Add(handle, new Peer(id) { ApprovalDeadline = Time.realtimeSinceStartupAsDouble + 1.5 });
        }

        private void TryAccept(HSteamNetConnection handle, Peer peer)
        {
            if (!authorize(peer.Id))
            {
                if (Time.realtimeSinceStartupAsDouble >= peer.ApprovalDeadline)
                    Drop(handle, "Guest is not a member of this world");
                return;
            }
            peer.Socket = CreateLoopbackSocket();
            peer.Socket.Connect(new IPEndPoint(IPAddress.Loopback, LocalPort));
            if (SteamNetworkingSockets.AcceptConnection(handle) != EResult.k_EResultOK)
                Drop(handle, "Unable to accept Steam connection");
        }

        private void Pump(HSteamNetConnection handle, Peer peer)
        {
            var outgoing = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                for (var index = 0; index < BatchSize && peer.Socket.Poll(0, SelectMode.SelectRead); index++)
                {
                    var length = ReadDatagram(peer);
                    if (length <= 0) continue;
                    var result = SteamNetworkingSockets.SendMessageToConnection(handle, outgoing.AddrOfPinnedObject(),
                        (uint)length, Constants.k_nSteamNetworkingSend_UnreliableNoNagle, out _);
                    if (result != EResult.k_EResultOK && result != EResult.k_EResultLimitExceeded)
                        throw new InvalidOperationException("Steam 数据发送失败。");
                }
            }
            finally { outgoing.Free(); }

            var count = SteamNetworkingSockets.ReceiveMessagesOnConnection(handle, messages, messages.Length);
            if (count < 0) throw new InvalidOperationException("Steam 数据连接不可用。");
            try
            {
                for (var index = 0; index < count; index++)
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(messages[index]);
                    if (message.m_cbSize <= 0 || message.m_cbSize > buffer.Length ||
                        (!peer.Socket.Connected && peer.LocalClient == null)) continue;
                    Marshal.Copy(message.m_pData, buffer, 0, message.m_cbSize);
                    try
                    {
                        if (peer.Socket.Connected) peer.Socket.Send(buffer, 0, message.m_cbSize, SocketFlags.None);
                        else peer.Socket.SendTo(buffer, 0, message.m_cbSize, SocketFlags.None, peer.LocalClient);
                    }
                    catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock) { }
                }
            }
            finally
            {
                for (var index = 0; index < count; index++) SteamNetworkingMessage_t.Release(messages[index]);
            }
        }

        private int ReadDatagram(Peer peer)
        {
            try
            {
                if (peer.Socket.Connected) return peer.Socket.Receive(buffer);
                EndPoint endpoint = new IPEndPoint(IPAddress.Any, 0);
                var count = peer.Socket.ReceiveFrom(buffer, ref endpoint);
                if (endpoint is not IPEndPoint ip || !IPAddress.IsLoopback(ip.Address)) return 0;
                peer.LocalClient ??= endpoint;
                return peer.LocalClient.Equals(endpoint) ? count : 0;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.WouldBlock or SocketError.MessageSize)
            {
                return 0;
            }
        }

        private static Socket CreateLoopbackSocket()
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                socket.Blocking = false;
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        private void Drop(HSteamNetConnection handle, string reason)
        {
            if (!peers.Remove(handle, out var peer)) return;
            if (peer.Socket != null && listener != HSteamListenSocket.Invalid &&
                peer.Socket.LocalEndPoint is IPEndPoint endpoint)
                closedPeers.Enqueue((ushort)endpoint.Port);
            peer.Socket?.Dispose();
            SteamNetworkingSockets.CloseConnection(handle, 0, reason, false);
            if (handle == guestConnection) Failure = reason;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            connectionChanged.Dispose();
            handles.Clear();
            handles.AddRange(peers.Keys);
            foreach (var handle in handles) Drop(handle, "World connection closed");
            if (listener != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(listener);
            listener = HSteamListenSocket.Invalid;
        }

        private sealed class Peer
        {
            public readonly CSteamID Id;
            public Socket Socket;
            public EndPoint LocalClient;
            public bool Connected;
            public double ApprovalDeadline;

            public Peer(CSteamID id) => Id = id;
        }
    }
}
#endif
