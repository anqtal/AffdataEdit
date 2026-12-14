using System.Collections.Generic;
using UnityEngine;

namespace Arcade.Gameplay
{
    // One owner for all long-note instances, independent of note lifetimes.
    public sealed class ArcLongNoteParticlePool : MonoBehaviour
    {
        public sealed class Instance
        {
            public ParticleSystem Particles;
            public Material Material;
            public ParticleSystemRenderer Renderer;
        }

        private static ArcLongNoteParticlePool current;
        private ParticleSystem template;
        private Texture bundledTexture;
        private static readonly int SourceFactor = Shader.PropertyToID("_SourceFactor");
        internal ParticleSystem.MinMaxCurve HoldSize, HoldSpeed, HoldVelocityX, HoldVelocityY, HoldVelocityZ;

        // Two linear envelopes give every starting diameter (170..206) the same final diameter.
        private static readonly ParticleSystem.MinMaxCurve ArcSize = new ParticleSystem.MinMaxCurve(1f,
            AnimationCurve.Linear(0, 170f / 206f, 1, 23f / 206f),
            AnimationCurve.Linear(0, 1, 1, 23f / 206f));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => current = null;

        private readonly Stack<Instance> available = new Stack<Instance>();
        private readonly List<Instance> instances = new List<Instance>();
        private const int MaxIdleInstances = 32;

        public static ArcLongNoteParticlePool Get()
        {
            if (current) return current;
            var root = new GameObject("Long note particles");
            root.transform.SetParent(ArcEffectManager.Instance.transform, false);
            current = root.AddComponent<ArcLongNoteParticlePool>();
            return current;
        }

        public Instance Acquire(int layer) => Acquire(layer, false);

        public Instance Acquire(int layer, bool arcContact)
        {
            Instance instance;
            if (available.Count > 0) instance = available.Pop();
            else
            {
                if (!template)
                {
                    template = Resources.Load<GameObject>("AlphaLongNote/LongNote").GetComponent<ParticleSystem>();
                    bundledTexture = template.GetComponent<ParticleSystemRenderer>().sharedMaterial.mainTexture;
                    var sourceMain = template.main;
                    var sourceVelocity = template.velocityOverLifetime;
                    HoldSize = sourceMain.startSize;
                    HoldSpeed = sourceMain.startSpeed;
                    HoldVelocityX = sourceVelocity.x;
                    HoldVelocityY = sourceVelocity.y;
                    HoldVelocityZ = sourceVelocity.z;
                }
                var particles = Instantiate(template, transform);
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = particles.main;
                var renderer = particles.GetComponent<ParticleSystemRenderer>();
                instance = new Instance
                {
                    Particles = particles,
                    Renderer = renderer,
                    Material = new Material(renderer.sharedMaterial)
                };
                renderer.sharedMaterial = instance.Material;
                renderer.sortingLayerName = "Effect";
                renderer.renderingLayerMask = 1u & ~ArcGameplayManager.Instance.SelectionLayerMask;
                // Alpha's UI camera faces XY directly; our gameplay camera is tilted.
                renderer.alignment = ParticleSystemRenderSpace.View;
                // Keep live particles attached to the hit point instead of leaving a trail
                // at previous positions when an Arc or FloatLane hold moves.
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.scalingMode = ParticleSystemScalingMode.Local;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                instances.Add(instance);
            }
            SetMotion(instance.Particles, arcContact);
            instance.Particles.gameObject.layer = layer;
            instance.Particles.gameObject.SetActive(true);
            return instance;
        }

