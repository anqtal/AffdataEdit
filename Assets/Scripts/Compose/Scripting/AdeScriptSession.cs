using System;
using System.Collections.Generic;
using System.Linq;
using Arcade.Compose.Command;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using MoonSharp.Interpreter;

namespace Arcade.Compose.Scripting
{
    // One tool run. Like Arcade Alpha, edits are recorded and applied together when the tool
    // returns, as a single undo step. Unlike Alpha, the script reads its own pending values, and
    // a run that fails or is cancelled commits nothing.
    internal sealed class AdeScriptSession
    {
        public static AdeScriptSession Current { get; private set; }

        internal static ulong ChartEpoch { get; private set; }
        internal static void EndChart()
        {
            ++ChartEpoch;
            Current?.Discard();
        }

        public static AdeScriptSession Require()
        {
            var session = Current ?? throw new ScriptRuntimeException("只能在工具执行时读取或修改谱面。");
            session.EnsureActive();
            return session;
        }

        // Lua files stay loaded between charts, and may keep userdata in globals.
        // Never allow a handle from a previous difficulty to seed a new transaction.
        internal static void CheckHandle(ulong objectEpoch)
        {
            if (objectEpoch != ChartEpoch) throw new ScriptRuntimeException("对象属于之前的谱面。");
        }

        internal static AdeScriptSession Require(ulong objectEpoch)
        {
            CheckHandle(objectEpoch);
            return Require();
        }

        private readonly ulong epoch;
        private readonly ArcChart chart;
        private readonly AdeCommandManager history;
        private bool invalidated;

        private void OnExternalCommand(ICommand command, bool undo) => invalidated = true;

        private void EnsureActive()
        {
            if (Current != this || epoch != ChartEpoch || chart != ArcGameplayManager.Instance.Chart)
                throw new OperationCanceledException("谱面已切换，未应用脚本修改。");
            if (invalidated) throw new ScriptRuntimeException("脚本等待期间谱面已修改，未应用脚本修改。");
        }

        private readonly string name;
        private readonly ArcTimingGroup initialGroup;
        // Commands are built at commit, before any of them runs, so each sees the original chart.
        private readonly List<Func<ICommand>> steps = new List<Func<ICommand>>();
        private readonly Dictionary<ArcEvent, ArcEvent> pending = new Dictionary<ArcEvent, ArcEvent>();
        private readonly HashSet<ArcEvent> created = new HashSet<ArcEvent>();
        private readonly List<ArcArcTap> addedArcTaps = new List<ArcArcTap>();
        private readonly HashSet<ArcEvent> removed = new HashSet<ArcEvent>();
        private readonly Dictionary<ArcTiming, ArcTimingGroup> timingGroups = new Dictionary<ArcTiming, ArcTimingGroup>();
        private readonly List<ArcTimingGroup> newGroups = new List<ArcTimingGroup>();
        private readonly Dictionary<ArcTimingGroup, string> attributes = new Dictionary<ArcTimingGroup, string>();

        public ArcTimingGroup CurrentGroup { get; set; }

        private AdeScriptSession(string name)
        {
            this.name = name;
            epoch = ChartEpoch;
            chart = ArcGameplayManager.Instance.Chart ?? throw new InvalidOperationException("请先打开谱面。");
            history = AdeCommandManager.Instance;
            initialGroup = AdeTimingEditor.Instance.currentTimingGroup;
            CurrentGroup = initialGroup;
            history.onCommandExecuted += OnExternalCommand;
        }

        public static AdeScriptSession Begin(string name)
        {
            if (Current != null) throw new InvalidOperationException("Another script session is running.");
            Current = new AdeScriptSession(name);
            return Current;
        }

        public bool HasChanges => steps.Count > 0;

        public void Commit()
        {
            ICommand[] commands;
            try
            {
                EnsureActive();
                ValidateTargets();
                commands = steps.Select(step => step()).ToArray();
            }
            finally
            {
                // Detach before submitting our own batch; never clear a newer session.
                Discard();
            }
            if (commands.Length > 0)
                history.Add(new BatchCommand(commands, "外置脚本：" + name));
            if (CurrentGroup != initialGroup
                && (CurrentGroup == null || ArcTimingManager.Instance.timingGroups.Contains(CurrentGroup)))
                AdeTimingEditor.Instance.SetCurrentTimingGroup(CurrentGroup);
        }

