using System;
using UnityEngine;

namespace Noraneko.Animations
{
    [Serializable]
    public sealed class AnimationFrameTrack
    {
        public string path;
        public Sprite[] sprites;
        public float[] times;
        public float[] flipTimes;
        public bool[] flipValues;
        public float duration;
        public bool loop;
    }

    // Generated from the table and .anim assets. No UnityEngine.Object references enter playback jobs.
    public sealed class AnimationFrameLibrary : ScriptableObject
    {
        public const string AssetName = "Assets/Settings/AnimationFrameLibrary.asset";
        public AnimationFrameTrack[] tracks = Array.Empty<AnimationFrameTrack>();

        public Sprite GetSprite(int trackId, int frame)
        {
            if ((uint)trackId >= (uint)tracks.Length) return null;
            var frames = tracks[trackId].sprites;
            return (uint)frame < (uint)frames.Length ? frames[frame] : null;
        }
    }
}
