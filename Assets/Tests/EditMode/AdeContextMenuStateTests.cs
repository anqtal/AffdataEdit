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
    private static ContextMenuLayout Layout(bool vertical)
        => vertical ? ContextMenuLayout.Vertical : ContextMenuLayout.Circular;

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
            VerticalOrder = new List<string> { "delete", "create-arctap" }
        };
        custom.States.Add(original);
        var basic = custom.For(ContextMenuState.CreateSelectedBasic);
        var convert = custom.For(ContextMenuState.CreateSelectedConvert);
        CollectionAssert.AreEqual(original.CircularOrder, basic.CircularOrder);
        CollectionAssert.AreEqual(original.VerticalOrder, convert.VerticalOrder);
        CollectionAssert.AreEqual(original.Hidden, basic.Hidden);
        CollectionAssert.Contains(basic.HiddenFor(ContextMenuLayout.Vertical), "create-arc-options");
        CollectionAssert.Contains(basic.HiddenFor(ContextMenuLayout.Vertical), "create-single-arctap");
        basic.Hidden.Remove("create-arc");
        basic.CircularOrder.Reverse();
        basic.VerticalOrder.Clear();
        basic.HiddenFor(ContextMenuLayout.Vertical).Clear();
        CollectionAssert.Contains(convert.HiddenFor(ContextMenuLayout.Vertical), "create-arc");
        CollectionAssert.AreEqual(original.CircularOrder, convert.CircularOrder);
        CollectionAssert.AreEqual(original.VerticalOrder, convert.VerticalOrder);
        CollectionAssert.Contains(convert.Hidden, "create-arc");
        CollectionAssert.Contains(original.Hidden, "create-arc");
        CollectionAssert.AreEqual(new[] { "create-arctap", "delete" }, original.CircularOrder);
        Assert.AreEqual(1, convert.HiddenFor(ContextMenuLayout.Vertical).Count(x => x == "create-arc-options"));
    }

    [Test]
    public void LegacyVisibilityMigratesOnceAndDefaultsResetOnlyTheSelectedStyle()
    {
        const string legacy = "{\"States\":[{\"State\":0,\"Hidden\":[\"create-arc\",\"create-arctap\",\"create-single-arctap\"],\"CircularOrder\":[\"grid\"],\"VerticalOrder\":[\"create-exit\"]}]}";
        var custom = Newtonsoft.Json.JsonConvert.DeserializeObject<ContextMenuCustomization>(legacy);
        var options = custom.For(ContextMenuState.Create);
        var ring = options.HiddenFor(ContextMenuLayout.Circular);
        var vertical = options.HiddenFor(ContextMenuLayout.Vertical);
        CollectionAssert.Contains(vertical, "create-arc-options");
        Assert.AreEqual(1, vertical.Count(id => id == "create-single-arctap"));
        Assert.AreNotSame(ring, vertical);
        ring.Remove("create-arc");
        vertical.Add("create-hold");
        CollectionAssert.Contains(vertical, "create-arc");
        CollectionAssert.DoesNotContain(ring, "create-hold");
        options.RestoreDefaults(ContextMenuLayout.Circular);
        Assert.IsEmpty(options.Hidden);
        Assert.IsEmpty(options.CircularOrder);
        CollectionAssert.Contains(options.VerticalHidden, "create-hold");
        CollectionAssert.AreEqual(new[] { "create-exit" }, options.VerticalOrder);
        options.CircularOrder.Add("create-tap");
        options.Hidden.Add("create-none");
        options.RestoreDefaults(ContextMenuLayout.Vertical);
        Assert.IsEmpty(options.VerticalHidden);
        Assert.IsEmpty(options.VerticalOrder);
        CollectionAssert.AreEqual(new[] { "create-tap" }, options.CircularOrder);

        var restored = Newtonsoft.Json.JsonConvert.DeserializeObject<ContextMenuCustomization>(Newtonsoft.Json.JsonConvert.SerializeObject(custom));
        var persisted = restored.For(ContextMenuState.Create);
        CollectionAssert.AreEqual(new[] { "create-none" }, persisted.HiddenFor(ContextMenuLayout.Circular));
        Assert.IsEmpty(persisted.HiddenFor(ContextMenuLayout.Vertical));
        var fresh = restored.For(ContextMenuState.Operation);
        Assert.IsEmpty(fresh.HiddenFor(ContextMenuLayout.Circular));
        Assert.IsEmpty(fresh.HiddenFor(ContextMenuLayout.Vertical));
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
            string[] Ids(ContextMenuState state, bool vertical = false) => manager.GetMenuChoices(state, Layout(vertical)).Select(c => c.Id).ToArray();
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
            // must remain available in both styles even without any children.
            var prune = typeof(AdeMarkingMenuManager).GetMethod("PruneEmptySubMenuLinks", fields);
            var emptyFlag = typeof(MarkingMenuItem).GetField("MenuSubmenuEmpty", fields);
            MarkingMenuItem[] Prune(IEnumerable<AdeMarkingMenuManager.MenuChoice> entries, bool vertical)
                => (MarkingMenuItem[])prune.Invoke(manager, new object[] { entries.Select(c => c.Item).ToArray(), Layout(vertical) });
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
            CollectionAssert.Contains(Prune(rootChoices, true), arcLink, "Ring visibility cannot hide the vertical menu");
            radialOptions.Hidden.Clear();
            CollectionAssert.Contains(Prune(ringRoot, false), arc);
            Assert.IsFalse((bool)emptyFlag.GetValue(arc));

            var apply = typeof(AdeMarkingMenuManager).GetMethod("ApplyChoices", fields);
            MarkingMenuItem[] Shown(ContextMenuState state, bool vertical)
                => (MarkingMenuItem[])apply.Invoke(manager, new object[] { manager.GetMenuChoices(state, Layout(vertical)).Select(c => c.Item).ToArray(), state, Layout(vertical) });
            var verticalBefore = Shown(ContextMenuState.ArcOptions, true);
            var choices = manager.GetMenuChoices(ContextMenuState.ArcOptions, ContextMenuLayout.Circular);
            radialOptions.CircularOrder = choices.Select(c => c.Id).Reverse().ToList();
            radialOptions.Hidden.Add(choices[0].Id);
            CollectionAssert.AreEqual(choices.Skip(1).Reverse().Select(c => c.Item), Shown(ContextMenuState.ArcOptions, false));
            CollectionAssert.AreEqual(verticalBefore, Shown(ContextMenuState.ArcOptions, true));
            var cancelChoices = manager.GetMenuChoices(ContextMenuState.Operation, ContextMenuLayout.Circular);
            var operationOptions = manager.Customization.For(ContextMenuState.Operation);
            operationOptions.Hidden.AddRange(cancelChoices.Select(c => c.Id));
            CollectionAssert.AreEqual(new[] { operation.CancelMenuEntry }, Shown(ContextMenuState.Operation, false));
            CollectionAssert.AreEquivalent(cancelChoices.Select(c => c.Item), Shown(ContextMenuState.Operation, true));
            operationOptions.HiddenFor(ContextMenuLayout.Vertical).AddRange(cancelChoices.Select(c => c.Id));
            CollectionAssert.AreEqual(new[] { operation.CancelMenuEntry }, Shown(ContextMenuState.Operation, true));
        }
        finally
        {
            foreach (var action in restore.AsEnumerable().Reverse()) action();
            EditorSceneManager.CloseScene(scene, true);
        }
    }
}
