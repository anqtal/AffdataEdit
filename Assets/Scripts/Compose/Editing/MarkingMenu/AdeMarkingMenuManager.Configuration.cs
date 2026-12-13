using System;
using System.Collections.Generic;
using System.Linq;
using Arcade.Compose.MarkingMenu;
using Arcade.Compose.Operation;

namespace Arcade.Compose
{
    public enum ContextMenuLayout { Circular = 0, Vertical = 1, Grid = 2 }

    public enum ContextMenuState
    {
        // Preserve the original numeric values for preference migration.
        Create = 0, Normal = 1, NormalSelected = 2, CreateSelected = 3,
        NormalTap = 4, NormalTapSnap = 5, NormalHold = 6, NormalHoldSnap = 7, NormalSlide = 8, NormalSlideSnap = 9,
        NormalArc = 10, NormalArcSnap = 11, NormalTrace = 12, NormalTraceSnap = 13,
        CreateSelectedBasic = 14, CreateSelectedConvert = 15, Operation = 16,
        ArcOptions = 17, ArcSiOptions = 18, ArcSoOptions = 19, ArcColorOptions = 20
    }

    public enum ContextMenuGroup
    {
        NormalUnselected, NormalSelectedNoGrid, NormalSelectedGrid,
        ClickToCreate, Operation, ArcSubMenus
    }

    [Serializable]
    public sealed class ContextMenuStateOptions
    {
        public ContextMenuState State;
        public List<string> Hidden = new List<string>();
        public List<string> CircularOrder = new List<string>();
        public List<string> VerticalOrder = new List<string>();
        // Missing or empty means the independent factory grid order. Existing
        // nonempty preferences are never reseeded from the radial menu.
        public List<string> GridOrder;
        // The vertical menu now exposes split actions independently. Keep its prior
        // visibility exactly when migrating the formerly shared hide flags.
        public List<string> VerticalHidden;
        // A missing value is a legacy preference that shared the ring's visibility.
        // Snapshot it once before any style's settings can be edited.
        public List<string> GridHidden;

        public void EnsureGridOrder()
        {
            if (GridOrder == null) GridOrder = new List<string>();
        }

        public List<string> HiddenFor(ContextMenuLayout layout)
        {
            if (layout == ContextMenuLayout.Grid) return GridHidden ?? (GridHidden = new List<string>(Hidden ?? new List<string>()));
            if (layout != ContextMenuLayout.Vertical) return Hidden ?? (Hidden = new List<string>());
            if (VerticalHidden == null)
            {
                VerticalHidden = new List<string>(Hidden ?? new List<string>());
                if (VerticalHidden.Contains("create-arc")) VerticalHidden.Add("create-arc-options");
                // Previously the single ArcTap tile was included iff the parent was visible.
                VerticalHidden.Remove("create-single-arctap");
                if (VerticalHidden.Contains("create-arctap")) VerticalHidden.Add("create-single-arctap");
            }
            return VerticalHidden;
        }

        public List<string> OrderFor(ContextMenuLayout layout) => layout == ContextMenuLayout.Grid ? GridOrder
            : layout == ContextMenuLayout.Vertical ? VerticalOrder : CircularOrder;

        public void SetOrder(ContextMenuLayout layout, List<string> order)
        {
            if (layout == ContextMenuLayout.Grid) GridOrder = order;
            else if (layout == ContextMenuLayout.Vertical) VerticalOrder = order;
            else CircularOrder = order;
        }

        public void RestoreDefaults(ContextMenuLayout layout)
        {
            // Materialize legacy visibility before replacing any old shared list.
            HiddenFor(ContextMenuLayout.Grid);
            HiddenFor(ContextMenuLayout.Vertical);
            SetOrder(layout, new List<string>());
            // Factory visibility shows every action. Replace only this style's list.
            if (layout == ContextMenuLayout.Grid) GridHidden = new List<string>();
            else if (layout == ContextMenuLayout.Vertical) VerticalHidden = new List<string>();
            else Hidden = new List<string>();
        }
    }

    [Serializable]
    public sealed class ContextMenuCustomization
    {
        public List<ContextMenuStateOptions> States = new List<ContextMenuStateOptions>();

