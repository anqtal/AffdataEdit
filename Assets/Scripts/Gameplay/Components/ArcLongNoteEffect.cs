using UnityEngine;
using System.Collections.Generic;
using Arcade.Gameplay.Chart;

namespace Arcade.Gameplay
{
    // Alpha's UI-camera world units are mapped into the gameplay camera's effect plane.
    public sealed class ArcLongNoteEffect : MonoBehaviour
    {
        private static readonly List<ArcLongNoteEffect> activeEffects = new List<ArcLongNoteEffect>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() { activeEffects.Clear(); AppearanceScale = 1; }


        internal static void ResetAll()
        {
            // ResetState disables each effect and removes it from the registry.
            for (int i = activeEffects.Count - 1; i >= 0; i--) activeEffects[i].ResetState();
        }
        internal static float AppearanceScale = 1;
        public Color StartColor = new Color(.4f, .2f, .4f, 1);
        public Color EndColor = new Color(.4f, .2f, .8f, 1);
        public Texture Texture;
        private ParticleSystem particles;
        private Material material;
        private ArcLongNoteParticlePool pool;
        private ArcLongNoteParticlePool.Instance instance;
        private bool requested, emitting, played;
        private float stopAt = -1;
        private Vector3? contactPosition;
        internal bool IsArcContact { get; set; }
        private static readonly int Opacity = Shader.PropertyToID("_Alpha");

        // Emitting or still inside the 200 ms stop delay.
        public bool Active => requested || emitting;
        internal ArcArcVisual FollowTarget { get; set; }

        public void RefreshSkin()
        {
            if (!particles) return;
            Color start = StartColor, end = EndColor;
            var diff = new Color(.1f, .1f, .1f, .5f);
            var max = new Gradient();
            max.SetKeys(new[] { new GradientColorKey(start - diff, 0), new GradientColorKey(start, .5f),
                new GradientColorKey(start + diff, 1) }, new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
            var min = new Gradient();
            min.SetKeys(new[] { new GradientColorKey(end, 0), new GradientColorKey(end, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
            var main = particles.main;
            main.startColor = new ParticleSystem.MinMaxGradient(min, max);
            pool.SetTexture(instance, Texture, IsArcContact);
        }

        public void SetEmission(bool value)
        {
            if (value && !requested && !emitting) activeEffects.Add(this);
            requested = value;
            if (value)
            {
                if (IsArcContact && stopAt >= 0 && material) material.SetFloat(Opacity, 1);
                stopAt = -1;
            }
            else if (emitting && stopAt < 0) stopAt = Time.time + .2f;
            enabled = requested || emitting;
        }

        internal void PulseAt(Vector3 position)
        {
            contactPosition = position;
            SetEmission(true);
        }

        public void ResetState()
        {
            contactPosition = null;
            stopAt = -1;
            requested = emitting = played = false;
            Release();
            enabled = false;
        }

        private void Release()
        {
            if (pool && particles) pool.Release(instance);
            instance = null;
            particles = null;
            material = null;
        }

        private void LateUpdate()
        {
            if (stopAt >= 0 && Time.time >= stopAt)
            {
                Release();
                emitting = false;
                stopAt = -1;
            }
            if (!requested && !emitting)
            {
                enabled = false;
                return;
            }
            if (!particles)
            {
                pool = ArcLongNoteParticlePool.Get();
                instance = pool.Acquire(gameObject.layer, IsArcContact);
                particles = instance.Particles;
                material = instance.Material;
                material.SetFloat(Opacity, 1);
                RefreshSkin();
            }
            // The Arc renderer updates the hit position during Update. Position first,
            // then prewarm/emit, so no particles are born at the prefab's old location.
            if (contactPosition.HasValue) transform.position = contactPosition.Value;
            else if (FollowTarget != null)
            {
                var arc = FollowTarget.Arc;
                if (arc.GroupHide() || (!arc.RenderHead && ArcGameplayManager.Instance.ChartTiming == arc.Timing))
                    FollowTarget.UpdateJudgePosition();
                transform.position = FollowTarget.JudgePosition;
            }
            UpdateSimulationSpace();
            if (!emitting)
            {
                var main = particles.main;
                main.prewarm = played || !ArcGameplayManager.Instance.IsPlaying
                    || (Arcade.Compose.AdeOperationManager.Instance && Arcade.Compose.AdeOperationManager.Instance.HasOngoingOperation);
                particles.Play();
                // A cold start must not wait for the first emission interval to become visible.
                if (!main.prewarm) particles.Emit(1);
                emitting = played = true;
            }
            if (contactPosition.HasValue)
            {
                contactPosition = null;
                if (FollowTarget == null) SetEmission(false);
            }
            // Arc contact holds full opacity for 100 ms, then fades for another 100 ms.
            if (IsArcContact && stopAt >= 0)
                material.SetFloat(Opacity, Mathf.Clamp01((stopAt - Time.time) / .1f));
        }

        private void UpdateSimulationSpace()
        {
            var plane = ArcEffectManager.Instance.EffectPlane;
            var camera = plane.ReferenceCamera;
            var cameraTransform = camera.transform;
            cameraTransform.GetPositionAndRotation(out var cameraPosition, out var rotation);
            Vector3 position = plane.GetPositionOnPlane(transform.position, cameraPosition, cameraTransform);
            float height = camera.orthographic ? camera.orthographicSize * 2
                : 2 * Mathf.Max(.0001f, Vector3.Dot(position - cameraPosition, rotation * Vector3.forward))
                    * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad / 2);
            var particleTransform = particles.transform;
            particleTransform.SetPositionAndRotation(position, rotation);
            if (IsArcContact)
            {
                // Native ordinary Arc emitter scale is 2.1 in the 1280 x 720 design view.
                float unit = 2.1f * AppearanceScale * height * Mathf.Min(1f / 720f, camera.aspect / 1280f);
                particleTransform.localScale = Vector3.one * unit;
                return;
            }
            // Alpha's UI camera has orthographicSize=20. Local particle scaling
            // ignores the CanvasScaler parent: size AND velocity are world units.
            float worldUnitScale = height / 40f;
            float scale = 1.1f * AppearanceScale * Mathf.Min(camera.aspect / (16f / 9), 1);
            particleTransform.localScale = new Vector3(scale, scale, 1);
            // Match Alpha's screen-relative size and motion using the UI camera's
            // 40-unit visible height, not the canvas's 1080 logical pixels.
            var main = particles.main;
            main.startSize = Scale(pool.HoldSize, worldUnitScale);
            main.startSpeed = Scale(pool.HoldSpeed, worldUnitScale);
            var velocity = particles.velocityOverLifetime;
            velocity.x = Scale(pool.HoldVelocityX, worldUnitScale);
            velocity.y = Scale(pool.HoldVelocityY, worldUnitScale);
            velocity.z = Scale(pool.HoldVelocityZ, worldUnitScale);
        }

        private static ParticleSystem.MinMaxCurve Scale(ParticleSystem.MinMaxCurve curve, float factor)
        {
            if (curve.mode == ParticleSystemCurveMode.Constant)
                curve.constant *= factor;
            else if (curve.mode == ParticleSystemCurveMode.TwoConstants)
            {
                curve.constantMin *= factor;
                curve.constantMax *= factor;
            }
            else curve.curveMultiplier *= factor;
            return curve;
        }

        private void OnDisable()
        {
            contactPosition = null;
            activeEffects.Remove(this);
            stopAt = -1;
            requested = emitting = false;
            if (!gameObject.activeInHierarchy) played = false;
            Release();
        }
        private void OnDestroy() { activeEffects.Remove(this); Release(); }
    }
}