        public void Discard()
        {
            if (history != null) history.onCommandExecuted -= OnExternalCommand;
            if (Current == this) Current = null;
        }

        private void ValidateTargets()
        {
            // A tool can keep an object across invocations or yield while another
            // operation changes an Arc. Recheck immediately before the first write.
            var required = new HashSet<ArcEvent>(pending.Keys);
            required.UnionWith(removed);
            foreach (var tap in addedArcTaps)
            {
                required.Add(tap.Arc);
                if (!removed.Contains(tap)) EnsureInArc(View(tap.Arc), View(tap).Timing);
            }
            required.ExceptWith(created);
            if (required.Count > 0)
            {
                required.ExceptWith(chart.Taps);
                required.ExceptWith(chart.Holds);
                required.ExceptWith(chart.Arcs);
                required.ExceptWith(chart.Timings);
                required.ExceptWith(chart.Cameras);
                required.ExceptWith(chart.SceneControl);
                required.ExceptWith(chart.Slides);
                if (required.Count > 0)
                    foreach (var group in chart.TimingGroups.Concat(newGroups)) required.ExceptWith(group.Timings);
                if (required.Count > 0)
                    foreach (var arc in chart.Arcs.Concat(created.OfType<ArcArc>()))
                        required.ExceptWith(arc.ArcTaps);
                if (required.Count > 0) throw new ScriptRuntimeException("脚本引用的事件已不在谱面中。");
            }

            var groups = new HashSet<ArcTimingGroup>(attributes.Keys);
            groups.UnionWith(timingGroups.Values);
            groups.UnionWith(pending.Values.Concat(created).Where(e => !(e is ArcArcTap)).OfType<IHasTimingGroup>().Select(e => e.TimingGroup));
            groups.Add(CurrentGroup);
            groups.Remove(null);
            groups.ExceptWith(chart.TimingGroups);
            groups.ExceptWith(newGroups);
            if (groups.Count > 0) throw new ScriptRuntimeException("脚本引用的时间组已不在谱面中。");
        }

        private static void EnsureInArc(ArcArc arc, int timing)
        {
            if (!arc.ContainsArcTapTiming(timing))
                throw new ScriptRuntimeException("ArcTap 时间不在 Arc 范围内。");
        }

        // ---- Timing groups. Id 0 is the default group (null); new groups follow the chart's.

        private static List<ArcTimingGroup> LiveGroups => ArcTimingManager.Instance.timingGroups;

        public int GroupCount => LiveGroups.Count + newGroups.Count + 1;

        public ArcTimingGroup Group(int id)
        {
            id = Math.Max(0, Math.Min(id, GroupCount - 1));
            if (id == 0) return null;
            int index = id - 1;
            return index < LiveGroups.Count ? LiveGroups[index] : newGroups[index - LiveGroups.Count];
        }

        public int IdOf(ArcTimingGroup group)
        {
            if (group == null) return 0;
            int index = LiveGroups.IndexOf(group);
            if (index >= 0) return index + 1;
            index = newGroups.IndexOf(group);
            return index >= 0 ? LiveGroups.Count + index + 1 : group.Id;
        }

        public ArcTimingGroup CreateGroup()
        {
            var group = new ArcTimingGroup
            {
                Id = GroupCount,
                Timings = new List<ArcTiming> { new ArcTiming { Timing = 0, Bpm = ArcTimingManager.Instance.BaseBpm, BeatsPerLine = 4 } },
            };
            newGroups.Add(group);
            steps.Add(() => new AddTimingGroup(group));
            return group;
        }

        public string Attributes(ArcTimingGroup group)
            => group == null ? "" : attributes.TryGetValue(group, out var value) ? value : group.Attributes;

        public void SetAttributes(ArcTimingGroup group, string value)
        {
            if (group == null || Attributes(group) == value) return;
            if (newGroups.Contains(group))
            {
                group.ApplyAttributes(value);
                return;
            }
            if (!attributes.ContainsKey(group))
                steps.Add(() => new EditTimingGroupAttributes(group, attributes[group]));
            attributes[group] = value;
        }

        // ---- Events.

