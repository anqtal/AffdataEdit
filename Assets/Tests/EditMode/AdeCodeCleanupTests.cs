using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Arcade.Aff;
using Arcade.Compose;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class AdeCodeCleanupTests
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.NonPublic;

    private static List<T> ListField<T>(object owner, string name) =>
        (List<T>)owner.GetType().GetField(name, InstanceMembers).GetValue(owner);

    private static void SetInstance<T>(T value) where T : MonoBehaviour =>
        typeof(T).GetProperty("Instance").SetValue(null, value);

    [Test]
    public void ChartTimingSnapAndWheelPreserveFirstTieAndBoundaryRules()
    {
        var owner = new GameObject("Timing snap test");
        owner.SetActive(false);
        var previousGame = ArcGameplayManager.Instance;
        try
        {
            var grid = owner.AddComponent<AdeGridManager>();
            var game = owner.AddComponent<ArcGameplayManager>();
            SetInstance(game);
            Assert.That(grid.AttachTiming(200), Is.EqualTo(200));
            Assert.That(grid.AttachScroll(200, -2), Is.EqualTo(100));
            Assert.That(grid.AttachBeatScroll(200, -2), Is.EqualTo(-200));
            Assert.That(grid.AttachMeasureScroll(200, -2), Is.EqualTo(-1400));

            var lines = ListField<BeatlineProperty>(grid, "beatlineTimings");
            var beats = ListField<int>(grid, "beatTimings");
            var measures = ListField<int>(grid, "measureTimings");
            foreach (int timing in new[] { 100, 200, 300 })
            {
                lines.Add(new BeatlineProperty { Timing = timing });
                beats.Add(timing);
                measures.Add(timing);
            }
            Assert.That(grid.AttachTiming(150), Is.EqualTo(100), "Equal distances keep the first line.");
            Assert.That(grid.AttachTiming(151), Is.EqualTo(200));

            var modes = new Func<int, float, int>[] { grid.AttachScroll, grid.AttachBeatScroll, grid.AttachMeasureScroll };
            foreach (var scroll in modes)
            {
                game.IsPlaying = false;
                Assert.That(scroll(150, 1), Is.EqualTo(200));
                Assert.That(scroll(150, -1), Is.EqualTo(100));
                Assert.That(scroll(198, 1), Is.EqualTo(200), "Outside the one millisecond tolerance.");
                Assert.That(scroll(199, 1), Is.EqualTo(300), "Within the one millisecond tolerance.");
                Assert.That(scroll(201, -1), Is.EqualTo(100));
                Assert.That(scroll(200, 0), Is.EqualTo(100), "Preserve the previous direction rule.");
                Assert.That(scroll(80, -1), Is.EqualTo(80));
                Assert.That(scroll(80, 1), Is.EqualTo(100));
                Assert.That(scroll(320, 1), Is.EqualTo(320));
                Assert.That(scroll(320, -1), Is.EqualTo(300));
                game.IsPlaying = true;
                Assert.That(scroll(160, 1), Is.EqualTo(300));
                Assert.That(scroll(160, -1), Is.EqualTo(100));
            }

            // Paste still uses the first line with strictly less than 2 ms exact
            // distance, even if another rounded line is nearer and grid is off.
            lines.Clear();
            lines.Add(new BeatlineProperty { Timing = 100, ExactTiming = 100.9 });
            lines.Add(new BeatlineProperty { Timing = 101, ExactTiming = 101.2 });
            grid.EnableBeatline = false;
            var fixPaste = typeof(AdeGridManager).GetMethod("FixPasteTiming", InstanceMembers);
            Assert.That(fixPaste.Invoke(grid, new object[] { 102 }), Is.EqualTo(100));
            lines[0] = new BeatlineProperty { Timing = 100, ExactTiming = 100 };
            Assert.That(fixPaste.Invoke(grid, new object[] { 102 }), Is.EqualTo(101));
        }
        finally
        {
            SetInstance(previousGame);
            Object.DestroyImmediate(owner);
        }
    }

    [Test]
    public void VerticalSnapPreservesDistanceTieAndVisibilityGates()
    {
        var owner = new GameObject("Vertical snap test");
        owner.SetActive(false);
        var previousGame = ArcGameplayManager.Instance;
        var previousCursor = AdeCursorManager.Instance;
        var previousCamera = ArcCameraManager.Instance;
        try
        {
            var grid = owner.AddComponent<AdeGridManager>();
            var game = owner.AddComponent<ArcGameplayManager>();
            var cursor = owner.AddComponent<AdeCursorManager>();
            var camera = owner.AddComponent<ArcCameraManager>();
            SetInstance(game);
            SetInstance(cursor);
            SetInstance(camera);
            var wall = typeof(AdeCursorManager).GetField("wallPanelEnabled", InstanceMembers);
            wall.SetValue(cursor, true);
            game.Chart = new ArcChart(new RawAffChart());
            grid.EnableVertical = true;
            var xs = ListField<float>(grid, "verticalXPositions");
            var ys = ListField<float>(grid, "verticalYPositions");
            xs.AddRange(new[] { 0f, .25f });
            ys.AddRange(new[] { .5f, 1f });
            Assert.That(grid.AttachVerticalX(.125f), Is.EqualTo(0f));
            Assert.That(grid.AttachVerticalY(.75f), Is.EqualTo(.5f));
            xs.RemoveAt(1);
            Assert.That(grid.AttachVerticalX(.299f), Is.EqualTo(0f));
            Assert.That(grid.AttachVerticalX(.3f), Is.EqualTo(.3f), "The threshold remains strictly less than 0.3.");
            Assert.That(float.IsNaN(grid.AttachVerticalX(float.NaN)), Is.True);

            grid.EnableVertical = false;
            Assert.That(grid.AttachVerticalX(.1f), Is.EqualTo(.1f));
            grid.EnableVertical = true;
            wall.SetValue(cursor, false);
            Assert.That(grid.AttachVerticalX(.1f), Is.EqualTo(.1f));
            wall.SetValue(cursor, true);
            game.Chart = null;
            Assert.That(grid.AttachVerticalX(.1f), Is.EqualTo(.1f));
            game.Chart = new ArcChart(new RawAffChart());
            xs.Clear();
            Assert.That(grid.AttachVerticalX(.1f), Is.EqualTo(.1f));

            var setAxis = typeof(AdeGridManager).GetMethod("SetAxisPositions", InstanceMembers);
            setAxis.Invoke(grid, new object[] { true, new List<float> { 0, 1 } });
            setAxis.Invoke(grid, new object[] { false, new List<float> { 0, 1 } });
            camera.EnwidenRatio = 1;
            Assert.That(grid.AttachVerticalX(1.21f), Is.EqualTo(1.25f));
            Assert.That(grid.AttachVerticalY(1.6f), Is.EqualTo(1.61f).Within(.00001f));
            camera.EnwidenRatio = 0;
            Assert.That(grid.AttachVerticalX(1.21f), Is.EqualTo(1f));
            Assert.That(grid.AttachVerticalY(1.6f), Is.EqualTo(1.6f));
        }
        finally
        {
            SetInstance(previousGame);
            SetInstance(previousCursor);
            SetInstance(previousCamera);
            Object.DestroyImmediate(owner);
        }
    }

    [Test]
    public void ReselectFixedTrackUsesLaneBoundsNotHoldTiming()
    {
        var owner = new GameObject("Short Hold track test");
        owner.SetActive(false);
        var previousGame = ArcGameplayManager.Instance;
        var previousTiming = ArcTimingManager.Instance;
        try
        {
            var game = owner.AddComponent<ArcGameplayManager>();
            var timing = owner.AddComponent<ArcTimingManager>();
            SetInstance(game);
            SetInstance(timing);
            game.Chart = new ArcChart(new RawAffChart()) { TimingPointDensityFactor = 1 };
            timing.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
            var hold = new ArcHold { Timing = 0, EndTiming = 3, Track = 1 };
            var preview = (ArcHold)hold.Clone();
            var update = typeof(AdeValueEditor).GetMethod("TryUpdateReselectedTrack", StaticMembers);
            foreach (int lane in new[] { 4, 5, 0 })
            {
                Assert.That(update.Invoke(null, new object[] { hold, preview, lane }), Is.True);
                Assert.That(hold.Track, Is.EqualTo(lane));
                Assert.That(preview.Track, Is.EqualTo(lane));
                Assert.That(hold.Timing, Is.Zero);
                Assert.That(hold.EndTiming, Is.EqualTo(3));
                Assert.That(preview.Timing, Is.Zero);
                Assert.That(preview.EndTiming, Is.EqualTo(3));
            }
            Assert.That(update.Invoke(null, new object[] { hold, preview, -1 }), Is.False);
            Assert.That(update.Invoke(null, new object[] { hold, preview, 6 }), Is.False);
            Assert.That(hold.Track, Is.Zero);
            Assert.That(preview.Track, Is.Zero);
        }
        finally
        {
            SetInstance(previousGame);
            SetInstance(previousTiming);
            Object.DestroyImmediate(owner);
        }
    }

    [Test]
    public void FieldSummaryStillHidesUnsupportedSelectionAfterMixedValues()
    {
        var summarize = typeof(AdeValueEditor).GetMethod("TrySummarizeField", StaticMembers).MakeGenericMethod(typeof(int?));
        int valueReads = 0;
        Func<ArcNote, bool> supports = note => note is ArcHold;
        Func<ArcNote, int?> value = note =>
        {
            valueReads++;
            return ((ArcHold)note).EndTiming;
        };
        var notes = new List<ArcNote> { new ArcHold { EndTiming = 10 }, new ArcHold { EndTiming = 10 } };
        object[] args = { notes, supports, value, null, null };
        Assert.That(summarize.Invoke(null, args), Is.True);
        Assert.That(args[4], Is.EqualTo(10));
        notes[1] = new ArcHold { EndTiming = 20 };
        notes.Add(new ArcHold { EndTiming = 30 });
        valueReads = 0;
        Assert.That(summarize.Invoke(null, args), Is.True);
        Assert.That(args[4], Is.Null);
        Assert.That(valueReads, Is.EqualTo(2), "Once mixed, later values need not be read.");
        notes.Add(new ArcTap());
        valueReads = 0;
        Assert.That(summarize.Invoke(null, args), Is.False);
        Assert.That(valueReads, Is.EqualTo(2));
        notes.Clear();
        Assert.That(summarize.Invoke(null, args), Is.True);
        Assert.That(args[4], Is.Null, "Preserve empty extension-row summary while the panel itself is hidden.");
    }

    [Test]
    public void ReselectionFactorySuppliesItsOwnCancellationTokenAndTask()
    {
        var create = typeof(AdeValueEditor).GetMethod("CreateReselectionOperation", StaticMembers);
        CancellationToken received = default;
        int started = 0;
        var task = new UniTaskCompletionSource();
        Func<CancellationToken, UniTask> start = token =>
        {
            received = token;
            started++;
            token.Register(() => task.TrySetCanceled(token));
            return task.Task;
        };
        var operation = (AdeOngoingOperation)create.Invoke(null, new object[] { start });
        using (operation.cancellation)
        {
            Assert.That(started, Is.EqualTo(1));
            Assert.That(received, Is.EqualTo(operation.cancellation.Token));
            Assert.That(operation.task.Status, Is.EqualTo(UniTaskStatus.Pending));
            operation.cancellation.Cancel();
            Assert.That(operation.task.Status, Is.EqualTo(UniTaskStatus.Canceled));
        }
    }

    [Test]
    public void NamedMissingTrackFallsBackAndExistingTrackStillRepeats()
    {
        var owner = new GameObject("Skin fallback test");
        owner.SetActive(false);
        string folder = Path.Combine(Path.GetTempPath(), "AE-SkinCleanup-" + Guid.NewGuid().ToString("N"));
        string trackFolder = Path.Combine(folder, "Playfield", "Track", "TrackBase");
        string file = Path.Combine(trackFolder, "present.png");
        var host = owner.AddComponent<AdeSkinHost>();
        var objects = ListField<Object>(host, "externalSkinDataObjects");
        var fallbackTexture = new Texture2D(8, 8);
        var fallbackSprite = Sprite.Create(fallbackTexture, new Rect(0, 0, 8, 8), Vector2.zero);
        try
        {
            typeof(AdeSkinHost).GetField("skinFolder", InstanceMembers).SetValue(host, folder);
            var fallback = new AdeSkinHost.ThemeSideData
            {
                Track = new AdeSkinHost.Labelled<Sprite> { value = fallbackSprite, label = "<internal:light>" },
                TrackExtra = new AdeSkinHost.Labelled<Sprite> { value = fallbackSprite, label = "<fallback>" }
            };
            var spec = new AdeSkinHost.ThemeSideDataSpec { track = "missing", trackExtra = "missing-extra" };
            var load = typeof(AdeSkinHost).GetMethod("LoadThemeSideData", InstanceMembers);
            var result = (AdeSkinHost.ThemeSideData)load.Invoke(host, new object[] { spec, fallback });
            Assert.That(result.Track.value, Is.SameAs(fallbackSprite));
            Assert.That(result.Track.label, Is.EqualTo("<internal:light>"));
            Assert.That(result.TrackExtra.value, Is.SameAs(fallbackSprite));
            Assert.That(result.TrackExtra.label, Is.EqualTo("<fallback>"));
            Assert.That(objects.Count, Is.Zero);

            Directory.CreateDirectory(trackFolder);
            File.WriteAllBytes(file, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAEUlEQVR4nGMQSLiAFTEMLQkAEplQAdr952YAAAAASUVORK5CYII="));
            spec.track = "present";
            result = (AdeSkinHost.ThemeSideData)load.Invoke(host, new object[] { spec, fallback });
            Assert.That(result.Track.value, Is.Not.SameAs(fallbackSprite));
            Assert.That(result.Track.value.texture.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
            Assert.That(result.Track.value.pivot, Is.EqualTo(new Vector2(4, 0)));
            Assert.That(result.Track.label, Is.EqualTo(file));
            Assert.That(result.TrackExtra.value, Is.SameAs(fallbackSprite));
            Assert.That(objects.Count, Is.EqualTo(2));
            Assert.That(objects[0], Is.SameAs(result.Track.value.texture));
            Assert.That(objects[1], Is.SameAs(result.Track.value));

            // The four typed loaders must use the same source labels and owned
            // texture/sprite order, with their distinct pivots and sliced border.
            var spriteLoader = typeof(AdeSkinHost).GetMethod("LoadLabelledSprite", InstanceMembers);
            var pivotLoader = typeof(AdeSkinHost).GetMethod("LoadLabelledPivotSprite", InstanceMembers);
            var sliceLoader = typeof(AdeSkinHost).GetMethod("LoadLabelled9SliceSprite", InstanceMembers);
            var textureLoader = typeof(AdeSkinHost).GetMethod("LoadLabelledTexture", InstanceMembers);
            var missing = Path.Combine(trackFolder, "absent.png");
            Assert.That(((AdeSkinHost.Labelled<Sprite>)spriteLoader.Invoke(host, new object[] { missing, fallbackSprite })).value, Is.SameAs(fallbackSprite));
            Assert.That(((AdeSkinHost.Labelled<Texture2D>)textureLoader.Invoke(host, new object[] { missing, fallbackTexture })).label, Is.EqualTo("<internal>"));
            Assert.That(objects.Count, Is.EqualTo(2));
            var normal = (AdeSkinHost.Labelled<Sprite>)spriteLoader.Invoke(host, new object[] { file, fallbackSprite });
            var pivot = (AdeSkinHost.Labelled<Sprite>)pivotLoader.Invoke(host, new object[] { file, Vector2.zero, fallbackSprite });
            var border = new Vector4(1, 2, 3, 0);
            var sliced = (AdeSkinHost.Labelled<Sprite>)sliceLoader.Invoke(host, new object[] { file, border, fallbackSprite });
            var texture = (AdeSkinHost.Labelled<Texture2D>)textureLoader.Invoke(host, new object[] { file, fallbackTexture });
            Assert.That(normal.label, Is.EqualTo(file));
            Assert.That(normal.value.pivot, Is.EqualTo(new Vector2(4, 4)));
            Assert.That(pivot.value.pivot, Is.EqualTo(Vector2.zero));
            Assert.That(sliced.value.border, Is.EqualTo(border));
            Assert.That(texture.label, Is.EqualTo(file));
            Assert.That(texture.value.width, Is.EqualTo(8));
            Assert.That(objects.Count, Is.EqualTo(9));
            Assert.That(objects[2], Is.SameAs(normal.value.texture));
            Assert.That(objects[3], Is.SameAs(normal.value));
            Assert.That(objects[4], Is.SameAs(pivot.value.texture));
            Assert.That(objects[5], Is.SameAs(pivot.value));
            Assert.That(objects[6], Is.SameAs(sliced.value.texture));
            Assert.That(objects[7], Is.SameAs(sliced.value));
            Assert.That(objects[8], Is.SameAs(texture.value));
        }
        finally
        {
            foreach (var obj in objects) Object.DestroyImmediate(obj);
            objects.Clear();
            Object.DestroyImmediate(fallbackSprite);
            Object.DestroyImmediate(fallbackTexture);
            Object.DestroyImmediate(owner);
            if (File.Exists(file)) File.Delete(file);
            for (string directory = trackFolder; directory.StartsWith(folder, StringComparison.Ordinal); directory = Path.GetDirectoryName(directory))
                if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }
}
