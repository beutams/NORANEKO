using System.Collections.Generic;

namespace Noraneko.Levels
{
    public sealed class LevelData
    {
        private readonly Dictionary<int, int> counters = new();
        private readonly HashSet<int> eventFlags = new();

        public int LevelInstanceId { get; }

        internal LevelData(int levelInstanceId) => LevelInstanceId = levelInstanceId;

        public int GetCount(int id) => counters.TryGetValue(id, out var count) ? count : 0;
        public void AddCount(int id, int amount = 1) => counters[id] = checked(GetCount(id) + amount);
        public bool HasEvent(int id) => eventFlags.Contains(id);
        public bool MarkEvent(int id) => eventFlags.Add(id);
    }
}
