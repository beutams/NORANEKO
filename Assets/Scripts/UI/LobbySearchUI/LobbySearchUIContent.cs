using System;
using Noraneko.Multiplayer;

namespace Noraneko.UI.Screens.Prefab_0b7ca0bb2a2a1c90f3e715581d0cf1cf
{
    public sealed class LobbySearchUIContent : UIContent
    {
        public MatchmakingComponent Session { get; }
        public Action Back { get; }
        public Action<string> Join { get; }

        public LobbySearchUIContent(MatchmakingComponent session, Action back, Action<string> join)
        {
            Session = session;
            Back = back;
            Join = join;
        }
    }
}
