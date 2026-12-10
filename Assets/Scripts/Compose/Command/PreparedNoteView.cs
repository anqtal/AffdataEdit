using System;
using System.Collections.Generic;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;

namespace Arcade.Compose.Command
{
    // The chart is the published edit revision. Game managers normally share its lists. During a
    // gesture only the affected render lists fork; chart readers (save, autosave, export, tools)
    // continue seeing the old notes until Commit. No chart scan is performed per mouse update.
    internal sealed class PreparedNoteView
    {
        private interface IFamily { void Attach(); void Finish(bool commit); }

        private sealed class Family<T> : IFamily where T : ArcNote
        {
            private readonly List<T> authored, drawing;
            private readonly Func<List<T>> getDrawing;
            private readonly Action<List<T>> setDrawing;
            // Most gestures only change membership (create, cut, copy), so no old notes are cloned.
            private readonly List<(int Index, T Original, T Snapshot)> edits
                = new List<(int, T, T)>();

            public Family(List<T> authored, Func<List<T>> getDrawing, Action<List<T>> setDrawing, HashSet<ArcEvent> edits)
            {
                this.authored = authored;
                this.getDrawing = getDrawing;
                this.setDrawing = setDrawing;
                if (!ReferenceEquals(authored, getDrawing()))
                    throw new InvalidOperationException("Cannot preview notes from a different chart.");
                drawing = new List<T>(authored);
                if (edits.Count == 0) return;
                for (int i = 0; i < authored.Count; i++)
                {
                    T note = authored[i];
                    if (!edits.Contains(note)) continue;
                    T snapshot = (T)note.Clone();
                    // Arc.Clone supplies its children but intentionally doesn't bind their runtime render state.
                    if (snapshot is ArcArc arc)
                        foreach (var tap in arc.ArcTaps) tap.Arc = arc;
                    this.edits.Add((i, note, snapshot));
                }
            }

            public void Attach()
            {
                foreach (var edit in edits) authored[edit.Index] = edit.Snapshot;
                setDrawing(drawing);
            }

            public void Finish(bool commit)
            {
                if (commit)
                {
                    // Publish to the original list so clients retaining it see the confirmed edit.
                    authored.Clear();
                    authored.AddRange(drawing);
                }
                else
                {
                    foreach (var edit in edits) authored[edit.Index] = edit.Original;
                }
                // A late cleanup must never bind the old list onto a newly loaded chart.
                if (ReferenceEquals(drawing, getDrawing())) setDrawing(authored);
            }
        }

        private readonly List<IFamily> families = new List<IFamily>(4);
        internal static PreparedNoteView Begin(ArcChart chart, ICommand command)
        {
            var view = new PreparedNoteView();
            bool taps = false, holds = false, arcs = false, slides = false;
            var edits = new HashSet<ArcEvent>();
            void Touch(ArcEvent note, bool changesValue)
            {
                if (note is ArcArcTap child) note = child.Arc;
                switch (note)
                {
                    case ArcTap _: taps = true; break;
                    case ArcHold _: holds = true; break;
                    case ArcArc _: arcs = true; break;
                    case ArcSlide _: slides = true; break;
                    default: throw new InvalidOperationException("Unsupported prepared note type.");
                }
                if (changesValue) edits.Add(note);
            }
            void Collect(ICommand pending)
            {
                switch (pending)
                {
                    case BatchCommand batch:
                        foreach (var child in batch.Children) Collect(child);
                        break;
                    case AddArcEventCommand add: Touch(add.PreviewTarget, false); break;
                    case RemoveArcEventCommand remove: Touch(remove.PreviewTarget, false); break;
                    case EditArcEventCommand edit: Touch(edit.PreviewTarget, true); break;
                    case AddArcTapCommand addChild: Touch(addChild.PreviewHost, true); break;
                    case RemoveArcTapCommand removeChild: Touch(removeChild.PreviewHost, true); break;
                    default: throw new InvalidOperationException("A prepared chart command must declare the notes it previews.");
                }
            }
            Collect(command);
            if (taps)
            {
                var manager = ArcTapNoteManager.Instance;
                view.families.Add(new Family<ArcTap>(chart.Taps, () => manager.Taps, list => manager.Taps = list, edits));
            }
            if (holds)
            {
                var manager = ArcHoldNoteManager.Instance;
                view.families.Add(new Family<ArcHold>(chart.Holds, () => manager.Holds, list => manager.Holds = list, edits));
            }
            if (arcs)
            {
                var manager = ArcArcManager.Instance;
                view.families.Add(new Family<ArcArc>(chart.Arcs, () => manager.Arcs, list => manager.Arcs = list, edits));
            }
            if (slides)
            {
                var manager = ArcSlideManager.Instance;
                view.families.Add(new Family<ArcSlide>(chart.Slides, () => manager.Slides, list => manager.Slides = list, edits));
            }
            // Prepare every family first: failure validating one must leave all others untouched.
            foreach (var family in view.families) family.Attach();
            return view;
        }

        internal void Finish(bool commit)
        {
            foreach (var family in families) family.Finish(commit);
            ArcEvent.InvalidateRenderIndex();
            ArcScoreManager.Invalidate();
        }
    }
}
