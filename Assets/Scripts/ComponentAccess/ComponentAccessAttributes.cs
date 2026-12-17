using System;
using Unity.Entities;

namespace Noraneko.ECS.ComponentAccess
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ComponentGetAttribute : Attribute
    {
        public string Id { get; }
        public string Label { get; }

        public ComponentGetAttribute(string id, string label)
        {
            Id = id;
            Label = label;
        }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ComponentSetAttribute : Attribute
    {
        public string Id { get; }
        public string Label { get; }

        public ComponentSetAttribute(string id, string label)
        {
            Id = id;
            Label = label;
        }
    }

    internal delegate TValue ComponentGetter<T, TValue>(in T component) where T : unmanaged, IComponentData;
    internal delegate bool ComponentSetter<T, TValue>(ref T component, TValue value) where T : unmanaged, IComponentData;
}
