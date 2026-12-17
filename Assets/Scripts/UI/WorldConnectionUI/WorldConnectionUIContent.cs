using System;

namespace Noraneko.UI.Screens.Prefab_6cd8427fb3d34bd9846849143940fd15
{
    public sealed class WorldConnectionUIContent : UIContent
    {
        public WorldConnectionUIModel Model { get; }
        public Action Back { get; }

        public WorldConnectionUIContent(WorldConnectionUIModel model, Action back)
        {
            Model = model;
            Back = back;
        }
    }
}
