using System;

namespace Noraneko.UI.Screens.Prefab_49d47e355e8ad0d44b04ac0e2a8bbbef
{
    public sealed class MainUIContent : UIContent
    {
        public Action StartGame { get; }
        public Action OpenMultiplayer { get; }

        public MainUIContent(Action startGame = null, Action openMultiplayer = null)
        {
            StartGame = startGame;
            OpenMultiplayer = openMultiplayer;
        }
    }
}
