using System;
using System.Collections.Generic;
using System.Linq;
using Arcade.Compose.MarkingMenu;
using Arcade.Compose.Operation;

namespace Arcade.Compose
{
    public enum ContextMenuState
    {
        // Preserve the original numeric values for preference migration.
        Create, Normal, NormalSelected, CreateSelected,
        NormalTap, NormalTapSnap, NormalHold, NormalHoldSnap, NormalSlide, NormalSlideSnap,
        NormalArc, NormalArcSnap, NormalTrace, NormalTraceSnap,
        CreateSelectedBasic, CreateSelectedConvert, Operation,
        ArcOptions, ArcSiOptions, ArcSoOptions, ArcColorOptions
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
        // The vertical menu now exposes split actions independently. Keep its prior
        // visibility exactly when migrating the formerly shared hide flags.
        public List<string> VerticalHidden;
        public List<string> HiddenFor(bool vertical)
        {
            if (!vertical) return Hidden ?? (Hidden = new List<string>());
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

        public void RestoreDefaults(bool vertical)
        {
            // Materialize legacy visibility before replacing any old shared list.
            HiddenFor(true);
            if (vertical)
            {
                VerticalOrder = new List<string>();
                VerticalHidden = new List<string>();
            }
            else
            {
                CircularOrder = new List<string>();
                Hidden = new List<string>();
            }
        }
    }

    [Serializable]
    public sealed class ContextMenuCustomization
    {
        public List<ContextMenuStateOptions> States = new List<ContextMenuStateOptions>();

