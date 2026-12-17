namespace Noraneko.UI.Screens.Prefab_6cd8427fb3d34bd9846849143940fd15
{
    public sealed class WorldConnectionUIViewModel
    {
        private readonly WorldConnectionUIContent content;

        public WorldConnectionUIViewModel(WorldConnectionUIContent content) => this.content = content;

        public string Message => content.Model.Message;
        public void Back() => content.Back?.Invoke();
    }
}
