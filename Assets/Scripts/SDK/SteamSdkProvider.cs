#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX || (!UNITY_EDITOR && UNITY_STANDALONE && !UNITY_SERVER)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Steamworks;

namespace Noraneko.Platform
{
    internal sealed class SteamSdkProvider : ISdkProvider
    {
        private const string NameKey = "noraneko_name";
        private const string HostKey = "noraneko_host";
        private const string VersionKey = "noraneko_version";
        private const string PortKey = "noraneko_port";
        private const string SessionKey = "noraneko_world";
        private const string HostIdKey = "noraneko_host_id";

        private readonly string version;
        private readonly SteamRequest<LobbyMatchList_t> search = new();
        private readonly SteamRequest<LobbyCreated_t> create = new();
        private readonly SteamRequest<LobbyEnter_t> join = new();
        private Callback<LobbyDataUpdate_t> dataChanged;
        private Callback<LobbyChatUpdate_t> membersChanged;
        private Callback<GameLobbyJoinRequested_t> inviteAccepted;
        private Callback<GameRichPresenceJoinRequested_t> presenceJoinRequested;
        private Callback<SteamServersDisconnected_t> disconnected;
        private CSteamID lobby;
        private string joinRequest;
        private bool initialized;
        private SteamWorldRelay worldRelay;
        private LobbyVisibility visibility;
        private bool published;

