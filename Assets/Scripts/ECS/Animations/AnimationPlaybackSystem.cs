using Noraneko.Animations;
using Noraneko.Gates;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.Animations
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public sealed partial class GamePresentationSystemGroup : ComponentSystemGroup
    {
        private GateComponent gate;
        protected override void OnUpdate()
        {
            if (gate == null) gate = GameEntry.GetComponent<GateComponent>();
            if (gate != null && gate.IsOpen(GateChannel.PresentationClock)) base.OnUpdate();
        }
    }

    [BurstCompile]
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(GamePresentationSystemGroup))]
    public partial struct AnimationPlaybackSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<AnimationDatabase>();
            state.RequireForUpdate<AnimationSampleComponent>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var database = SystemAPI.GetSingleton<AnimationDatabase>();
            state.Dependency = new PlaybackJob
            {
                Database = database.Blob,
                Index = database.Index.AsReadOnly(),
                DeltaTime = math.max(0, SystemAPI.Time.DeltaTime)
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct PlaybackJob : IJobEntity
        {
            [ReadOnly] public BlobAssetReference<AnimationDatabaseBlob> Database;
            [ReadOnly] public NativeHashMap<AnimationKey, int>.ReadOnly Index;
            public float DeltaTime;

            private void Execute(ref AnimationComponent animation, ref AnimationSampleComponent sample)
            {
                var key = new AnimationKey { SetId = animation.AnimationSetId, Name = animation.AnimationName };
                if (key.Name.IsEmpty || !Index.TryGetValue(key, out var index))
                {
                    animation.Finished = 0;
                    animation.CurrentClipLength = 0;
                    animation.PlayingSequence = 0;
                    return;
                }

                ref var database = ref Database.Value;
                ref var entry = ref database.Entries[index];
                var trackId = ResolveTrack(ref animation, in entry);
                ref var track = ref database.Tracks[trackId];
                var restart = animation.Sequence != animation.PlayingSequence ||
                    !animation.AnimationName.Equals(animation.PlayingAnimationName);
                if (restart)
                {
                    animation.PlayingAnimationName = animation.AnimationName;
                    animation.PlayingSequence = animation.Sequence;
                    animation.ElapsedSeconds = 0;
                }
                else animation.ElapsedSeconds += DeltaTime;

                animation.CurrentClipLength = track.Duration;
                animation.Finished = track.Loop == 0 && animation.ElapsedSeconds >= track.Duration ? (byte)1 : (byte)0;
                var time = track.Duration <= 0 ? 0 : track.Loop != 0
                    ? animation.ElapsedSeconds % track.Duration : math.min(animation.ElapsedSeconds, track.Duration);
                var frame = SampleIndex(ref track.Times, time);
                var flip = track.FlipTimes.Length == 0 ? (byte)0 :
                    track.FlipValues[SampleIndex(ref track.FlipTimes, time)];

                if (sample.Revision != 0 && sample.TrackId == trackId && sample.SpriteIndex == frame &&
                    sample.FlipX == flip) return;
                sample.TrackId = trackId;
                sample.SpriteIndex = frame;
                sample.FlipX = flip;
                if (++sample.Revision == 0) sample.Revision = 1;
            }

            private static int ResolveTrack(ref AnimationComponent animation, in AnimationEntryBlob entry)
            {
                if (entry.Mode == AnimationDirectionMode.None) return entry.TrackIds.x;
                var facing = animation.Facing;
                if (math.abs(facing.x) > 0.0001f)
                    animation.LastTwoDirectionFacing = facing.x < 0 ? AnimationFacing.Left : AnimationFacing.Right;
                if (entry.Mode == AnimationDirectionMode.TwoDirections)
                    return animation.LastTwoDirectionFacing == AnimationFacing.Left ? entry.TrackIds.z : entry.TrackIds.w;
                if (math.abs(facing.y) >= math.abs(facing.x))
                    return facing.y > 0 ? entry.TrackIds.y : entry.TrackIds.x;
                return facing.x < 0 ? entry.TrackIds.z : entry.TrackIds.w;
            }

            private static int SampleIndex(ref BlobArray<float> times, float time)
            {
                var low = 1;
                var high = times.Length;
                while (low < high)
                {
                    var middle = (low + high) >> 1;
                    if (times[middle] <= time) low = middle + 1;
                    else high = middle;
                }
                return low - 1;
            }
        }
    }
}
