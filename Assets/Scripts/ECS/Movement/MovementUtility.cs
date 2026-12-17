using Unity.Mathematics;

namespace Noraneko.ECS.Movement
{
    internal static class MovementUtility
    {
        internal static float2 CalculateDisplacement(float2 direction, float speed, float deltaTime)
        {
            if (!(speed > 0f) || !(deltaTime > 0f) || !math.all(math.isfinite(direction)))
                return float2.zero;

            var distance = speed * deltaTime;
            if (!math.isfinite(distance)) return float2.zero;

            var largestAxis = math.cmax(math.abs(direction));
            direction = largestAxis > 1f
                ? math.normalize(direction / largestAxis)
                : direction * math.rsqrt(math.max(1f, math.lengthsq(direction)));

            return direction * distance;
        }
    }
}
