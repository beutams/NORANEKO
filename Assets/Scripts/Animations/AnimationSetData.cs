using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Animations
{
    public enum AnimationDirectionMode : byte { None, TwoDirections, FourDirections }
    public enum AnimationFacing : byte { Front, Back, Left, Right }

    [Serializable]
    public sealed class AnimationEntry
    {
        public string name;
        public AnimationDirectionMode mode;
        public string clip;
        public string front;
        public string back;
        public string left;
        public string right;

        public IEnumerable<string> Paths()
        {
            if (mode == AnimationDirectionMode.None) { yield return clip; yield break; }
            yield return left;
            yield return right;
            if (mode == AnimationDirectionMode.FourDirections)
            {
                yield return front;
                yield return back;
            }
        }
    }

    [Serializable]
    public sealed class AnimationSetData : DataRowBase
    {
        public const string AssetName = "Assets/Settings/AnimationSets.txt";
        [SerializeField] private int id;
        public string title;
        public List<AnimationEntry> animations = new();
        public override int Id => id;

        public AnimationSetData() { }
        public AnimationSetData(int id, string title) { this.id = id; this.title = title; }

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            var row = JsonUtility.FromJson<AnimationSetData>(dataRowString);
            if (row == null) return false;
            row.Validate();
            id = row.Id;
            title = row.title;
            animations = row.animations;
            return true;
        }

        public void Validate()
        {
            if (id <= 0 || string.IsNullOrWhiteSpace(title) || animations == null)
                throw new FormatException($"动画集 #{id} 缺少有效 ID、名称或条目列表。");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in animations)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.name) || entry.name != entry.name.Trim() ||
                    Encoding.UTF8.GetByteCount(entry.name) > FixedString64Bytes.UTF8MaxLengthInBytes ||
                    !names.Add(entry.name) || entry.mode > AnimationDirectionMode.FourDirections)
                    throw new FormatException($"动画集 #{id} 中的动画「{entry?.name}」名称为空、重复、过长或方向无效。");
                foreach (var path in entry.Paths())
                    if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                        !path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                        throw new FormatException($"动画集 #{id} 的 {entry.name} 缺少对应方向的 .anim 文件。");
            }
        }
    }
}
