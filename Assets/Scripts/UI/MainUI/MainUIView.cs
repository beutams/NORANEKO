namespace Noraneko.UI.Screens.Prefab_49d47e355e8ad0d44b04ac0e2a8bbbef
{
    public sealed class MainUIView : UIView
    {
        public MainUIData Data { get; private set; }
        public MainUIViewModel ViewModel { get; private set; }

        protected override void OnOpen(UIContent content)
        {
            if (content != null && !(content is MainUIContent))
                throw new System.ArgumentException("Expected MainUIContent.", nameof(content));

            Data = new MainUIData(transform);
            ViewModel = new MainUIViewModel(new MainUIModel(), (content as MainUIContent) ?? new MainUIContent());
            Data.NewGame.Button.onClick.AddListener(ViewModel.StartGame);
            Data.Multiplayer.Button.interactable = ViewModel.Content.OpenMultiplayer != null;
            Data.Multiplayer.Button.onClick.AddListener(ViewModel.OpenMultiplayer);
            LobbyRows.ApplyFont(Data.Multiplayer.Transform);
            LobbyRows.ApplyFont(Data.NewGame.Transform);
        }

        protected override void OnClose()
        {
            if (ViewModel != null)
            {
                Data.NewGame.Button.onClick.RemoveListener(ViewModel.StartGame);
                Data.Multiplayer.Button.onClick.RemoveListener(ViewModel.OpenMultiplayer);
            }
            ViewModel = null;
            Data = null;
        }
    }
}