        public ContextMenuStateOptions For(ContextMenuState state)
        {
            if (States == null) States = new List<ContextMenuStateOptions>();
            var options = States.FirstOrDefault(s => s != null && s.State == state);
            if (options == null)
            {
                var templateState = AdeMarkingMenuManager.LegacyContextState(state);
                var template = States.FirstOrDefault(s => s != null && s.State == templateState);
                List<string> Copy(List<string> value) => value == null ? null : new List<string>(value);
                options = template == null ? new ContextMenuStateOptions { State = state }
                    : new ContextMenuStateOptions
                    {
                        State = state, Hidden = Copy(template.Hidden), VerticalHidden = Copy(template.VerticalHidden),
                        CircularOrder = Copy(template.CircularOrder), VerticalOrder = Copy(template.VerticalOrder)
                    };
                States.Add(options);
            }
            options.HiddenFor(true);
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

        private static readonly string[] NormalSelectedExtraIds = { "mirror-y", "horizontal-cut", "convert-slide" };

        internal static ContextMenuState LegacyContextState(ContextMenuState state)
        {
            if ((int)state >= (int)ContextMenuState.NormalTap && (int)state <= (int)ContextMenuState.NormalTraceSnap) return ContextMenuState.NormalSelected;
            if (state == ContextMenuState.CreateSelectedBasic || state == ContextMenuState.CreateSelectedConvert) return ContextMenuState.CreateSelected;
            return state;
        }

        public static List<ContextMenuState> EditableStates(bool vertical)
        {
            var states = new List<ContextMenuState> { ContextMenuState.Normal, ContextMenuState.Create };
            for (int i = (int)ContextMenuState.NormalTap; i <= (int)ContextMenuState.NormalTraceSnap; i++) states.Add((ContextMenuState)i);
            states.AddRange(new[] { ContextMenuState.CreateSelectedBasic, ContextMenuState.CreateSelectedConvert, ContextMenuState.Operation, ContextMenuState.ArcOptions });
            if (vertical) states.AddRange(new[] { ContextMenuState.ArcSiOptions, ContextMenuState.ArcSoOptions, ContextMenuState.ArcColorOptions });
            return states;
        }

        public static ContextMenuGroup ContextGroupFor(ContextMenuState state)
        {
            if (state == ContextMenuState.Normal) return ContextMenuGroup.NormalUnselected;
            if (state == ContextMenuState.Create || state == ContextMenuState.CreateSelected
                || state == ContextMenuState.CreateSelectedBasic || state == ContextMenuState.CreateSelectedConvert)
                return ContextMenuGroup.ClickToCreate;
            if (state == ContextMenuState.Operation) return ContextMenuGroup.Operation;
            if ((int)state >= (int)ContextMenuState.ArcOptions) return ContextMenuGroup.ArcSubMenus;
            int index = (int)state - (int)ContextMenuState.NormalTap;
            return index >= 0 && index % 2 == 1 ? ContextMenuGroup.NormalSelectedGrid : ContextMenuGroup.NormalSelectedNoGrid;
        }

        public static List<ContextMenuGroup> EditableGroups(bool vertical) => EditableStates(vertical)
            .Select(ContextGroupFor).Distinct().OrderBy(group => (int)group).ToList();

        public static List<ContextMenuState> EditableStates(ContextMenuGroup group, bool vertical) => EditableStates(vertical)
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

        public static string ContextStateTitle(ContextMenuState state)
        {
            switch (state)
            {
                case ContextMenuState.Normal:
                case ContextMenuState.Create: return "未选中";
                case ContextMenuState.CreateSelectedBasic: return "已选中 · 无转Slide";
                case ContextMenuState.CreateSelectedConvert: return "已选中 · 可转Slide";
                case ContextMenuState.Operation: return "取消操作 / 网格";
                case ContextMenuState.ArcOptions: return "Arc 属性";
                case ContextMenuState.ArcSiOptions: return "Si 选项";
                case ContextMenuState.ArcSoOptions: return "So 选项";
                case ContextMenuState.ArcColorOptions: return "更多颜色";
            }
            int index = (int)state - (int)ContextMenuState.NormalTap;
            string[] capabilities = { "Tap / ArcTap", "Hold · 转Slide", "Slide · 上下翻转", "Arc / Hold+Slide", "含黑线 · 水平剪切" };
            return index >= 0 && index < 10 ? capabilities[index / 2] : state.ToString();
        }

        internal static ContextMenuState ResolveContextMenuState(bool create, bool selected, bool flip, bool convert, bool trace, bool snap)
        {
            if (!selected) return create ? ContextMenuState.Create : ContextMenuState.Normal;
            if (create) return convert ? ContextMenuState.CreateSelectedConvert : ContextMenuState.CreateSelectedBasic;
            int capability = trace ? 4 : flip && convert ? 3 : flip ? 2 : convert ? 1 : 0;
            return (ContextMenuState)((int)ContextMenuState.NormalTap + capability * 2 + (snap ? 1 : 0));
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
        public List<MenuChoice> GetMenuChoices(ContextMenuState state, bool vertical)
        {
            if ((int)state >= (int)ContextMenuState.ArcOptions) return GetSubMenuChoices(state, vertical);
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
                int capability = (int)state - (int)ContextMenuState.NormalTap;
                if (capability >= 0 && capability < 10)
                {
                    int kind = capability / 2;
                    choices.RemoveAll(c => c.Id == "snap-time" && capability % 2 == 0
                        || c.Id == "horizontal-cut" && kind != 4
                        || c.Id == "mirror-y" && kind != 2 && kind != 3 && kind != 4
                        || c.Id == "convert-slide" && kind != 1 && kind != 3 && kind != 4);
                }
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
            var options = Customization.For(state);
            var order = vertical ? options.VerticalOrder : options.CircularOrder;
            if (order == null || order.Count == 0)
                order = new List<string>(legacy == ContextMenuState.NormalSelected ? NormalSelectedDefaultOrder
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
                    var hidden = options.HiddenFor(true);
                    var visible = Expand(choices.Where(c => !hidden.Contains(c.Id)))
                        .Where(c => !hidden.Contains(c.Id)).ToList();
                    var legacyVisibleIds = new HashSet<string>(visible.Select(c => c.Id));
                    int next = 0;
                    for (int i = 0; i < expanded.Count; i++)
                        if (legacyVisibleIds.Contains(expanded[i].Id)) expanded[i] = visible[next++];
                    choices = expanded;
                    // Expand once; subsequent visibility changes must not regroup
                    // or overwrite the now independently configurable positions.
                    options.VerticalOrder = choices.Select(c => c.Id).ToList();
                }
            }
            return choices;
        }

        private static List<MenuChoice> SortChoices(List<MenuChoice> choices, List<string> order)
        {
            if (order == null || order.Count == 0) return choices;
            return choices.OrderBy(c => { int n = order.IndexOf(c.Id); return n < 0 ? int.MaxValue : n; }).ToList();
        }

        private List<MenuChoice> GetSubMenuChoices(ContextMenuState state, bool vertical)
        {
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
            var options = Customization.For(state);
            var order = vertical ? options.VerticalOrder : options.CircularOrder;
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

        private MarkingMenuItem[] EffectiveSubMenu(MarkingMenuItem parent, MarkingMenuItem[] items, bool vertical)
        {
            if (items == null || items.Length == 0) return Array.Empty<MarkingMenuItem>();
            if (!vertical) items = ArrangeRingItems(items);
            var state = SubMenuState(parent);
            if (state.HasValue) items = ApplyChoices(items, state.Value, vertical);
            return PruneEmptySubMenuLinks(items, vertical);
        }

        private MarkingMenuItem[] PrepareSubMenu(MarkingMenuItem parent, MarkingMenuItem[] items)
        {
            items = EffectiveSubMenu(parent, items, verticalStyle);
            if (verticalStyle) ConfigureVerticalRows(items);
            return items;
        }

        private MarkingMenuItem[] PruneEmptySubMenuLinks(MarkingMenuItem[] items, bool vertical)
        {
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
                    item.MenuSubmenuEmpty = EffectiveSubMenu(item, children, vertical).Length == 0;
                    // The four vertical split buttons are navigation only. Don't
                    // leave a dead chevron or accidentally confirm its parent action.
                    // Radial Arc remains a usable direct creation action.
                    if (vertical && item.MenuSubmenuEmpty && (item == arcMoreItem
                        || item.name == "ContextMenuSiOptions" || item.name == "ContextMenuSoOptions"
                        || item.name == "ContextMenuArcColors")) continue;
                }
                result.Add(item);
            }
            return result.ToArray();
        }

        private MarkingMenuItem[] ApplyChoices(IEnumerable<MarkingMenuItem> available, ContextMenuState state, bool vertical)
        {
            var items = available.Where(item => item).ToArray();
            var choices = GetMenuChoices(state, vertical);
            var hidden = Customization.For(state).HiddenFor(vertical);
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
            bool vertical = ArcadeComposeManager.Instance.ArcadePreference.VerticalContextMenu;
            var arranged = vertical ? ArrangeVerticalItems(available.ToArray()) : ArrangeRingItems(available.ToArray());
            var result = PruneEmptySubMenuLinks(ApplyChoices(arranged, state, vertical), vertical);
            if (vertical) ConfigureVerticalRows(result);
            return result;
        }
    }
}
