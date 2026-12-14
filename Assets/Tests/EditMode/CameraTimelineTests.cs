using System.Collections.Generic;
using System.Reflection;
using Arcade.Gameplay.Chart;
using NUnit.Framework;
using UnityEngine;

public class CameraTimelineTests
{
    private static readonly MethodInfo EvaluateMethod = typeof(ArcCamera).Assembly
        .GetType("Arcade.Gameplay.Chart.CameraTimeline", true)
        .GetMethod("Evaluate", BindingFlags.Static | BindingFlags.NonPublic);

    private static (Vector3 Position, Vector3 EulerAngles, bool IsReset) Evaluate(List<ArcCamera> cameras, int timing)
        => ((Vector3, Vector3, bool))EvaluateMethod.Invoke(null,
            new object[] { cameras, timing, new Vector3(0, 9, 8), new Vector3(27, 180, 0) });

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyOffsetsFromTheLastResetOnwardSurviveAtEqualTimes(bool resetFirst)
    {
        var reset = new ArcCamera { Timing = 100, Duration = 100, CameraType = CameraEaseType.Reset,
            Move = new Vector3(200, 400, 600), Rotate = new Vector3(2, 4, 6) };
        var move = new ArcCamera { Timing = 100, Duration = 100, CameraType = CameraEaseType.L,
            Move = new Vector3(400, 0, 0), Rotate = new Vector3(4, 0, 0) };
        var cameras = resetFirst ? new List<ArcCamera> { reset, move } : new List<ArcCamera> { move, reset };
        var pose = Evaluate(cameras, 150);
        Assert.That(pose.Position, Is.EqualTo(new Vector3(resetFirst ? -3 : -1, 11, 11)));
        Assert.That(pose.EulerAngles, Is.EqualTo(new Vector3(25, resetFirst ? 177 : 179, 3)));
        Assert.That(pose.IsReset, Is.EqualTo(!resetFirst));
        Assert.That(reset.Percent, Is.EqualTo(.5f));
        Assert.That(move.Percent, Is.EqualTo(resetFirst ? .5f : 0f));
    }

    [Test]
    public void MultipleResetsResampleAllEarlierEventsAtTheLastResetAndAllowReverseSeeks()
    {
        var cameras = new List<ArcCamera>
        {
            new ArcCamera { Timing = 0, Duration = 400, CameraType = CameraEaseType.Qi, Move = new Vector3(800, 0, 0) },
            new ArcCamera { Timing = 50, Duration = 300, CameraType = CameraEaseType.Reset },
            new ArcCamera { Timing = 100, Duration = 200, CameraType = CameraEaseType.Qo, Move = new Vector3(0, 800, 0) },
            new ArcCamera { Timing = 200, Duration = 0, CameraType = CameraEaseType.Reset },
            new ArcCamera { Timing = 250, Duration = 100, CameraType = CameraEaseType.S, Move = new Vector3(0, 0, 200) }
        };

        var forward = Evaluate(cameras, 300);
        Assert.That(forward.Position, Is.EqualTo(new Vector3(0, 9, 9)));
        Assert.That(forward.IsReset, Is.False);
        Assert.That(cameras[0].Percent, Is.EqualTo(.125f));
        Assert.That(cameras[1].Percent, Is.EqualTo(.5f));
        Assert.That(cameras[2].Percent, Is.EqualTo(.875f));
        Assert.That(cameras[3].Percent, Is.EqualTo(1f));
        Assert.That(cameras[4].Percent, Is.EqualTo(.5f));

        var rewind = Evaluate(cameras, 150);
        Assert.That(rewind.Position, Is.EqualTo(new Vector3(0, 13.625f, 8)));
        Assert.That(cameras[0].Percent, Is.EqualTo(.001953125f));
        Assert.That(cameras[2].Percent, Is.EqualTo(.578125f));
        Assert.That(cameras[4].Percent, Is.EqualTo(.5f), "Future events retain their last sample.");
        Assert.That(Evaluate(cameras, -1).IsReset, Is.True);
        Assert.That(Evaluate(cameras, 300), Is.EqualTo(forward));
    }

    [Test]
    public void ZeroDurationPreservesItsExactStartBoundaryAndZeroMotionLeavesTiltAlone()
    {
        var cameras = new List<ArcCamera>
        {
            new ArcCamera { Timing = 10, Duration = 0, CameraType = CameraEaseType.L, Move = new Vector3(0, 100, 0) },
            new ArcCamera { Timing = 20, Duration = 0, CameraType = CameraEaseType.Reset },
            new ArcCamera { Timing = 20, Duration = 0, CameraType = CameraEaseType.L }
        };

        Assert.That(Evaluate(cameras, 10).Position.y, Is.EqualTo(9f));
        Assert.That(Evaluate(cameras, 10).IsReset, Is.False);
        Assert.That(Evaluate(cameras, 11).Position.y, Is.EqualTo(10f));
        Assert.That(Evaluate(cameras, 20).IsReset, Is.True);
        Assert.That(cameras[1].Percent, Is.Zero);
        Assert.That(Evaluate(cameras, 21).IsReset, Is.True);
        Assert.That(cameras[1].Percent, Is.EqualTo(1f));
    }
}
