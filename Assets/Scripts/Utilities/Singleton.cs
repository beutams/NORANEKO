using System;

namespace Noraneko.Utilities
{
    public abstract class Singleton<T> where T : Singleton<T>
    {
        private static readonly Lazy<T> instance = new Lazy<T>(() =>
            (T)Activator.CreateInstance(typeof(T), nonPublic: true));

        public static T Instance => instance.Value;

        protected Singleton()
        {
        }
    }
}
