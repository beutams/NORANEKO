using Noraneko.ECS.Buffs;
using Noraneko.ECS.StateScripts;
using Unity.Entities;

namespace Noraneko.ECS
{
    public enum EventListenerType : byte { Buff, StateScript }

    [InternalBufferCapacity(0)]
    public struct UnitEventListener : IBufferElementData
    {
        public CombatEventType EventType;
        public CombatEventRole Role;
        public EventListenerType ListenerType;
        public int InstanceId;
        public int ListenerId;
        public ulong RegisteredAfter;
    }

    public static class EventDispatchUtility
    {
        public static void Register(DynamicBuffer<UnitEventListener> listeners, in UnitEventListener entry)
        {
            for (var i = 0; i < listeners.Length; i++)
            {
                var item = listeners[i];
                if (item.ListenerType != entry.ListenerType || item.InstanceId != entry.InstanceId ||
                    item.ListenerId != entry.ListenerId) continue;
                listeners[i] = entry;
                return;
            }
            listeners.Add(entry);
        }

        public static void Unregister(DynamicBuffer<UnitEventListener> listeners, EventListenerType kind,
            int instanceId, int listenerId = -1)
        {
            for (var i = listeners.Length - 1; i >= 0; i--)
            {
                var item = listeners[i];
                if (item.ListenerType == kind && item.InstanceId == instanceId &&
                    (listenerId < 0 || item.ListenerId == listenerId)) listeners.RemoveAt(i);
            }
        }

        public static bool Match(in UnitEventListener entry, Entity owner, in CombatEventContext evt) =>
            entry.EventType == evt.EventType &&
            ((entry.Role != CombatEventRole.Target && owner == evt.Source) ||
             (entry.Role != CombatEventRole.Source && owner == evt.Target));

        public static bool FindListeners(Entity owner, BufferLookup<UnitEventListener> lookup,
            out DynamicBuffer<UnitEventListener> listeners)
        {
            listeners = default;
            return owner != Entity.Null && lookup.TryGetBuffer(owner, out listeners);
        }

        public static void Dispatch(Entity owner, in CombatEventContext evt,
            BufferLookup<UnitEventListener> lookup, BufferLookup<BuffTriggerRequest> buffs,
            BufferLookup<StateScriptEvent> scripts)
        {
            if (!FindListeners(owner, lookup, out var listeners)) return;
            foreach (var entry in listeners)
            {
                if (evt.Sequence <= entry.RegisteredAfter || !Match(in entry, owner, in evt)) continue;
                if (entry.ListenerType == EventListenerType.Buff)
                {
                    if (buffs.TryGetBuffer(owner, out var requests))
                        requests.Add(new BuffTriggerRequest
                        {
                            InstanceId = entry.InstanceId, ModifyIndex = entry.ListenerId, Event = evt
                        });
                }
                else if (scripts.TryGetBuffer(owner, out var events))
                    events.Add(new StateScriptEvent
                    {
                        EntryIndex = entry.InstanceId, NodeIndex = entry.ListenerId, Event = evt
                    });
            }
        }
    }
}