        public ContextMenuStateOptions For(ContextMenuState state, ContextMenuLayout layout = ContextMenuLayout.Circular)
        {
            if (States == null) States = new List<ContextMenuStateOptions>();
            var options = States.FirstOrDefault(s => s != null && s.State == state);
            if (options == null)
            {
                var templateState = AdeMarkingMenuManager.LegacyContextState(state);
                var template = States.FirstOrDefault(s => s != null && s.State == templateState);
                List<string> Copy(List<string> value) => value == null ? null : new List<string>(value);
                options = template == null ? new ContextMenuStateOptions { State = state, GridHidden = new List<string>() }
                    : new ContextMenuStateOptions
                    {
                        State = state, Hidden = Copy(template.Hidden), VerticalHidden = Copy(template.VerticalHidden), GridHidden = Copy(template.GridHidden),
                        CircularOrder = Copy(template.CircularOrder), VerticalOrder = Copy(template.VerticalOrder), GridOrder = Copy(template.GridOrder)
                    };
                States.Add(options);
            }
            if (layout == ContextMenuLayout.Grid) options.EnsureGridOrder();
            options.HiddenFor(ContextMenuLayout.Grid);
            options.HiddenFor(ContextMenuLayout.Vertical);
            return options;
        }

    }

    public partial class AdeMarkingMenuManager
    {
        public sealed class MenuChoice
        {
            public readonly string Id, Title;
            public readonly MarkingMenuItem Item;
            public bool Required => Id == "cancel-operation";
            public MenuChoice(string id, string title, MarkingMenuItem item)
            { Id = id; Title = title; Item = item; }
        }

        private static readonly string[] VerticalDefaultOrder =
        {
            "copy", "cut", "horizontal-cut", "mirror-x", "mirror-y", "snap-time", "convert-slide",
            "create-tap", "create-hold", "create-arc", "create-arctap", "create-slide",
            "create-none", "create-exit", "create-toggle", "grid", "delete"
        };
        private static readonly string[] CircularDefaultOrder =
        {
            // AA's supported creation entries, read clockwise from its left-hand origin.
            "create-none", "grid", "create-single-arctap", "create-arctap", "create-exit",
            "create-arc", "create-hold", "create-tap", "create-slide",
            "create-toggle", "delete", "snap-time", "mirror-x", "mirror-y", "copy", "cut", "horizontal-cut", "convert-slide"
        };

        // AA 1.13.1 normal selection: retain the common clockwise order, then AE additions.
        internal static readonly string[] CreateSelectedDefaultOrder =
        {
            "create-none", "delete", "grid", "create-single-arctap", "create-arctap", "create-exit",
            "create-arc", "create-hold", "create-tap", "convert-slide"
        };

        internal static readonly string[] NormalSelectedDefaultOrder =
        {
            "grid", "create-toggle", "mirror-y", "horizontal-cut", "convert-slide",
            "mirror-x", "cut", "copy", "snap-time", "delete"
        };

        // Factory grid layout captured from the configured, effective grid pages.
        // Preserve each page independently: neither factory reset nor first use
        // should copy the radial menu or infer changes for an unrelated state.
        private static readonly Dictionary<ContextMenuState, string[]> GridFactoryOrders = new Dictionary<ContextMenuState, string[]>
        {
            [ContextMenuState.Normal] = new[] { "create-toggle", "grid" },
            [ContextMenuState.Create] = new[] { "grid", "create-single-arctap", "create-arctap", "create-none", "create-exit", "create-tap", "create-hold", "create-arc" },
            [ContextMenuState.NormalTap] = new[] { "grid", "create-toggle", "mirror-x", "cut", "copy", "delete" },
            [ContextMenuState.NormalTapSnap] = new[] { "grid", "create-toggle", "mirror-x", "cut", "copy", "delete", "snap-time" },
            [ContextMenuState.NormalHold] = new[] { "grid", "convert-slide", "mirror-x", "create-toggle", "delete", "copy", "cut" },
            [ContextMenuState.NormalHoldSnap] = new[] { "grid", "convert-slide", "mirror-x", "create-toggle", "cut", "copy", "delete", "snap-time" },
            [ContextMenuState.NormalSlide] = new[] { "grid", "mirror-y", "mirror-x", "create-toggle", "delete", "copy", "cut" },
            [ContextMenuState.NormalSlideSnap] = new[] { "grid", "create-toggle", "mirror-y", "mirror-x", "cut", "copy", "delete", "snap-time" },
            [ContextMenuState.NormalArc] = new[] { "grid", "create-toggle", "mirror-y", "convert-slide", "mirror-x", "cut", "copy", "delete" },
            [ContextMenuState.NormalArcSnap] = new[] { "grid", "mirror-y", "mirror-x", "create-toggle", "cut", "convert-slide", "copy", "delete", "snap-time" },
            [ContextMenuState.NormalTrace] = new[] { "grid", "mirror-y", "horizontal-cut", "create-toggle", "mirror-x", "convert-slide", "cut", "copy", "delete" },
            [ContextMenuState.NormalTraceSnap] = new[] { "grid", "mirror-y", "mirror-x", "convert-slide", "create-toggle", "cut", "horizontal-cut", "copy", "delete", "snap-time" },
            [ContextMenuState.CreateSelectedBasic] = new[] { "grid", "create-single-arctap", "create-arctap", "create-none", "create-exit", "delete", "create-tap", "create-hold", "create-arc" },
            [ContextMenuState.CreateSelectedConvert] = new[] { "grid", "create-single-arctap", "create-arctap", "convert-slide", "create-none", "create-exit", "delete", "create-tap", "create-hold", "create-arc" },
            [ContextMenuState.Operation] = new[] { "grid", "cancel-operation" },
            [ContextMenuState.ArcOptions] = new[] { "submenu-ArcIsVoid", "submenu-S", "submenu-ArcColor", "submenu-SISI", "submenu-SISO", "submenu-SOSI", "submenu-SOSO", "submenu-SI", "submenu-B", "submenu-SO" }
        };

