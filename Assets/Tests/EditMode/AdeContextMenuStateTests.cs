using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Arcade.Compose;
using Arcade.Compose.MarkingMenu;
using Arcade.Compose.Operation;
using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

public class AdeContextMenuStateTests
{
    private static ContextMenuLayout Layout(bool vertical, bool grid = false)
        => grid ? ContextMenuLayout.Grid : vertical ? ContextMenuLayout.Vertical : ContextMenuLayout.Circular;

    [Test]
    public void EveryDistinctActionCapabilityHasOnlyOneEditableState()
    {
        var resolve = typeof(AdeMarkingMenuManager).GetMethod("ResolveContextMenuState", BindingFlags.Static | BindingFlags.NonPublic);
        ContextMenuState State(bool create, bool selected, bool flip, bool convert, bool trace, bool snap)
            => (ContextMenuState)resolve.Invoke(null, new object[] { create, selected, flip, convert, trace, snap });
        var root = new HashSet<ContextMenuState> { State(false, false, false, false, false, false), State(true, false, false, false, false, false) };
        foreach (bool snap in new[] { false, true })
        {
            root.Add(State(false, true, false, false, false, snap));
            root.Add(State(false, true, false, true, false, snap));
            root.Add(State(false, true, true, false, false, snap));
            root.Add(State(false, true, true, true, false, snap));
            root.Add(State(false, true, true, true, true, snap));
        }
        root.Add(State(true, true, true, false, false, true));
        root.Add(State(true, true, true, true, true, true));
        root.Add(ContextMenuState.Operation);
        Assert.AreEqual(15, root.Count);
        CollectionAssert.AreEquivalent(root.Append(ContextMenuState.ArcOptions), AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Circular));
        Assert.AreEqual(19, AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Vertical).Distinct().Count());
        Assert.AreEqual(ContextMenuState.NormalTap, State(false, true, false, false, false, false));
        Assert.AreEqual(ContextMenuState.NormalTraceSnap, State(false, true, true, true, true, true));
        Assert.AreEqual(ContextMenuState.CreateSelectedBasic, State(true, true, false, false, false, true));
        foreach (bool vertical in new[] { false, true })
        {
            var groups = AdeMarkingMenuManager.EditableGroups(Layout(vertical));
            Assert.AreEqual(6, groups.Count);
            var grouped = groups.SelectMany(group => AdeMarkingMenuManager.EditableStates(group, Layout(vertical))).ToArray();
            CollectionAssert.AreEquivalent(AdeMarkingMenuManager.EditableStates(Layout(vertical)), grouped);
            Assert.AreEqual(grouped.Length, grouped.Distinct().Count());
            CollectionAssert.AreEqual(new[] { 1, 5, 5, 3, 1, vertical ? 4 : 1 }, groups.Select(group => AdeMarkingMenuManager.EditableStates(group, Layout(vertical)).Count));
            foreach (var group in groups)
            {
                var states = AdeMarkingMenuManager.EditableStates(group, Layout(vertical));
                Assert.AreEqual(states.Count, states.Select(AdeMarkingMenuManager.ContextStateTitle).Distinct().Count());
                Assert.IsTrue(states.All(state => AdeMarkingMenuManager.ContextGroupFor(state) == group));
            }
        }
    }

    [Test]
    public void PersistedStateIdsAndAllCapabilityCombinationsStayStable()
    {
        var stateNames = new[] { "Create", "Normal", "NormalSelected", "CreateSelected",
            "NormalTap", "NormalTapSnap", "NormalHold", "NormalHoldSnap", "NormalSlide", "NormalSlideSnap",
            "NormalArc", "NormalArcSnap", "NormalTrace", "NormalTraceSnap", "CreateSelectedBasic",
            "CreateSelectedConvert", "Operation", "ArcOptions", "ArcSiOptions", "ArcSoOptions", "ArcColorOptions" };
        for (int index = 0; index < stateNames.Length; index++)
            Assert.AreEqual(stateNames[index], Enum.GetName(typeof(ContextMenuState), index));

        var resolve = typeof(AdeMarkingMenuManager).GetMethod("ResolveContextMenuState", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (bool create in new[] { false, true })
        foreach (bool selected in new[] { false, true })
        foreach (bool flip in new[] { false, true })
        foreach (bool convert in new[] { false, true })
        foreach (bool trace in new[] { false, true })
        foreach (bool snap in new[] { false, true })
        {
            int kind = trace ? 4 : flip && convert ? 3 : flip ? 2 : convert ? 1 : 0;
            var expected = !selected ? (create ? ContextMenuState.Create : ContextMenuState.Normal)
                : create ? (convert ? ContextMenuState.CreateSelectedConvert : ContextMenuState.CreateSelectedBasic)
                : (ContextMenuState)(4 + 2 * kind + (snap ? 1 : 0));
            var actual = (ContextMenuState)resolve.Invoke(null, new object[] { create, selected, flip, convert, trace, snap });
            Assert.AreEqual(expected, actual);
        }
        CollectionAssert.AreEqual(AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Circular),
            AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Grid));
        CollectionAssert.AreEqual(AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Circular).Concat(new[]
        {
            ContextMenuState.ArcSiOptions, ContextMenuState.ArcSoOptions, ContextMenuState.ArcColorOptions
        }), AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Vertical));
    }

    [Test]
    public void ExistingPreferencesAreCopiedToNewStatesWithoutSharingMutableLists()
    {
        var custom = new ContextMenuCustomization();
        var original = new ContextMenuStateOptions
        {
            State = ContextMenuState.CreateSelected,
            Hidden = new List<string> { "create-arc", "create-arctap" },
            CircularOrder = new List<string> { "create-arctap", "delete" },
            VerticalOrder = new List<string> { "delete", "create-arctap" },
            GridOrder = new List<string> { "delete", "create-arctap", "grid" }
        };
        custom.States.Add(original);
        var basic = custom.For(ContextMenuState.CreateSelectedBasic);
        var convert = custom.For(ContextMenuState.CreateSelectedConvert);
        CollectionAssert.AreEqual(original.CircularOrder, basic.CircularOrder);
        CollectionAssert.AreEqual(original.VerticalOrder, convert.VerticalOrder);
        CollectionAssert.AreEqual(original.Hidden, basic.Hidden);
        CollectionAssert.AreEqual(original.Hidden, basic.HiddenFor(ContextMenuLayout.Grid));
        CollectionAssert.AreEqual(original.Hidden, convert.HiddenFor(ContextMenuLayout.Grid));
        CollectionAssert.Contains(basic.HiddenFor(ContextMenuLayout.Vertical), "create-arc-options");
        CollectionAssert.Contains(basic.HiddenFor(ContextMenuLayout.Vertical), "create-single-arctap");
        CollectionAssert.AreEqual(original.GridOrder, basic.GridOrder);
        CollectionAssert.AreEqual(original.GridOrder, convert.GridOrder);
        custom.For(ContextMenuState.CreateSelectedBasic, ContextMenuLayout.Grid);
        custom.For(ContextMenuState.CreateSelectedConvert, ContextMenuLayout.Grid);
        basic.Hidden.Remove("create-arc"); basic.GridOrder.Reverse(); basic.HiddenFor(ContextMenuLayout.Vertical).Clear();
        CollectionAssert.Contains(basic.HiddenFor(ContextMenuLayout.Grid), "create-arc");
        basic.HiddenFor(ContextMenuLayout.Grid).Add("grid");
        CollectionAssert.DoesNotContain(convert.HiddenFor(ContextMenuLayout.Grid), "grid");
        CollectionAssert.Contains(convert.Hidden, "create-arc");
        CollectionAssert.Contains(original.Hidden, "create-arc");
        CollectionAssert.AreEqual(original.GridOrder, convert.GridOrder);
        CollectionAssert.AreEqual(new[] { "create-arctap", "delete" }, original.CircularOrder);
        Assert.AreEqual(1, convert.HiddenFor(ContextMenuLayout.Vertical).Count(x => x == "create-arc-options"));
    }

    [Test]
    public void LegacyVisibilityMigratesOnceAndDefaultsResetOnlyTheSelectedStyle()
    {
        const string legacy = "{\"States\":[{\"State\":0,\"Hidden\":[\"create-arc\",\"create-arctap\",\"create-single-arctap\"],\"CircularOrder\":[\"grid\"],\"VerticalOrder\":[\"create-exit\"],\"GridOrder\":[\"create-none\"]}]}";
        var custom = Newtonsoft.Json.JsonConvert.DeserializeObject<ContextMenuCustomization>(legacy);
        var options = custom.For(ContextMenuState.Create);
        var ring = options.HiddenFor(ContextMenuLayout.Circular);
        var vertical = options.HiddenFor(ContextMenuLayout.Vertical);
        var grid = options.HiddenFor(ContextMenuLayout.Grid);
        CollectionAssert.AreEqual(ring, grid);
        CollectionAssert.Contains(vertical, "create-arc-options");
        Assert.AreNotSame(ring, grid);
        Assert.AreNotSame(vertical, grid);
        ring.Remove("create-arc");
        grid.Add("grid");
        vertical.Add("create-hold");
        CollectionAssert.Contains(grid, "create-arc");
        CollectionAssert.DoesNotContain(ring, "grid");
        CollectionAssert.DoesNotContain(grid, "create-hold");
        CollectionAssert.DoesNotContain(vertical, "grid");

        // The captured grid defaults are fully visible; neither the old ring nor
        // vertical settings should be reset when resetting the grid page.
        options.RestoreDefaults(ContextMenuLayout.Grid);
        Assert.IsEmpty(options.GridHidden);
        Assert.IsEmpty(options.GridOrder);
        CollectionAssert.AreEqual(new[] { "grid" }, options.CircularOrder);
        CollectionAssert.AreEqual(new[] { "create-exit" }, options.VerticalOrder);
        CollectionAssert.AreEqual(new[] { "create-arctap", "create-single-arctap" }, options.Hidden);
        CollectionAssert.Contains(options.VerticalHidden, "create-hold");
        options.GridHidden.Add("create-none");
        options.RestoreDefaults(ContextMenuLayout.Circular);
        Assert.IsEmpty(options.Hidden);
        Assert.IsEmpty(options.CircularOrder);
        CollectionAssert.AreEqual(new[] { "create-none" }, options.GridHidden);
        CollectionAssert.Contains(options.VerticalHidden, "create-hold");
        options.RestoreDefaults(ContextMenuLayout.Vertical);
        Assert.IsEmpty(options.VerticalHidden);
        Assert.IsEmpty(options.VerticalOrder);
        CollectionAssert.AreEqual(new[] { "create-none" }, options.GridHidden);

        var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<ContextMenuCustomization>(Newtonsoft.Json.JsonConvert.SerializeObject(custom));
        var persisted = restored.For(ContextMenuState.Create);
        CollectionAssert.AreEqual(new[] { "create-none" }, persisted.HiddenFor(ContextMenuLayout.Grid));
        Assert.IsEmpty(persisted.HiddenFor(ContextMenuLayout.Circular));
        Assert.IsEmpty(persisted.HiddenFor(ContextMenuLayout.Vertical));
        var fresh = restored.For(ContextMenuState.Operation);
        Assert.IsEmpty(fresh.HiddenFor(ContextMenuLayout.Grid));
        Assert.IsEmpty(fresh.HiddenFor(ContextMenuLayout.Circular));
        Assert.IsEmpty(fresh.HiddenFor(ContextMenuLayout.Vertical));
    }

    [Test]
    public void GridOrderUsesIndependentDefaultAndKeepsExistingCustomizations()
    {
        var custom = new ContextMenuCustomization();
        var normal = custom.For(ContextMenuState.Normal);
        var selected = custom.For(ContextMenuState.NormalHold);
        // Reading/editing ring/vertical pages never seeds the grid from ring.
        Assert.IsNull(normal.GridOrder);
        Assert.IsNull(selected.GridOrder);
        normal.CircularOrder.AddRange(new[] { "create-toggle", "grid" });
        selected.CircularOrder.AddRange(new[] { "delete", "copy" });
        custom.For(ContextMenuState.Normal, ContextMenuLayout.Grid);
        custom.For(ContextMenuState.NormalHold, ContextMenuLayout.Grid);
        Assert.IsEmpty(normal.GridOrder);
        Assert.IsEmpty(selected.GridOrder);
        selected.GridOrder.AddRange(new[] { "copy", "grid" });
        normal.CircularOrder.Reverse();
        custom.For(ContextMenuState.Normal, ContextMenuLayout.Grid);
        custom.For(ContextMenuState.NormalHold, ContextMenuLayout.Grid);
        CollectionAssert.AreEqual(new[] { "copy", "grid" }, selected.GridOrder);
        Assert.IsEmpty(normal.GridOrder);
        CollectionAssert.AreEqual(new[] { "delete", "copy" }, selected.CircularOrder);
        // Empty but non-null is an explicit reset to the grid defaults, not a
        // request to snapshot today's customized ring again.
        selected.GridOrder.Clear();
        custom.For(ContextMenuState.NormalHold, ContextMenuLayout.Grid);
        Assert.IsEmpty(selected.GridOrder);
    }

    [Test]
    public void RealMenuSceneCatalogueExposesAllPagesAndAppliesSubmenuOrderAndSafety()
    {
        var scene = EditorSceneManager.OpenScene("Assets/_Scenes/ArcEditor.unity", OpenSceneMode.Additive);
        var restore = new List<Action>();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        T Find<T>() where T : Component => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).First();
        void Singleton<T>(T instance) where T : Component
        {
            var property = typeof(T).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
            object previous = property.GetValue(null);
            property.SetValue(null, instance);
            restore.Add(() => property.SetValue(null, previous));
        }
        MarkingMenuItem Clone(MarkingMenuItem item, string name)
        {
            var result = UnityEngine.Object.Instantiate(item, item.transform.parent);
            result.name = name; result.StartupText = name;
            result.gameObject.SetActive(false);
            return result;
        }
        try
        {
            var manager = Find<AdeMarkingMenuManager>(); Singleton(manager);
            var compose = Find<ArcadeComposeManager>(); Singleton(compose);
            var create = Find<AdeClickToCreate>(); Singleton(create);
            var grid = Find<AdeGridManager>(); Singleton(grid);
            var operation = Find<AdeOperationManager>(); Singleton(operation);
            var copy = Find<AdeCopyOrCutPasteOperation>(); Singleton(copy);
            var mirror = Find<AdeMirrorOperation>(); Singleton(mirror);
            Singleton(Find<AdeTimingSnapOperation>());
            // Runtime-created entries normally supplied in Start; emulate only those entries.
            typeof(AdeCopyOrCutPasteOperation).GetField("horizontalCutItem", fields).SetValue(copy, Clone(copy.CutItem, "Horizontal cut"));
            typeof(AdeMirrorOperation).GetField("verticalEntry", fields).SetValue(mirror, Clone(mirror.Entry, "Vertical mirror"));
            typeof(AdeMirrorOperation).GetField("convertToSlideEntry", fields).SetValue(mirror, Clone(mirror.Entry, "Convert Arc to Slide"));
            create.ClickToCreateItems = create.ClickToCreateItems.Append(Clone(create.ClickToCreateItems[0], "Slide")).ToArray();
            string[] Ids(ContextMenuState state, bool vertical = false, bool gridStyle = false) => manager.GetMenuChoices(state, Layout(vertical, gridStyle)).Select(c => c.Id).ToArray();
            foreach (bool vertical in new[] { false, true })
            foreach (var state in AdeMarkingMenuManager.EditableStates(Layout(vertical)))
            {
                var ids = Ids(state, vertical);
                Assert.IsNotEmpty(ids, state.ToString());
                Assert.AreEqual(ids.Length, ids.Distinct().Count(), state.ToString());
            }
            // Titles must fit both the 320-unit state selector caption and its
            // themed options' narrower text area at the real UI font size.
            var dropdownText = compose.ResolutionDropdown.itemText;
            dropdownText.font = Resources.Load<TMPro.TMP_FontAsset>("AffdataEdit/Fonts/EditorUI SDF");
            Assert.IsNotNull(dropdownText.font);
            dropdownText.fontSize = 24;
            dropdownText.enableAutoSizing = false;
            dropdownText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            var groups = AdeMarkingMenuManager.EditableGroups(ContextMenuLayout.Vertical);
            var titles = groups.Select(AdeMarkingMenuManager.ContextGroupTitle)
                .Concat(AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Vertical).Select(AdeMarkingMenuManager.ContextStateTitle)).ToArray();
            foreach (var title in titles)
                Assert.LessOrEqual(dropdownText.GetPreferredValues(title).x, 262f, title);
            // The real runtime menu catalogue (including Arc properties) has
            // independent factory orders even when ring was edited before grid.
            var configuredFactory = new Dictionary<ContextMenuState, string[]>
            {
                [ContextMenuState.Normal] = new[] { "create-toggle", "grid" },
                [ContextMenuState.Create] = new[] { "grid", "create-single-arctap", "create-arctap", "create-none", "create-exit", "create-tap", "create-hold", "create-arc" },
                [ContextMenuState.NormalTapSnap] = new[] { "grid", "create-toggle", "mirror-x", "cut", "copy", "delete", "snap-time" },
                [ContextMenuState.NormalHold] = new[] { "grid", "convert-slide", "mirror-x", "create-toggle", "delete", "copy", "cut" },
                [ContextMenuState.NormalHoldSnap] = new[] { "grid", "convert-slide", "mirror-x", "create-toggle", "cut", "copy", "delete", "snap-time" },
                [ContextMenuState.NormalSlide] = new[] { "grid", "mirror-y", "mirror-x", "create-toggle", "delete", "copy", "cut" },
                [ContextMenuState.NormalSlideSnap] = new[] { "grid", "create-toggle", "mirror-y", "mirror-x", "cut", "copy", "delete", "snap-time" },
                [ContextMenuState.NormalArcSnap] = new[] { "grid", "mirror-y", "mirror-x", "create-toggle", "cut", "convert-slide", "copy", "delete", "snap-time" },
                [ContextMenuState.NormalTrace] = new[] { "grid", "mirror-y", "horizontal-cut", "create-toggle", "mirror-x", "convert-slide", "cut", "copy", "delete" },
                [ContextMenuState.NormalTraceSnap] = new[] { "grid", "mirror-y", "mirror-x", "convert-slide", "create-toggle", "cut", "horizontal-cut", "copy", "delete", "snap-time" },
                [ContextMenuState.CreateSelectedBasic] = new[] { "grid", "create-single-arctap", "create-arctap", "create-none", "create-exit", "delete", "create-tap", "create-hold", "create-arc" },
                [ContextMenuState.CreateSelectedConvert] = new[] { "grid", "create-single-arctap", "create-arctap", "convert-slide", "create-none", "create-exit", "delete", "create-tap", "create-hold", "create-arc" },
                [ContextMenuState.Operation] = new[] { "grid", "cancel-operation" },
                [ContextMenuState.ArcOptions] = new[] { "submenu-ArcIsVoid", "submenu-S", "submenu-ArcColor", "submenu-SISI", "submenu-SISO", "submenu-SOSI", "submenu-SOSO", "submenu-SI", "submenu-B", "submenu-SO" }
            };
            // The pages without explicitly saved grid order retain their
            // exact previous effective layout, not an inferred radial layout.
            var unchangedSelected = new[] { "grid", "create-toggle", "mirror-y", "horizontal-cut", "convert-slide", "mirror-x", "cut", "copy", "snap-time", "delete" };
            foreach (var state in AdeMarkingMenuManager.EditableStates(ContextMenuLayout.Circular))
            {
                var stateOptions = manager.Customization.For(state);
                var originalCircular = stateOptions.CircularOrder;
                var originalGrid = stateOptions.GridOrder;
                stateOptions.GridOrder = null;
                var stock = Ids(state, gridStyle: true);
                Assert.IsEmpty(stateOptions.HiddenFor(ContextMenuLayout.Grid), state.ToString());
                var expectedFactory = configuredFactory.TryGetValue(state, out var configured)
                    ? configured : unchangedSelected.Where(stock.Contains).ToArray();
                CollectionAssert.AreEqual(expectedFactory, stock, "Captured factory layout: " + state);
                stateOptions.GridOrder = null;
                stateOptions.CircularOrder = Ids(state).Reverse().ToList();
                CollectionAssert.AreEqual(stock, Ids(state, gridStyle: true), state.ToString());
                stateOptions.GridOrder = stock.Reverse().ToList();
                var gridCustom = stateOptions.GridOrder.ToArray();
                stateOptions.CircularOrder.Reverse();
                CollectionAssert.AreEqual(gridCustom, Ids(state, gridStyle: true), state.ToString());
                stateOptions.RestoreDefaults(ContextMenuLayout.Grid);
                CollectionAssert.AreEqual(stock, Ids(state, gridStyle: true), state.ToString());
                stateOptions.CircularOrder = originalCircular;
                stateOptions.GridOrder = originalGrid;
            }
            CollectionAssert.AreEqual(new[] { "grid", "create-toggle" }, Ids(ContextMenuState.Normal));
            CollectionAssert.AreEqual(new[] { "cancel-operation", "grid" }, Ids(ContextMenuState.Operation));
            CollectionAssert.AreEqual(new[] { "cancel-operation", "grid" }, Ids(ContextMenuState.Operation, true));
            CollectionAssert.AreEquivalent(new[] { "grid", "create-toggle", "mirror-x", "cut", "copy", "delete" }, Ids(ContextMenuState.NormalTap));
            CollectionAssert.Contains(Ids(ContextMenuState.NormalTraceSnap), "horizontal-cut");
            CollectionAssert.Contains(Ids(ContextMenuState.NormalTraceSnap), "snap-time");
            Assert.AreEqual(10, Ids(ContextMenuState.ArcOptions).Length);
            Assert.AreEqual(10, Ids(ContextMenuState.ArcOptions, true).Length);
            Assert.AreEqual(2, Ids(ContextMenuState.ArcSiOptions, true).Length);
            Assert.AreEqual(2, Ids(ContextMenuState.ArcSoOptions, true).Length);
            Assert.AreEqual(3, Ids(ContextMenuState.ArcColorOptions, true).Length);
            CollectionAssert.Contains(Ids(ContextMenuState.Create, true), "create-single-arctap");
            CollectionAssert.Contains(Ids(ContextMenuState.Create, true), "create-arc-options");
            CollectionAssert.DoesNotContain(Ids(ContextMenuState.Create), "create-slide");
            CollectionAssert.Contains(Ids(ContextMenuState.Create, true), "create-slide");
            // The old vertical ordering packed only visible entries. Hiding Arc
            // prevented Tap/Hold from being forcibly regrouped across the grid row.
            var migrated = manager.Customization.For(ContextMenuState.Create);
            migrated.VerticalOrder = new List<string> { "create-tap", "grid", "create-hold", "create-arc", "create-arctap", "create-slide", "create-none", "create-exit" };
            migrated.Hidden = new List<string> { "create-arc" };
            migrated.VerticalHidden = null;
            var legacyVisible = manager.GetMenuChoices(ContextMenuState.Create, ContextMenuLayout.Vertical)
                .Where(c => !migrated.HiddenFor(ContextMenuLayout.Vertical).Contains(c.Id)).Select(c => c.Id).ToArray();
            CollectionAssert.AreEqual(new[] { "create-tap", "grid", "create-hold", "create-arctap", "create-single-arctap", "create-slide", "create-none", "create-exit" }, legacyVisible);
            CollectionAssert.Contains(migrated.VerticalOrder, "create-arc-options");
            CollectionAssert.Contains(migrated.VerticalOrder, "create-single-arctap");
            var explicitOrder = migrated.VerticalOrder.ToArray();
            migrated.VerticalHidden.Clear();
            CollectionAssert.AreEqual(explicitOrder, Ids(ContextMenuState.Create, true));

            // Pure navigation links disappear if their descendants are all hidden,
            // and return as soon as one child is re-enabled. The primary Arc action
            // must remain available in all three styles even without any children.
            var prune = typeof(AdeMarkingMenuManager).GetMethod("PruneEmptySubMenuLinks", fields);
            var emptyFlag = typeof(MarkingMenuItem).GetField("MenuSubmenuEmpty", fields);
            MarkingMenuItem[] Prune(IEnumerable<AdeMarkingMenuManager.MenuChoice> entries, bool vertical, bool grid = false)
                => (MarkingMenuItem[])prune.Invoke(manager, new object[] { entries.Select(c => c.Item).ToArray(), Layout(vertical, grid) });
            var arcOptions = manager.GetMenuChoices(ContextMenuState.ArcOptions, ContextMenuLayout.Vertical);
            var si = arcOptions.First(c => c.Item.name == "SI");
            var siLink = arcOptions.First(c => c.Item.name == "ContextMenuSiOptions");
            var siHidden = manager.Customization.For(ContextMenuState.ArcSiOptions).HiddenFor(ContextMenuLayout.Vertical);
            siHidden.AddRange(Ids(ContextMenuState.ArcSiOptions, true));
            var visibleArcOptions = Prune(arcOptions, true);
            CollectionAssert.Contains(visibleArcOptions, si.Item);
            CollectionAssert.DoesNotContain(visibleArcOptions, siLink.Item);
            Assert.IsTrue((bool)emptyFlag.GetValue(siLink.Item));
            var rootChoices = manager.GetMenuChoices(ContextMenuState.Create, ContextMenuLayout.Vertical);
            var arc = rootChoices.First(c => c.Id == "create-arc").Item;
            var arcLink = rootChoices.First(c => c.Id == "create-arc-options").Item;
            manager.Customization.For(ContextMenuState.ArcOptions).HiddenFor(ContextMenuLayout.Vertical).AddRange(arcOptions.Where(c => c.Id != siLink.Id).Select(c => c.Id));
            var visibleRoot = Prune(rootChoices, true);
            CollectionAssert.Contains(visibleRoot, arc);
            CollectionAssert.DoesNotContain(visibleRoot, arcLink);
            siHidden.RemoveAt(0);
            CollectionAssert.Contains(Prune(rootChoices, true), arcLink);
            Assert.IsFalse((bool)emptyFlag.GetValue(siLink.Item));
            Assert.IsFalse((bool)emptyFlag.GetValue(arcLink));

            migrated.Hidden.Clear();
            var radialOptions = manager.Customization.For(ContextMenuState.ArcOptions);
            radialOptions.Hidden.AddRange(Ids(ContextMenuState.ArcOptions));
            var ringRoot = manager.GetMenuChoices(ContextMenuState.Create, ContextMenuLayout.Circular);
            CollectionAssert.Contains(Prune(ringRoot, false), arc);
            Assert.IsTrue((bool)emptyFlag.GetValue(arc));
            CollectionAssert.Contains(Prune(ringRoot, false, true), arc);
            Assert.IsFalse((bool)emptyFlag.GetValue(arc), "Hiding radial children cannot hide grid children");
            radialOptions.HiddenFor(ContextMenuLayout.Grid).AddRange(Ids(ContextMenuState.ArcOptions, gridStyle: true));
            CollectionAssert.Contains(Prune(ringRoot, false, true), arc);
            Assert.IsTrue((bool)emptyFlag.GetValue(arc));
            radialOptions.Hidden.Clear();
            CollectionAssert.Contains(Prune(ringRoot, false), arc);
            Assert.IsFalse((bool)emptyFlag.GetValue(arc));
            CollectionAssert.Contains(Prune(ringRoot, false, true), arc);
            Assert.IsTrue((bool)emptyFlag.GetValue(arc), "Showing radial children cannot show hidden grid children");
            radialOptions.HiddenFor(ContextMenuLayout.Grid).Clear();
            CollectionAssert.Contains(Prune(ringRoot, false, true), arc);
            Assert.IsFalse((bool)emptyFlag.GetValue(arc));

            var choices = manager.GetMenuChoices(ContextMenuState.ArcOptions, ContextMenuLayout.Circular);
            var options = manager.Customization.For(ContextMenuState.ArcOptions);
            options.GridOrder = choices.Select(c => c.Id).Reverse().ToList();
            options.HiddenFor(ContextMenuLayout.Grid).Add(choices[0].Id);
            var apply = typeof(AdeMarkingMenuManager).GetMethod("ApplyChoices", fields);
            var shown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { choices.Select(c => c.Item).ToArray(), ContextMenuState.ArcOptions, ContextMenuLayout.Grid });
            CollectionAssert.AreEqual(choices.Skip(1).Reverse().Select(c => c.Item), shown);
            var ringShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { choices.Select(c => c.Item).ToArray(), ContextMenuState.ArcOptions, ContextMenuLayout.Circular });
            CollectionAssert.AreEqual(choices.Select(c => c.Item), ringShown);
            var cancelChoices = manager.GetMenuChoices(ContextMenuState.Operation, ContextMenuLayout.Circular);
            var operationOptions = manager.Customization.For(ContextMenuState.Operation);
            operationOptions.Hidden.AddRange(cancelChoices.Select(c => c.Id));
            var cancelShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { cancelChoices.Select(c => c.Item).ToArray(), ContextMenuState.Operation, ContextMenuLayout.Circular });
            CollectionAssert.AreEqual(new[] { operation.CancelMenuEntry }, cancelShown);
            var gridCancelShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { cancelChoices.Select(c => c.Item).ToArray(), ContextMenuState.Operation, ContextMenuLayout.Grid });
            CollectionAssert.AreEquivalent(cancelChoices.Select(c => c.Item), gridCancelShown);
            operationOptions.HiddenFor(ContextMenuLayout.Grid).AddRange(cancelChoices.Select(c => c.Id));
            gridCancelShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { cancelChoices.Select(c => c.Item).ToArray(), ContextMenuState.Operation, ContextMenuLayout.Grid });
            CollectionAssert.AreEqual(new[] { operation.CancelMenuEntry }, gridCancelShown);
            var verticalCancelShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { cancelChoices.Select(c => c.Item).ToArray(), ContextMenuState.Operation, ContextMenuLayout.Vertical });
            CollectionAssert.AreEquivalent(cancelChoices.Select(c => c.Item), verticalCancelShown);
            operationOptions.HiddenFor(ContextMenuLayout.Vertical).AddRange(cancelChoices.Select(c => c.Id));
            verticalCancelShown = (MarkingMenuItem[])apply.Invoke(manager, new object[] { cancelChoices.Select(c => c.Item).ToArray(), ContextMenuState.Operation, ContextMenuLayout.Vertical });
            CollectionAssert.AreEqual(new[] { operation.CancelMenuEntry }, verticalCancelShown);
        }
        finally
        {
            foreach (var action in restore.AsEnumerable().Reverse()) action();
            EditorSceneManager.CloseScene(scene, true);
        }
    }
}
