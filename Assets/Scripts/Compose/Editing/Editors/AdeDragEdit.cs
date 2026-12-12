using System;
using System.Threading;
using System.Linq;
using Arcade.Compose.Command;
using Arcade.Compose.UI;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Arcade.Util.UniTaskHelper;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcade.Compose.Editing
{
    // One's interaction: select one note, hold middle mouse, release for one undoable edit.
    public sealed partial class AdeDragEdit : AdeOperation
    {
        public enum DragMode { Off, Time, Position }
        public static AdeDragEdit Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => Instance = null;
        private const string PreferenceKey = "AffdataEdit.DragMode";
        public DragMode Mode { get; private set; }
        public bool IsDragging { get; private set; }
        internal bool IsDraggingSlide => IsDragging && note is ArcSlide;
        private ArcNote note, before, draft;
        private ArcChart chart;
        private ArcTimingGroup previousGroup;
        private bool end, right, prepared, wasEditingHold;
        private Vector2 slideRange;
        private DragMode activeMode;
        private int endpointTiming;
        private Vector3 previewPoint;
        private EditArcEventCommand command;
        private Action<bool> finishGroup;

        private void Awake()
        {
            Instance = this;
            Mode = (DragMode)Mathf.Clamp(AdeSettings.GetInt(PreferenceKey, (int)DragMode.Time), 0, 2);
        }

        public void SetMode(DragMode mode)
        {
            if (Mode == mode) return;
            if (IsDragging) AdeOperationManager.Instance.CancelOngoingOperation();
            Mode = mode;
            AdeSettings.SetInt(PreferenceKey, (int)mode);
            AdeToast.Instance.Show(mode == DragMode.Time ? "中键拖动：时间" : mode == DragMode.Position ? "中键拖动：位置" : "已关闭中键拖动");
        }

        private void Update()
        {
            if (!IsDragging && !AdeGameplayContentInputHandler.InputActive) return;
            var input = AdeInputManager.Instance;
            var hotkeys = input.Hotkeys.Get();
            if (input.CheckHotkeyActionPressed(hotkeys.FindAction("Drag Edit Time"))) SetMode(DragMode.Time);
            else if (input.CheckHotkeyActionPressed(hotkeys.FindAction("Drag Edit Position"))) SetMode(DragMode.Position);
            else if (input.CheckHotkeyActionPressed(hotkeys.FindAction("Drag Edit Off")))
            {
                if (IsDragging) AdeOperationManager.Instance.CancelOngoingOperation();
                SetMode(DragMode.Off);
            }
        }

        public override AdeOperationResult TryExecuteOperation()
        {
            var mouse = Mouse.current;
            if (AdeCameraManager.FreeCameraEnabled || Mode == DragMode.Off || mouse == null || !mouse.middleButton.wasPressedThisFrame
                || !AdeGameplayContentInputHandler.InputActive || !ArcGameplayManager.Instance.IsLoaded) return false;
            var selected = AdeSelectionManager.Instance.SelectedNotes;
            bool alt = Keyboard.current != null && (Keyboard.current.leftAltKey.isPressed || Keyboard.current.rightAltKey.isPressed);
            if (selected.Count == 0 || (alt && Mode == DragMode.Time)) return false;
            var targets = ResolveDragTargets(selected);
            bool singleArcTapHost = targets.Length == 1 && targets[0] is ArcArc arc
                && arc.ArcTaps.Count > 0 && AdeSelectionManager.IsSingleArcTapHost(arc);
            if (alt || singleArcTapHost)
            {
                var token = new CancellationTokenSource();
                return AdeOperationResult.FromOngoingOperation(new AdeOngoingOperation
                { cancellation = token, keepSelection = true, cancel = () => Finish(false),
                    task = MoveSelection(targets, Mode, !alt && Mode == DragMode.Position, token.Token).WithExceptionLogger() });
            }
            if (selected.Count != 1) return false;
            if (!BeginDrag(selected[0], Mode, mouse.position.ReadValue())) return false;
            if (Mode == DragMode.Position && !mouse.middleButton.isPressed)
            {
                Finish(true);
                return true;
            }
            var cancellation = new CancellationTokenSource();
            return AdeOperationResult.FromOngoingOperation(new AdeOngoingOperation
            {
                cancellation = cancellation, keepSelection = true, cancel = () => Finish(false),
                task = RunDrag(cancellation).WithExceptionLogger()
            });
        }

        internal static ArcNote[] ResolveDragTargets(System.Collections.Generic.IEnumerable<ArcNote> selected)
        {
            var targets = selected.Select(n => n is ArcArcTap tap && AdeSelectionManager.IsSingleArcTapHost(tap.Arc) ? tap.Arc : n)
                .Distinct().ToArray();
            return targets.Where(n => !(n is ArcArcTap tap) || !targets.Contains(tap.Arc)).ToArray();
        }

        internal static void OffsetTiming(ArcNote value, ArcNote original, int delta)
        {
            value.Timing = checked(original.Timing + delta);
            if (value is ArcLongNote longValue && original is ArcLongNote longSource)
                longValue.EndTiming = checked(longSource.EndTiming + delta);
        }

        private async UniTask MoveSelection(ArcNote[] targets, DragMode mode, bool applyOnPress, CancellationToken cancellationToken)
        {
            bool time = mode == DragMode.Time;
            bool horizontalGroup = !time && targets.Any(HasFloatLane);
            bool hasSlide = horizontalGroup && targets.Any(n => n is ArcSlide);
            bool supported = time ? targets.All(n => n is ArcArc || n is ArcSlide || n is ArcTap || n is ArcHold || n is ArcArcTap)
                : targets.All(n => n is ArcSlide || (horizontalGroup ? HasFloatLane(n) : n is ArcArc));
            if (!supported)
            { AdeToast.Instance.Show("浮点 Tap／Hold 可与 Slide 混选横移；Arc、Trace、Slide、单 ArcTap 可整体移动"); return; }
            var cursor = AdeCursorManager.Instance;
            var camera = cursor.GameplayCamera;
            Vector2 startPointer = Mouse.current.position.ReadValue();
            if (!TryChooseGroupAnchor(targets, camera, startPointer, !time, out var anchor, out int timing, out var group)) return;
            float anchorDepthOffset = anchor.z + ArcTimingManager.Instance.CalculatePositionByTiming(timing, group) / 1000f;
            // Arc.Assign deliberately does not assign its child taps. Move each live child once with its own undo command.
            var edits = time ? targets.Concat(targets.OfType<ArcArc>().SelectMany(a => a.ArcTaps)).Distinct().ToArray() : targets;
            var originals = edits.Select(n => (ArcNote)n.Clone()).ToArray();
            var values = edits.Select(n => (ArcNote)n.Clone()).ToArray();
            for (int i = 0; i < edits.Length; i++)
                if (values[i] is ArcArcTap tap)
                { tap.Arc = ((ArcArcTap)edits[i]).Arc; ((ArcArcTap)originals[i]).Arc = tap.Arc; }
            var batch = new BatchCommand(edits.Select((n, i) => (ICommand)new EditArcEventCommand(n, values[i], true)).ToArray(),
                time ? "整体时间移动" : "整体位置移动");
            var sourceChart = ArcGameplayManager.Instance.Chart;
            var previous = AdeTimingEditor.Instance.currentTimingGroup;
            if (!cursor.BeginDragCursor(!time, true)) return;
            AdeTimingEditor.Instance.SetCurrentTimingGroup(group);
            var start = new Vector2(ArcAlgorithm.WorldXToArc(anchor.x), ArcAlgorithm.WorldYToArc(anchor.y));
            bool preparedBatch = false, changed = false, movedHorizontally = false;
            float previewX = anchor.x;
            IsDragging = true;
            finishGroup = commit =>
            {
                if (preparedBatch) { if (commit && changed) AdeCommandManager.Instance.Commit(); else AdeCommandManager.Instance.Cancel(); preparedBatch = false; }
                IsDragging = false;
            };
            try
            {
                if (horizontalGroup || applyOnPress) cursor.UpdateDragCursor(timing, anchor);
                while (IsDragging)
                {
                    if (!applyOnPress)
                    {
                        await UniTask.NextFrame(cancellationToken, cancelImmediately: true);
                        if (!IsDragging || !Application.isFocused || Mouse.current == null || ArcGameplayManager.Instance.Chart != sourceChart) return;
                    }
                    applyOnPress = false;
                    Vector2 pointer = Mouse.current.position.ReadValue();
                    var ray = camera.ScreenPointToRay(pointer);
                    float z = anchorDepthOffset - ArcTimingManager.Instance.CalculatePositionByTiming(timing, group) / 1000f;
                    var display = anchor; display.z = z;
                    int displayTiming = timing;
                    Vector2 positionOffset = default;
                    bool valid = false;
                    if (time)
                    {
                        if (TryGroundTiming(ray, timing, out int raw, out var ground))
                        {
                            long delta = (long)AdeGridManager.Instance.AttachDragTimingFromPos(ground.z, raw) - timing;
                            long min = int.MinValue, max = int.MaxValue;
                            foreach (var original in originals)
                            {
                                min = Math.Max(min, (long)int.MinValue - original.Timing);
                                max = Math.Min(max, (long)int.MaxValue - (original is ArcLongNote ln ? ln.EndTiming : original.Timing));
                            }
                            // Standalone taps on ordinary arcs remain within their unchanged host.
                            foreach (var tap in originals.OfType<ArcArcTap>())
                                if (!targets.Contains(tap.Arc)) { min = Math.Max(min, (long)tap.Arc.Timing - tap.Timing); max = Math.Min(max, (long)tap.Arc.EndTiming - tap.Timing); }
                            delta = Math.Max(min, Math.Min(max, delta));
                            if (delta >= int.MinValue && delta <= int.MaxValue)
                            {
                                for (int i = 0; i < values.Length; i++) OffsetTiming(values[i], originals[i], (int)delta);
                                displayTiming = checked(timing + (int)delta);
                                display.z = -ArcTimingManager.Instance.CalculatePositionByTiming(displayTiming, group) / 1000;
                                valid = true;
                            }
                        }
                    }
                    else if (horizontalGroup)
                    {
                        movedHorizontally |= (pointer - startPointer).sqrMagnitude >= 4;
                        if (movedHorizontally && TryGetHorizontalGroupPosition(ray, camera.ScreenPointToRay(startPointer),
                            display, hasSlide, out float x, out float offsetX))
                        {
                            display.x = previewX = x;
                            positionOffset.x = offsetX;
                            valid = true;
                        }
                        else
                        {
                            display.x = previewX;
                            cursor.UpdateDragCursor(timing, display);
                        }
                    }
                    else if (new Plane(Vector3.forward, new Vector3(0, 0, z)).Raycast(ray, out float distance))
                    {
                        var hit = ray.GetPoint(distance);
                        var point = AdeGridManager.Instance.AttachDragCoordinate(new Vector2(ArcAlgorithm.WorldXToArc(hit.x), ArcAlgorithm.WorldYToArc(hit.y)));
                        positionOffset = point - start;
                        display = new Vector3(ArcAlgorithm.ArcXToWorld(point.x), ArcAlgorithm.ArcYToWorld(point.y), z);
                        valid = true;
                    }
                    if (valid)
                    {
                        if (!time)
                            for (int i = 0; i < values.Length; i++) OffsetNote(values[i], originals[i], positionOffset);
                        changed = values.Where((value, i) => Changed(value, originals[i])).Any();
                        if (changed && !preparedBatch) { AdeCommandManager.Instance.Prepare(batch); preparedBatch = true; }
                        else if (preparedBatch) batch.Do();
                        cursor.UpdateDragCursor(displayTiming, display);
                        AdeValueEditor.Instance.UpdateFields();
                    }
                    if (!Mouse.current.middleButton.isPressed) { finishGroup(true); return; }
                }
            }
            finally
            {
                if (preparedBatch) AdeCommandManager.Instance.Cancel();
                IsDragging = false; finishGroup = null;
                cursor.EndDragCursor();
                AdeTimingEditor.Instance.SetCurrentTimingGroup(previous);
                AdeValueEditor.Instance.UpdateFields();
            }
        }

        internal static void OffsetNote(ArcNote value, ArcNote original, Vector2 delta)
        {
            if (value is ArcArc arc && original is ArcArc from)
            {
                arc.XStart = from.XStart + delta.x; arc.XEnd = from.XEnd + delta.x;
                arc.YStart = from.YStart + delta.y; arc.YEnd = from.YEnd + delta.y;
            }
            else if (value is ArcSlide slide && original is ArcSlide source)
            {
                slide.StartCenter = source.StartCenter + delta.x;
                slide.EndCenter = source.EndCenter + delta.x;
            }
            // An AFF float lane spans 17 world units; one Arc X unit spans 8.5.
            else if (value is ArcTap tap && original is ArcTap sourceTap)
                tap.FloatLane = sourceTap.FloatLane + delta.x * .5f;
            else if (value is ArcHold hold && original is ArcHold sourceHold)
                hold.FloatLane = sourceHold.FloatLane + delta.x * .5f;
        }

        internal bool BeginDrag(ArcNote target, DragMode mode, Vector2 pointer)
        {
            if (IsDragging || mode == DragMode.Off || !(target is ArcTap || target is ArcHold
                || target is ArcArc || target is ArcArcTap || target is ArcSlide)) return false;
            right = false;
            bool isEnd;
            if (mode == DragMode.Position && target is ArcSlide slide)
            {
                if (!TryChooseSlideCorner(slide, pointer, out isEnd, out right)) return false;
                slideRange = AdeSlideEditor.EditingRange(slide, isEnd);
            }
            else if (!TryChooseEndpoint(target, mode, pointer, out isEnd)) return false;
            if (!AdeCursorManager.Instance.BeginDragCursor(mode == DragMode.Position && UsesPositionGrid(target),
                target is ArcArc || target is ArcSlide)) return false;
            note = target; before = (ArcNote)target.Clone(); draft = (ArcNote)target.Clone();
            if (draft is ArcArcTap draftTap) draftTap.Arc = ((ArcArcTap)target).Arc;
            chart = ArcGameplayManager.Instance.Chart;
            activeMode = mode; end = isEnd;
            endpointTiming = end ? ((ArcLongNote)note).EndTiming : note.Timing;
            previewPoint = DragEndpointPosition();
            previousGroup = AdeTimingEditor.Instance.currentTimingGroup;
            var group = target is ArcArcTap tap ? tap.Arc.TimingGroup : ((IHasTimingGroup)target).TimingGroup;
            AdeTimingEditor.Instance.SetCurrentTimingGroup(group);
            if (note is ArcHold hold) { wasEditingHold = hold.IsEditing; hold.IsEditing = true; }
            prepared = false;
            command = new EditArcEventCommand(note, draft, true);
            IsDragging = true;
            // Activate the drag cursor before sampling so the first point uses the same snap as held frames.
            UpdateCursor();
            ApplyPointer(pointer);
            AdeToast.Instance.Show(mode == DragMode.Time || target is ArcArcTap
                ? (end ? "拖动结束时间" : "拖动开始时间") : (end ? "拖动终点位置" : "拖动起点位置"));
            return true;
        }

        private async UniTask RunDrag(CancellationTokenSource cancellation)
        {
            try
            {
                while (IsDragging)
                {
                    await UniTask.NextFrame(cancellation.Token, cancelImmediately: true);
                    if (!Application.isFocused || Mouse.current == null || ArcGameplayManager.Instance.Chart != chart) return;
                    bool constrainedPosition = activeMode == DragMode.Position && UsesPositionGrid(note)
                        && AdeGridManager.Instance.EnableVertical;
                    if (AdeGameplayContentInputHandler.InputActive || constrainedPosition) ApplyPointer(Mouse.current.position.ReadValue());
                    else UpdateCursor();
                    if (!Mouse.current.middleButton.isPressed) { Finish(true); return; }
                }
            }
            finally
            {
                Finish(false);
                cancellation.Dispose();
            }
        }

        internal void ApplyPointer(Vector2 pointer)
        {
            bool timing = activeMode == DragMode.Time || note is ArcArcTap;
            Ray ray = AdeCursorManager.Instance.GameplayCamera.ScreenPointToRay(pointer);
            if (timing)
            {
                if (!TryGroundTiming(ray, endpointTiming, out int raw, out var point)) return;
                int snapped = AdeGridManager.Instance.AttachDragTimingFromPos(point.z, raw);
                ApplyTiming(snapped);
            }
            else if (note is ArcTap || note is ArcHold)
            {
                var grid = AdeGridManager.Instance;
                bool useGrid = HasFloatLane(draft) && grid.EnableVertical;
                var plane = useGrid ? PositionPlane() : Ground;
                if (!plane.Raycast(ray, out float distance)) return;
                float x = ray.GetPoint(distance).x;
                if (useGrid) x = grid.AttachDragWorldX(x);
                int track = Mathf.Clamp((int)(x / -4.25f + 3), 0, 5);
                if (draft is ArcTap tap)
                {
                    if (tap.FloatLane.HasValue) tap.FloatLane = LanePosition.FloatLaneFromWorldX(x);
                    else tap.Track = track;
                }
                else
                {
                    var hold = (ArcHold)draft;
                    if (hold.FloatLane.HasValue) hold.FloatLane = LanePosition.FloatLaneFromWorldX(x);
                    else hold.Track = track;
                }
            }
            else
            {
                if (!PositionPlane().Raycast(ray, out float distance)) return;
                Vector3 point = ray.GetPoint(distance);
                var grid = AdeGridManager.Instance;
                Vector2 coordinate = grid.AttachDragCoordinate(new Vector2(ArcAlgorithm.WorldXToArc(point.x),
                    ArcAlgorithm.WorldYToArc(point.y)));
                ApplyCoordinate(coordinate);
            }
            ApplyDraft();
            UpdateCursor();
        }

        internal void ApplyTiming(int timing)
        {
            if (draft is ArcArc arc)
            {
                int lower = before.Timing, upper = ((ArcLongNote)before).EndTiming;
                foreach (var tap in arc.ArcTaps) { lower = Math.Max(lower, tap.Timing); upper = Math.Min(upper, tap.Timing); }
                if (end) arc.EndTiming = Math.Max(lower, timing);
                else arc.Timing = Math.Min(upper, timing);
            }
            else if (draft is ArcLongNote longNote)
            {
                int gap = draft is ArcSlide ? 2 : 1;
                if (end) longNote.EndTiming = (int)Math.Min(int.MaxValue, Math.Max((long)before.Timing + gap, timing));
                else longNote.Timing = (int)Math.Max(int.MinValue, Math.Min((long)((ArcLongNote)before).EndTiming - gap, timing));
            }
            else if (draft is ArcArcTap tap)
                tap.Timing = Mathf.Clamp(timing, tap.Arc.Timing, tap.Arc.EndTiming);
            else draft.Timing = timing;
            endpointTiming = end ? ((ArcLongNote)draft).EndTiming : draft.Timing;
        }

        internal void ApplyCoordinate(Vector2 coordinate)
        {
            if (draft is ArcArc arc)
            {
                if (end) { arc.XEnd = coordinate.x; arc.YEnd = coordinate.y; }
                else { arc.XStart = coordinate.x; arc.YStart = coordinate.y; }
            }
            else if (draft is ArcSlide slide)
            {
                float x = .5f - (ArcAlgorithm.ArcXToWorld(coordinate.x) / slide.WorldWidth);
                if (slideRange.x == slideRange.y) right = x > slideRange.x;
                var candidate = (ArcSlide)slide.Clone();
                AdeSlideEditor.SetRangeEndpoints(candidate, end,
                    right ? slideRange.x : Mathf.Min(x, slideRange.y),
                    right ? Mathf.Max(x, slideRange.x) : slideRange.y);
                if (!candidate.IsValid) return;
                slide.StartCenter = candidate.StartCenter; slide.StartWidth = candidate.StartWidth;
                slide.EndCenter = candidate.EndCenter; slide.EndWidth = candidate.EndWidth;
            }
        }

        internal void ApplyDraft()
        {
            if (!Changed(note, draft)) return;
            if (!prepared) { AdeCommandManager.Instance.Prepare(command); prepared = true; }
            else command.Do();
            previewPoint = DragEndpointPosition();
            AdeValueEditor.Instance.UpdateFields();
        }

        private void UpdateCursor()
        {
            previewPoint = DragEndpointPosition();
            AdeCursorManager.Instance.UpdateDragCursor(endpointTiming, previewPoint);
        }

        internal void Finish(bool commit)
        {
            if (finishGroup != null) { finishGroup(commit); return; }
            if (!IsDragging) return;
            IsDragging = false;
            try
            {
                if (prepared)
                {
                    if (commit && Changed(note, before)) AdeCommandManager.Instance.Commit();
                    else AdeCommandManager.Instance.Cancel();
                }
            }
            finally
            {
                if (note is ArcHold hold) hold.IsEditing = wasEditingHold;
                AdeCursorManager.Instance.EndDragCursor();
                AdeTimingEditor.Instance.SetCurrentTimingGroup(previousGroup);
                note = before = draft = null; chart = null; command = null; previousGroup = null;
                prepared = false;
                AdeValueEditor.Instance.UpdateFields();
            }
        }

        private void OnApplicationFocus(bool focused) { if (!focused && IsDragging) AdeOperationManager.Instance.CancelOngoingOperation(); }
        private void OnDisable() { if (IsDragging) AdeOperationManager.Instance.CancelOngoingOperation(); }
        private void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