        private static string[] GridFactoryOrder(ContextMenuState state)
        {
            if (state == ContextMenuState.NormalSelected) state = ContextMenuState.NormalTraceSnap;
            else if (state == ContextMenuState.CreateSelected) state = ContextMenuState.CreateSelectedConvert;
            return GridFactoryOrders.TryGetValue(state, out var order) ? order : Array.Empty<string>();
        }

        private static readonly string[] NormalSelectedExtraIds = { "mirror-y", "horizontal-cut", "convert-slide" };

        [Flags]
        private enum SelectionActions { None = 0, Flip = 1, Convert = 2, TraceCut = 4, Snap = 8, All = Flip | Convert | TraceCut | Snap }

        private sealed class StateDefinition
        {
            public readonly ContextMenuState State, Legacy;
            public readonly ContextMenuGroup Group;
            public readonly string Title;
            public readonly bool Editable, VerticalOnly;
            public readonly SelectionActions? Actions;

            public StateDefinition(ContextMenuState state, ContextMenuGroup group, string title,
                ContextMenuState? legacy = null, SelectionActions? actions = null, bool verticalOnly = false, bool editable = true)
            {
                State = state; Group = group; Title = title; Legacy = legacy ?? state;
                Actions = actions; VerticalOnly = verticalOnly; Editable = editable;
            }

            public static StateDefinition Selected(ContextMenuState state, string title, SelectionActions actions)
                => new StateDefinition(state, (actions & SelectionActions.Snap) != 0
                    ? ContextMenuGroup.NormalSelectedGrid : ContextMenuGroup.NormalSelectedNoGrid,
                    title, ContextMenuState.NormalSelected, actions);
        }

