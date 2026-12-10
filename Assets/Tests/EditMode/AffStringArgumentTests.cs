using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arcade.Aff;
using Arcade.Gameplay.Chart;
using NUnit.Framework;

public class AffStringArgumentTests
{
    [Test]
    public void QuotedEffectsAndSceneWordsSurviveSavingAndReloading()
    {
        const string fixture = "AudioOffset:0\n-\ntiming(0,254.9996,4);\n"
            + "arc(10,20,0,1,s,0,1,0,'guide)drum_wav',true)[arctap(15)];\n"
            + "arc(30,40,0,1,s,0,1,0,\"dry,snare_wav\",false);\n"
            + "timinggroup(){scenecontrol(50,\"x,custom\",\"A)B, C\",12,0.5);};\n(60,2);\n";
        var chart = AffParser.Parse(fixture);
        Assert.That(chart.error.Concat(chart.warning).Concat(chart.recoverableError), Is.Empty);
        using (var stream = new MemoryStream())
        {
            ArcaeaFileFormat.DumpToStream(stream, chart);
            string saved = Encoding.UTF8.GetString(stream.ToArray());
            StringAssert.Contains("timing(0,255.000,4.00);", saved, "BPM format remains unchanged");
            var reloaded = AffParser.Parse(saved);
            Assert.That(reloaded.error.Concat(reloaded.warning).Concat(reloaded.recoverableError), Is.Empty, saved);
            Assert.AreEqual(5, reloaded.items.Count);
            var arcs = reloaded.items.OfType<RawAffArc>().ToList();
            CollectionAssert.AreEqual(new[] { "guide)drum_wav", "dry,snare_wav" }, arcs.Select(x => x.Effect));
            Assert.AreEqual(15, arcs[0].ArcTaps.Single().Timing);
            var scene = reloaded.items.OfType<RawAffTimingGroup>().Single().Items.OfType<RawAffSceneControl>().Single();
            Assert.AreEqual("x,custom", scene.Type);
            Assert.AreEqual(3, scene.Params.Count);
            Assert.AreEqual("A)B, C", ((RawAffWord)scene.Params[0]).data);
            Assert.AreEqual(12, ((RawAffInt)scene.Params[1]).data);
            Assert.AreEqual(.5f, ((RawAffFloat)scene.Params[2]).data);
            Assert.AreEqual(60, reloaded.items.OfType<RawAffTap>().Single().Timing);
        }
    }

    [TestCase("")]
    [TestCase(" space ")]
    [TestCase("//not a comment")]
    [TestCase("ヒット,\"clap\" and 'snare' )")]
    [TestCase("literal\\n,keep")]
    [TestCase("trailing,\\")]
    [TestCase("mixed,\\\\'\\\"")]
    [TestCase("\\\\server\\folder\\mix,a")]
    [TestCase("show);\r\n(123,4);")]
    public void StringValueRetainsExactBoundaryAndCannotCreateExtraEvents(string value)
    {
        var item = new RawAffSceneControl
        {
            Timing = 1,
            Type = "custom",
            Params = new List<IRawAffValue> { new RawAffWord { data = value }, new RawAffInt { data = 7 } },
        };
        string line = ArcaeaFileFormat.FormatItem(item);
        var parsed = AffParser.Parse("AudioOffset:0\n-\n" + line + "\n(80,2);\n");
        Assert.That(parsed.error.Concat(parsed.warning).Concat(parsed.recoverableError), Is.Empty, line);
        Assert.AreEqual(2, parsed.items.Count);
        var result = (RawAffSceneControl)parsed.items[0];
        Assert.AreEqual(value, ((RawAffWord)result.Params[0]).data);
        Assert.AreEqual(7, ((RawAffInt)result.Params[1]).data);
    }
}
