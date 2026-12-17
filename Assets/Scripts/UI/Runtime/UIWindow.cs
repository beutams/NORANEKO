using System;

namespace Noraneko.UI
{
    internal enum UIPresentation { Pending, Visible, Paused, Hidden }

    public sealed class UIWindow
    {
        public UIView View { get; }
        public bool IsOpen { get; internal set; } = true;
        public bool IsVisible => IsOpen && View != null && View.gameObject.activeInHierarchy;
        public bool IsPaused => IsOpen && Presentation == UIPresentation.Paused;
        public string GroupName => Group.Name;

        internal UIContent Content { get; }
        internal UIGroup Group { get; }
        internal UIGroup ChildGroup { get; set; }
        internal bool CoversBelow { get; }
        internal UIWindow Owner { get; set; }
        internal UIWindow JumpHiddenBy { get; set; }
        internal UIPresentation Presentation { get; set; }
        internal Action ReleaseAsset { get; set; }

        internal UIWindow(UIView view, UIContent content, UIGroup group, UIWindow owner, bool coversBelow)
        {
            View = view;
            Content = content;
            Group = group;
            Owner = owner;
            CoversBelow = coversBelow;
        }
    }
}