        // Explicit rows share state names, settings groups, migration and runtime
        // capabilities. Neither adding a state nor reordering this table renumbers preferences.
        private static readonly StateDefinition[] StateCatalog =
        {
            new StateDefinition(ContextMenuState.Normal, ContextMenuGroup.NormalUnselected, "未选中"),
            new StateDefinition(ContextMenuState.Create, ContextMenuGroup.ClickToCreate, "未选中"),
            StateDefinition.Selected(ContextMenuState.NormalTap, "Tap / ArcTap", SelectionActions.None),
            StateDefinition.Selected(ContextMenuState.NormalTapSnap, "Tap / ArcTap", SelectionActions.Snap),
            StateDefinition.Selected(ContextMenuState.NormalHold, "Hold · 转Slide", SelectionActions.Convert),
            StateDefinition.Selected(ContextMenuState.NormalHoldSnap, "Hold · 转Slide", SelectionActions.Convert | SelectionActions.Snap),
            StateDefinition.Selected(ContextMenuState.NormalSlide, "Slide · 上下翻转", SelectionActions.Flip),
            StateDefinition.Selected(ContextMenuState.NormalSlideSnap, "Slide · 上下翻转", SelectionActions.Flip | SelectionActions.Snap),
            StateDefinition.Selected(ContextMenuState.NormalArc, "Arc / Hold+Slide", SelectionActions.Flip | SelectionActions.Convert),
            StateDefinition.Selected(ContextMenuState.NormalArcSnap, "Arc / Hold+Slide", SelectionActions.Flip | SelectionActions.Convert | SelectionActions.Snap),
            StateDefinition.Selected(ContextMenuState.NormalTrace, "含黑线 · 水平剪切", SelectionActions.Flip | SelectionActions.Convert | SelectionActions.TraceCut),
            StateDefinition.Selected(ContextMenuState.NormalTraceSnap, "含黑线 · 水平剪切", SelectionActions.All),
            new StateDefinition(ContextMenuState.CreateSelectedBasic, ContextMenuGroup.ClickToCreate, "已选中 · 无转Slide", ContextMenuState.CreateSelected),
            new StateDefinition(ContextMenuState.CreateSelectedConvert, ContextMenuGroup.ClickToCreate, "已选中 · 可转Slide", ContextMenuState.CreateSelected),
            new StateDefinition(ContextMenuState.Operation, ContextMenuGroup.Operation, "取消操作 / 网格"),
            new StateDefinition(ContextMenuState.ArcOptions, ContextMenuGroup.ArcSubMenus, "Arc 属性"),
            new StateDefinition(ContextMenuState.ArcSiOptions, ContextMenuGroup.ArcSubMenus, "Si 选项", verticalOnly: true),
            new StateDefinition(ContextMenuState.ArcSoOptions, ContextMenuGroup.ArcSubMenus, "So 选项", verticalOnly: true),
            new StateDefinition(ContextMenuState.ArcColorOptions, ContextMenuGroup.ArcSubMenus, "更多颜色", verticalOnly: true),
            // Old preference pages remain migration templates, but are not selectable pages.
            new StateDefinition(ContextMenuState.NormalSelected, ContextMenuGroup.NormalSelectedNoGrid, nameof(ContextMenuState.NormalSelected), editable: false),
            new StateDefinition(ContextMenuState.CreateSelected, ContextMenuGroup.ClickToCreate, nameof(ContextMenuState.CreateSelected), editable: false)
        };

        private static readonly Dictionary<ContextMenuState, StateDefinition> StatesById = StateCatalog.ToDictionary(d => d.State);

        private static StateDefinition Describe(ContextMenuState state)
            => StatesById.TryGetValue(state, out var definition) ? definition : null;

        internal static ContextMenuState LegacyContextState(ContextMenuState state) => Describe(state)?.Legacy ?? state;

        public static List<ContextMenuState> EditableStates(ContextMenuLayout layout) => StateCatalog
            .Where(d => d.Editable && (!d.VerticalOnly || layout == ContextMenuLayout.Vertical))
            .Select(d => d.State).ToList();

        public static ContextMenuGroup ContextGroupFor(ContextMenuState state)
            => Describe(state)?.Group ?? ContextMenuGroup.NormalSelectedNoGrid;

        public static List<ContextMenuGroup> EditableGroups(ContextMenuLayout layout) => EditableStates(layout)
            .Select(ContextGroupFor).Distinct().OrderBy(group => (int)group).ToList();

        public static List<ContextMenuState> EditableStates(ContextMenuGroup group, ContextMenuLayout layout) => EditableStates(layout)
            .Where(state => ContextGroupFor(state) == group).ToList();

        public static string ContextGroupTitle(ContextMenuGroup group)
        {
            switch (group)
            {
                case ContextMenuGroup.NormalUnselected: return "普通 · 未选中";
                case ContextMenuGroup.NormalSelectedNoGrid: return "普通已选 · 网格关";
                case ContextMenuGroup.NormalSelectedGrid: return "普通已选 · 网格开";
                case ContextMenuGroup.ClickToCreate: return "点立得";
                case ContextMenuGroup.Operation: return "操作进行中";
                case ContextMenuGroup.ArcSubMenus: return "Arc 子菜单";
                default: return group.ToString();
            }
        }

        public static string ContextStateTitle(ContextMenuState state) => Describe(state)?.Title ?? state.ToString();

