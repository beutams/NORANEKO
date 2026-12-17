using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Platform
{
    [DisallowMultipleComponent]
    public sealed class SdkComponent : GameFrameworkComponent
    {
        [SerializeField] private SdkKind selected = SdkKind.Steam;
        private ISdkProvider provider;
        private bool initialized;
        private string unavailableReason = "平台服务尚未初始化。";

        public bool IsAvailable => provider?.IsAvailable == true;
        public string Status => provider?.Status ?? unavailableReason;
        public event Action<LobbySnapshot> RoomChanged;

        public void Initialize()
        {
            if (!initialized) TrySelect(selected);
        }

        public bool TrySelect(SdkKind kind)
        {
            if (provider?.IsBusy == true || provider?.CurrentRoom != null) return false;
            if (kind != SdkKind.Steam && kind != SdkKind.Offline) return false;

            ReleaseProvider();
            selected = kind;
            initialized = true;
            if (kind == SdkKind.Offline)
            {
                unavailableReason = "当前使用离线模式。";
                return true;
            }

#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX || (!UNITY_EDITOR && UNITY_STANDALONE && !UNITY_SERVER)
            try
            {
                provider = new SteamSdkProvider(Application.version);
                provider.RoomChanged += OnRoomChanged;
                return true;
            }
            catch (Exception ex)
            {
                unavailableReason = $"Steam 初始化失败。{ex.Message}";
                Debug.LogWarning(unavailableReason, this);
                return false;
            }
#else
            unavailableReason = "当前环境不支持 Steam 客户端。";
            return false;
#endif
        }

        public Task<IReadOnlyList<LobbySummary>> SearchLobbiesAsync(LobbyQuery query) =>
            RequireProvider().SearchLobbiesAsync(query);
        public Task<LobbySnapshot> CreateLobbyAsync(LobbyOptions options) => RequireProvider().CreateLobbyAsync(options);
        public Task<LobbySnapshot> JoinLobbyAsync(string id) => RequireProvider().JoinLobbyAsync(id);
        public void LeaveLobby() => provider?.LeaveLobby();
        public void SetLobbyVisibility(LobbyVisibility visibility) => RequireProvider().SetLobbyVisibility(visibility);
        public void PublishWorld(int virtualPort, string sessionId) => RequireProvider().PublishWorld(virtualPort, sessionId);
        public WorldAddress ReadWorld() => RequireProvider().ReadWorld();
        internal IWorldRelay OpenWorldRelay(ushort serverPort, int virtualPort) =>
            RequireProvider().OpenWorldRelay(serverPort, virtualPort);
        internal IWorldRelay ConnectWorldRelay(WorldAddress address) => RequireProvider().ConnectWorldRelay(address);
        public bool TryOpenInviteDialog() => RequireProvider().TryOpenInviteDialog();
        public IReadOnlyList<SdkFriend> GetFriends() => RequireProvider().GetFriends();
        public void InviteFriend(string id) => RequireProvider().InviteFriend(id);

        public bool TryTakeJoinRequest(out string id)
        {
            id = null;
            return IsAvailable && provider.TryTakeJoinRequest(out id);
        }

        private ISdkProvider RequireProvider() =>
            IsAvailable ? provider : throw new InvalidOperationException(Status);

        private void OnRoomChanged(LobbySnapshot room) => RoomChanged?.Invoke(room);
        private void Update() => provider?.Tick();
        private void OnDestroy() => ReleaseProvider();

        private void ReleaseProvider()
        {
            if (provider == null) return;
            provider.RoomChanged -= OnRoomChanged;
            provider.Dispose();
            provider = null;
        }
    }
}
