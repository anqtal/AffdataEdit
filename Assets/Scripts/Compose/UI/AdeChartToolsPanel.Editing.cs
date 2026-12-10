using TMPro;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Arcade.Aff;
using Arcade.Compose.Command;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcade.Compose
{
    public sealed partial class AdeChartToolsPanel
    {
        private sealed class TimingRow
        {
            public RectTransform Root;
            public ArcTiming Timing;
            public int Index = -1;
            public TMP_InputField Time, Bpm, Beats;
            public Button Remove;
        }

        private bool Loaded()
        {
            if (ArcGameplayManager.Instance.Chart != null) return true;
            Message("请先打开谱面。", true);
            return false;
        }

        private void AddGroup()
        {
            if (!Loaded()) return;
            AdeTimingEditor.Instance.AddTimingGroup();
            dirty = true;
            Message("已添加时间组，使用 base BPM 初始化一条 Timing。可撤销。");
        }

        private int GroupEventCount(ArcTimingGroup group)
        {
            if (group == null) return defaultGroupEvents;
            return groupEventCounts.TryGetValue(group, out int count) ? count : 0;
        }
        private readonly Dictionary<ArcTimingGroup, int> groupEventCounts = new Dictionary<ArcTimingGroup, int>();
        private int defaultGroupEvents;
        private void RefreshGroupEventCounts()
        {
            groupEventCounts.Clear(); defaultGroupEvents = 0;
            if (lastChart == null) return;
            void Count(IHasTimingGroup note)
            {
                var group = note.TimingGroup;
                if (group == null) defaultGroupEvents++;
                else { groupEventCounts.TryGetValue(group, out int value); groupEventCounts[group] = value + 1; }
            }
            foreach (var note in lastChart.Taps) Count(note);
            foreach (var note in lastChart.Holds) Count(note);
            foreach (var note in lastChart.Arcs) Count(note);
            foreach (var note in lastChart.Slides) Count(note);
            foreach (var note in lastChart.Cameras) Count(note);
            foreach (var note in lastChart.SceneControl) Count(note);
        }

        private void DuplicateGroup(int index)
        {
            if (!Loaded() || index < 0 || index >= groups.Count) return;
            var source = groups[index];
            var copy = new ArcTimingGroup
            {
                Id = ArcTimingManager.Instance.timingGroups.Count + 1,
                Timings = ArcTimingManager.Instance.GetTiming(source).Select(t => (ArcTiming)t.Clone()).ToList()
            };
            copy.ApplyAttributes(source?.Attributes ?? "");
            AdeCommandManager.Instance.Add(new AddTimingGroup(copy));
            AdeTimingEditor.Instance.SetCurrentTimingGroup(copy);
            dirty = true;
            Message("已复制时间组的 Timing，未复制组内音符及其他事件。可撤销。");
        }

        private void DeleteGroup(int index)
        {
            if (!Loaded() || index <= 0 || index >= groups.Count) return;
            SelectGroup(index);
            Refresh();
            pendingDelete = lastGroup;
            deletePrompt.text = $"删除 {GroupName(pendingDelete)} 及组内 {GroupEventCount(pendingDelete)} 个音符 / 事件？\nTiming 也会删除，操作可撤销。";
            deleteConfirmation.gameObject.SetActive(true);
        }

        private void ConfirmDeleteGroup()
        {
            if (pendingDelete == null || !groups.Contains(pendingDelete)) return;
            AdeCommandManager.Instance.Add(new RemoveTimingGroup(pendingDelete));
            deleteConfirmation.gameObject.SetActive(false);
            pendingDelete = null;
            Message("时间组及组内内容已删除。可撤销。");
        }

        private void EnsureGroupRows()
        {
            if (!groupTopSpacer)
            {
                groupTopSpacer = Rect("Top spacer", groupList);
                groupTopSpacer.SetAsFirstSibling();
                groupBottomSpacer = Rect("Bottom spacer", groupList);
                groupTopSpacer.gameObject.SetActive(false); groupBottomSpacer.gameObject.SetActive(false);
            }
            while (groupRows.Count < Mathf.Min(groups.Count, GroupRowCount))
            {
                int slot = groupRows.Count;
                var button = Quiet(Button(groupList, "", () => SelectGroup(groupFirst + slot)));
                button.GetComponentInChildren<TMP_Text>(true).alignment = TextAlignmentOptions.Left;
                button.GetComponentInChildren<TMP_Text>(true).fontSize = 24;
                var layout = button.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.padding = new RectOffset(12, 12, 0, 0); layout.spacing = 8;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;
                layout.childAlignment = TextAnchor.MiddleLeft;
                Size(button.GetComponentInChildren<TMP_Text>(true).transform, -1, ControlHeight);
                var detail = MutedLabel(button.transform, "", ControlHeight, 18);
                detail.alignment = TextAlignmentOptions.Right;
                detail.textWrappingMode = TextWrappingModes.NoWrap;
                Size(detail.transform, 104, ControlHeight);
                groupCopies.Add(IconButton(button.transform, "复制时间组", "Copy", () => DuplicateGroup(groupFirst + slot)));
                groupDeletes.Add(IconButton(button.transform, "删除时间组", "Trash", () => DeleteGroup(groupFirst + slot)));
                groupDetails.Add(detail);
                groupRows.Add(button);
                groupBottomSpacer.SetAsLastSibling();
            }
        }
        private void RefreshGroups()
        {
            RefreshGroupEventCounts();
            EnsureGroupRows();
            groupFirst = -1;
            ScrollGroups();
            bool loaded = lastChart != null;
            bool editable = loaded && lastGroup != null;
            groupCount.text = "Timing  ·  " + groups.Count;
            Size(groupScroll.transform, -1, editCollapsed ? groupListHeight : Mathf.Min(groups.Count, 4) * (ControlHeight + 4) - 4);
            groupLayoutDirty = true;
            groupProperties.gameObject.SetActive(editable);
            defaultGroupHint.gameObject.SetActive(!editable);
            noInput.SetIsOnWithoutNotify(lastGroup?.NoInput ?? false);
            fadingHolds.SetIsOnWithoutNotify(lastGroup?.FadingHolds ?? false);
            noClip.SetIsOnWithoutNotify(lastGroup?.NoClip ?? false);
            angleX.SetTextWithoutNotify(((lastGroup?.AngleX ?? 0) / 10f).ToString("0.#", CultureInfo.InvariantCulture));
            angleY.SetTextWithoutNotify(((lastGroup?.AngleY ?? 0) / 10f).ToString("0.#", CultureInfo.InvariantCulture));
            attributes.SetTextWithoutNotify(lastGroup?.Attributes ?? "");
            if (pendingDelete != lastGroup) { pendingDelete = null; deleteConfirmation.gameObject.SetActive(false); }
            timingFirst = -1;
            timingLayoutDirty = true;
            VirtualContent(timingList, loaded ? ArcTimingManager.Instance.GetTiming(lastGroup).Count : 0, TimingPitch);
        }

        // Binds only the viewport and overscan rows; event counts were cached on data refresh.
        private void ScrollGroups()
        {
            if (!groupList || !groupScroll) return;
            const float pitch = ControlHeight + 4;
            EnsureGroupRows();
            VirtualContent(groupList, groups.Count, pitch);
            int slots = Mathf.Min(groups.Count, GroupRowCount);
            int first = VirtualFirst(groupList.anchoredPosition.y, pitch, groups.Count, slots);
            if (first == groupFirst && slots == groupSlots) return;
            groupFirst = first;
            groupSlots = slots;
            bool loaded = lastChart != null;
            for (int i = 0; i < groupRows.Count; i++)
            {
                int index = first + i;
                groupRows[i].gameObject.SetActive(i < slots && index < groups.Count);
                if (i >= slots || index >= groups.Count) continue;
                VirtualRow((RectTransform)groupRows[i].transform, index, pitch);
                var group = groups[index];
                groupRows[i].GetComponentInChildren<TMP_Text>(true).text = GroupName(group);
                groupDetails[i].text = group == null ? "基础" : GroupEventCount(group) + " 个事件";
                groupRows[i].interactable = loaded;
                groupCopies[i].interactable = loaded;
                groupDeletes[i].interactable = loaded && group != null;
                Style(groupCopies[i]); Style(groupDeletes[i]);
                Highlight(groupRows[i], group == lastGroup);
            }
        }

        private void ApplyGroup()
        {
            if (!Loaded() || lastGroup == null) return;
            if (!ChartControlText.Float(angleX.text, out float x) || !ChartControlText.Float(angleY.text, out float y))
            {
                angleX.SetTextWithoutNotify((lastGroup.AngleX / 10f).ToString("0.#", CultureInfo.InvariantCulture));
                angleY.SetTextWithoutNotify((lastGroup.AngleY / 10f).ToString("0.#", CultureInfo.InvariantCulture));
                return;
            }
            int ax = Mathf.RoundToInt((x % 360 + 360) % 360 * 10) % 3600;
            int ay = Mathf.RoundToInt((y % 360 + 360) % 360 * 10) % 3600;
            var tokens = lastGroup.Attributes.Split('_').Where(t => t.Length > 0 && t != "noinput" && t != "fadingholds"
                && t != "noclip" && !t.StartsWith("anglex", StringComparison.Ordinal) && !t.StartsWith("angley", StringComparison.Ordinal)).ToList();
            if (noInput.isOn) tokens.Add("noinput");
            if (fadingHolds.isOn) tokens.Add("fadingholds");
            if (noClip.isOn) tokens.Add("noclip");
            if (ax != 0) tokens.Add("anglex" + ax);
            if (ay != 0) tokens.Add("angley" + ay);
            SetAttributes(string.Join("_", tokens));
        }

        private void ApplyAttributes()
        {
            if (!Loaded() || lastGroup == null) return;
            SetAttributes(attributes.text.Trim());
        }

        private void SetAttributes(string text)
        {
            if (!ChartControlText.ValidateAttributes(text, out string error))
            { attributes.SetTextWithoutNotify(lastGroup.Attributes); Message(error, true); return; }
            if (text == lastGroup.Attributes) return;
            AdeCommandManager.Instance.Add(new EditTimingGroupAttributes(lastGroup, text));
            dirty = true;
            ClearMessage();
        }

        private void AddTiming()
        {
            if (!Loaded()) return;
            var timing = new ArcTiming { Timing = ArcGameplayManager.Instance.ChartTiming,
                Bpm = ArcTimingManager.Instance.CalculateBpmByTiming(ArcGameplayManager.Instance.ChartTiming, lastGroup), BeatsPerLine = 4 };
            AdeCommandManager.Instance.Add(new AddTimingEvent(lastGroup, timing));
            Message("Timing 已添加。可撤销。");
        }

        private const float TimingPitch = ControlHeight + 8;
        private int timingFirst = -1, timingSlots;
        private readonly Dictionary<ArcTiming, int> pendingTimingRows = new Dictionary<ArcTiming, int>();
        private readonly Stack<TimingRow> spareTimingRows = new Stack<TimingRow>();

        private TimingRow CreateTimingRow()
        {
            var row = new TimingRow { Root = Instantiate(timingRowTemplate, timingList, false) };
            row.Root.name = "Timing";
            row.Time = row.Root.Find("Time").GetComponent<TMP_InputField>();
            row.Bpm = row.Root.Find("BPM").GetComponent<TMP_InputField>();
            row.Beats = row.Root.Find("Beats").GetComponent<TMP_InputField>();
            foreach (var field in new[] { row.Time, row.Bpm, row.Beats })
            { field.characterLimit = 0; controls.Add(field); labels.Add(field.textComponent); }
            row.Time.onEndEdit.AddListener(_ => ApplyTiming(row, row.Time));
            row.Bpm.onEndEdit.AddListener(_ => ApplyTiming(row, row.Bpm));
            row.Beats.onEndEdit.AddListener(_ => ApplyTiming(row, row.Beats));
            row.Remove = Quiet(row.Root.Find("Remove").GetComponent<Button>());
            controls.Add(row.Remove);
            row.Remove.onClick.AddListener(() =>
            {
                if (ArcTimingManager.Instance.GetTiming(lastGroup).Count > 1)
                    AdeCommandManager.Instance.Add(new RemoveTimingEvent(lastGroup, row.Timing));
            });
            timingRows.Add(row);
            AdeUiTheme.Refresh();
            return row;
        }

        private void ScrollTimings()
        {
            var timings = ArcTimingManager.Instance.GetTiming(lastGroup);
            int slots = VirtualRowCount(timingScroll.viewport.rect.height, TimingPitch, timings.Count);
            int first = VirtualFirst(timingList.anchoredPosition.y, TimingPitch, timings.Count, slots);
            if (first == timingFirst && slots == timingSlots) return;
            bool refresh = timingFirst < 0;
            timingFirst = first;
            timingSlots = slots;

            pendingTimingRows.Clear();
            for (int i = first; i < first + slots; i++) pendingTimingRows.Add(timings[i], i);
            var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            foreach (var row in timingRows)
            {
                if (row.Timing != null && pendingTimingRows.TryGetValue(row.Timing, out int index))
                {
                    pendingTimingRows.Remove(row.Timing);
                    BindTimingRow(row, row.Timing, index, timings.Count, refresh);
                    continue;
                }
                // Keep the selected field bound even when a wheel scroll takes it off screen.
                if (selected && selected.transform.IsChildOf(row.Root))
                {
                    int original = refresh ? timings.IndexOf(row.Timing) : row.Index;
                    if (original >= 0)
                    {
                        BindTimingRow(row, row.Timing, original, timings.Count, refresh);
                        continue;
                    }
                    EventSystem.current.SetSelectedGameObject(null);
                }
                spareTimingRows.Push(row);
            }
            foreach (var entry in pendingTimingRows)
            {
                var row = spareTimingRows.Count > 0 ? spareTimingRows.Pop() : CreateTimingRow();
                BindTimingRow(row, entry.Key, entry.Value, timings.Count, true);
            }
            while (spareTimingRows.Count > 0)
            {
                var row = spareTimingRows.Pop();
                row.Root.gameObject.SetActive(false);
                row.Timing = null;
                row.Index = -1;
            }
        }

        private void BindTimingRow(TimingRow row, ArcTiming timing, int index, int count, bool refresh)
        {
            if (row.Index != index) VirtualRow(row.Root, index, TimingPitch);
            row.Index = index;
            if (!refresh) return;
            bool sameTiming = row.Timing == timing;
            row.Timing = timing;
            row.Root.gameObject.SetActive(true);
            SetTimingFields(row, sameTiming);
            row.Remove.interactable = count > 1;
            Style(row.Remove);
        }

        private void ResizeTimingList()
        {
            if (!expanded || activePage != Page.Groups || activeGroupTab != 0 || lastChart == null || editCollapsed) return;
            float height = ((RectTransform)pages[0].parent).rect.height;
            if (!timingLayoutDirty && Mathf.Approximately(height, timingViewportHeight)) return;
            timingLayoutDirty = false;
            timingViewportHeight = height;
            LayoutRebuilder.ForceRebuildLayoutImmediate(pages[0]);
            float otherHeight = LayoutUtility.GetPreferredHeight(pages[0])
                - LayoutUtility.GetPreferredHeight((RectTransform)timingScroll.transform);
            int count = ArcTimingManager.Instance.GetTiming(lastGroup).Count;
            float contentHeight = Mathf.Max(1, count) * TimingPitch - 8;
            Size(timingScroll.transform, -1, Mathf.Min(contentHeight, Mathf.Max(ControlHeight, height - otherHeight)));
            LayoutRebuilder.ForceRebuildLayoutImmediate(pages[0]);
        }

        private static void SetTimingFields(TimingRow row, bool preserveInput = true)
        {
            if (!preserveInput || !row.Time.isFocused) row.Time.SetTextWithoutNotify(row.Timing.Timing.ToString(CultureInfo.InvariantCulture));
            if (!preserveInput || !row.Bpm.isFocused) row.Bpm.SetTextWithoutNotify(row.Timing.Bpm.ToString("0.###", CultureInfo.InvariantCulture));
            if (!preserveInput || !row.Beats.isFocused) row.Beats.SetTextWithoutNotify(ChartControlText.Number(row.Timing.BeatsPerLine));
        }

        private void ApplyTiming(TimingRow row, TMP_InputField field)
        {
            if (lastChart == null || lastChart != ArcGameplayManager.Instance.Chart || row.Timing == null
                || !ArcTimingManager.Instance.GetTiming(lastGroup).Contains(row.Timing)) return;
            var next = (ArcTiming)row.Timing.Clone();
            if (field == row.Time && ChartControlText.Integer(field.text, out int time)) next.Timing = time;
            else if (field == row.Bpm && ChartControlText.Float(field.text, out float bpm))
                next.Bpm = (float)Math.Round(bpm, 3, MidpointRounding.AwayFromZero);
            else if (field == row.Beats && ChartControlText.Float(field.text, out float beats) && beats >= 0)
                next.BeatsPerLine = beats;
            else { SetTimingFields(row, false); return; }
            if (next.Timing == row.Timing.Timing && next.Bpm == row.Timing.Bpm && next.BeatsPerLine == row.Timing.BeatsPerLine)
            { SetTimingFields(row, false); return; }
            AdeCommandManager.Instance.Add(new EditTimingEvent(lastGroup, row.Timing, next));
            SetTimingFields(row, false);
            ClearMessage();
        }

        private void RefreshControls(ControlPage page)
        {
            int revision = page.Camera ? ArcCameraManager.Instance.Revision : ArcSceneControlManager.Instance.Revision;
            if (page.EventsRevision != revision || page.EventsChart != lastChart
                || page.EventsGroup != lastGroup || page.EventsScope != page.Scope.value)
            {
                page.Events.Clear();
                if (lastChart != null)
                {
                    IEnumerable<ArcEvent> events = page.Camera ? ArcCameraManager.Instance.Cameras.Cast<ArcEvent>()
                        : ArcSceneControlManager.Instance.OrderedSceneControls;
                    foreach (var e in events)
                        if (page.Camera || page.Scope.value == 1 || ((IHasTimingGroup)e).TimingGroup == lastGroup) page.Events.Add(e);
                }
                page.EventsRevision = revision;
                page.EventsChart = lastChart;
                page.EventsGroup = lastGroup;
                page.EventsScope = page.Scope.value;
                if (!page.Events.Contains(page.Selected)) page.Selected = page.Events.FirstOrDefault();
            }
            if (!page.TopSpacer)
            {
                page.TopSpacer = Rect("Top spacer", page.List);
                page.TopSpacer.SetAsFirstSibling();
                page.BottomSpacer = Rect("Bottom spacer", page.List);
                page.TopSpacer.gameObject.SetActive(false); page.BottomSpacer.gameObject.SetActive(false);
            }
            while (page.Rows.Count < VirtualRowCount(4 * (ControlHeight + 4), ControlHeight + 4, page.Events.Count))
            {
                int index = page.Rows.Count;
                var button = Quiet(Button(page.List, "", () =>
                {
                    page.Selected = page.Events[page.First + index];
                    var selectedGroup = ((IHasTimingGroup)page.Selected).TimingGroup;
                    AdeTimingEditor.Instance.SetCurrentTimingGroup(selectedGroup);
                    RevealCurrentGroup();
                    FillControl(page); HighlightControlRows(page); ClearMessage();
                }));
                button.GetComponentInChildren<TMP_Text>(true).alignment = TextAlignmentOptions.Left;
                button.GetComponentInChildren<TMP_Text>(true).fontSize = 20;
                Size(button.GetComponentInChildren<TMP_Text>(true).transform, 100, ControlHeight);
                var layout = button.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.padding = new RectOffset(8, 8, 0, 0); layout.spacing = 8;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;
                layout.childAlignment = TextAnchor.MiddleLeft;
                var description = Label(button.transform, "", ControlHeight, 20);
                description.textWrappingMode = TextWrappingModes.NoWrap;
                description.overflowMode = TextOverflowModes.Ellipsis;
                page.Descriptions.Add(description);
                var group = MutedLabel(button.transform, "", ControlHeight, 18);
                group.alignment = TextAlignmentOptions.Right;
                group.textWrappingMode = TextWrappingModes.NoWrap;
                Size(group.transform, 72, ControlHeight);
                page.Groups.Add(group);
                page.Rows.Add(button);
                page.BottomSpacer.SetAsLastSibling();
            }
            page.Scroll.gameObject.SetActive(page.Events.Count > 0);
            Size(page.Scroll.transform, -1, Mathf.Clamp(page.Events.Count, 1, 4) * (ControlHeight + 4) - 4);
            page.Summary.text = page.Events.Count == 0
                ? (page.Camera ? "暂无事件" : "当前范围暂无事件") + "，点击「+ 当前时间」添加。" : $"{page.Events.Count} 个事件";
            page.First = -1;
            ScrollControls(page);
            FillControl(page);
        }

        private void ScrollControls(ControlPage page)
        {
            if (!page.TopSpacer) return;
            const float pitch = ControlHeight + 4;
            VirtualContent(page.List, page.Events.Count, pitch);
            int first = VirtualFirst(page.List.anchoredPosition.y, pitch, page.Events.Count, page.Rows.Count);
            if (first == page.First) return;
            page.First = first;
            for (int i = 0; i < page.Rows.Count; i++)
            {
                int index = first + i;
                page.Rows[i].gameObject.SetActive(index < page.Events.Count);
                if (index >= page.Events.Count) continue;
                VirtualRow((RectTransform)page.Rows[i].transform, index, pitch);
                var e = page.Events[index];
                string name = e is ArcCamera c ? $"{c.CameraType.ToString().ToLowerInvariant()} · {c.Duration} ms" : ((RawAffSceneControl)((ArcSceneControl)e).IntoRawItem()).Type;
                page.Rows[i].GetComponentInChildren<TMP_Text>(true).text = $"{e.Timing} ms";
                page.Descriptions[i].text = name;
                page.Groups[i].text = GroupName(((IHasTimingGroup)e).TimingGroup);
            }
            HighlightControlRows(page);
        }

        private void HighlightControlRows(ControlPage page)
        {
            for (int i = 0; i < page.Rows.Count; i++)
                if (page.Rows[i].gameObject.activeSelf)
                    Highlight(page.Rows[i], page.Selected == page.Events[page.First + i]);
        }

        private void FillControl(ControlPage page, bool preserveInput = true)
        {
            bool selected = page.Selected != null;
            page.Form.gameObject.SetActive(selected);
            page.Delete.interactable = page.Duplicate.interactable = selected;
            if (!selected) { page.Statement.SetTextWithoutNotify(""); return; }
            if (!preserveInput || !page.Time.isFocused) page.Time.SetTextWithoutNotify(page.Selected.Timing.ToString());
            page.Group.SetValueWithoutNotify(Mathf.Max(0, groups.IndexOf(((IHasTimingGroup)page.Selected).TimingGroup)));
            page.Group.RefreshShownValue();
            if (!preserveInput || !page.GroupInput.isFocused)
                page.GroupInput.SetTextWithoutNotify((((IHasTimingGroup)page.Selected).TimingGroup?.Id ?? 0).ToString());
            if (page.Selected is ArcCamera camera)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (!preserveInput || !page.Vectors[i].isFocused) page.Vectors[i].SetTextWithoutNotify(ChartControlText.Number(camera.Move[i]));
                    if (!preserveInput || !page.Vectors[3 + i].isFocused) page.Vectors[3 + i].SetTextWithoutNotify(ChartControlText.Number(camera.Rotate[i]));
                }
                page.Type.SetValueWithoutNotify((int)camera.CameraType); page.Type.RefreshShownValue();
                if (!preserveInput || !page.Duration.isFocused) page.Duration.SetTextWithoutNotify(camera.Duration.ToString());
            }
            else
            {
                var raw = (RawAffSceneControl)((ArcSceneControl)page.Selected).IntoRawItem();
                int index = Array.IndexOf(ChartControlText.SceneTypes, raw.Type);
                page.Type.SetValueWithoutNotify(index < 0 ? ChartControlText.SceneTypes.Length : index); page.Type.RefreshShownValue();
                page.CustomType.SetTextWithoutNotify(raw.Type);
                page.Parameters.SetTextWithoutNotify(string.Join(",", raw.Params.Select(x => x is RawAffInt i ? i.data.ToString()
                    : x is RawAffFloat f ? ChartControlText.Number(f.data) : ((RawAffWord)x).data)));
                UpdateSceneType(page, false);
            }
            page.Statement.SetTextWithoutNotify(ChartControlText.Format(page.Selected));
        }

        private void UpdateSceneType(ControlPage page, bool resetParameters)
        {
            bool custom = page.Type.value == ChartControlText.SceneTypes.Length;
            page.CustomType.transform.parent.gameObject.SetActive(custom);
            string type = custom ? page.CustomType.text : ChartControlText.SceneTypes[page.Type.value];
            bool noArgs = type == "trackhide" || type == "trackshow";
            page.Parameters.interactable = !noArgs;
            page.Parameters.transform.parent.gameObject.SetActive(!noArgs);
            page.Hint.text = custom ? "扩展 SC 按原文保存；预览效果取决于当前支持。"
                : type == "huddissolve" ? "参数：溶解时长（ms）,目标（0 消失 / 1 出现）"
                : noArgs ? "此类型不需要参数。" : type == "hidegroup" ? "参数：0.00,开关（0 显示 / 1 隐藏）"
                : type == "enwidencamera" || type == "enwidenlanes" ? "参数：时长（ms）,开关（0 / 1）"
                : "参数：时长（秒）,整数值";
            if (resetParameters && !custom) page.Parameters.text = noArgs ? "" : type == "hidegroup" ? "0.00,1"
                : type == "enwidencamera" || type == "enwidenlanes" ? "1000.00,1" : type == "redline" ? "1.00,0"
                : type == "huddissolve" ? "1000,0"
                : type == "trackdisplay" ? "0.50,128" : "0.50,255";
        }

        private void AddControl(ControlPage page)
        {
            if (!Loaded()) return;
            int time = ArcGameplayManager.Instance.ChartTiming;
            ArcEvent value = page.Camera ? (ArcEvent)new ArcCamera { Timing = time, TimingGroup = lastGroup, Duration = 1000 }
                : new ArcSceneControl(new RawAffSceneControl { Timing = time, Type = "trackhide", Params = new List<IRawAffValue>() }, lastGroup);
            AdeCommandManager.Instance.Add(new ChartControlCommand(value, null, value));
            page.Selected = value; dirty = true;
            Message(page.Camera ? "事件已添加。参数修改会自动应用。" : "事件已添加。修改参数后点击应用。");
        }

        private void DuplicateControl(ControlPage page)
        {
            if (!Loaded() || page.Selected == null) return;
            var value = page.Selected.Clone(); value.Timing = ArcGameplayManager.Instance.ChartTiming;
            AdeCommandManager.Instance.Add(new ChartControlCommand(value, null, value));
            page.Selected = value; dirty = true;
            Message("已复制到当前时间。可撤销。");
        }

        private void DeleteControl(ControlPage page)
        {
            if (!Loaded() || page.Selected == null) return;
            AdeCommandManager.Instance.Add(new ChartControlCommand(page.Selected, page.Selected, null));
            Message("事件已删除。可撤销。");
        }

        private void ApplyControl(ControlPage page, bool statement)
        {
            if (!Loaded() || page.Selected == null) return;
            string text = page.Statement.text;
            if (!statement)
            {
                if (page.Camera)
                    text = $"camera({page.Time.text},{string.Join(",", page.Vectors.Select(x => x.text))},{ChartControlText.CameraTypes[page.Type.value]},{page.Duration.text});";
                else
                {
                    string type = page.Type.value < ChartControlText.SceneTypes.Length ? ChartControlText.SceneTypes[page.Type.value] : page.CustomType.text.Trim();
                    string args = page.Parameters.interactable ? page.Parameters.text.Trim() : "";
                    text = $"scenecontrol({page.Time.text},{type}{(args.Length == 0 ? "" : "," + args)});";
                }
            }
            if (!TryReadGroupInput(page, out var timingGroup)) return;
            if (!ChartControlText.TryParse(text, page.Camera, timingGroup, out var next, out string error))
            { Message(error, true); return; }
            AdeCommandManager.Instance.Add(new ChartControlCommand(page.Selected, page.Selected, next));
            Message("修改已应用。可撤销。");
        }
    }
}