        internal static ContextMenuState ResolveContextMenuState(bool create, bool selected, bool flip, bool convert, bool trace, bool snap)
        {
            if (!selected) return create ? ContextMenuState.Create : ContextMenuState.Normal;
            if (create) return convert ? ContextMenuState.CreateSelectedConvert : ContextMenuState.CreateSelectedBasic;
            // Trace implies the full set of editing actions even when other
            // provider flags were not individually present (legacy classification).
            var actions = trace ? SelectionActions.TraceCut | SelectionActions.Flip | SelectionActions.Convert
                : (flip ? SelectionActions.Flip : SelectionActions.None) | (convert ? SelectionActions.Convert : SelectionActions.None);
            if (snap) actions |= SelectionActions.Snap;
            return Array.Find(StateCatalog, d => d.Actions == actions).State;
        }

        public ContextMenuCustomization Customization
        {
            get
            {
                var preference = ArcadeComposeManager.Instance.ArcadePreference;
                return preference.ContextMenuItems ?? (preference.ContextMenuItems = new ContextMenuCustomization());
            }
        }

        public ContextMenuState CurrentState => ResolveAvailableState(CollectAvailableItems());

        private ContextMenuState ResolveAvailableState(List<MarkingMenuItem> available)
        {
            if (AdeOperationManager.Instance && AdeOperationManager.Instance.HasOngoingOperation) return ContextMenuState.Operation;
            bool create = AdeClickToCreate.Instance.Enable;
            bool selected = AdeSelectionManager.Instance.SelectedNotes.Count > 0;
            var mirror = AdeMirrorOperation.Instance;
            var copy = AdeCopyOrCutPasteOperation.Instance;
            var snapOperation = AdeTimingSnapOperation.Instance;
            bool flip = mirror && mirror.VerticalItem && available.Contains(mirror.VerticalItem);
            bool convert = mirror && mirror.ConvertToSlideItem && available.Contains(mirror.ConvertToSlideItem);
            bool trace = copy && copy.HorizontalCutItem && available.Contains(copy.HorizontalCutItem);
            bool snap = snapOperation && available.Contains(snapOperation.Entry);
            return ResolveContextMenuState(create, selected, flip, convert, trace, snap);
        }

