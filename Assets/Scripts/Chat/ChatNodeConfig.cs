using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;
using UnityEngine;

namespace Noraneko.Chats
{
    [Serializable, GeneratePropertyBag]
    public abstract class ChatNodeConfig
    {
        public const string In = "in";
        public const string Next = "next";
        public string id;
        public string type;
        public string name;
        public float2 position;

        protected ChatNodeConfig(string typeId) => type = typeId;
        public virtual IReadOnlyList<string> Inputs => Array.Empty<string>();
        public virtual IReadOnlyList<string> Outputs => Array.Empty<string>();

        public bool HasPort(string portId, bool output)
        {
            foreach (var port in output ? Outputs : Inputs)
                if (port == portId) return true;
            return false;
        }

        public static ChatNodeConfig Create(string typeId, float2 position)
        {
            ChatNodeConfig node = typeId switch
            {
                ChatEntryNodeConfig.TypeId => new ChatEntryNodeConfig(),
                ChatEndNodeConfig.TypeId => new ChatEndNodeConfig(),
                _ => throw new ArgumentException($"未知 Chat 节点类型 {typeId}。")
            };
            node.id = Guid.NewGuid().ToString("N");
            node.position = position;
            return node;
        }

        // Stable type names keep table data independent of assembly and C# class names.
        internal sealed class Adapter : IJsonAdapter<ChatNodeConfig>
        {
            public void Serialize(in JsonSerializationContext<ChatNodeConfig> context, ChatNodeConfig node) =>
                context.Writer.WriteValueLiteral(JsonUtility.ToJson(node));

            public ChatNodeConfig Deserialize(in JsonDeserializationContext<ChatNodeConfig> context)
            {
                var value = context.SerializedValue;
                if (!value.AsObjectView().TryGetValueAsString("type", out var typeId))
                    throw new FormatException("Chat 节点缺少 type。");
                return typeId switch
                {
                    ChatEntryNodeConfig.TypeId => context.DeserializeValue<ChatEntryNodeConfig>(value),
                    ChatEndNodeConfig.TypeId => context.DeserializeValue<ChatEndNodeConfig>(value),
                    _ => throw new FormatException($"未知 Chat 节点类型 {typeId}。")
                };
            }
        }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class ChatEntryNodeConfig : ChatNodeConfig
    {
        public const string TypeId = "entry";
        private static readonly string[] Ports = { Next };
        public override IReadOnlyList<string> Outputs => Ports;
        public ChatEntryNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public sealed class ChatEndNodeConfig : ChatNodeConfig
    {
        public const string TypeId = "end";
        private static readonly string[] Ports = { In };
        public override IReadOnlyList<string> Inputs => Ports;
        public ChatEndNodeConfig() : base(TypeId) { }
    }

    [Serializable, GeneratePropertyBag]
    public struct ChatEdgeConfig
    {
        public string fromNodeId;
        public string fromPortId;
        public string toNodeId;
        public string toPortId;
    }
}
