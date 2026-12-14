using System.Collections.Generic;
using System.Reflection;
using Arcade.Compose;
using Arcade.Compose.MarkingMenu;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

public class AdeGridContextMenuTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void GridLayoutFitsCornersAndRestrictedBoundsWithoutOverlappingOrReordering()
    {
        var calculate = typeof(AdeMarkingMenuManager).GetMethod("CalculateGridTilePositions", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(calculate);
        foreach (var bounds in new[] { new Rect(180, 80, 1440, 840), new Rect(310, 80, 160, 650), new Rect(50, 110, 260, 108) })
        foreach (var origin in new[] { bounds.min, bounds.max, new Vector2(bounds.xMax, bounds.yMin), new Vector2(bounds.xMin, bounds.yMax), bounds.center })
        for (int count = 0; count <= 18; count++)
        {
            // Call the exact production calculator, without opening a UI or Unity window.
            var args = new object[] { bounds, origin, count, 120f, 0f };
            var positions = (Vector2[])calculate.Invoke(null, args);
            float size = (float)args[4];
            Assert.That(positions.Length, Is.EqualTo(count));
            if (count == 0) { Assert.That(size, Is.EqualTo(0f)); continue; }
            Assert.That(size, Is.GreaterThan(0f).And.LessThanOrEqualTo(120f));
            for (int i = 0; i < count; i++)
            {
                var tile = new Rect(positions[i] - Vector2.one * size / 2, Vector2.one * size);
                Assert.That(tile.xMin, Is.GreaterThanOrEqualTo(bounds.xMin - .01f));
                Assert.That(tile.yMin, Is.GreaterThanOrEqualTo(bounds.yMin - .01f));
                Assert.That(tile.xMax, Is.LessThanOrEqualTo(bounds.xMax + .01f));
                Assert.That(tile.yMax, Is.LessThanOrEqualTo(bounds.yMax + .01f));
                for (int j = 0; j < i; j++)
                {
                    var previous = new Rect(positions[j] - Vector2.one * size / 2, Vector2.one * size);
                    Assert.IsFalse(tile.Overlaps(previous), $"Tiles {i} and {j} overlap for {count} items");
                }
                if (i == 0) continue;
                if (Mathf.Approximately(positions[i].y, positions[i - 1].y))
                    Assert.Greater(positions[i].x, positions[i - 1].x);
                else
                {
                    Assert.Less(positions[i].y, positions[i - 1].y);
                }
            }
        }
    }

    [Test]
    public void GridCentresOnOpeningPointerWithEmptyCellAndBalancedOpposites()
    {
        var calculate = typeof(AdeMarkingMenuManager).GetMethod("CalculateGridTilePositions", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(calculate);
        var bounds = new Rect(180, 80, 1440, 840);
        var origin = new Vector2(720, 530);
        for (int count = 1; count <= 18; count++)
        {
            var args = new object[] { bounds, origin, count, 96f, 0f };
            var positions = (Vector2[])calculate.Invoke(null, args);
            float size = (float)args[4];
            Assert.AreEqual(96f, size);
            const float gap = 8;
            float pitch = size + gap;
            foreach (var position in positions)
            {
                var offset = (position - origin) / pitch;
                Assert.That(offset.x, Is.EqualTo(Mathf.Round(offset.x)).Within(.001f));
                Assert.That(offset.y, Is.EqualTo(Mathf.Round(offset.y)).Within(.001f));
                Assert.IsFalse(new Rect(position - Vector2.one * size / 2, Vector2.one * size).Contains(origin),
                    "The pointer must occupy a genuinely empty centre cell");
                if (count <= 8)
                {
                    Assert.LessOrEqual(Mathf.Abs(offset.x), 1.001f);
                    Assert.LessOrEqual(Mathf.Abs(offset.y), 1.001f);
                }
                if (count % 2 == 0)
                {
                    var opposite = origin * 2 - position;
                    Assert.IsTrue(System.Array.Exists(positions, p => Vector2.Distance(p, opposite) < .001f),
                        "Even counts should occupy balanced opposite slots");
                }
            }
        }
    }

    [Test]
    public void GridAtEdgesKeepsItsShapeSizeAndOrderAndOnlyTranslates()
    {
        var calculate = typeof(AdeMarkingMenuManager).GetMethod("CalculateGridTilePositions", BindingFlags.Static | BindingFlags.NonPublic);
        // Adaptation to an actually small viewport is allowed, but must give
        // identical geometry independent of the opening point in that viewport.
        foreach (var bounds in new[] { new Rect(180, 80, 1440, 840), new Rect(310, 80, 160, 650), new Rect(50, 110, 260, 108) })
        for (int count = 1; count <= 18; count++)
        {
            var centreArgs = new object[] { bounds, bounds.center, count, 96f, 0f };
            var centrePositions = (Vector2[])calculate.Invoke(null, centreArgs);
            float size = (float)centreArgs[4];
            foreach (var origin in new[] { bounds.min, bounds.max, new Vector2(bounds.xMin + 68, bounds.center.y),
                                            new Vector2(bounds.xMax - 68, bounds.center.y) })
            {
                var args = new object[] { bounds, origin, count, 96f, 0f };
                var positions = (Vector2[])calculate.Invoke(null, args);
                Assert.That((float)args[4], Is.EqualTo(size));
                Vector2 translation = positions[0] - centrePositions[0];
                for (int i = 0; i < count; i++)
                    Assert.That(Vector2.Distance(positions[i] - centrePositions[i], translation), Is.LessThan(.001f),
                        "Edge handling must translate every tile together, never change shape or order");
            }
        }
        var installedArgs = new object[] { new Rect(180, 80, 1440, 840), new Vector2(248, 500), 2, 96f, 0f };
        var installedPositions = (Vector2[])calculate.Invoke(null, installedArgs);
        Assert.That((float)installedArgs[4], Is.EqualTo(96f));
        // Preserve the installed left-edge geometry, rather than verticalising
        // or shrinking these two tiles merely to keep the origin in the gap.
        Assert.That(installedPositions[0], Is.EqualTo(new Vector2(228, 500)));
        Assert.That(installedPositions[1], Is.EqualTo(new Vector2(436, 500)));
    }

    [Test]
    public void GridOriginIsNeutralButAnyPhysicalPixelMovementArmsWithoutAnExtraFrame()
    {
        var previousMouse = Mouse.current;
        var mouse = InputSystem.AddDevice<Mouse>();
        var owner = new GameObject("Grid gate test");
        owner.SetActive(false);
        try
        {
            // This is a virtual test device only; never move or inject into the OS mouse.
            mouse.MakeCurrent();
            var manager = owner.AddComponent<AdeMarkingMenuManager>();
            var type = typeof(AdeMarkingMenuManager);
            var style = type.GetField("menuLayout", PrivateInstance);
            var origin = type.GetField("gridPointerOrigin", PrivateInstance);
            var armed = type.GetProperty("GridPointerArmed", PrivateInstance);
            var reset = type.GetMethod("ResetGridPointerGate", PrivateInstance);
            style.SetValue(manager, ContextMenuLayout.Grid);
            Vector2 pointer = mouse.position.ReadValue();
            bool Armed() => (bool)armed.GetValue(manager);
            void Displacement(float distance) => origin.SetValue(manager, pointer - new Vector2(distance, 0));
            reset.Invoke(manager, null);
            Assert.IsFalse(Armed());
            Displacement(0); Assert.IsFalse(Armed());
            Displacement(.25f); Assert.IsTrue(Armed(), "No residual movement threshold");
            Displacement(1); Assert.IsTrue(Armed(), "One pixel is eligible in this frame");
            Displacement(-1); Assert.IsTrue(Armed());
            Displacement(0); Assert.IsFalse(Armed(), "Returning exactly to the opening point cancels");
            Displacement(1); Assert.IsTrue(Armed());
            reset.Invoke(manager, null); Assert.IsFalse(Armed(), "A replacement page has its own neutral origin");
            style.SetValue(manager, ContextMenuLayout.Circular);
            Assert.IsTrue(Armed(), "Existing ring and vertical modes are not grid-gated");
        }
        finally
        {
            Object.DestroyImmediate(owner);
            InputSystem.RemoveDevice(mouse);
            if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        }
    }

    [Test]
    public void CoveredOpeningTileCanSelectAfterOnePixelAndUsesExactlyTheRingDwellThreshold()
    {
        var previousMouse = Mouse.current;
        var mouse = InputSystem.AddDevice<Mouse>();
        var owner = new GameObject("Grid gate test");
        owner.SetActive(false);
        var singleton = typeof(AdeMarkingMenuManager).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
        object oldInstance = singleton.GetValue(null);
        try
        {
            mouse.MakeCurrent();
            var manager = owner.AddComponent<AdeMarkingMenuManager>();
            singleton.SetValue(null, manager);
            var managerType = typeof(AdeMarkingMenuManager);
            var itemType = typeof(MarkingMenuItem);
            var managerStyle = managerType.GetField("menuLayout", PrivateInstance);
            var itemStyle = itemType.GetField("menuLayout", PrivateInstance);
            var origin = managerType.GetField("gridPointerOrigin", PrivateInstance);
            var reset = managerType.GetMethod("ResetGridPointerGate", PrivateInstance);
            var canSelect = managerType.GetMethod("CanGridPointerSelect", PrivateInstance);
            var rawHover = itemType.GetProperty("PointerInItem", BindingFlags.Instance | BindingFlags.Public);
            var highlight = itemType.GetProperty("PointerHighlighted", PrivateInstance);
            var dwell = itemType.GetField("pointerInItemTiming", PrivateInstance);
            var tileObject = new GameObject("Grid tile", typeof(RectTransform));
            tileObject.transform.SetParent(owner.transform, false);
            var tile = tileObject.AddComponent<MarkingMenuItem>();

            bool CanSelect() => (bool)canSelect.Invoke(manager, new object[] { tile });
            bool Highlighted() => (bool)highlight.GetValue(tile);
            managerStyle.SetValue(manager, ContextMenuLayout.Grid);
            itemStyle.SetValue(tile, ContextMenuLayout.Grid);
            // Simulate the pointer staying within the same tile that overlaps
            // the page's opening point, without injecting any OS input.
            rawHover.SetValue(tile, true);
            reset.Invoke(manager, null);
            dwell.SetValue(tile, 1f);
            Assert.IsFalse(CanSelect());
            Assert.IsFalse(Highlighted());
            Assert.IsFalse(tile.PointerHangOver);

            origin.SetValue(manager, mouse.position.ReadValue() - Vector2.right);
            dwell.SetValue(tile, 0f);
            Assert.IsTrue(CanSelect(), "One pixel is enough while still inside the very same tile");
            Assert.IsTrue(Highlighted(), "The tile looks selectable immediately");
            Assert.IsFalse(tile.PointerHangOver, "Submenus retain the regular dwell");

            Assert.That(tile.EnterTimeThreshold, Is.EqualTo(.4f));
            foreach (bool grid in new[] { true, false })
            {
                managerStyle.SetValue(manager, grid ? ContextMenuLayout.Grid : ContextMenuLayout.Circular);
                itemStyle.SetValue(tile, grid ? ContextMenuLayout.Grid : ContextMenuLayout.Circular);
                Assert.IsTrue(CanSelect());
                Assert.IsTrue(Highlighted());
                dwell.SetValue(tile, .399f);
                Assert.IsFalse(tile.PointerHangOver);
                dwell.SetValue(tile, .401f);
                Assert.IsTrue(tile.PointerHangOver, "Both marking menus use the same 400ms dwell");
            }

            managerStyle.SetValue(manager, ContextMenuLayout.Grid);
            itemStyle.SetValue(tile, ContextMenuLayout.Grid);
            reset.Invoke(manager, null);
            Assert.IsFalse(CanSelect());
            Assert.IsFalse(Highlighted());
            Assert.IsFalse(tile.PointerHangOver);
        }
        finally
        {
            Object.DestroyImmediate(owner);
            singleton.SetValue(null, oldInstance);
            InputSystem.RemoveDevice(mouse);
            if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        }
    }

    [Test]
    public void GridStyleAndOrderPreserveLegacyPreferencesAndRemainIndependent()
    {
        Assert.AreEqual(0, JsonConvert.DeserializeObject<ArcadePreference>("{}").ContextMenuStyle);
        Assert.AreEqual(1, JsonConvert.DeserializeObject<ArcadePreference>("{\"VerticalContextMenu\":true}").ContextMenuStyle);
        Assert.AreEqual(2, JsonConvert.DeserializeObject<ArcadePreference>("{\"VerticalContextMenu\":true,\"GridContextMenu\":true}").ContextMenuStyle);
        var preference = JsonConvert.DeserializeObject<ArcadePreference>("{\"VerticalContextMenu\":true,\"GridContextMenu\":true}");
        Assert.AreEqual(ContextMenuLayout.Grid, preference.MenuLayout);
        foreach (ContextMenuLayout layout in System.Enum.GetValues(typeof(ContextMenuLayout)))
        {
            preference.MenuLayout = layout;
            var json = Newtonsoft.Json.Linq.JObject.Parse(JsonConvert.SerializeObject(preference));
            Assert.AreEqual(layout == ContextMenuLayout.Vertical, (bool)json["VerticalContextMenu"]);
            Assert.AreEqual(layout == ContextMenuLayout.Grid, (bool)json["GridContextMenu"]);
            Assert.IsNull(json["MenuLayout"], "No new serialized style key");
            Assert.AreEqual(layout, JsonConvert.DeserializeObject<ArcadePreference>(json.ToString()).MenuLayout);
        }
        var options = new ContextMenuStateOptions { CircularOrder = new List<string> { "grid", "copy" } };
        options.EnsureGridOrder();
        CollectionAssert.IsEmpty(options.GridOrder, "New grid order must use its own factory default, never copy the ring");
        Assert.AreNotSame(options.CircularOrder, options.GridOrder);
        options.GridOrder.AddRange(new[] { "copy", "grid" });
        options.EnsureGridOrder();
        CollectionAssert.AreEqual(new[] { "copy", "grid" }, options.GridOrder);
        CollectionAssert.AreEqual(new[] { "grid", "copy" }, options.CircularOrder);
        var restored = JsonConvert.DeserializeObject<ContextMenuStateOptions>(JsonConvert.SerializeObject(options));
        restored.EnsureGridOrder();
        CollectionAssert.AreEqual(options.GridOrder, restored.GridOrder);
        CollectionAssert.AreEqual(options.CircularOrder, restored.CircularOrder);
    }
}
