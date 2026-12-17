using System;
using Noraneko.Multiplayer;
using Noraneko.Platform;

namespace Noraneko.UI.Screens.Prefab_a068b417f3c3361e24cdeafb64b71f34
{
    public sealed class LobbyRoomUIView : UIView
    {
        private LobbyRoomUIData data;
        private LobbyRoomUIViewModel viewModel;
        private MatchmakingComponent session;
        private LobbyRows options;
        private LobbyRows friends;
        private LobbyVisibility? renderedVisibility;
        private bool renderedBusy;

        protected override void OnOpen(UIContent content)
        {
            if (content is not LobbyRoomUIContent args || args.Session == null)
                throw new ArgumentException("世界设置需要本地会话。", nameof(content));
            data = new LobbyRoomUIData(transform);
            viewModel = new LobbyRoomUIViewModel(args);
            session = args.Session;
            viewModel.Model.Visibility = session.Visibility;
            options = new LobbyRows(data.Members.RectTransform);
            friends = new LobbyRows(data.Friends.RectTransform);
            LobbyRows.ApplyFont(transform);
            data.InviteForm.GameObject.SetActive(false);
            data.Ready.Button.onClick.AddListener(() => _ = viewModel.ToggleSharing());
            data.Leave.Button.onClick.AddListener(() => args.Back?.Invoke());
            data.Invite.Button.onClick.AddListener(OpenInvite);
            data.CloseInvite.Button.onClick.AddListener(() => { data.InviteForm.GameObject.SetActive(false); Render(); });
            session.Changed += Render;
            Render();
        }

        private void OpenInvite()
        {
            if (!session.CanInvite || viewModel.OpenInviteDialog()) return;
            data.InviteForm.GameObject.SetActive(true);
            friends.Clear();
            friends.ResetScroll();
            var entries = viewModel.GetFriends();
            if (entries.Count == 0) friends.Add("当前没有可显示的好友。");
            foreach (var friend in entries)
                friends.Add(friend.Name + (friend.Online ? "" : "（离线）"), "邀请", () =>
                {
                    data.InviteForm.GameObject.SetActive(false);
                    viewModel.InviteFriend(friend.Id);
                    Render();
                });
            Render();
        }

        private void SelectVisibility(LobbyVisibility visibility)
        {
            viewModel.SetVisibility(visibility);
            Render();
        }

        private void Render()
        {
            var visibility = session.Visibility;
            if (renderedVisibility != visibility || renderedBusy != session.IsBusy)
            {
                renderedVisibility = visibility;
                renderedBusy = session.IsBusy;
                options.Clear();
                AddOption("公开", LobbyVisibility.Public);
                AddOption("仅好友", LobbyVisibility.FriendsOnly);
                AddOption("仅邀请", LobbyVisibility.Private);
            }

            data.Title.Text.text = "开放联机";
            data.Status.Text.text = session.Status ?? (session.HostOpen ? "世界已开放。" : "当前世界未开放。");
            data.Invite.GameObject.SetActive(session.CanInvite);
            if (!session.CanInvite) data.InviteForm.GameObject.SetActive(false);
            var inviting = data.InviteForm.GameObject.activeSelf;
            data.Ready.Button.interactable = !session.IsBusy && !inviting;
            data.Label_3.Text.text = session.HostOpen ? "关闭联机" : "开放联机";
            data.Leave.Button.interactable = !inviting;
        }

        private void AddOption(string label, LobbyVisibility visibility)
        {
            if (session.Visibility == visibility) options.Add(label + "  ·  当前");
            else options.Add(label, "选择", () =>
            {
                if (!data.InviteForm.GameObject.activeSelf) SelectVisibility(visibility);
            }, !session.IsBusy);
        }

        protected override void OnClose()
        {
            if (session != null) session.Changed -= Render;
            viewModel = null;
        }
    }
}