        internal void SetTexture(Instance instance, Texture texture, bool arcContact)
        {
            instance.Material.mainTexture = texture;
            // The bundled 64px image has nonzero bilinear samples only in [1.5, 63.5] on both axes.
            // Crop the submitted quad and its UVs together, leaving every visible sample in place.
            bool trim = arcContact && texture && texture == bundledTexture;
            if (arcContact) instance.Material.EnableKeyword("ARC_ADDITIVE");
            else instance.Material.DisableKeyword("ARC_ADDITIVE");
            instance.Material.SetFloat(SourceFactor, (float)(arcContact
                ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.SrcAlpha));
            const float uvScale = 62f / 64f;
            instance.Material.mainTextureScale = trim ? Vector2.one * uvScale : Vector2.one;
            instance.Material.mainTextureOffset = trim ? Vector2.one * (1.5f / 64f) : Vector2.zero;
            instance.Renderer.pivot = trim ? new Vector3(.5f / 62f, .5f / 62f, 0) : Vector3.zero;
            if (arcContact)
            {
                var size = instance.Particles.sizeOverLifetime;
                size.sizeMultiplier = trim ? uvScale : 1;
            }
        }

        private void SetMotion(ParticleSystem particles, bool arcContact)
        {
            var shape = particles.shape;
            // The Hold prefab has no emission shape. Only reconfigure on a pool role change.
            if (shape.enabled == arcContact) return;
            var velocity = particles.velocityOverLifetime;
            var size = particles.sizeOverLifetime;
            shape.enabled = arcContact;
            if (arcContact)
            {
                var main = particles.main;
                main.startSize = 206f;
                main.startSpeed = 0;
                size.size = ArcSize;
                // Native position is -radius * (cos(angle), sin(angle)), angle = -52 +/- 19.
                // A subpixel seed radius supplies Unity's radial module with an initial direction.
                const float seedRadius = .002f;
                shape.shapeType = ParticleSystemShapeType.Circle;
                shape.radius = seedRadius;
                shape.radiusThickness = 0;
                shape.arc = 38;
                shape.rotation = new Vector3(0, 0, 109);
                velocity.space = ParticleSystemSimulationSpace.Local;
                velocity.x = velocity.y = velocity.z = 0;
                velocity.speedModifier = 1;
                velocity.radial = (15f - seedRadius) / main.startLifetime.constant;
                // Unity evaluates the three orbital axes in a single curve mode.
                velocity.orbitalX = velocity.orbitalY = new ParticleSystem.MinMaxCurve(0, 0);
                velocity.orbitalZ = new ParticleSystem.MinMaxCurve(-386f * Mathf.Deg2Rad, 298f * Mathf.Deg2Rad);
            }
            else
            {
                var main = particles.main;
                var source = template.velocityOverLifetime;
                main.startSize = HoldSize;
                main.startSpeed = HoldSpeed;
                size.size = template.sizeOverLifetime.size;
                velocity.x = HoldVelocityX;
                velocity.y = HoldVelocityY;
                velocity.z = HoldVelocityZ;
                velocity.space = source.space;
                velocity.speedModifier = source.speedModifier;
                velocity.radial = source.radial;
                velocity.orbitalX = source.orbitalX;
                velocity.orbitalY = source.orbitalY;
                velocity.orbitalZ = source.orbitalZ;
            }
        }

        public void Release(Instance instance)
        {
            instance.Particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            instance.Particles.gameObject.SetActive(false);
            // Retain the current chart's working set during playback; repeated dense bursts
            // should reuse their particles instead of allocating/destroying them each time.
            if (available.Count < MaxIdleInstances || ArcGameplayManager.Instance && ArcGameplayManager.Instance.IsPlaying)
                available.Push(instance);
            else DestroyInstance(instance);
        }

        private void DestroyInstance(Instance instance)
        {
            instances.Remove(instance);
            if (instance.Material) Destroy(instance.Material);
            if (instance.Particles) Destroy(instance.Particles.gameObject);
        }

        internal static void TrimIdle(int retainedCount)
        {
            if (!current) return;
            while (current.available.Count > retainedCount)
                current.DestroyInstance(current.available.Pop());
        }

        private void OnDestroy()
        {
            foreach (var instance in instances)
                if (instance.Material) Destroy(instance.Material);
            if (current == this) current = null;
        }
    }
}
