using UnityEngine;

namespace Arcade.Gameplay
{
    // Alpha 1.12.2 presentation; AE keeps its batching and long-note clipping.
    public static class ArcadeAlphaAppearance
    {
        public const float ArcOpacity = 225f / 255f;

        public static float TapAlpha(float forwardDistance)
            => Mathf.Clamp01((90f - forwardDistance) / 10f);

        public static float TapLength(float forwardDistance, float velocity)
        {
            // Keep the original single-precision phase and stretch, then truncate
            // the double-precision length in native units. Folding 340*1.5/100
            // into a float 5.1 rounds down at exact boundaries on some runtimes.
            float phase = (float)(1f - (float)((100f - forwardDistance) / 100f));
            float stretch = Mathf.Clamp(Mathf.Abs(velocity) * .015f, 1f, 1.5f);
            float scaledPhase = (float)(phase * stretch);
            return Mathf.Max(0, (int)(200d + 340d * scaledPhase)) * .01f;
        }

        public static float ArcDistanceAlpha(float forwardDistance, bool zeroDuration)
        {
            float threshold = zeroDuration ? 80f : 85f;
            return forwardDistance < threshold ? 1f
                : Mathf.Lerp(225f / 255f, 75f / 255f, (forwardDistance - threshold) * .1f);
        }

        public static float TiltTarget(float leftExtent, float rightExtent, float enwidenScale)
            => Mathf.Clamp((leftExtent - rightExtent) / enwidenScale / 4.25f, -1, 1) * .05f;

        // The reference advances once per scene update, regardless of the direction of tilt.
        public static float StepTilt(float current, float target, float deltaTime = 0)
            => current + (target != 0f ? .04f : .02f) * (target - current);

        // The width must exceed 1280 after truncation, not before it.
        public static float BackgroundOffset(Vector2 designResolution)
            => Mathf.Abs(designResolution.y - 720f) < .001f && designResolution.x >= 1281f
                ? -(int)Mathf.Min(designResolution.x, 1560f) * 50f / 1560f : 0f;
    }
}
