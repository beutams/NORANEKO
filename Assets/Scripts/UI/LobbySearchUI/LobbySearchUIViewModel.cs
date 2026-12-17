using System.Threading.Tasks;
using Noraneko.Platform;

namespace Noraneko.UI.Screens.Prefab_0b7ca0bb2a2a1c90f3e715581d0cf1cf
{
    public sealed class LobbySearchUIViewModel
    {
        public LobbySearchUIModel Model { get; } = new();
        public LobbySearchUIContent Content { get; }

        public LobbySearchUIViewModel(LobbySearchUIContent content) => Content = content;

        public Task Search(string keyword) => Content.Session.SearchAsync(Model.Query(keyword));

        public void ChangeRegion() =>
            Model.Region = Model.Region == LobbyRegion.Nearby ? LobbyRegion.Worldwide : LobbyRegion.Nearby;

        public void ChangeFreeSlots() => Model.FreeSlots = Model.FreeSlots == 4 ? 1 : Model.FreeSlots + 1;
    }
}
