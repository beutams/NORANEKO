using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.Platform;
using Noraneko.Worlds;
using Unity.Entities;
using UnityEngine;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;

namespace Noraneko.Multiplayer
{
    [DisallowMultipleComponent]
    public sealed class MatchmakingComponent : GameFrameworkComponent
    {
        private SdkComponent sdk;
        private IWorldRelay relay;
        private World serverWorld;
        private World guestWorld;
        private Entity guestConnection;
        private bool closing;
        private int operationVersion;
        private int searchVersion;
        private bool previousRunInBackground;
        private bool runningInBackground;

        public IReadOnlyList<LobbySummary> Rooms { get; private set; } = Array.Empty<LobbySummary>();
        public LobbySnapshot CurrentRoom { get; private set; }
        public LobbyVisibility Visibility { get; private set; } = LobbyVisibility.FriendsOnly;
        public string Status { get; private set; }
        public bool IsSearching { get; private set; }
        public bool IsBusy { get; private set; }
        public bool HostOpen { get; private set; }
        public bool GuestConnected { get; private set; }
        public bool IsAvailable => sdk != null && sdk.IsAvailable;
        public string PlatformStatus => sdk != null ? sdk.Status : "未配置平台服务。";
        public bool CanInvite => IsAvailable && HostOpen && CurrentRoom != null;
        public event Action Changed;

        public void Initialize()
        {
            if (sdk != null) return;
            sdk = GameEntry.GetComponent<SdkComponent>();
            if (sdk != null) sdk.RoomChanged += OnRoomChanged;
        }

        public void ClearSearch()
        {
            searchVersion++;
            Rooms = Array.Empty<LobbySummary>();
            if (!IsBusy && CurrentRoom == null) Status = null;
        }

        public bool TryTakeInvite(out string id)
        {
            id = null;
            return !IsBusy && sdk != null && sdk.TryTakeJoinRequest(out id);
        }

        public async Task SearchAsync(LobbyQuery query)
        {
            if (IsSearching || IsBusy || !IsAvailable || CurrentRoom != null) return;
            var version = searchVersion;
            IsSearching = true;
            SetStatus(null);
            try
            {
                var rooms = await sdk.SearchLobbiesAsync(query);
                if (version == searchVersion) Rooms = rooms;
            }
            catch (Exception ex)
            {
                if (version == searchVersion) Status = ex.Message;
            }
            finally
            {
                IsSearching = false;
                Changed?.Invoke();
            }
        }

        public async Task OpenWorldAsync(ushort serverPort, LobbyVisibility visibility)
        {
            if (IsBusy || HostOpen || CurrentRoom != null) return;
            if (!IsAvailable || serverPort == 0)
            {
                SetStatus(IsAvailable ? "本地世界尚未就绪。" : PlatformStatus);
                return;
            }

            var version = BeginOperation("正在开放世界…");
            try
            {
                var lobby = await sdk.CreateLobbyAsync(new LobbyOptions("我的世界", 4, visibility));
                if (version != operationVersion)
                {
                    if (sdk != null) sdk.LeaveLobby();
                    return;
                }

                var virtualPort = UnityEngine.Random.Range(32, 1000);
                var worlds = GameEntry.GetComponent<WorldComponent>();
                serverWorld = worlds != null ? worlds.ServerWorld : null;
                if (serverWorld is not { IsCreated: true }) throw new InvalidOperationException("本地世界尚未就绪。");
                relay = sdk.OpenWorldRelay(serverPort, virtualPort);
                sdk.PublishWorld(virtualPort, Guid.NewGuid().ToString("N"));
                CurrentRoom = lobby;
                Visibility = visibility;
                HostOpen = true;
                Status = "世界已开放。";
            }
            catch (Exception ex)
            {
                if (version == operationVersion)
                {
                    ReleaseSession();
                    Status = ex.Message;
                }
            }
            finally
            {
                IsBusy = false;
                if (!HostOpen && !GuestConnected) SetBackground(false);
                Changed?.Invoke();
            }
        }