        // Catalog all possible entries for this state, including entries currently unavailable
        // for the selected note type. Runtime availability still comes from the providers.
        public List<MenuChoice> GetMenuChoices(ContextMenuState state, ContextMenuLayout layout)
        {
            bool vertical = layout == ContextMenuLayout.Vertical;
            bool grid = layout == ContextMenuLayout.Grid;
            if (ContextGroupFor(state) == ContextMenuGroup.ArcSubMenus) return GetSubMenuChoices(state, layout);
            var choices = new List<MenuChoice>();
            var create = AdeClickToCreate.Instance;
            var legacy = LegacyContextState(state);
            bool selected = legacy == ContextMenuState.NormalSelected || legacy == ContextMenuState.CreateSelected;
            if (state == ContextMenuState.Operation)
            {
                var operation = AdeOperationManager.Instance;
                var gridManager = AdeGridManager.Instance;
                if (operation && operation.CancelMenuEntry) choices.Add(new MenuChoice("cancel-operation", "取消", operation.CancelMenuEntry));
                if (gridManager && gridManager.Entry.Length > 0) choices.Add(new MenuChoice("grid", "网格线", gridManager.Entry[0]));
            }
            else if (legacy == ContextMenuState.Create || legacy == ContextMenuState.CreateSelected)
            {
                string[] ids = { "create-none", "create-tap", "create-hold", "create-arc", "create-arctap", "create-exit", "grid", "create-slide" };
                string[] titles = { "不创建", "Tap", "Hold", "Arc", "ArcTap", "退出点立得", "网格线", "Slide" };
                for (int i = 0; i < ids.Length && i < create.ClickToCreateItems.Length; i++)
                {
                    if (i == 7 && !vertical) continue;
                    if (i == 4 && !vertical)
                    {
                        var ring = ArrangeRingItems(new[] { create.ClickToCreateItems[i] });
                        choices.Add(new MenuChoice("create-single-arctap", "单Arctap", ring[0]));
                        choices.Add(new MenuChoice(ids[i], "Arctap", ring[1]));
                        continue;
                    }
                    choices.Add(new MenuChoice(ids[i], titles[i], create.ClickToCreateItems[i]));
                }
                if (selected)
                {
                    choices.Add(new MenuChoice("delete", "删除", create.Delete));
                    var mirror = AdeMirrorOperation.Instance;
                    if (state != ContextMenuState.CreateSelectedBasic && mirror && mirror.ConvertToSlideItem)
                        choices.Add(new MenuChoice("convert-slide", "转Slide", mirror.ConvertToSlideItem));
                }
            }
            else
            {
                // Keep the serialized provider order used before the layout fix (087d922).
                foreach (var provider in Providers)
                {
                    if (selected && provider is AdeCopyOrCutPasteOperation copy)
                    {
                        choices.Add(new MenuChoice("copy", "复制", copy.CopyItem));
                        choices.Add(new MenuChoice("cut", "剪切", copy.CutItem));
                        choices.Add(new MenuChoice("horizontal-cut", "水平剪切", copy.HorizontalCutItem));
                    }
                    else if (provider is AdeGridManager gridManager)
                        choices.Add(new MenuChoice("grid", "网格线", gridManager.Entry[0]));
                    else if (selected && provider is AdeDeleteNoteOperation delete)
                        choices.Add(new MenuChoice("delete", "删除", delete.DeleteItem));
                    else if (selected && provider is AdeTimingSnapOperation snap)
                        choices.Add(new MenuChoice("snap-time", "时间对齐", snap.Entry));
                    else if (selected && provider is AdeMirrorOperation mirror)
                    {
                        choices.Add(new MenuChoice("mirror-x", "水平镜像", mirror.Entry));
                        choices.Add(new MenuChoice("mirror-y", "上下翻转", mirror.VerticalItem));
                        choices.Add(new MenuChoice("convert-slide", "转Slide", mirror.ConvertToSlideItem));
                    }
                    else if (provider is AdeClickToCreate)
                        choices.Add(new MenuChoice("create-toggle", "点立得", create.Entry[0]));
                }
            }
            if (legacy == ContextMenuState.NormalSelected)
            {
                if (Describe(state)?.Actions is SelectionActions actions)
                    choices.RemoveAll(c => c.Id == "snap-time" && (actions & SelectionActions.Snap) == 0
                        || c.Id == "horizontal-cut" && (actions & SelectionActions.TraceCut) == 0
                        || c.Id == "mirror-y" && (actions & SelectionActions.Flip) == 0
                        || c.Id == "convert-slide" && (actions & SelectionActions.Convert) == 0);
                foreach (var choice in choices.Where(c => c.Id == "mirror-x"))
                {
                    choice.Item.StartupText = "镜像";
                    choice.Item.Text = "镜像";
                }
                for (int i = 0; i < choices.Count; i++)
                {
                    var choice = choices[i];
                    if (choice.Id == "mirror-x") choices[i] = new MenuChoice(choice.Id, "镜像", choice.Item);
                }
            }
            foreach (var choice in choices)
                if (choice.Item) choice.Item.SetIcon(choice.Required ? "cancel" : choice.Id);
            var options = Customization.For(state, layout);
            var order = options.OrderFor(layout);
            if (order == null || order.Count == 0)
                order = new List<string>(grid
                    ? GridFactoryOrder(state)
                    : legacy == ContextMenuState.NormalSelected ? NormalSelectedDefaultOrder
                    : !vertical && legacy == ContextMenuState.CreateSelected ? CreateSelectedDefaultOrder
                    : state == ContextMenuState.Operation ? new[] { "cancel-operation", "grid" }
                    : vertical ? VerticalDefaultOrder : CircularDefaultOrder);
            if (!vertical && order.Contains("create-arctap") && !order.Contains("create-single-arctap"))
            {
                order = new List<string>(order);
                order.Insert(order.IndexOf("create-arctap"), "create-single-arctap");
            }
            // Expand the former parent at its configured position without losing child ordering.
            if (legacy == ContextMenuState.NormalSelected && order.Contains("selection-more"))
            {
                var extras = order.Where(NormalSelectedExtraIds.Contains).Concat(NormalSelectedExtraIds).Distinct().ToArray();
                var expanded = order.Where(id => !NormalSelectedExtraIds.Contains(id)).ToList();
                int index = expanded.IndexOf("selection-more");
                expanded.RemoveAt(index); expanded.InsertRange(index, extras);
                order = expanded;
            }
            // Unknown/stale IDs are ignored; new entries retain their default relative order.
            choices = choices.Where(c => c.Item).OrderBy(c =>
            {
                int index = order.IndexOf(c.Id);
                return index < 0 ? int.MaxValue : index;
            }).ToList();

            if (vertical && (legacy == ContextMenuState.Create || legacy == ContextMenuState.CreateSelected))
            {
                var byItem = choices.ToDictionary(c => c.Item);
                List<MenuChoice> Expand(IEnumerable<MenuChoice> source)
                {
                    return ArrangeVerticalItems(source.Select(c => c.Item).ToArray()).Select(item =>
                    {
                        if (item == arcMoreItem) return new MenuChoice("create-arc-options", "Arc · 属性", item);
                        if (arcTapItems != null && item == arcTapItems[0]) return new MenuChoice("create-arctap", "ArcTap", item);
                        if (arcTapItems != null && item == arcTapItems[1]) return new MenuChoice("create-single-arctap", "单 ArcTap", item);
                        return byItem[item];
                    }).ToList();
                }
                var expanded = Expand(choices);
                if (order.Contains("create-arc-options") || order.Contains("create-single-arctap"))
                    choices = SortChoices(expanded, order);
                else
                {
                    // Old menus filtered the hidden parent entries before packing
                    // rows. Reconstruct that visible order first; otherwise hiding
                    // Arc, for example, unexpectedly moves Tap/Hold on upgrade.
                    var hidden = options.HiddenFor(ContextMenuLayout.Vertical);
                    var visible = Expand(choices.Where(c => !hidden.Contains(c.Id)))
                        .Where(c => !hidden.Contains(c.Id)).ToList();
                    var legacyVisibleIds = new HashSet<string>(visible.Select(c => c.Id));
                    int next = 0;
                    for (int i = 0; i < expanded.Count; i++)
                        if (legacyVisibleIds.Contains(expanded[i].Id)) expanded[i] = visible[next++];
                    choices = expanded;
                    // Expand once; subsequent visibility changes must not regroup
                    // or overwrite the now independently configurable positions.
                    options.SetOrder(ContextMenuLayout.Vertical, choices.Select(c => c.Id).ToList());
                }
            }
            return choices;
        }

