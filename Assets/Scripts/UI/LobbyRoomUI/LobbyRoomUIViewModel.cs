using System.Collections.Generic;
using System.Threading.Tasks;
using Noraneko.Platform;

namespace Noraneko.UI.Screens.Prefab_a068b417f3c3361e24cdeafb64b71f34
{
    public sealed class LobbyRoomUIViewModel
    {
        public LobbyRoomUIModel Model { get; } = new();
        public LobbyRoomUIContent Content { get; }

        public LobbyRoomUIViewModel(LobbyRoomUIContent content) => Content = content;

        public Task ToggleSharing()
        {
            if (Content.Session.IsBusy) return Task.CompletedTask;
            if (!Content.Session.HostOpen) return Content.Session.OpenWorldAsync(Content.LocalPort, Model.Visibility);
            Content.Session.CloseWorld();
            return Task.CompletedTask;
        }

        public void SetVisibility(LobbyVisibility visibility)
        {
            Content.Session.SetVisibility(visibility);
            Model.Visibility = Content.Session.Visibility;
        }

        public bool OpenInviteDialog() => Content.Session.Invite();
        public IReadOnlyList<SdkFriend> GetFriends() => Content.Session.GetInviteFriends();
        public void InviteFriend(string id) => Content.Session.InviteFriend(id);
    }
}
