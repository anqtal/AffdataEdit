using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Arcade.Audio;
using Arcade.Compose;
using Arcade.Compose.Editing;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

public class ArcEffectBindingTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly List<GameObject> owners = new List<GameObject>();
    private readonly List<Action> restore = new List<Action>();
    private ArcEffectManager effects;
    private Type visualType;
    private MethodInfo setEffect;

    private T Inactive<T>() where T : Component
    {
        var owner = new GameObject(typeof(T).Name + " effect rule check");
        owner.SetActive(false);
        owners.Add(owner);
        return owner.AddComponent<T>();
    }

    private void Singleton<T>(T value) where T : Component
    {
        var field = typeof(T).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        object previous = field.GetValue(null);
        field.SetValue(null, value);
        restore.Add(() => field.SetValue(null, previous));
    }

    [SetUp]
    public void SetUp()
    {
        effects = Inactive<ArcEffectManager>();
        Singleton(effects);
        var arcs = Inactive<ArcArcManager>();
        Singleton(arcs);
        var skin = Inactive<ArcArcRenderer>();
        var template = Inactive<ArcLongNoteEffect>();
        skin.JudgeEffect = template;
        effects.HoldNoteEffects[0] = template;
        // New anchors live beneath this fixture, so teardown also releases the registry entries.
        template.transform.SetParent(effects.transform, false);
        arcs.ArcNotePrefab = skin.gameObject;
        visualType = typeof(ArcArcManager).Assembly.GetType("Arcade.Gameplay.ArcArcVisual", true);
        setEffect = typeof(ArcEffectManager).GetMethod("SetArcEffect", Members);
    }

    [TearDown]
    public void TearDown()
    {
        // These edit-mode fixtures stay inactive, so Unity need not call
        // OnDisable/OnDestroy on their synthetic anchors. Remove only the
        // registry entries owned by this fixture before destroying its objects.
        if (effects)
        {
            var active = (List<ArcLongNoteEffect>)typeof(ArcLongNoteEffect)
                .GetField("activeEffects", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            active.RemoveAll(effect => effect && effect.transform.IsChildOf(effects.transform));
        }
        for (int i = owners.Count - 1; i >= 0; i--)
            if (owners[i]) Object.DestroyImmediate(owners[i]);
        for (int i = restore.Count - 1; i >= 0; i--) restore[i]();
        owners.Clear();
        restore.Clear();
    }

    private object Visual(ArcArc note)
    {
        note.LineType = ArcLineType.FalseNotVoid;
        object visual = Activator.CreateInstance(visualType, true);
        visualType.GetField("arc", Members).SetValue(visual, note);
        return visual;
    }

    private void Report(object visual, bool enable) => setEffect.Invoke(effects, new[] { visual, (object)0, enable });
    private IDictionary States => (IDictionary)typeof(ArcEffectManager).GetField("arcEffects", Members).GetValue(effects);
    private ArcLongNoteEffect Anchor => (ArcLongNoteEffect)States[0].GetType().GetField("Effect", Members).GetValue(States[0]);
    private object Target => typeof(ArcLongNoteEffect).GetProperty("FollowTarget", Members).GetValue(Anchor);

    private ArcGameplayManager ContactPlayback()
    {
        var game = Inactive<ArcGameplayManager>();
        Singleton(game);
        game.Auto = game.IsPlaying = true;
        var timing = Inactive<ArcTimingManager>();
        Singleton(timing);
        timing.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
        return game;
    }

    private void Frame(ArcGameplayManager game, int time)
    {
        typeof(ArcGameplayManager).GetField("audioTiming", Members).SetValue(game, time / 1000f);
        typeof(ArcArcManager).GetMethod("Update", Members).Invoke(ArcArcManager.Instance, null);
    }

    [TestCase(22u)]
    [TestCase(851u)]
    public void ArcContactFollowsRadiusAndShrinksToCommonDiameter(uint seed)
    {
        ContactPlayback();
        var root = new GameObject("Particle motion check");
        var pool = root.AddComponent<ArcLongNoteParticlePool>();
        var instance = pool.Acquire(0, true);
        try
        {
            var ps = instance.Particles;
            var main = ps.main;
            main.prewarm = false;
            var emission = ps.emission;
            emission.enabled = false;
            ps.randomSeed = seed;
            ps.Play();
            ps.Emit(1);
            var sample = new ParticleSystem.Particle[1];
            Assert.That(ps.GetParticles(sample), Is.EqualTo(1));
            float diameter = sample[0].GetCurrentSize(ps);
            Assert.That(diameter, Is.InRange(170f, 206f));
            float startAngle = Mathf.Atan2(sample[0].position.y, sample[0].position.x) * Mathf.Rad2Deg;
            Assert.That(startAngle, Is.InRange(108.99f, 147.01f));
            float lastAngle = startAngle, lastStep = 0;
            for (int i = 1; i <= 4; i++)
            {
                ps.Simulate(.12f, false, false, true);
                Assert.That(ps.GetParticles(sample), Is.EqualTo(1));
                Vector3 position = sample[0].position;
                float age = 1f - sample[0].remainingLifetime / sample[0].startLifetime;
                Assert.That(position.magnitude, Is.EqualTo(15f * age).Within(.01f));
                Assert.That(sample[0].GetCurrentSize(ps), Is.EqualTo(Mathf.Lerp(diameter, 23f, age)).Within(.6f));
                float angle = Mathf.Atan2(position.y, position.x) * Mathf.Rad2Deg;
                float step = Mathf.DeltaAngle(lastAngle, angle);
                Assert.That(step / .12f, Is.InRange(-386.1f, 298.1f));
                if (i > 1) Assert.That(step, Is.EqualTo(lastStep).Within(.1f));
                lastAngle = angle;
                lastStep = step;
            }

            pool.Release(instance);
            var hold = pool.Acquire(0);
            Assert.That(hold, Is.SameAs(instance));
            Assert.That(hold.Particles.shape.enabled, Is.False);
            Assert.That(hold.Particles.velocityOverLifetime.radial.constant, Is.Zero);
            Assert.That(hold.Particles.main.startSize.mode, Is.EqualTo(ParticleSystemCurveMode.TwoConstants));
        }
        finally
        {
            Object.DestroyImmediate(instance.Material);
            Object.DestroyImmediate(root);
        }
    }

    private static ArcArc Instant(int color, float x, int timing = 1000) => new ArcArc
    {
        Timing = timing, EndTiming = timing, LineType = ArcLineType.FalseNotVoid,
        Color = color, XStart = x, XEnd = x + .2f, YStart = .25f, YEnd = .75f
    };

    [TestCase(false)]
    [TestCase(true)]
    public void F6UsesTheDrawnTailAcrossBpmChanges(bool crossTiming)
    {
        var game = ContactPlayback();
        typeof(ArcGameplayManager).GetField("audioTiming", Members).SetValue(game, 1.1f);
        var cursor = Inactive<AdeCursorManager>();
        Singleton(cursor);
        var camera = cursor.GameplayCamera = Inactive<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(0, 4, 25), Quaternion.Euler(0, 180, 0));
        camera.pixelRect = new Rect(0, 0, 800, 600);
        var arcs = ArcArcManager.Instance;
        arcs.ArcLayer = arcs.transform;
        var arc = new ArcArc { Timing = 1000, EndTiming = 1500, XStart = .5f, XEnd = .8f,
            YStart = .5f, YEnd = .5f, LineType = ArcLineType.TrueIsVoid, TimingGroup = new ArcTimingGroup() };
        arc.TimingGroup.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
        arc.TimingGroup.Timings.Add(new ArcTiming { Timing = 1300, Bpm = 500 });
        bool previous = ArcArcRenderer.AllowCrossTiming;
        try
        {
            ArcArcRenderer.AllowCrossTiming = crossTiming;
            arc.Enable = true;
            var visual = typeof(ArcArc).GetField("arcRenderer", Members).GetValue(arc);
            float root = -ArcTimingManager.Instance.CalculatePositionByTiming(arc.Timing, arc.TimingGroup) / 1000;
            visualType.GetField("RootZ", Members).SetValue(visual, root);
            var tail = (Vector3)visualType.GetMethod("DrawnEndpoint", Members).Invoke(visual, new object[] { true });
            Vector2 pointer = camera.WorldToScreenPoint(tail);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var pick = typeof(AdeDragEdit).GetMethod("TryChooseEndpoint", flags);
            object[] args = { arc, AdeDragEdit.DragMode.Position, pointer, false };
            Assert.That(pick.Invoke(null, args), Is.EqualTo(!crossTiming));
            if (!crossTiming) Assert.That(args[3], Is.True, "Only the drawn tail is ahead of the judgment line.");
            var groupPick = typeof(AdeDragEdit).GetMethod("TryChooseGroupAnchor", flags);
            object[] groupArgs = { new ArcNote[] { arc }, camera, pointer, true, default(Vector3), 0, null };
            Assert.That(groupPick.Invoke(null, groupArgs), Is.EqualTo(!crossTiming));
            if (!crossTiming) Assert.That(groupArgs[5], Is.EqualTo(arc.EndTiming));
            Vector2 outsideWall = camera.WorldToScreenPoint(new Vector3(9, tail.y, tail.z));
            args[2] = groupArgs[2] = outsideWall;
            Assert.That(pick.Invoke(null, args), Is.False);
            Assert.That(groupPick.Invoke(null, groupArgs), Is.False);
        }
        finally
        {
            arc.Enable = false;
            ArcArcRenderer.AllowCrossTiming = previous;
        }
    }

    [TestCase(8.64f, 3f, 8.5f, 3f, false, true)]
    [TestCase(8.66f, 3f, 8.5f, 3f, false, false)]
    [TestCase(-8.66f, 3f, -8.5f, 3f, false, false)]
    [TestCase(0f, 5.64f, 0f, 5.5f, false, true)]
    [TestCase(0f, 5.66f, 0f, 5.5f, false, false)]
    [TestCase(0f, -.14f, 0f, 0f, false, true)]
    [TestCase(0f, -.16f, 0f, 0f, false, false)]
    [TestCase(11f, 3f, 8.51f, 3f, false, true)]
    [TestCase(0f, -2f, 0f, -.01f, false, true)]
    [TestCase(12.89f, 8.39f, 9f, 7f, true, true)]
    [TestCase(12.91f, 7f, 9f, 7f, true, false)]
    [TestCase(9f, 8.41f, 9f, 7f, true, false)]
    public void F6ChecksThePointerAgainstTheCurrentWall(float x, float y, float endpointX, float endpointY,
        bool widened, bool eligible)
    {
        var manager = Inactive<ArcCameraManager>();
        Singleton(manager);
        manager.EnwidenRatio = widened ? 1 : 0;
        var camera = Inactive<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(0, 3, 25), Quaternion.Euler(0, 180, 0));
        camera.pixelRect = new Rect(0, 0, 800, 600);
        Vector2 pointer = camera.WorldToScreenPoint(new Vector3(x, y, -10));
        var pick = typeof(AdeDragEdit).GetMethod("TryChooseArcEndpoint", BindingFlags.Static | BindingFlags.NonPublic);
        // The tail is past the judgment line, even though it is outside the wall.
        object[] args = { camera, pointer, new Vector3(endpointX, endpointY, -10), new Vector3(9, 3, 1), false };
        Assert.That(pick.Invoke(null, args), Is.EqualTo(eligible));
        if (eligible) Assert.That(args[4], Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void F6ChecksNearAndFarEndpointPlanesIndependently(bool reverse)
    {
        var camera = Inactive<Camera>();
        camera.transform.SetPositionAndRotation(new Vector3(0, 3, 25), Quaternion.Euler(0, 180, 0));
        camera.pixelRect = new Rect(0, 0, 800, 600);
        var near = new Vector3(0, 3, -10);
        var far = new Vector3(8.5f, 3, -45);
        // The far projection is closer to its endpoint but outside its wall. The near projection is inside.
        Vector2 pointer = camera.WorldToScreenPoint(new Vector3(9, 3, far.z));
        var pick = typeof(AdeDragEdit).GetMethod("TryChooseArcEndpoint", BindingFlags.Static | BindingFlags.NonPublic);
        object[] args = { camera, pointer, reverse ? far : near, reverse ? near : far, false };
        Assert.That(pick.Invoke(null, args), Is.True);
        Assert.That(args[4], Is.EqualTo(reverse));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SimultaneousContactsShareByColorAndResolveTiesInChartOrder(bool reverse)
    {
        var game = ContactPlayback();
        var first = Instant(0, .1f);
        var second = Instant(0, .8f);
        var otherColor = Instant(1, .45f);
        var older = Instant(0, .3f, 998);
        var trace = Instant(2, .7f); trace.LineType = ArcLineType.TrueIsVoid;
        var noInput = Instant(4, .4f); noInput.TimingGroup = new ArcTimingGroup { NoInput = true };
        var wideTap = Instant(3, .2f); wideTap.YEnd = wideTap.YStart;
        ArcArcManager.Instance.Arcs.AddRange(new[] { reverse ? second : first, otherColor,
            reverse ? first : second, older, trace, noInput, wideTap });
        Frame(game, 990);
        Frame(game, 1000);
        Assert.That(States.Count, Is.EqualTo(2));
        Vector3? Pending(int color)
        {
            var state = States[color];
            var anchor = (ArcLongNoteEffect)state.GetType().GetField("Effect", Members).GetValue(state);
            return (Vector3?)typeof(ArcLongNoteEffect).GetField("contactPosition", Members).GetValue(anchor);
        }
        Vector3 Position(ArcArc arc) => new Vector3(ArcAlgorithm.ArcXToWorld(arc.XStart), ArcAlgorithm.ArcYToWorld(arc.YStart), 0);
        Assert.That(Pending(0), Is.EqualTo(Position(reverse ? first : second)));
        Assert.That(Pending(1), Is.EqualTo(Position(otherColor)));
        first.CalculateJudgeTimings();
        Assert.That(first.JudgementCount, Is.Zero);
        Frame(game, 1017);
        var pending = (IDictionary)typeof(ArcArcManager).GetField("instantContacts", Members).GetValue(ArcArcManager.Instance);
        Assert.That(pending.Count, Is.Zero, "The exact hit frame must not replay on the next frame.");
    }

    [TestCase(35)]
    [TestCase(-35)]
    public void SimultaneousZeroDurationArcsMixOneHitOnTheMusicClock(int delay)
    {
        var game = ContactPlayback();
        var compose = Inactive<ArcadeComposeManager>();
        Singleton(compose);
        compose.ArcadePreference.DisplayDelay = delay;
        typeof(ArcGameplayManager).GetProperty("Exporting", Members).SetValue(game, true);
        // Capture the real sound dispatch as export cues without opening an audio device.
        var clip = ScriptableObject.CreateInstance<BassClip>();
        effects.ArcAudio = clip;
        typeof(BassClip).GetProperty("FilePath", Members).SetValue(clip, Path.Combine(Application.streamingAssetsPath, "Audio", "Arc.wav"));
        string directory = Path.Combine(Path.GetTempPath(), "AffdataEdit-ArcMix-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var mixType = typeof(ArcEffectManager).Assembly.GetType("Arcade.Compose.Feature.PreviewAudioMix", true);
        var mix = Activator.CreateInstance(mixType, Members, null, new object[] { directory, clip, 0, 0, delay, 0, null, 96000L }, null);
        var current = mixType.GetField("Current", BindingFlags.Static | BindingFlags.NonPublic);
        var previousMix = current.GetValue(null);
        float volume = BassAudio.EffectVolume;
        try
        {
            current.SetValue(null, mix);
            BassAudio.EffectVolume = 1;
            var hidden = Instant(1, .8f); hidden.TimingGroup = new ArcTimingGroup { GroupHide = true };
            var noInput = Instant(2, .1f); noInput.TimingGroup = new ArcTimingGroup { NoInput = true };
            var trace = Instant(0, .4f); trace.LineType = ArcLineType.TrueIsVoid;
            var wideTap = Instant(3, .7f); wideTap.YEnd = wideTap.YStart;
            ArcArcManager.Instance.Arcs.AddRange(new[] { Instant(0, .5f), Instant(0, .2f), Instant(1, .8f), hidden, noInput, trace, wideTap });
            var cues = (IList)mixType.GetField("cues", Members).GetValue(mix);
            Frame(game, 900);
            Frame(game, 1000 - delay);
            Assert.That(cues.Count, Is.Zero);
            Frame(game, 1017 - delay);
            Frame(game, 1100);
            Assert.That(cues.Count, Is.EqualTo(4), "Hiding Arc geometry still permits audio; noinput, traces and wide taps have no ordinary Arc hit.");
            Assert.That(cues[0].GetType().GetField("Start", Members).GetValue(cues[0]), Is.EqualTo(48000L));
            mixType.GetMethod("PrepareSamples", Members).Invoke(mix, null);
            var encoder = mixType.Assembly.GetType("Arcade.Compose.Feature.PreviewEncoder", true)
                .GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            byte[] Audio()
            {
                using var output = new MemoryStream();
                mixType.GetMethod("WriteHits", Members).Invoke(mix, new object[] { output, 60000L, encoder, System.Threading.CancellationToken.None });
                return output.ToArray();
            }
            byte[] simultaneous = Audio();
            while (cues.Count > 1) cues.RemoveAt(cues.Count - 1);
            Assert.That(Array.Exists(simultaneous, sample => sample != 0), Is.True);
            CollectionAssert.AreEqual(Audio(), simultaneous, "Simultaneous same- and different-color Arcs must mix exactly like one hit.");
        }
        finally
        {
            current.SetValue(null, previousMix);
            BassAudio.EffectVolume = volume;
            Object.DestroyImmediate(clip);
            File.Delete(Path.Combine(directory, "sample.f32"));
            Directory.Delete(directory);
        }
    }

    [Test]
    public void SharedColorFollowsLastReportWithoutAllocatingAnotherAnchor()
    {
        object first = Visual(new ArcArc());
        object second = Visual(new ArcArc());
        Report(first, true);
        ArcLongNoteEffect shared = Anchor;
        Report(second, true);
        Assert.That(Target, Is.SameAs(second));
        // Report order, rather than the order in which owners first became active, wins.
        Report(second, true);
        Report(first, true);
        Assert.That(Target, Is.SameAs(first));
        Report(second, false);
        Assert.That(Target, Is.SameAs(first), "Removing another owner must preserve this frame's selected hit point.");
        Report(second, true);
        Report(second, false);
        Assert.That(Target, Is.SameAs(first), "Ending the selected owner falls back to the surviving owner.");
        Assert.That(Anchor, Is.SameAs(shared));
        Assert.That(States.Count, Is.EqualTo(1));
        Report(first, false);
        Assert.That(Target, Is.Null);
    }

    [Test]
    public void NoInputTransitionUnregistersAnAlreadyActiveVisual()
    {
        var note = new ArcArc { TimingGroup = new ArcTimingGroup() };
        object visual = Visual(note);
        PropertyInfo enable = visualType.GetProperty("EnableEffect", Members);
        enable.SetValue(visual, true);
        Assert.That(Target, Is.SameAs(visual));
        note.TimingGroup.NoInput = true;
        enable.SetValue(visual, true);
        Assert.That(enable.GetValue(visual), Is.EqualTo(false));
        Assert.That(Target, Is.Null);
        Assert.That(((IList)States[0].GetType().GetField("Owners", Members).GetValue(States[0])).Count, Is.Zero);
    }

    [Test]
    public void SharedColorUsesTimingThenEndOrderForUnsortedReports()
    {
        object first = Visual(new ArcArc { Timing = 100, EndTiming = 900 });
        object second = Visual(new ArcArc { Timing = 200, EndTiming = 400 });
        object third = Visual(new ArcArc { Timing = 200, EndTiming = 600 });
        Report(third, true);
        Report(first, true);
        Report(second, true);
        Assert.That(Target, Is.SameAs(third));
        Report(third, false);
        Assert.That(Target, Is.SameAs(second));
        // The first active report of a new frame replaces the previous frame's selection.
        States[0].GetType().GetField("ReportFrame", Members).SetValue(States[0], int.MinValue);
        Report(first, true);
        Assert.That(Target, Is.SameAs(first));
    }

    [TestCase(true, 100, false)]
    [TestCase(true, 101, true)]
    [TestCase(false, 99, false)]
    [TestCase(false, 100, true)]
    [TestCase(false, 200, true)]
    [TestCase(false, 201, false)]
    public void HeadAndConnectedSegmentUseTheirOwnStartBoundary(bool head, int timing, bool expected)
    {
        var note = new ArcArc { Timing = 100, EndTiming = 200, RenderHead = head, Judging = true, LineType = ArcLineType.FalseNotVoid };
        var rule = typeof(ArcArcManager).GetMethod("ShouldEnableArcEffect", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(rule.Invoke(null, new object[] { note, timing }), Is.EqualTo(expected));
        note.TimingGroup = new ArcTimingGroup { NoInput = true };
        Assert.That(rule.Invoke(null, new object[] { note, timing }), Is.EqualTo(false));
    }

    [TestCase(.005f, false)]
    [TestCase(.000005f, true)]
    public void NearbyButDifferentHeightsDoNotHideAnIndependentHead(float heightDifference, bool connected)
    {
        var first = new ArcArc { Timing = 1000, EndTiming = 2000, XEnd = .5f, YEnd = .5f };
        var next = new ArcArc { Timing = 2000, EndTiming = 3000, XStart = .5f, YStart = .5f + heightDifference };
        Group(first, next);
        Assert.That(next.RenderHead, Is.EqualTo(!connected));
        Assert.That(ReferenceEquals(first.ArcGroup, next.ArcGroup), Is.EqualTo(connected));
    }

    [Test]
    public void ShortArcsOnlyConnectForwardAndKeepTheFirstHead()
    {
        var first = new ArcArc { Timing = 1000, EndTiming = 1000 };
        var next = new ArcArc { Timing = 1000, EndTiming = 1005 };
        // Input order must not make the later ending arc close the first arc's head.
        Group(next, first);
        Assert.That(first.RenderHead, Is.True);
        Assert.That(next.RenderHead, Is.False);
        Assert.That(first.ArcGroup, Is.SameAs(next.ArcGroup));
    }

    private static void Group(params ArcArc[] notes)
        => typeof(ArcArcManager).GetMethod("CalculateArcGroups", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { new List<ArcArc>(notes) });

    private float RebuildSlamShadow(object visual)
    {
        visualType.GetMethod("BuildSegments", Members).Invoke(visual, null);
        return (float)visualType.GetField("slamShadowOffsetX", Members).GetValue(visual);
    }

    [TestCase(100, 100, false, -.6375f)]
    [TestCase(100, 100, true, .6375f)]
    [TestCase(10, 100, false, .6375f)]
    [TestCase(10, 20, false, 0f)]
    public void SlamShadowUsesFirstReachingBranch(int firstDuration, int secondDuration, bool reverse, float expected)
    {
        ContactPlayback();
        typeof(ArcTimingManager).GetField("settingVelocity", Members).SetValue(ArcTimingManager.Instance, 100);
        var slam = Instant(1, .3f);
        slam.YStart = slam.YEnd;
        var first = Instant(1, slam.XEnd);
        var second = Instant(1, slam.XEnd);
        first.EndTiming += firstDuration;
        second.EndTiming += secondDuration;
        first.CurveType = second.CurveType = ArcCurveType.S;
        first.YStart = second.YStart = slam.YEnd;
        first.XEnd = first.XStart + .25f;
        second.XEnd = second.XStart - .25f;
        Group(slam, reverse ? second : first, reverse ? first : second);

        var visual = Visual(slam);
        Assert.That(RebuildSlamShadow(visual), Is.EqualTo(expected).Within(.0001f));
        // Reusing a visual after an edit must clear its old far corner in both fallback cases.
        slam.YStart -= .5f;
        Assert.That(RebuildSlamShadow(visual), Is.Zero);
        slam.YStart = slam.YEnd;
        Group(slam);
        Assert.That(RebuildSlamShadow(visual), Is.Zero);
    }

    [Test]
    public void SlamShadowUsesTheCrossingSampleEvenWhenTheSuccessorReversesLater()
    {
        ContactPlayback();
        var timing = ArcTimingManager.Instance;
        typeof(ArcTimingManager).GetField("settingVelocity", Members).SetValue(timing, 60);
        timing.Timings.Add(new ArcTiming { Timing = 1080, Bpm = -200 });
        var slam = Instant(1, .3f);
        slam.YStart = slam.YEnd;
        var next = Instant(1, slam.XEnd);
        next.EndTiming += 200;
        next.YStart = slam.YEnd;
        next.CurveType = ArcCurveType.B;
        next.Smoothness = 2;
        Group(slam, next);

        bool previous = ArcArcRenderer.AllowCrossTiming;
        try
        {
            ArcArcRenderer.AllowCrossTiming = true;
            // At 28 samples/s, the 50 ms depth crossing falls between samples 1 and 2.
            float p = 1f / (28f * .2f);
            float x1 = ArcAlgorithm.ArcXToWorld(ArcAlgorithm.B(next.XStart, next.XEnd, p));
            float x2 = ArcAlgorithm.ArcXToWorld(ArcAlgorithm.B(next.XStart, next.XEnd, 2 * p));
            float expected = (x2 - x1) * (50f * 28f / 1000f);
            Assert.That(RebuildSlamShadow(Visual(slam)), Is.EqualTo(expected).Within(.0001f));
        }
        finally
        {
            ArcArcRenderer.AllowCrossTiming = previous;
        }
    }

    public void ExerciseInstantContactOnHeldColor()
    {
        var game = ContactPlayback();
        var arcs = ArcArcManager.Instance;
        arcs.ArcLayer = arcs.transform;
        arcs.ArcNotePrefab.GetComponent<ArcArcRenderer>().HeightIndicatorRenderer = Inactive<SpriteRenderer>();
        effects.EffectPlane = Inactive<ArcEffectPlane>();
        var camera = Inactive<Camera>();
        camera.transform.position = new Vector3(0, 0, -10);
        effects.EffectPlane.ReferenceCamera = camera;
        effects.enabled = false;
        effects.gameObject.SetActive(true);

        var held = Instant(0, .1f, 800);
        held.EndTiming = 1400;
        held.TimingGroup = new ArcTimingGroup { GroupHide = true, latestRenderTime = 2000 };
        held.TimingGroup.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
        var first = Instant(0, .4f);
        var second = Instant(0, .9f);
        var red = Instant(1, .6f);
        arcs.Arcs.AddRange(new[] { held, first, red, second });
        Group(held, first, red, second);
        Frame(game, 990);
        Frame(game, 1010);
        var blueAnchor = Anchor;
        var redState = States[1];
        var redAnchor = (ArcLongNoteEffect)redState.GetType().GetField("Effect", Members).GetValue(redState);
        var update = typeof(ArcLongNoteEffect).GetMethod("LateUpdate", Members);
        update.Invoke(blueAnchor, null);
        update.Invoke(redAnchor, null);
        Assert.That(blueAnchor.transform.position.x, Is.EqualTo(ArcAlgorithm.ArcXToWorld(second.XStart)).Within(.0001f));
        Assert.That(redAnchor.transform.position.x, Is.EqualTo(ArcAlgorithm.ArcXToWorld(red.XStart)).Within(.0001f));
        var particles = typeof(ArcLongNoteEffect).GetField("particles", Members);
        Assert.That(((ParticleSystem)particles.GetValue(blueAnchor)).particleCount, Is.GreaterThan(0));
        Assert.That(((ParticleSystem)particles.GetValue(redAnchor)).particleCount, Is.GreaterThan(0));
        Assert.That(effects.GetComponentsInChildren<ParticleSystem>(true).Length, Is.EqualTo(2));

        Frame(game, 1020);
        update.Invoke(blueAnchor, null);
        Assert.That(Anchor, Is.SameAs(blueAnchor));
        Assert.That(blueAnchor.transform.position.x, Is.LessThan(ArcAlgorithm.ArcXToWorld(held.XStart) + .01f)
            .And.GreaterThan(ArcAlgorithm.ArcXToWorld(held.XEnd) - .01f));
        var deadline = typeof(ArcLongNoteEffect).GetField("stopAt", Members);
        deadline.SetValue(redAnchor, Time.time + .05f);
        update.Invoke(redAnchor, null);
        var material = (Material)typeof(ArcLongNoteEffect).GetField("material", Members).GetValue(redAnchor);
        Assert.That(material.GetFloat("_Alpha"), Is.EqualTo(.5f).Within(.001f));
        deadline.SetValue(redAnchor, Time.time);
        update.Invoke(redAnchor, null);
        Assert.That(particles.GetValue(redAnchor), Is.Null);
        Assert.That(particles.GetValue(blueAnchor), Is.Not.Null);
    }

    public IEnumerator ExerciseHiddenSharedParticleLifecycle()
    {
        var game = Inactive<ArcGameplayManager>();
        Singleton(game);
        game.IsPlaying = true;
        var timing = Inactive<ArcTimingManager>();
        Singleton(timing);
        timing.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
        var arcs = ArcArcManager.Instance;
        arcs.ArcLayer = arcs.transform;
        arcs.ArcNotePrefab.GetComponent<ArcArcRenderer>().HeightIndicatorRenderer = Inactive<SpriteRenderer>();
        effects.EffectPlane = Inactive<ArcEffectPlane>();
        var camera = Inactive<Camera>();
        camera.transform.position = new Vector3(0, 0, -10);
        effects.EffectPlane.ReferenceCamera = camera;
        // Only the anchor and pooled particle lifecycle run; unrelated gameplay managers stay inactive.
        effects.enabled = false;
        effects.gameObject.SetActive(true);
        var group = new ArcTimingGroup { GroupHide = true, latestRenderTime = 10000 };
        group.Timings.Add(new ArcTiming { Timing = 0, Bpm = 100 });
        var note = new ArcArc { Timing = 1000, EndTiming = 2000, XStart = .2f, XEnd = .8f,
            LineType = ArcLineType.FalseNotVoid, CurveType = ArcCurveType.S,
            YStart = .5f, YEnd = .5f, Judging = true, RenderHead = true, TimingGroup = group };
        note.ArcGroup = new List<ArcArc> { note };
        arcs.Arcs.Add(note);
        var render = typeof(ArcArcManager).GetMethod("RenderArcs", Members);
        var clock = typeof(ArcGameplayManager).GetField("audioTiming", Members);
        clock.SetValue(game, 1.25f);
        render.Invoke(arcs, null);
        Assert.That(note.Enable, Is.True);
        yield return null;
        yield return null;
        ParticleSystem particle = (ParticleSystem)typeof(ArcLongNoteEffect).GetField("particles", Members).GetValue(Anchor);
        Assert.That(particle, Is.Not.Null);
        Assert.That(particle.isPlaying, Is.True);
        Assert.That(particle.particleCount, Is.GreaterThan(0));
        Vector3 firstPosition = Anchor.transform.position;
        clock.SetValue(game, 1.75f);
        render.Invoke(arcs, null);
        yield return null;
        yield return null;
        Assert.That(Anchor.transform.position.x, Is.Not.EqualTo(firstPosition.x));

        var second = new ArcArc { Timing = 1000, EndTiming = 2000, XStart = .1f, XEnd = .4f,
            LineType = ArcLineType.FalseNotVoid, CurveType = ArcCurveType.S,
            YStart = .75f, YEnd = .75f, Judging = true, RenderHead = true, TimingGroup = group };
        second.ArcGroup = new List<ArcArc> { second };
        arcs.Arcs.Add(second);
        render.Invoke(arcs, null);
        yield return null;
        yield return null;
        Assert.That(Anchor.GetType().GetProperty("FollowTarget", Members).GetValue(Anchor),
            Is.SameAs(typeof(ArcArc).GetField("arcRenderer", Members).GetValue(second)));
        Assert.That(effects.GetComponentsInChildren<ParticleSystem>(true).Length, Is.EqualTo(1),
            "Overlapping hidden arcs of one color must keep a single emitter.");
        Assert.That(note.Enable, Is.False, "Only the selected hidden arc should retain a visual.");
        Assert.That(second.Enable, Is.True);
        var renderer = Inactive<ArcNoteRenderer>();
        visualType.GetMethod("Submit", Members).Invoke(Target, new object[] { renderer });
        Assert.That(((IList)typeof(ArcNoteRenderer).GetField("items", Members).GetValue(renderer)).Count, Is.Zero);

        clock.SetValue(game, 2.5f);
        render.Invoke(arcs, null);
        Assert.That(note.Enable, Is.False);
        Assert.That(second.Enable, Is.False);
        Assert.That(Target, Is.Null);
        Assert.That(typeof(ArcLongNoteEffect).GetField("requested", Members).GetValue(Anchor), Is.EqualTo(false));
        float stopAt = (float)typeof(ArcLongNoteEffect).GetField("stopAt", Members).GetValue(Anchor);
        // EditMode's enumerator does not advance a WaitForSeconds instruction like a player coroutine.
        float timeout = Time.realtimeSinceStartup + 3;
        while (Time.time < stopAt + .02f && Time.realtimeSinceStartup < timeout) yield return null;
        yield return null;
        Assert.That(Time.time, Is.GreaterThanOrEqualTo(stopAt));
        Assert.That(particle.gameObject.activeSelf, Is.False,
            "Anchor enabled=" + Anchor.enabled + ", active=" + Anchor.Active
            + ", stopAt=" + typeof(ArcLongNoteEffect).GetField("stopAt", Members).GetValue(Anchor)
            + ", same particle=" + ReferenceEquals(particle, typeof(ArcLongNoteEffect).GetField("particles", Members).GetValue(Anchor)));
    }
}

public class HiddenArcParticleLifecycleTests
{
    [UnityEngine.TestTools.UnityTest]
    public IEnumerator SimultaneousInstantArcsEmitAndRestoreHeldColor()
    {
        yield return new UnityEngine.TestTools.EnterPlayMode();
        var fixture = new ArcEffectBindingTests();
        try
        {
            fixture.SetUp();
            fixture.ExerciseInstantContactOnHeldColor();
        }
        finally { fixture.TearDown(); }
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }

    [UnityEngine.TestTools.UnityTest]
    public IEnumerator HiddenArcsKeepOneMovingParticleWithoutSubmittingBodies()
    {
        yield return new UnityEngine.TestTools.EnterPlayMode();
        var fixture = new ArcEffectBindingTests();
        try
        {
            fixture.SetUp();
            yield return fixture.ExerciseHiddenSharedParticleLifecycle();
        }
        finally { fixture.TearDown(); }
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }
}