        private static List<MenuChoice> SortChoices(List<MenuChoice> choices, List<string> order)
        {
            if (order == null || order.Count == 0) return choices;
            return choices.OrderBy(c => { int n = order.IndexOf(c.Id); return n < 0 ? int.MaxValue : n; }).ToList();
        }

        private List<MenuChoice> GetSubMenuChoices(ContextMenuState state, ContextMenuLayout layout)
        {
            bool vertical = layout == ContextMenuLayout.Vertical;
            var create = AdeClickToCreate.Instance;
            var arc = create.ClickToCreateItems[3];
            MarkingMenuItem[] items;
            if (vertical)
            {
                EnsureVerticalArcItems(arc);
                if (!arcMoreItem) return new List<MenuChoice>();
                string parentName = state == ContextMenuState.ArcSiOptions ? "ContextMenuSiOptions"
                    : state == ContextMenuState.ArcSoOptions ? "ContextMenuSoOptions"
                    : state == ContextMenuState.ArcColorOptions ? "ContextMenuArcColors" : null;
                var parent = parentName == null ? arcMoreItem : Array.Find(arcMoreItem.VerticalSubItems, item => item.name == parentName);
                items = parent ? parent.VerticalSubItems : Array.Empty<MarkingMenuItem>();
            }
            else
                items = state == ContextMenuState.ArcOptions ? ArrangeRingItems(arc.SubItems) : Array.Empty<MarkingMenuItem>();
            var choices = new List<MenuChoice>();
            foreach (var item in items ?? Array.Empty<MarkingMenuItem>())
            {
                if (!item) continue;
                string title = vertical ? item.VerticalCaption ?? item.StartupText : item.StartupText;
                if (string.IsNullOrEmpty(title))
                    title = item.name == "ContextMenuSiOptions" ? "Si · 更多类型" : item.name == "ContextMenuSoOptions" ? "So · 更多类型" : "更多颜色";
                choices.Add(new MenuChoice("submenu-" + item.name, title, item));
            }
            var options = Customization.For(state, layout);
            var order = options.OrderFor(layout);
            if (layout == ContextMenuLayout.Grid && (order == null || order.Count == 0))
                order = new List<string>(GridFactoryOrder(state));
            return SortChoices(choices, order);
        }

