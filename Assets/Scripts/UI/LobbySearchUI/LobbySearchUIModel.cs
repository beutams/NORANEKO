using Noraneko.Platform;

namespace Noraneko.UI.Screens.Prefab_0b7ca0bb2a2a1c90f3e715581d0cf1cf
{
    public sealed class LobbySearchUIModel
    {
        public LobbyRegion Region { get; set; }
        public int FreeSlots { get; set; } = 1;
        public double NextRefreshAt { get; set; }

        public LobbyQuery Query(string keyword) => new(Region, FreeSlots, keyword);
    }
}
