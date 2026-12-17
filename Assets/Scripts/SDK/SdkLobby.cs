using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Noraneko.Platform
{
    public enum SdkKind { Offline, Steam }
    public enum LobbyVisibility { Public, FriendsOnly, Private }
    public enum LobbyRegion { Nearby, Worldwide }

    public readonly struct WorldAddress
    {
        public string HostId { get; }
        public int Port { get; }
        public string SessionId { get; }

        internal WorldAddress(string hostId, int port, string sessionId)
        {
            HostId = hostId;
            Port = port;
            SessionId = sessionId;
        }
    }

    internal interface IWorldRelay : IDisposable
    {
        ushort LocalPort { get; }
        bool IsConnected { get; }
        string Failure { get; }
        void Tick();
        bool TryTakeClosedPeer(out ushort port);
    }

    public readonly struct LobbyQuery
    {
        public LobbyRegion Region { get; }
        public int FreeSlots { get; }
        public string Name { get; }

        public LobbyQuery(LobbyRegion region, int freeSlots, string name)
        {
            Region = region;
            FreeSlots = Math.Max(1, freeSlots);
            Name = name?.Trim() ?? string.Empty;
        }
    }

    public readonly struct LobbyOptions
    {
        public string Name { get; }
        public int Capacity { get; }
        public LobbyVisibility Visibility { get; }

        public LobbyOptions(string name, int capacity, LobbyVisibility visibility)
        {
            Name = name?.Trim();
            Capacity = capacity;
            Visibility = visibility;
        }
    }

    public sealed class LobbySummary
    {
        public string Id { get; }
        public string Name { get; }
        public string HostName { get; }
        public int Count { get; }
        public int Capacity { get; }

        internal LobbySummary(string id, string name, string hostName, int count, int capacity)
        {
            Id = id;
            Name = name;
            HostName = hostName;
            Count = count;
            Capacity = capacity;
        }
    }

    public sealed class LobbyMember
    {
        public string Id { get; }
        public string Name { get; }
        public bool IsLocal { get; }

        internal LobbyMember(string id, string name, bool local)
        {
            Id = id;
            Name = name;
            IsLocal = local;
        }
    }

    public sealed class LobbySnapshot
    {
        public LobbySummary Room { get; }
        public string OwnerId { get; }
        public IReadOnlyList<LobbyMember> Members { get; }

        internal LobbySnapshot(LobbySummary room, string ownerId, LobbyMember[] members)
        {
            Room = room;
            OwnerId = ownerId;
            Members = Array.AsReadOnly(members);
        }
    }

    public readonly struct SdkFriend
    {
        public string Id { get; }
        public string Name { get; }
        public bool Online { get; }

        internal SdkFriend(string id, string name, bool online)
        {
            Id = id;
            Name = name;
            Online = online;
        }
    }

    internal interface ISdkProvider : IDisposable
    {
        bool IsAvailable { get; }
        bool IsBusy { get; }
        string Status { get; }
        LobbySnapshot CurrentRoom { get; }
        event Action<LobbySnapshot> RoomChanged;
        void Tick();
        Task<IReadOnlyList<LobbySummary>> SearchLobbiesAsync(LobbyQuery query);
        Task<LobbySnapshot> CreateLobbyAsync(LobbyOptions options);
        Task<LobbySnapshot> JoinLobbyAsync(string id);
        void LeaveLobby();
        void SetLobbyVisibility(LobbyVisibility visibility);
        void PublishWorld(int virtualPort, string sessionId);
        WorldAddress ReadWorld();
        IWorldRelay OpenWorldRelay(ushort serverPort, int virtualPort);
        IWorldRelay ConnectWorldRelay(WorldAddress address);
        bool TryOpenInviteDialog();
        IReadOnlyList<SdkFriend> GetFriends();
        void InviteFriend(string id);
        bool TryTakeJoinRequest(out string id);
    }
}
