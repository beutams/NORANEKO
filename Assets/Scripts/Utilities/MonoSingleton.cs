using UnityEngine;

namespace Noraneko.Utilities
{
    public abstract class MonoSingleton<T> : MonoBehaviour where T : MonoSingleton<T>
    {
        public static T Instance { get; private set; }

        protected virtual void Awake()
        {
            var current = (T)this;
            if (Instance != null && Instance != current)
            {
                enabled = false;
                Destroy(this);
                return;
            }

            Instance = current;
        }

        protected virtual void OnDestroy()
        {
            if (ReferenceEquals(Instance, this)) Instance = null;
        }
    }
}
