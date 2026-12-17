using System;
using System.Collections.Generic;
using Noraneko.Animations;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Animations
{
    internal struct AnimationKey : IEquatable<AnimationKey>
    {
        public int SetId;
        public FixedString64Bytes Name;
        public bool Equals(AnimationKey other) => SetId == other.SetId && Name.Equals(other.Name);
        public override int GetHashCode() => unchecked(SetId * 397 ^ Name.GetHashCode());
    }

    internal struct AnimationEntryBlob
    {
        public AnimationDirectionMode Mode;
        public int4 TrackIds; // Front, Back, Left, Right
    }

    internal struct AnimationTrackBlob
    {
        public BlobArray<float> Times;
        public BlobArray<float> FlipTimes;
        public BlobArray<byte> FlipValues;
        public float Duration;
        public byte Loop;
    }

    internal struct AnimationDatabaseBlob
    {
        public BlobArray<AnimationEntryBlob> Entries;
        public BlobArray<AnimationTrackBlob> Tracks;
    }

    internal struct AnimationDatabase : IComponentData, IDisposable
    {
        public BlobAssetReference<AnimationDatabaseBlob> Blob;
        public NativeHashMap<AnimationKey, int> Index;

        public static AnimationDatabase Build(AnimationSetData[] sets, AnimationFrameLibrary library)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<AnimationDatabaseBlob>();
            var paths = new Dictionary<string, int>(StringComparer.Ordinal);
            var tracks = builder.Allocate(ref root.Tracks, library.tracks.Length);
            for (var i = 0; i < tracks.Length; i++)
            {
                var source = library.tracks[i];
                if (source.times.Length == 0 || source.sprites.Length != source.times.Length ||
                    source.flipTimes.Length != source.flipValues.Length)
                    throw new FormatException($"动画轨道无效。{source.path}");
                paths.Add(source.path, i);
                ref var track = ref tracks[i];
                builder.Construct(ref track.Times, source.times);
                builder.Construct(ref track.FlipTimes, source.flipTimes);
                var flips = builder.Allocate(ref track.FlipValues, source.flipValues.Length);
                for (var j = 0; j < flips.Length; j++) flips[j] = source.flipValues[j] ? (byte)1 : (byte)0;
                track.Duration = source.duration;
                track.Loop = source.loop ? (byte)1 : (byte)0;
            }

            var count = 0;
            foreach (var set in sets) count += set.animations.Count;
            var entries = builder.Allocate(ref root.Entries, count);
            var result = new AnimationDatabase
            {
                Index = new NativeHashMap<AnimationKey, int>(math.max(1, count), Allocator.Persistent)
            };
            try
            {
                var index = 0;
                foreach (var set in sets)
                foreach (var entry in set.animations)
                {
                    var key = new AnimationKey { SetId = set.Id, Name = new FixedString64Bytes(entry.name) };
                    result.Index.Add(key, index);
                    entries[index++] = new AnimationEntryBlob
                    {
                        Mode = entry.mode,
                        TrackIds = entry.mode switch
                        {
                            AnimationDirectionMode.None => new int4(paths[entry.clip]),
                            AnimationDirectionMode.TwoDirections => new int4(-1, -1, paths[entry.left], paths[entry.right]),
                            _ => new int4(paths[entry.front], paths[entry.back], paths[entry.left], paths[entry.right])
                        }
                    };
                }
                result.Blob = builder.CreateBlobAssetReference<AnimationDatabaseBlob>(Allocator.Persistent);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (Index.IsCreated) Index.Dispose();
            if (Blob.IsCreated) Blob.Dispose();
        }
    }
}
