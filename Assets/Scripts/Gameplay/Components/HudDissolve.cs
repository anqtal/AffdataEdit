using System.Collections.Generic;
using UnityEngine;

namespace Affdata.Gameplay.Visuals
{
    // Resolve against chart time so a seek and an uninterrupted play give the same frame.
    [DisallowMultipleComponent]
    public sealed class HudDissolve : MonoBehaviour
    {
        private struct Sweep
        {
            public int Time;
            public float Duration, From, To;

            public float At(int time) => Duration <= 0 ? To
                : Mathf.Lerp(From, To, (float)((long)time - Time) / Duration);
        }

        private readonly List<Sweep> sweeps = new List<Sweep>();
        private readonly List<CanvasRenderer> renderers = new List<CanvasRenderer>();
        private readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> originals = new Dictionary<Material, Material>();
        private readonly HashSet<Material> updated = new HashSet<Material>();
        private static readonly int Amount = Shader.PropertyToID("_HudDissolve");
        private Shader spriteShader;
        private float initialAmount;
        private float amount;
        public bool HasEvents => sweeps.Count != 0;

        public void Add(int time, float duration, bool show)
        {
            // A leading instantaneous command at zero sets the countdown's initial state.
            if (sweeps.Count == 0 && time == 0 && duration == 0) initialAmount = show ? 0 : 1;
            sweeps.Add(new Sweep { Time = time, Duration = duration, From = ValueAt(time), To = show ? 0 : 1 });
        }

        private float ValueAt(int time)
        {
            int lo = 0, hi = sweeps.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (sweeps[mid].Time <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo == 0 ? initialAmount : sweeps[lo - 1].At(time);
        }

        public void Apply(int time)
        {
            if (!isActiveAndEnabled) return;
            float next = ValueAt(time);
            if (amount == next) return;
            if (next == 0) Restore();
            else if (amount == 0) Canvas.willRenderCanvases += Draw;
            amount = next;
        }

        // Read the actual draw material after UGUI and TMP have applied their masks and styles.
        // HP fill, glow and font materials can change even while the beam is stationary.
        private void Draw()
        {
            updated.Clear();
            GetComponentsInChildren(false, renderers);
            foreach (var renderer in renderers)
            {
                for (int slot = 0; slot < renderer.materialCount; slot++)
                {
                    var current = renderer.GetMaterial(slot);
                    if (!current) continue;
                    var source = originals.TryGetValue(current, out var original) ? original : current;
                    if (!source) continue;
                    if (!copies.TryGetValue(source, out var copy))
                    {
                        copy = new Material(source) { hideFlags = HideFlags.HideAndDontSave };
                        if (!source.HasProperty(Amount))
                        {
                            if (!spriteShader) spriteShader = Resources.Load<Shader>("HudDissolveSprite");
                            copy.shader = spriteShader;
                        }
                        copies.Add(source, copy);
                        originals.Add(copy, source);
                    }
                    if (updated.Add(copy))
                    {
                        copy.CopyPropertiesFromMaterial(source);
                        copy.SetFloat(Amount, amount);
                    }
                    if (current != copy) renderer.SetMaterial(copy, slot);
                }
            }
        }

        private void Restore()
        {
            Canvas.willRenderCanvases -= Draw;
            GetComponentsInChildren(true, renderers);
            foreach (var renderer in renderers)
            {
                for (int slot = 0; slot < renderer.materialCount; slot++)
                {
                    var current = renderer.GetMaterial(slot);
                    if (current && originals.TryGetValue(current, out var source))
                        renderer.SetMaterial(source, slot);
                }
            }
            foreach (var copy in copies.Values) Object.Destroy(copy);
            copies.Clear();
            originals.Clear();
            updated.Clear();
            renderers.Clear();
            amount = 0;
        }

        private void OnDisable()
        {
            if (amount != 0) Restore();
        }

        public void Clear()
        {
            if (amount != 0) Restore();
            initialAmount = 0;
            sweeps.Clear();
        }
    }
}
