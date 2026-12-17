using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace Noraneko.ECS.Animations
{
    // Both worlds load the same subscene. Entities Graphics creates companion renderers in each one.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(LateSimulationSystemGroup), OrderLast = true)]
    internal partial class ServerSpriteVisibilitySystem : SystemBase
    {
        private EntityQuery renderers;

        protected override void OnCreate()
        {
            renderers = GetEntityQuery(ComponentType.ReadOnly<AnimationComponent>(), ComponentType.ReadOnly<SpriteRenderer>());
            renderers.SetChangedVersionFilter(ComponentType.ReadOnly<SpriteRenderer>());
            RequireForUpdate(renderers);
        }

        protected override void OnUpdate()
        {
            if (renderers.IsEmpty) return;
            using var entities = renderers.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var renderer = EntityManager.GetComponentObject<SpriteRenderer>(entity);
                if (renderer != null && renderer.enabled) renderer.enabled = false;
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation)]
    [UpdateInGroup(typeof(GamePresentationSystemGroup))]
    [UpdateAfter(typeof(AnimationPlaybackSystem))]
    public partial class SpritePresentationSystem : SystemBase
    {
        protected override void OnCreate()
        {
            RequireForUpdate<AnimationDatabase>();
            RequireForUpdate<AnimationSampleComponent>();
        }

        protected override void OnUpdate()
        {
            var holder = SystemAPI.GetSingletonEntity<AnimationDatabase>();
            var library = EntityManager.GetComponentObject<AnimationResources>(holder).Library;
            if (library == null) return;
            // SpriteRenderer is an Entities Graphics companion. Only the final application needs the main thread.
            foreach (var (sample, world, entity) in SystemAPI.Query<RefRW<AnimationSampleComponent>, RefRO<LocalToWorld>>()
                         .WithAll<AnimationComponent, SpriteRenderer>().WithEntityAccess())
            {
                ref var frame = ref sample.ValueRW;
                if (frame.Revision == 0) continue;
                var order = (int)math.clamp(math.round(-world.ValueRO.Position.y * 100f), -32768f, 32767f);
                if (frame.Revision == frame.AppliedRevision && order == frame.AppliedSortingOrder) continue;
                var renderer = EntityManager.GetComponentObject<SpriteRenderer>(entity);
                if (renderer == null) continue;
                if (frame.AppliedRevision == 0 || order != frame.AppliedSortingOrder)
                {
                    renderer.sortingOrder = order;
                    frame.AppliedSortingOrder = order;
                }
                if (frame.Revision == frame.AppliedRevision) continue;
                var sprite = library.GetSprite(frame.TrackId, frame.SpriteIndex);
                if (sprite == null) continue;
                renderer.sprite = sprite;
                renderer.flipX = frame.FlipX != 0;
                frame.AppliedRevision = frame.Revision;
            }
        }
    }
}
