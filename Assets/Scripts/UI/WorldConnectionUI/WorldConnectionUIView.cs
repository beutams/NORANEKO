using System;

namespace Noraneko.UI.Screens.Prefab_6cd8427fb3d34bd9846849143940fd15
{
    public sealed class WorldConnectionUIView : UIView
    {
        private WorldConnectionUIViewModel viewModel;
        private WorldConnectionUIData data;

        protected override void OnOpen(UIContent content)
        {
            if (content is not WorldConnectionUIContent args)
                throw new ArgumentException("连接界面需要状态数据。", nameof(content));
            data = new WorldConnectionUIData(transform);
            viewModel = new WorldConnectionUIViewModel(args);
            LobbyRows.ApplyFont(transform);
            data.Back.Button.onClick.AddListener(viewModel.Back);
            data.Status.Text.text = viewModel.Message;
        }

        private void Update()
        {
            if (viewModel != null && data.Status.Text.text != viewModel.Message)
                data.Status.Text.text = viewModel.Message;
        }

        protected override void OnClose()
        {
            viewModel = null;
        }
    }
}
