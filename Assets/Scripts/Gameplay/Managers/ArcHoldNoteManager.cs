using System.Collections.Generic;
using Affdata.Core.Geometry;
using UnityEngine;
using Arcade.Gameplay.Chart;

namespace Arcade.Gameplay
{
	public class ArcHoldNoteManager : MonoBehaviour
	{
		public static ArcHoldNoteManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;

		private void Awake()
		{
			Instance = this;
		}

		[HideInInspector]
		[System.NonSerialized]
		public List<ArcHold> Holds = new List<ArcHold>();
        internal readonly List<ArcHold> RenderingHolds = new List<ArcHold>();
        private readonly List<ArcHold> renderCandidates = new List<ArcHold>();
        private readonly ArcVisibleNoteIndex<ArcHold> renderIndex = new ArcVisibleNoteIndex<ArcHold>(n => n.EndTiming);
		[HideInInspector]
		public readonly float[] Lanes = { 10.625f, 6.375f, 2.125f, -2.125f, -6.375f, -10.625f };
		public GameObject HoldNotePrefab;
        internal const float RenderHeightInNoteLayer = .06f - ArcTapNoteManager.RenderHeight;
		public Transform NoteLayer;
		public Sprite DefaultSprite, HighlightSprite;
		public Material HoldNoteMatrial;

		public void Clean()
		{
			foreach (var t in Holds) t.Destroy();
			Holds.Clear();
            renderIndex.Clear(); renderCandidates.Clear(); RenderingHolds.Clear();
		}
		public void Load(List<ArcHold> holds)
		{
			Holds = holds;
			foreach (var t in Holds)
			{
				t.Instantiate();
			}
		}

		public void Add(ArcHold hold) => Insert(Holds.Count, hold);
		internal void Insert(int index, ArcHold hold)
		{
			ArcScoreManager.Invalidate();
			hold.Instantiate();
			Holds.Insert(index, hold);
		}
		public void Remove(ArcHold hold)
		{
			ArcScoreManager.Invalidate();
			hold.Destroy();
			Holds.Remove(hold);
		}

		private void Update()
		{
			if (Holds == null) return;
			if (ArcGameplayManager.Instance.Auto) JudgeHoldNotes();
			RenderHoldNotes();
		}

		private void RenderHoldNotes()
		{
            foreach (var note in RenderingHolds) note.Enable = false;
            RenderingHolds.Clear();
            renderIndex.Query(Holds, renderCandidates);
			ArcTimingManager timing = ArcTimingManager.Instance;
            Matrix4x4 parentMatrix = NoteLayer.localToWorldMatrix;
            Quaternion rotation = HoldNotePrefab.transform.localRotation;
            float widthScale = DefaultSprite ? NoteMeshDefinitions.HoldWidth / DefaultSprite.bounds.size.x : 1f;

			foreach (var t in renderCandidates)
			{
				int duration = t.EndTiming - t.Timing;
				if (!timing.ShouldTryRender(t.Timing, t.TimingGroup, duration, note: !t.IsEditing) || (t.Judged && !t.IsEditing) || t.GroupHide())
				{
					t.Enable = false;
					continue;
				}
                float head = timing.CalculatePositionByTiming(t.Timing, t.TimingGroup);
                float tail = timing.CalculatePositionByTiming(t.EndTiming, t.TimingGroup);
                Vector2 span = CalculateRenderSpan(head, tail, t.Judging, t.NoInput(),
                    ArcGameplayManager.Instance.ChartTiming > t.EndTiming, t.IsEditing);
                if (span.x >= span.y)
                {
                    t.Enable = false;
                    continue;
                }
                t.Position = span.x;
                float endPosition = span.y;
				t.Enable = true;
                RenderingHolds.Add(t);
				float pos = t.Position / 1000f;
				float length = (endPosition - t.Position) / 1000f;
                // Preserve the Hold's .06 height above the track after lifting the shared layer for Tap.
                Vector3 position = new Vector3(LanePosition.RenderWorldX(t.Track, t.FloatLane), pos, RenderHeightInNoteLayer);
                float width = widthScale * t.Width;
                if (float.IsNaN(width) || float.IsInfinity(width)) width = widthScale;
                Vector3 scale = new Vector3(-width, length / 3.79f, 1);
                t.RenderMatrix = parentMatrix * Matrix4x4.TRS(position, rotation, scale);

				float alpha = 1;
				if (t.Judging)
				{
					t.FlashCount = (t.FlashCount + 1) % 4;
					if (t.FlashCount == 0) alpha = 0.85f;
					t.Highlight = true;
				}
				else
				{
					if (t.Timing < ArcGameplayManager.Instance.ChartTiming)
					{
						if (!t.FadingHolds())
						{
							alpha = 0.5f;
						}
						else
						{
							int firstJudge = t.FirstJudgementTiming;
							if (firstJudge < ArcGameplayManager.Instance.ChartTiming)
							{
								alpha = 0.5f;
							}
						}
					}
					t.Highlight = false;
				}
				t.Alpha = alpha * 0.8627451f * t.GroupAlpha();
			}
		}
        // Distances increase away from the judgement line here. Resolve the effective
        // head before choosing the sprite base; a change of direction must not erase
        // the remaining span. The existing positive-length mesh maps the native
        // sprite's opposite depth axis without another mesh, material or draw call.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static Vector2 CalculateRenderSpan(float head, float tail, bool judging,
            bool noInput, bool ended, bool editing)
        {
            if (!editing)
            {
                if ((judging || noInput) && ended) return Vector2.zero;
                if (judging || (noInput && head < 0)) head = 0;
            }
            if (tail < head) { float swap = head; head = tail; tail = swap; }
            if (head < -100000) head = -100000;
            if (tail > 100000) tail = 100000;
            return new Vector2(head, tail);
        }

		private void JudgeHoldNotes()
		{
			ArcTimingManager timing = ArcTimingManager.Instance;
			int currentTiming = ArcGameplayManager.Instance.ChartTiming;
			int soundTiming = ArcGameplayManager.Instance.SoundChartTiming;
			ArcEffectManager.Instance.ResetHoldNoteEffect();
			foreach (var t in Holds)
			{
                if (t.IsEditing)
                {
                    t.Judged = false;
                    t.Judging = false;
                    continue;
                }
				if (t.NoInput())
				{
					continue;
				}
				// The sound follows the music's time (ahead of the drawn time by the visual delay).
				if (!t.AudioPlayed && soundTiming >= t.Timing && (soundTiming <= t.EndTiming || ArcGameplayManager.Instance.Exporting && t.EndTiming >= t.Timing))
				{
					if (ArcGameplayManager.Instance.IsPlaying && t.ShouldPlayAudio) ArcEffectManager.Instance.PlayTapSound(t.Timing);
					t.AudioPlayed = true;
				}
				if (t.Judged) continue;
				if (currentTiming >= t.Timing && currentTiming <= t.EndTiming)
				{
					t.Judging = true;
					ArcEffectManager.Instance.SetHoldNoteEffect(t);
					ArcEffectManager.Instance.ShowLongNoteHitType(t, new Vector3(t.WorldX, 0, 0));
				}
				else if (currentTiming > t.EndTiming)
				{
					t.Judging = false;
					t.Judged = true;
				}
				else
				{
					t.ShouldPlayAudio = true;
				}
			}
		}
		public void SetHoldNoteSkin(Sprite normal, Sprite highlight)
		{
			HoldNoteMatrial.mainTexture = normal.texture;
			DefaultSprite = normal;
			HighlightSprite = highlight;
		}
	}
}
