using System;
using Noraneko.Multiplayer;

namespace Noraneko.UI.Screens.Prefab_a068b417f3c3361e24cdeafb64b71f34
{
    public sealed class LobbyRoomUIContent : UIContent
    {
        public MatchmakingComponent Session { get; }
        public ushort LocalPort { get; }
        public Action Back { get; }

        public LobbyRoomUIContent(MatchmakingComponent session, ushort localPort, Action back)
        {
            Session = session;
            LocalPort = localPort;
            Back = back;
        }
    }
}
