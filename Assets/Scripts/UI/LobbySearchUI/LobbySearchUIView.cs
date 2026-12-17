using System;
using System.Collections.Generic;
using Noraneko.Multiplayer;
using Noraneko.Platform;
using UnityEngine;

namespace Noraneko.UI.Screens.Prefab_0b7ca0bb2a2a1c90f3e715581d0cf1cf
{
    public sealed class LobbySearchUIView : UIView
    {
        private const double RefreshInterval = 8;
        private LobbySearchUIData data;
        private LobbySearchUIViewModel viewModel;
        private MatchmakingComponent session;
        private LobbyRows rows;
        private IReadOnlyList<LobbySummary> displayed;
        private bool lastAvailable;

        protected override void OnOpen(UIContent content)
        {
            if (content is not LobbySearchUIContent args || args.Session == null)
                throw new ArgumentException("加入游戏界面需要世界会话。", nameof(content));
            data = new LobbySearchUIData(transform);
            viewModel = new LobbySearchUIViewModel(args);
            session = args.Session;
            rows = new LobbyRows(data.Rooms.RectTransform);
            LobbyRows.ApplyFont(transform);
            data.Search.Button.onClick.AddListener(RequestRefresh);
            data.Region.Button.onClick.AddListener(() => { viewModel.ChangeRegion(); RequestRefresh(); });
            data.FreeSlots.Button.onClick.AddListener(() => { viewModel.ChangeFreeSlots(); RequestRefresh(); });
            data.Back.Button.onClick.AddListener(() => args.Back?.Invoke());
            session.Changed += Render;
            lastAvailable = session.IsAvailable;
            Render();
        }

        private void Update()
        {
            if (viewModel == null) return;
            if (lastAvailable != session.IsAvailable)
            {
                lastAvailable = session.IsAvailable;
                RequestRefresh();
            }
            var now = Time.unscaledTimeAsDouble;
            if (now < viewModel.Model.NextRefreshAt || !session.IsAvailable || session.IsSearching || session.IsBusy)
                return;
            viewModel.Model.NextRefreshAt = now + RefreshInterval;
            _ = viewModel.Search(data.Keyword.InputField.text);
        }

        private void RequestRefresh()
        {
            viewModel.Model.NextRefreshAt = 0;
            Render();
        }

        private void Render()
        {
            var available = session.IsAvailable;
            var enabled = available && !session.IsBusy;
            data.Search.Button.interactable = enabled;
            data.Region.Button.interactable = enabled;
            data.FreeSlots.Button.interactable = enabled;
            data.Label_2.Text.text = $"至少 {viewModel.Model.FreeSlots} 个空位";
            data.Label.Text.text = viewModel.Model.Region == LobbyRegion.Worldwide ? "全球" : "附近地区";
            data.Status.Text.text = !available ? session.PlatformStatus
                : session.IsBusy ? "正在退出上一次连接…"
                : session.IsSearching ? "正在搜索世界…"
                : session.Status ?? (session.Rooms.Count == 0 ? "未找到可加入的世界。" : $"找到 {session.Rooms.Count} 个世界。");

            if (ReferenceEquals(displayed, session.Rooms)) return;
            displayed = session.Rooms;
            rows.Clear();
            foreach (var world in displayed)
                rows.Add($"{world.Name}    {world.HostName}    {world.Count}/{world.Capacity}", "加入", () =>
                {
                    if (!session.IsBusy && session.IsAvailable) viewModel.Content.Join?.Invoke(world.Id);
                });
        }

        protected override void OnClose()
        {
            if (session != null) session.Changed -= Render;
            viewModel = null;
            data = null;
        }
    }
}
