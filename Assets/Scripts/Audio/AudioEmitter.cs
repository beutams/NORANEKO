using System;
using GameFramework.Sound;
using Noraneko.Resource;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Audio
{
    [DisallowMultipleComponent]
    public sealed class AudioEmitter : MonoBehaviour
    {
        [Serializable]
        private sealed class SoundEntry
        {
            public string name = string.Empty;
            public string assetName = string.Empty;
            public string groupName = "FXClient";
            [Range(0f, 1f)] public float volume = 1f;
            public bool loop = false;
            [Range(0f, 1f)] public float spatialBlend = 0f;
        }

        private const int DefaultLoadPriority = 0;

        [SerializeField] private SoundEntry[] sounds = Array.Empty<SoundEntry>();

        public int Play(string soundName)
        {
            if (string.IsNullOrWhiteSpace(soundName))
                throw new ArgumentException("需要指定发声器内的音效名称。", nameof(soundName));

            var entry = FindSound(soundName);
            var soundComponent = GameEntry.GetComponent<SoundComponent>();
            if (soundComponent == null)
                throw new InvalidOperationException("播放音效需要已初始化的 Game Framework SoundComponent。");

            if (string.IsNullOrWhiteSpace(entry.groupName) || !soundComponent.HasSoundGroup(entry.groupName))
                throw new InvalidOperationException($"音效“{soundName}”的声音组“{entry.groupName}”未配置或尚未初始化。");

            var assetPath = AssetPath.GetAudio(entry.assetName);
            var playParams = PlaySoundParams.Create();
            playParams.VolumeInSoundGroup = Mathf.Clamp01(entry.volume);
            playParams.Loop = entry.loop;
            playParams.SpatialBlend = Mathf.Clamp01(entry.spatialBlend);
            return soundComponent.PlaySound(assetPath, entry.groupName, DefaultLoadPriority, playParams, transform.position);
        }

        private SoundEntry FindSound(string soundName)
        {
            SoundEntry match = null;
            foreach (var entry in sounds)
            {
                if (entry == null || !string.Equals(entry.name, soundName, StringComparison.Ordinal)) continue;

                if (match != null)
                    throw new InvalidOperationException($"发声器中有多个音效使用名称“{soundName}”。");

                match = entry;
            }

            return match ?? throw new ArgumentException($"发声器中没有名称为“{soundName}”的音效。", nameof(soundName));
        }
    }
}