        private ContextMenuState? SubMenuState(MarkingMenuItem parent)
        {
            return parent && parent.name == "ContextMenuSiOptions" ? ContextMenuState.ArcSiOptions
                : parent && parent.name == "ContextMenuSoOptions" ? ContextMenuState.ArcSoOptions
                : parent && parent.name == "ContextMenuArcColors" ? ContextMenuState.ArcColorOptions
                : parent && (parent == arcMoreItem || parent == AdeClickToCreate.Instance.ClickToCreateItems[3]) ? ContextMenuState.ArcOptions
                : (ContextMenuState?)null;
        }

        private MarkingMenuItem[] EffectiveSubMenu(MarkingMenuItem parent, MarkingMenuItem[] items, ContextMenuLayout layout)
        {
            if (items == null || items.Length == 0) return Array.Empty<MarkingMenuItem>();
            if (layout != ContextMenuLayout.Vertical) items = ArrangeRingItems(items);
            var state = SubMenuState(parent);
            if (state.HasValue) items = ApplyChoices(items, state.Value, layout);
            return PruneEmptySubMenuLinks(items, layout);
        }

        private MarkingMenuItem[] PrepareSubMenu(MarkingMenuItem parent, MarkingMenuItem[] items)
        {
            items = EffectiveSubMenu(parent, items, menuLayout);
            if (verticalStyle) ConfigureVerticalRows(items);
            return items;
        }

        private MarkingMenuItem[] PruneEmptySubMenuLinks(MarkingMenuItem[] items, ContextMenuLayout layout)
        {
            bool vertical = layout == ContextMenuLayout.Vertical;
            var result = new List<MarkingMenuItem>(items.Length);
            foreach (var item in items)
            {
                if (!item) continue;
                item.MenuSubmenuEmpty = false;
                // Inspect the original children, not the previous page's effective
                // flag, so re-enabling a child restores the link immediately.
                var children = vertical
                    ? (item.HasRawVerticalSubMenu ? item.VerticalSubItems ?? item.SubItems : null)
                    : item.HasSubMenu ? item.SubItems : null;
                if (children != null && children.Length > 0)
                {
                    item.MenuSubmenuEmpty = EffectiveSubMenu(item, children, layout).Length == 0;
                    // The four vertical split buttons are navigation only. Don't
                    // leave a dead chevron or accidentally confirm its parent action.
                    // Radial/grid Arc remains a usable direct creation action.
                    if (vertical && item.MenuSubmenuEmpty && (item == arcMoreItem
                        || item.name == "ContextMenuSiOptions" || item.name == "ContextMenuSoOptions"
                        || item.name == "ContextMenuArcColors")) continue;
                }
                result.Add(item);
            }
            return result.ToArray();
        }

        private MarkingMenuItem[] ApplyChoices(IEnumerable<MarkingMenuItem> available, ContextMenuState state, ContextMenuLayout layout)
        {
            var items = available.Where(item => item).ToArray();
            var choices = GetMenuChoices(state, layout);
            var hidden = Customization.For(state, layout).HiddenFor(layout);
            var result = choices.Where(c => items.Contains(c.Item) && (c.Required || !hidden.Contains(c.Id))).Select(c => c.Item).ToList();
            result.AddRange(items.Where(item => !choices.Any(c => c.Item == item)));
            return result.ToArray();
        }

        private List<MarkingMenuItem> CollectAvailableItems()
        {
            var available = new List<MarkingMenuItem>();
            // This menu takes priority over point-to-create even if the provider
            // order was customized: cancellation may never become inaccessible.
            if (AdeOperationManager.Instance && AdeOperationManager.Instance.HasOngoingOperation)
                return new List<MarkingMenuItem>(AdeOperationManager.Instance.MarkingMenuItems);
            foreach (var provider in Providers)
            {
                var items = provider.MarkingMenuItems;
                if (items == null) continue;
                if (provider.IsOnlyMarkingMenu)
                {
                    available.Clear();
                    available.AddRange(items);
                    break;
                }
                available.AddRange(items);
            }
            return available;
        }

        public MarkingMenuItem[] GetCurrentMenuItems()
        {
            var available = CollectAvailableItems();
            var state = ResolveAvailableState(available);
            var layout = ArcadeComposeManager.Instance.ArcadePreference.MenuLayout;
            var arranged = layout == ContextMenuLayout.Vertical ? ArrangeVerticalItems(available.ToArray()) : ArrangeRingItems(available.ToArray());
            var result = PruneEmptySubMenuLinks(ApplyChoices(arranged, state, layout), layout);
            if (layout == ContextMenuLayout.Vertical) ConfigureVerticalRows(result);
            return result;
        }
    }
}
