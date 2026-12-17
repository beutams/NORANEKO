using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Noraneko.Animations.Editor
{
    internal static class AnimationFrameLibraryBuilder
    {
        public static AnimationFrameTrack[] Collect(IEnumerable<AnimationSetData> sets)
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var set in sets)
            {
                set.Validate();
                foreach (var entry in set.animations) paths.UnionWith(entry.Paths());
            }
            return paths.Select(BuildTrack).ToArray();
        }

        private static AnimationFrameTrack BuildTrack(string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (clip == null) throw new InvalidDataException($"找不到动画片段。{path}");
            var binding = EditorCurveBinding.PPtrCurve(string.Empty, typeof(SpriteRenderer), "m_Sprite");
            var frames = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            if (frames == null || frames.Length == 0 || frames.Any(frame => !(frame.value is Sprite)))
                throw new InvalidDataException($"动画必须有有效的根节点 SpriteRenderer 精灵关键帧。{path}");
            var flip = EditorCurveBinding.FloatCurve(string.Empty, typeof(SpriteRenderer), "m_FlipX");
            var flips = AnimationUtility.GetEditorCurve(clip, flip)?.keys ?? Array.Empty<Keyframe>();
            return new AnimationFrameTrack
            {
                path = path,
                sprites = frames.Select(frame => (Sprite)frame.value).ToArray(),
                times = frames.Select(frame => frame.time).ToArray(),
                flipTimes = flips.Select(key => key.time).ToArray(),
                flipValues = flips.Select(key => key.value >= 0.5f).ToArray(),
                duration = clip.length,
                loop = clip.isLooping
            };
        }

        public static void Write(AnimationFrameTrack[] tracks)
        {
            const string path = AnimationFrameLibrary.AssetName;
            var library = AssetDatabase.LoadAssetAtPath<AnimationFrameLibrary>(path);
            if (library == null)
            {
                if (File.Exists(path)) throw new InvalidDataException($"无法读取动画帧库。{path}");
                library = ScriptableObject.CreateInstance<AnimationFrameLibrary>();
                library.tracks = tracks;
                AssetDatabase.CreateAsset(library, path);
            }
            else
            {
                if (Unchanged(library.tracks, tracks)) return;
                library.tracks = tracks;
                EditorUtility.SetDirty(library);
            }
            AssetDatabase.SaveAssetIfDirty(library);
        }

        private static bool Unchanged(AnimationFrameTrack[] current, AnimationFrameTrack[] next)
        {
            if (current == null || current.Length != next.Length) return false;
            for (var i = 0; i < current.Length; i++)
            {
                var a = current[i];
                var b = next[i];
                if (a == null || a.path != b.path || a.duration != b.duration || a.loop != b.loop ||
                    a.sprites?.SequenceEqual(b.sprites) != true || a.times?.SequenceEqual(b.times) != true ||
                    a.flipTimes?.SequenceEqual(b.flipTimes) != true || a.flipValues?.SequenceEqual(b.flipValues) != true)
                    return false;
            }
            return true;
        }

        public static void Rebuild() => Write(Collect(AnimationSetTable.Parse(AnimationSetTable.Read(), out _)));
    }

    internal sealed class AnimationFrameBuildStep : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;
        public void OnPreprocessBuild(BuildReport report)
        {
            try { AnimationFrameLibraryBuilder.Rebuild(); }
            catch (Exception ex) { throw new BuildFailedException(ex.Message); }
        }
    }

    internal sealed class AnimationFrameImports : AssetPostprocessor
    {
        private static bool scheduled;

        [InitializeOnLoadMethod]
        private static void EnsureLibrary() => Schedule();

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous)
        {
            if (imported.Concat(deleted).Concat(moved).Concat(previous).Any(path =>
                    path == AnimationSetData.AssetName || path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) ||
                    path == AnimationFrameLibrary.AssetName && !File.Exists(path))) Schedule();
        }

        private static void Schedule()
        {
            if (scheduled || AssetDatabase.IsAssetImportWorkerProcess()) return;
            scheduled = true;
            EditorApplication.delayCall += () =>
            {
                scheduled = false;
                if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer) return;
                try { AnimationFrameLibraryBuilder.Rebuild(); }
                catch (Exception ex) { Debug.LogError($"动画帧库更新失败。{ex.Message}"); }
            };
        }
    }
}
