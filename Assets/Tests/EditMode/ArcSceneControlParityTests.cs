using System;
using System.Reflection;
using Arcade.Aff;
using Arcade.Gameplay.Chart;
using NUnit.Framework;

public class ArcSceneControlParityTests
{
    private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly Type OpacityFade = typeof(ArcSceneControlManager).GetNestedType("OpacityFade", BindingFlags.NonPublic);
    private static readonly MethodInfo Begin = OpacityFade.GetMethod("Begin");
    private static readonly MethodInfo ValueAt = OpacityFade.GetMethod("ValueAt");
    private static readonly MethodInfo SetGroupHidden = typeof(ArcSceneControlManager).GetMethod("SetGroupHidden", StaticPrivate);

    private static object NewFade(int initial)
    {
        object fade = Activator.CreateInstance(OpacityFade);
        OpacityFade.GetField("Start").SetValue(fade, initial);
        OpacityFade.GetField("Target").SetValue(fade, initial);
        return fade;
    }

    private static void Transition(object fade, int timing, int target, float duration, bool quadratic)
        => Begin.Invoke(fade, new object[] { timing, target, duration, quadratic });

    private static int At(object fade, int timing, bool quadratic)
        => (int)ValueAt.Invoke(fade, new object[] { timing, quadratic });

    [Test]
    public void TrackFadeUsesQuadraticStepsAndContinuousInterruption()
    {
        object fade = NewFade(255);
        Transition(fade, 0, 0, 1000f, true);
        Assert.That(At(fade, 500, true), Is.EqualTo(191));
        Assert.That(At(fade, 555, true), Is.EqualTo(177));
        Transition(fade, 500, 255, 1000f, true);
        Assert.That(At(fade, 500, true), Is.EqualTo(191));
        Assert.That(At(fade, 1000, true), Is.EqualTo(207));
        Assert.That(At(fade, 1500, true), Is.EqualTo(255));
        Transition(fade, 1500, 0, 0, true);
        Assert.That(At(fade, 1500, true), Is.Zero);
    }

    [Test]
    public void BackgroundEffectsFadeLinearlyAndAcceptZeroDuration()
    {
        object fade = NewFade(0);
        Transition(fade, 0, 255, 1000f, false);
        Assert.That(At(fade, 500, false), Is.EqualTo(127));
        Transition(fade, 500, 0, 0, false);
        Assert.That(At(fade, 500, false), Is.Zero);
    }

    [Test]
    public void HideGroupAffectsRootWithoutChangingNamedGroups()
    {
        var rootNote = new ArcHold();
        var group = new ArcTimingGroup();
        var groupNote = new ArcHold { TimingGroup = group };
        var rootHidden = typeof(ArcSceneControlManager).GetProperty("DefaultGroupHidden", StaticPrivate);
        bool oldRootHidden = (bool)rootHidden.GetValue(null);
        Action<ArcTimingGroup, bool> hide = (g, value) => SetGroupHidden.Invoke(null, new object[] { g, value });
        try
        {
            hide(null, true);
            Assert.That(rootNote.GroupHide(), Is.True);
            Assert.That(groupNote.GroupHide(), Is.False);
            hide(group, true);
            hide(null, false);
            Assert.That(rootNote.GroupHide(), Is.False);
            Assert.That(groupNote.GroupHide(), Is.True);
        }
        finally { hide(null, oldRootHidden); }
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(-1, true)]
    public void HideGroupUsesNonzeroArgument(int value, bool hidden)
    {
        var raw = AffParser.Parse($"-\nscenecontrol(0,hidegroup,0.00,{value});");
        var control = new ArcSceneControl((RawAffSceneControl)raw.items[0], null);
        Assert.That(control.Type, Is.EqualTo(SceneControlType.HideGroup));
        Assert.That(control.Enable, Is.EqualTo(hidden));
    }

    [Test]
    public void AngleAttributesRetainTheFirstValueAndResetOnEdit()
    {
        var group = new ArcTimingGroup();
        group.ApplyAttributes("anglex0_anglex900_angley180_angley900_noinput_noclip");
        Assert.That(group.AngleX, Is.Zero);
        Assert.That(group.AngleY, Is.EqualTo(180));
        Assert.That(group.NoInput, Is.True);
        Assert.That(group.NoClip, Is.True);
        group.ApplyAttributes("anglex450_angley0");
        Assert.That(group.AngleX, Is.EqualTo(450));
        Assert.That(group.AngleY, Is.Zero);
        Assert.That(group.NoInput, Is.False);
        Assert.That(group.NoClip, Is.False);
    }

    [Test]
    public void RedlineAndDebrisUseTheirIndependentMillisecondCycles()
    {
        var redline = typeof(ArcSceneControlManager).GetMethod("RedlineAlphaAt", StaticPrivate);
        var debris = typeof(ArcSceneControlManager).GetMethod("DebrisXAt", StaticPrivate);
        byte Alpha(long time) => (byte)redline.Invoke(null, new object[] { time });
        float X(int time) => (float)debris.Invoke(null, new object[] { time });
        Assert.That(Alpha(25), Is.EqualTo(127));
        Assert.That(Alpha(50), Is.EqualTo(255));
        Assert.That(Alpha(56), Is.EqualTo(200));
        Assert.That(Alpha(106), Is.EqualTo(200));
        Assert.That(Alpha(112), Is.EqualTo(255));
        Assert.That(X(3), Is.EqualTo(2).Within(.0001f));
        Assert.That(X(76), Is.EqualTo(4).Within(.0001f));
        Assert.That(X(79), Is.EqualTo(2).Within(.0001f));
        Assert.That(X(82), Is.Zero);
    }
}