        public void SetVisibility(LobbyVisibility visibility)
        {
            if (IsBusy) return;
            try
            {
                if (HostOpen) sdk.SetLobbyVisibility(visibility);
                Visibility = visibility;
                Changed?.Invoke();
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        public bool Invite()
        {
            if (!CanInvite) return false;
            try { return sdk.TryOpenInviteDialog(); }
            catch (Exception ex) { SetStatus(ex.Message); return false; }
        }

        public IReadOnlyList<SdkFriend> GetInviteFriends()
        {
            if (!CanInvite) return Array.Empty<SdkFriend>();
            try { return sdk.GetFriends(); }
            catch (Exception ex) { SetStatus(ex.Message); return Array.Empty<SdkFriend>(); }
        }

        public void InviteFriend(string id)
        {
            if (!CanInvite) return;
            try
            {
                sdk.InviteFriend(id);
                SetStatus("邀请已发送。");
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }

        public async Task JoinWorldAsync(WorldComponent worlds, string roomId, CancellationToken cancellation)
        {
            if (IsBusy || CurrentRoom != null || HostOpen)
                throw new InvalidOperationException("当前正在处理另一个世界。");
            if (!IsAvailable) throw new InvalidOperationException(PlatformStatus);

            var version = BeginOperation("正在加入世界大厅…");
            try
            {
                var joined = await sdk.JoinLobbyAsync(roomId);
                CheckOperation(version, cancellation);
                CurrentRoom = joined;
                var address = sdk.ReadWorld();
                var link = relay = sdk.ConnectWorldRelay(address);
                SetStatus("正在连接房主…");
                var deadline = Time.realtimeSinceStartupAsDouble + 20;
                while (!link.IsConnected)
                {
                    CheckOperation(version, cancellation);
                    if (link.Failure != null) throw new InvalidOperationException(link.Failure);
                    if (Time.realtimeSinceStartupAsDouble >= deadline)
                        throw new TimeoutException("连接房主超时。");
                    await Awaitable.NextFrameAsync(cancellation);
                }

                CheckOperation(version, cancellation);
                if (sdk.ReadWorld().SessionId != address.SessionId)
                    throw new InvalidOperationException("房主已重新开放世界，请重新加入。");
                if (!worlds.CreateGuestWorld())
                    throw new InvalidOperationException("无法创建访客 Client World。");
                guestWorld = worlds.ClientWorld;
                await Noraneko.ECS.Prefabs.EntityPrefabRuntimeSetup.InitializeAsync(guestWorld, cancellation);
                await Noraneko.ECS.StateScripts.StateScriptRuntimeSetup.InitializeAsync(
                    guestWorld, Noraneko.StateScripts.StateScriptSide.Client, cancellation);
                await Noraneko.Skills.SkillRuntimeSetup.InitializeAsync(guestWorld, cancellation);
                await Noraneko.ECS.Animations.AnimationRuntimeSetup.InitializeAsync(guestWorld, cancellation);
                guestConnection = GameConnection.Connect(guestWorld, link.LocalPort);
                await GameConnection.WaitForHandshakeAsync(guestWorld, guestConnection, cancellation,
                    () => link.Failure ?? (version != operationVersion ? "与房主的连接已关闭。" : null));
                CheckOperation(version, cancellation);
                GuestConnected = true;
                Status = "已连接。";
            }
            catch
            {
                ReleaseSession();
                throw;
            }
            finally
            {
                IsBusy = false;
                if (!GuestConnected) SetBackground(false);
                Changed?.Invoke();
            }
        }

        public void CloseWorld()
        {
            operationVersion++;
            ReleaseSession();
            SetStatus(null);
        }

        private void Update()
        {
            if (closing || relay == null) return;
            DisconnectClosedPeers();
            if (GuestConnected && (relay.Failure != null || !GameConnection.IsConnected(guestWorld, guestConnection)))
            {
                ReleaseSession();
                SetStatus("与房主的连接已断开。");
                return;
            }
            if (HostOpen && !IsAvailable)
            {
                ReleaseSession();
                SetStatus("Steam 已断开，世界已停止共享。");
            }
        }

        private int BeginOperation(string message)
        {
            var version = ++operationVersion;
            IsBusy = true;
            SetBackground(true);
            SetStatus(message);
            return version;
        }

        private void CheckOperation(int version, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (version != operationVersion || !IsAvailable)
                throw new InvalidOperationException("与世界大厅的连接已关闭。");
        }

        private void OnRoomChanged(LobbySnapshot room)
        {
            if (closing || CurrentRoom == null) return;
            if (room == null)
            {
                operationVersion++;
                var wasHost = HostOpen;
                ReleaseSession(leaveLobby: false);
                SetStatus(wasHost ? "世界已停止共享。" : "世界大厅已断开。");
            }
            else if (CurrentRoom.Room.Id == room.Room.Id)
            {
                CurrentRoom = room;
                Changed?.Invoke();
            }
        }

        private void ReleaseSession(bool leaveLobby = true)
        {
            if (closing) return;
            closing = true;
            try
            {
                relay?.Dispose();
                DisconnectClosedPeers();
                relay = null;
                serverWorld = null;
                HostOpen = false;
                GuestConnected = false;
                CurrentRoom = null;
                guestWorld = null;
                guestConnection = Entity.Null;
                if (leaveLobby && sdk != null) sdk.LeaveLobby();
            }
            finally
            {
                closing = false;
                SetBackground(false);
            }
        }

        private void DisconnectClosedPeers()
        {
            if (relay == null || serverWorld is not { IsCreated: true }) return;
            while (relay.TryTakeClosedPeer(out var port)) GameConnection.DisconnectRelayedClient(serverWorld, port);
        }

        private void SetBackground(bool enable)
        {
            if (enable == runningInBackground) return;
            runningInBackground = enable;
            if (enable)
            {
                previousRunInBackground = Application.runInBackground;
                Application.runInBackground = true;
            }
            else Application.runInBackground = previousRunInBackground;
        }

        private void SetStatus(string text)
        {
            Status = text;
            Changed?.Invoke();
        }

        private void OnDestroy()
        {
            operationVersion++;
            searchVersion++;
            if (sdk != null) sdk.RoomChanged -= OnRoomChanged;
            ReleaseSession();
        }
    }
}