        public T View<T>(T e) where T : ArcEvent => e != null && pending.TryGetValue(e, out var value) ? (T)value : e;

        public bool IsCreated(ArcEvent e) => created.Contains(e);

        // Returns the object to change: the event itself before it is added, otherwise its pending copy.
        public T Mutable<T>(T e) where T : ArcEvent
        {
            if (created.Contains(e)) return e;
            if (removed.Contains(e)) throw new ScriptRuntimeException("不能修改已删除的事件。");
            if (pending.TryGetValue(e, out var value)) return (T)value;
            var copy = (T)e.Clone();
            if (copy is ArcArcTap tap) tap.Arc = (e as ArcArcTap)?.Arc;
            pending[e] = copy;
            steps.Add(() => EditCommand(e, pending[e]));
            return copy;
        }

        private ICommand EditCommand(ArcEvent e, ArcEvent values)
        {
            switch (e)
            {
                case ArcTiming timing:
                    return new EditTimingEvent(GroupOf(timing), timing, (ArcTiming)values.Clone());
                case ArcCamera _:
                case ArcSceneControl _:
                    return new ChartControlCommand(e, e, values);
                default:
                    return new EditArcEventCommand(e, values);
            }
        }

        public void Add(ArcEvent e)
        {
            if (!created.Add(e)) return;
            switch (e)
            {
                case ArcTap _:
                case ArcHold _:
                case ArcArc _:
                    steps.Add(() => new AddArcEventCommand(e));
                    break;
                case ArcCamera _:
                case ArcSceneControl _:
                    steps.Add(() => new ChartControlCommand(e, null, e));
                    break;
                default:
                    throw new ScriptRuntimeException("AffdataEdit 不支持添加该类型的事件。");
            }
        }

        public void AddTiming(ArcTiming timing, ArcTimingGroup group)
        {
            if (!created.Add(timing)) return;
            timingGroups[timing] = group;
            steps.Add(() => new AddTimingEvent(timingGroups[timing], timing));
        }

        public void AddArcTap(ArcArc arc, ArcArcTap tap)
        {
            if (removed.Contains(arc)) throw new ScriptRuntimeException("不能向已删除的 Arc 添加 ArcTap。");
            EnsureInArc(View(arc), tap.Timing);
            addedArcTaps.Add(tap);
            created.Add(tap);
            tap.Arc = arc;
            if (created.Contains(arc))
            {
                arc.ArcTaps.Add(tap);
                return;
            }
            steps.Add(() => new AddArcTapCommand(arc, tap));
        }

        public void Remove(ArcEvent e)
        {
            if (e == null || !removed.Add(e)) return;
            switch (e)
            {
                case ArcArcTap tap:
                    var arc = tap.Arc;
                    if (arc != null && created.Contains(arc))
                    {
                        // Also covers taps supplied inside a newly cloned Arc.
                        created.Add(tap);
                        arc.ArcTaps.Remove(tap);
                    }
                    else if (arc != null) steps.Add(() => new RemoveArcTapCommand(arc, tap));
                    break;
                case ArcTiming timing:
                    steps.Add(() => new RemoveTimingEvent(GroupOf(timing), timing));
                    break;
                case ArcCamera _:
                case ArcSceneControl _:
                    steps.Add(() => new ChartControlCommand(e, e, null));
                    break;
                default:
                    steps.Add(() => new RemoveArcEventCommand(e));
                    break;
            }
        }

        public ArcTimingGroup GroupOf(ArcTiming timing)
        {
            if (timingGroups.TryGetValue(timing, out var group)) return group;
            if (ArcTimingManager.Instance.Timings.Contains(timing)) return null;
            return LiveGroups.Concat(newGroups).FirstOrDefault(g => g.Timings.Contains(timing));
        }

        public void MoveTiming(ArcTiming timing, ArcTimingGroup group)
        {
            if (created.Contains(timing))
            {
                timingGroups[timing] = group;
                return;
            }
            if (GroupOf(timing) == group) return;
            var copy = (ArcTiming)View(timing).Clone();
            Remove(timing);
            AddTiming(copy, group);
        }

        public ArcTimingGroup GroupOf(ArcEvent e)
            => e is ArcTiming timing ? GroupOf(timing) : (View(e) as IHasTimingGroup)?.TimingGroup;
    }
}