        public SteamSdkProvider(string gameVersion)
        {
            version = "world-1:" + gameVersion;
            if (SteamAPI.InitEx(out var error) != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
                throw new InvalidOperationException("请确认 Steam 客户端和游戏 App ID 可用。" + error);
            initialized = true;
            try
            {
                dataChanged = Callback<LobbyDataUpdate_t>.Create(message =>
                {
                    if (lobby.m_SteamID == message.m_ulSteamIDLobby) RefreshRoom();
                });
                membersChanged = Callback<LobbyChatUpdate_t>.Create(OnMembersChanged);
                inviteAccepted = Callback<GameLobbyJoinRequested_t>.Create(message =>
                {
                    if (message.m_steamIDLobby.IsValid()) joinRequest = ToId(message.m_steamIDLobby);
                });
                presenceJoinRequested = Callback<GameRichPresenceJoinRequested_t>.Create(message =>
                {
                    var id = ReadLaunchLobby(SplitCommandLine(message.m_rgchConnect));
                    if (id != null) joinRequest = id;
                });
                disconnected = Callback<SteamServersDisconnected_t>.Create(_ => OnDisconnected());
                SteamApps.GetLaunchCommandLine(out var commandLine, 4096);
                joinRequest = ReadLaunchLobby(SplitCommandLine(commandLine)) ??
                    ReadLaunchLobby(Environment.GetCommandLineArgs());
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public bool IsAvailable => initialized && SteamUser.BLoggedOn();
        public bool IsBusy => search.IsPending || create.IsPending || join.IsPending;
        public string Status => IsAvailable ? "Steam 已连接。" : "Steam 尚未连接，请检查 Steam 客户端。";
        public LobbySnapshot CurrentRoom { get; private set; }
        public event Action<LobbySnapshot> RoomChanged;

        public void Tick()
        {
            if (!initialized) return;
            SteamAPI.RunCallbacks();
            worldRelay?.Tick();
        }

        public async Task<IReadOnlyList<LobbySummary>> SearchLobbiesAsync(LobbyQuery query)
        {
            if (search.IsPending) throw new InvalidOperationException("正在搜索房间。");
            SteamMatchmaking.AddRequestLobbyListStringFilter(VersionKey, version,
                ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(Math.Max(1, query.FreeSlots));
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(query.Region == LobbyRegion.Worldwide
                ? ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide
                : ELobbyDistanceFilter.k_ELobbyDistanceFilterDefault);
            var result = await search.Run(SteamMatchmaking.RequestLobbyList());
            RequireOnline();
            var rooms = new List<LobbySummary>();
            for (var index = 0; index < result.m_nLobbiesMatching; index++)
            {
                var id = SteamMatchmaking.GetLobbyByIndex(index);
                if (!id.IsValid() || string.IsNullOrEmpty(SteamMatchmaking.GetLobbyData(id, SessionKey))) continue;
                var summary = ReadSummary(id, SteamMatchmaking.GetLobbyData(id, HostKey));
                if (!string.IsNullOrEmpty(query.Name) &&
                    summary.Name.IndexOf(query.Name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                rooms.Add(summary);
            }
            return rooms.AsReadOnly();
        }

        public async Task<LobbySnapshot> CreateLobbyAsync(LobbyOptions options)
        {
            RequireRoomOperation();
            var type = ToSteamVisibility(options.Visibility);
            var result = await create.Run(SteamMatchmaking.CreateLobby(type, options.Capacity));
            RequireOnline();
            if (result.m_eResult != EResult.k_EResultOK)
                throw new InvalidOperationException($"创建房间失败（{result.m_eResult}）。");
            lobby = new CSteamID(result.m_ulSteamIDLobby);
            visibility = options.Visibility;
            try
            {
                if (!SteamMatchmaking.SetLobbyJoinable(lobby, false) ||
                    !SteamMatchmaking.SetLobbyData(lobby, NameKey, options.Name) ||
                    !SteamMatchmaking.SetLobbyData(lobby, HostKey, SteamFriends.GetPersonaName()))
                    throw new InvalidOperationException("写入房间资料失败。");
                return EnterLobby();
            }
            catch
            {
                LeaveLobby();
                throw;
            }
        }

        public async Task<LobbySnapshot> JoinLobbyAsync(string id)
        {
            RequireRoomOperation();
            var target = ParseId(id);
            var result = await join.Run(SteamMatchmaking.JoinLobby(target));
            RequireOnline();
            var response = (EChatRoomEnterResponse)result.m_EChatRoomEnterResponse;
            if (response != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
                throw new InvalidOperationException($"加入房间失败（{response}）。");
            lobby = new CSteamID(result.m_ulSteamIDLobby);
            try
            {
                if (!string.Equals(SteamMatchmaking.GetLobbyData(lobby, VersionKey), version, StringComparison.Ordinal))
                    throw new InvalidOperationException("房间的游戏版本与当前客户端不一致。");
                return EnterLobby();
            }
            catch
            {
                LeaveLobby();
                throw;
            }
        }

        public void LeaveLobby()
        {
            var previous = lobby;
            lobby = CSteamID.Nil;
            if (initialized && previous.IsValid())
            {
                if (published && SteamMatchmaking.GetLobbyOwner(previous) == SteamUser.GetSteamID())
                {
                    SteamMatchmaking.SetLobbyJoinable(previous, false);
                    SteamMatchmaking.DeleteLobbyData(previous, SessionKey);
                    SteamFriends.SetRichPresence("connect", string.Empty);
                }
                SteamMatchmaking.LeaveLobby(previous);
            }
            published = false;
            Publish(null);
        }

        public void SetLobbyVisibility(LobbyVisibility visibility)
        {
            RequireLobbyOwner();
            if (!SteamMatchmaking.SetLobbyType(lobby, ToSteamVisibility(visibility)))
                throw new InvalidOperationException("调整世界可见性失败。");
            this.visibility = visibility;
            PublishFriendJoin();
        }

        public void PublishWorld(int virtualPort, string sessionId)
        {
            RequireLobbyOwner();
            if (!SteamMatchmaking.SetLobbyData(lobby, HostIdKey, ToId(SteamUser.GetSteamID())) ||
                !SteamMatchmaking.SetLobbyData(lobby, PortKey, virtualPort.ToString(CultureInfo.InvariantCulture)) ||
                !SteamMatchmaking.SetLobbyData(lobby, SessionKey, sessionId) ||
                !SteamMatchmaking.SetLobbyData(lobby, VersionKey, version) ||
                !SteamMatchmaking.SetLobbyJoinable(lobby, true))
                throw new InvalidOperationException("发布世界连接信息失败。");
            published = true;
            PublishFriendJoin();
        }

        private void PublishFriendJoin()
        {
            if (!published) return;
            SteamFriends.SetRichPresence("connect", visibility == LobbyVisibility.Private
                ? string.Empty : "+connect_lobby " + ToId(lobby));
        }

        public WorldAddress ReadWorld()
        {
            if (!lobby.IsValid()) throw new InvalidOperationException("尚未进入世界大厅。");
            var host = SteamMatchmaking.GetLobbyData(lobby, HostIdKey);
            var session = SteamMatchmaking.GetLobbyData(lobby, SessionKey);
            if (string.IsNullOrEmpty(session) || host != ToId(SteamMatchmaking.GetLobbyOwner(lobby)) ||
                !int.TryParse(SteamMatchmaking.GetLobbyData(lobby, PortKey), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var port) || port is < 0 or >= 1000)
                throw new InvalidOperationException("房主已关闭或离开这个世界。");
            return new WorldAddress(host, port, session);
        }

        public IWorldRelay OpenWorldRelay(ushort serverPort, int virtualPort)
        {
            RequireOnline();
            worldRelay?.Dispose();
            return worldRelay = SteamWorldRelay.OpenHost(serverPort, virtualPort, IsWorldMember);
        }

        public IWorldRelay ConnectWorldRelay(WorldAddress address)
        {
            RequireOnline();
            worldRelay?.Dispose();
            return worldRelay = SteamWorldRelay.ConnectGuest(ParseId(address.HostId), address.Port);
        }

        private bool IsWorldMember(CSteamID id)
        {
            if (!IsAvailable || !id.IsValid() || !lobby.IsValid() ||
                SteamMatchmaking.GetLobbyOwner(lobby) != SteamUser.GetSteamID()) return false;
            var count = SteamMatchmaking.GetNumLobbyMembers(lobby);
            for (var index = 0; index < count; index++)
                if (SteamMatchmaking.GetLobbyMemberByIndex(lobby, index) == id) return true;
            return false;
        }

        private void RequireLobbyOwner()
        {
            if (!lobby.IsValid() || SteamMatchmaking.GetLobbyOwner(lobby) != SteamUser.GetSteamID())
                throw new InvalidOperationException("只有房主可以开放和调整世界。");
        }

        private static ELobbyType ToSteamVisibility(LobbyVisibility visibility) => visibility switch
        {
            LobbyVisibility.Public => ELobbyType.k_ELobbyTypePublic,
            LobbyVisibility.FriendsOnly => ELobbyType.k_ELobbyTypeFriendsOnly,
            LobbyVisibility.Private => ELobbyType.k_ELobbyTypePrivate,
            _ => throw new ArgumentOutOfRangeException(nameof(visibility))
        };

        public bool TryOpenInviteDialog()
        {
            if (!lobby.IsValid() || !SteamUtils.IsOverlayEnabled()) return false;
            SteamFriends.ActivateGameOverlayInviteDialog(lobby);
            return true;
        }

        public IReadOnlyList<SdkFriend> GetFriends()
        {
            const EFriendFlags flags = EFriendFlags.k_EFriendFlagImmediate;
            var result = new List<SdkFriend>();
            var count = SteamFriends.GetFriendCount(flags);
            for (var index = 0; index < count; index++)
            {
                var id = SteamFriends.GetFriendByIndex(index, flags);
                var state = SteamFriends.GetFriendPersonaState(id);
                result.Add(new SdkFriend(ToId(id), SteamFriends.GetFriendPersonaName(id),
                    state != EPersonaState.k_EPersonaStateOffline));
            }
            return result.AsReadOnly();
        }

        public void InviteFriend(string id)
        {
            if (!lobby.IsValid() || !SteamMatchmaking.InviteUserToLobby(lobby, ParseId(id)))
                throw new InvalidOperationException("发送邀请失败。");
        }

        public bool TryTakeJoinRequest(out string id)
        {
            id = joinRequest;
            joinRequest = null;
            return id != null;
        }

        private LobbySnapshot EnterLobby()
        {
            RefreshRoom();
            return CurrentRoom;
        }

        private void OnMembersChanged(LobbyChatUpdate_t message)
        {
            if (lobby.m_SteamID != message.m_ulSteamIDLobby) return;
            var state = (EChatMemberStateChange)message.m_rgfChatMemberStateChange;
            var removed = (state & (EChatMemberStateChange.k_EChatMemberStateChangeLeft |
                EChatMemberStateChange.k_EChatMemberStateChangeDisconnected |
                EChatMemberStateChange.k_EChatMemberStateChangeKicked |
                EChatMemberStateChange.k_EChatMemberStateChangeBanned)) != 0;
            if (removed && message.m_ulSteamIDUserChanged == SteamUser.GetSteamID().m_SteamID)
            {
                lobby = CSteamID.Nil;
                Publish(null);
                return;
            }
            RefreshRoom();
        }

        private void RefreshRoom()
        {
            if (!lobby.IsValid()) return;
            var owner = SteamMatchmaking.GetLobbyOwner(lobby);
            var local = SteamUser.GetSteamID();
            var ownerName = SteamMatchmaking.GetLobbyData(lobby, HostKey);
            var room = ReadSummary(lobby, ownerName);
            var members = new List<LobbyMember>(room.Count);
            for (var index = 0; index < room.Count; index++)
            {
                var id = SteamMatchmaking.GetLobbyMemberByIndex(lobby, index);
                if (!id.IsValid()) continue;
                members.Add(new LobbyMember(ToId(id), SteamFriends.GetFriendPersonaName(id), id == local));
            }
            Publish(new LobbySnapshot(room, ToId(owner), members.ToArray()));
        }

        private static LobbySummary ReadSummary(CSteamID id, string hostName)
        {
            var name = SteamMatchmaking.GetLobbyData(id, NameKey);
            return new LobbySummary(ToId(id), string.IsNullOrEmpty(name) ? "房间" : name, hostName,
                SteamMatchmaking.GetNumLobbyMembers(id), SteamMatchmaking.GetLobbyMemberLimit(id));
        }

        private void Publish(LobbySnapshot room)
        {
            if (CurrentRoom == null && room == null) return;
            CurrentRoom = room;
            RoomChanged?.Invoke(room);
        }

        private void OnDisconnected()
        {
            var failure = new InvalidOperationException("与 Steam 的连接已断开。");
            search.Fail(failure);
            create.Fail(failure);
            join.Fail(failure);
            worldRelay?.Dispose();
            worldRelay = null;
            published = false;
            lobby = CSteamID.Nil;
            Publish(null);
        }

        private void RequireOnline()
        {
            if (!IsAvailable) throw new InvalidOperationException(Status);
        }

        private void RequireRoomOperation()
        {
            RequireOnline();
            if (lobby.IsValid() || create.IsPending || join.IsPending)
                throw new InvalidOperationException("已加入房间或正在处理入房请求。");
        }

        private static string ReadLaunchLobby(string[] args)
        {
            for (var index = 0; index + 1 < args.Length; index++)
                if (args[index] == "+connect_lobby" &&
                    ulong.TryParse(args[index + 1].Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
                    new CSteamID(value).IsValid()) return ToId(new CSteamID(value));
            return null;
        }

        private static string[] SplitCommandLine(string value) =>
            (value ?? string.Empty).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        private static string ToId(CSteamID id) => id.m_SteamID.ToString(CultureInfo.InvariantCulture);

        private static CSteamID ParseId(string id)
        {
            if (ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                var steamId = new CSteamID(value);
                if (steamId.IsValid()) return steamId;
            }
            throw new ArgumentException("无效的平台 ID。", nameof(id));
        }

        public void Dispose()
        {
            try
            {
                worldRelay?.Dispose();
                worldRelay = null;
                LeaveLobby();
            }
            finally
            {
                search.Dispose();
                create.Dispose();
                join.Dispose();
                dataChanged?.Dispose();
                membersChanged?.Dispose();
                inviteAccepted?.Dispose();
                presenceJoinRequested?.Dispose();
                disconnected?.Dispose();
                if (initialized)
                {
                    initialized = false;
                    SteamAPI.Shutdown();
                }
            }
        }

        private sealed class SteamRequest<T> : IDisposable
        {
            private readonly CallResult<T> callback;
            private TaskCompletionSource<T> pending;

            public SteamRequest() => callback = CallResult<T>.Create(Complete);
            public bool IsPending => pending != null;

            public Task<T> Run(SteamAPICall_t handle)
            {
                if (handle == SteamAPICall_t.Invalid)
                    throw new InvalidOperationException("Steam 未接受请求。");
                var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = completion;
                callback.Set(handle);
                return completion.Task;
            }

            public void Fail(Exception failure)
            {
                var completion = pending;
                pending = null;
                callback.Cancel();
                completion?.TrySetException(failure);
            }

            private void Complete(T result, bool failed)
            {
                var completion = pending;
                pending = null;
                if (failed) completion?.TrySetException(new InvalidOperationException("Steam 请求失败，请重试。"));
                else completion?.TrySetResult(result);
            }

            public void Dispose()
            {
                Fail(new OperationCanceledException());
                callback.Dispose();
            }
        }
    }
}
#endif
