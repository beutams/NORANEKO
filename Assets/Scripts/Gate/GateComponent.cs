using System;
using System.Collections.Generic;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Gates
{
    [Flags]
    public enum GateChannel
    {
        None = 0,
        GameplayClock = 1 << 0,
        PresentationClock = 1 << 1,
        GameplayInput = 1 << 2,
        UIInput = 1 << 3,
        GameClock = 1 << 4
    }

    [DisallowMultipleComponent]
    public sealed class GateComponent : GameFrameworkComponent
    {
        private readonly HashSet<GateLease> activeLeases = new();
        private GateChannel blockedChannels;

        public bool IsOpen(GateChannel channels)
        {
            if ((channels & (GateChannel.GameplayClock | GateChannel.PresentationClock)) != 0)
                channels |= GateChannel.GameClock;
            return (blockedChannels & channels) == 0;
        }

        public float GetDeltaTime(GateChannel channel, float deltaTime) => IsOpen(channel) ? deltaTime : 0f;

        public IDisposable Acquire(GateChannel channels)
        {
            if (this == null) throw new ObjectDisposedException(nameof(GateComponent));

            var lease = new GateLease(this, channels);
            activeLeases.Add(lease);
            blockedChannels |= channels;
            return lease;
        }

        private void Release(GateLease lease)
        {
            if (!activeLeases.Remove(lease)) return;

            blockedChannels = GateChannel.None;
            foreach (var active in activeLeases)
                blockedChannels |= active.Channels;
        }

        private sealed class GateLease : IDisposable
        {
            private GateComponent owner;

            public GateChannel Channels { get; }

            public GateLease(GateComponent owner, GateChannel channels)
            {
                this.owner = owner;
                Channels = channels;
            }

            public void Dispose()
            {
                var component = owner;
                owner = null;
                if (component != null) component.Release(this);
            }
        }
    }
}
