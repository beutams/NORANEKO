namespace Noraneko.UI.Screens.Prefab_49d47e355e8ad0d44b04ac0e2a8bbbef
{
    public sealed class MainUIViewModel
    {
        public MainUIModel Model { get; }
        public MainUIContent Content { get; }

        public MainUIViewModel(MainUIModel model, MainUIContent content)
        {
            Model = model;
            Content = content;
        }

        public void StartGame()
        {
            Content.StartGame?.Invoke();
        }

        public void OpenMultiplayer() => Content.OpenMultiplayer?.Invoke();
    }
}
