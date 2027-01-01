using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using TheRavine.EntityControl;
using TheRavine.Inventory;

[Category("Core")]
public class ColonyNeedsViewTests : RussianUiTests
{
    private static readonly float2 Forward = new(0f, 1f);
    private static readonly float2 Right = new(1f, 0f);
    private static readonly ColonyNeedsSettings Settings = ColonyNeedsSettings.Default;

    private static ColonyNeedsReading Task(float seconds = 60f) => new()
    {
        Flags = ColonyNeedsReading.TaskFlag,
        TaskKind = TaskKind.BringFuel,
        Origin = new float2(10f, 10f),
        TaskPosition = new float2(10f, 22f),
        TaskDistance = 12f,
        TaskBudget = 0.8f,
        TaskSecondsLeft = seconds,
    };

    private static ColonyNeedsReading Site(float enclosure = 0.3f, bool material = true) => new()
    {
        Flags = (byte)(ColonyNeedsReading.SiteFlag | ColonyNeedsReading.TargetFlag | (material ? ColonyNeedsReading.MaterialFlag : 0)),
        Origin = new float2(10f, 10f),
        SitePosition = new float2(4f, 10f),
        SiteTarget = new float2(5f, 11f),
        SiteDistance = 6f,
        SiteMissing = 9,
        SiteEnclosure = enclosure,
    };

    private static ColonyNeedsReading Both(float seconds, float enclosure)
    {
        ColonyNeedsReading task = Task(seconds), site = Site(enclosure);
        task.Flags |= site.Flags;
        task.SitePosition = site.SitePosition;
        task.SiteTarget = site.SiteTarget;
        task.SiteDistance = site.SiteDistance;
        task.SiteMissing = site.SiteMissing;
        task.SiteEnclosure = site.SiteEnclosure;
        return task;
    }

    [Test]
    public void NothingIsShownForAnEmptyReading()
    {
        ColonyNeedsLines lines = ColonyNeedsView.Evaluate(default, Forward, Right, in Settings);
        Assert.IsTrue(lines.IsEmpty);
        Assert.AreEqual(ColonyNeedsRow.None, lines.Accent);

        var startOnly = new ColonyNeedsReading { Flags = ColonyNeedsReading.StartFlag | ColonyNeedsReading.MaterialFlag };
        Assert.IsTrue(ColonyNeedsView.Evaluate(in startOnly, Forward, Right, in Settings).IsEmpty, "a free slot is not a need to show");
    }

    [Test]
    public void OneRowPerNeedAndNoMoreThanTwo()
    {
        ColonyNeedsReading task = Task();
        ColonyNeedsLines t = ColonyNeedsView.Evaluate(in task, Forward, Right, in Settings);
        Assert.IsTrue(t.Has(ColonyNeedsRow.Task));
        Assert.IsFalse(t.Has(ColonyNeedsRow.Site));

        ColonyNeedsReading site = Site();
        ColonyNeedsLines s = ColonyNeedsView.Evaluate(in site, Forward, Right, in Settings);
        Assert.IsFalse(s.Has(ColonyNeedsRow.Task));
        Assert.IsTrue(s.Has(ColonyNeedsRow.Site));

        ColonyNeedsReading both = Both(60f, 0.3f);
        ColonyNeedsLines b = ColonyNeedsView.Evaluate(in both, Forward, Right, in Settings);
        Assert.IsTrue(b.Has(ColonyNeedsRow.Task) && b.Has(ColonyNeedsRow.Site));
        Assert.AreEqual(2, ColonyNeedsLines.RowCount);
    }

    [Test]
    public void TheDirectionGlyphFollowsTheViewInEightSectors()
    {
        float2[] deltas = { new(0, 1), new(1, 1), new(1, 0), new(1, -1), new(0, -1), new(-1, -1), new(-1, 0), new(-1, 1) };
        for (int i = 0; i < 8; i++) Assert.AreEqual(i, ColonyNeedsView.Sector(deltas[i], Forward, Right), "sector " + i);

        Assert.AreEqual(0, ColonyNeedsView.Sector(new float2(1, 0), new float2(1, 0), new float2(0, -1)), "turned view: ahead is ahead");
        Assert.AreEqual(2, ColonyNeedsView.Sector(new float2(0, -1), new float2(1, 0), new float2(0, -1)), "turned view: right is right");
        Assert.AreEqual(0, ColonyNeedsView.Sector(float2.zero, Forward, Right), "on the spot reads ahead");
        Assert.AreEqual(0, ColonyNeedsView.Sector(new float2(float.NaN, 1f), Forward, Right));

        var seen = new HashSet<string>();
        for (int i = 0; i < 8; i++) seen.Add(ColonyNeedsView.Glyph(i));
        Assert.AreEqual(8, seen.Count);
        Assert.AreEqual(ColonyNeedsView.Glyph(1), ColonyNeedsView.Glyph(9));
    }

    [Test]
    public void TheTaskRowShowsKindDistanceDirectionAndTimeLeft()
    {
        ColonyNeedsReading task = Task(45f);
        string text = ColonyNeedsView.TaskText(in task, 0);

        StringAssert.Contains(ColonyNeedsView.FuelTask, text);
        StringAssert.Contains("12 м", text);
        StringAssert.Contains(ColonyNeedsView.Glyph(0), text);
        StringAssert.Contains("45 с", text);

        task.TaskKind = TaskKind.BringFood;
        StringAssert.Contains(ColonyNeedsView.FoodTask, ColonyNeedsView.TaskText(in task, 2));
        task.TaskKind = (TaskKind)99;
        StringAssert.Contains(ColonyNeedsView.UnknownTask, ColonyNeedsView.TaskText(in task, 2));
    }

    [Test]
    public void TheSiteRowShowsMissingCellsAndNamesOnlyAMissingMaterial()
    {
        ColonyNeedsReading site = Site(0.3f, true);
        string held = ColonyNeedsView.SiteText(in site, 6);
        StringAssert.Contains("клеток 9", held);
        StringAssert.Contains("6 м", held);
        StringAssert.DoesNotContain(ColonyNeedsView.NoMaterial, held);

        site.Flags &= unchecked((byte)~ColonyNeedsReading.MaterialFlag);
        StringAssert.Contains(ColonyNeedsView.NoMaterial, ColonyNeedsView.SiteText(in site, 6));
    }

    [Test]
    public void TheShownLineIsTheAccentedNeed()
    {
        ColonyNeedsReading both = Both(3f, 0.9f);
        ColonyNeedsLines lines = ColonyNeedsView.Evaluate(in both, Forward, Right, in Settings);
        Assert.AreEqual(ColonyNeedsView.TaskText(in both, lines.TaskSector), ColonyNeedsView.Text(lines.Accent, in both, in lines));
        Assert.AreEqual(ColonyNeedsView.SiteText(in both, lines.SiteSector), ColonyNeedsView.Text(ColonyNeedsRow.Site, in both, in lines));
        Assert.IsEmpty(ColonyNeedsView.Text(ColonyNeedsRow.None, in both, in lines));
    }

    [Test]
    public void TextNeverPassesItsCapWhateverTheNumbers()
    {
        ColonyNeedsReading r = Both(1e9f, 1f);
        r.TaskDistance = 1e9f;
        r.SiteDistance = float.PositiveInfinity;
        r.SiteMissing = 9999;
        r.TaskBudget = float.NaN;

        Assert.LessOrEqual(ColonyNeedsView.TaskText(in r, 3).Length, ColonyNeedsView.MaxText);
        Assert.LessOrEqual(ColonyNeedsView.SiteText(in r, 3).Length, ColonyNeedsView.MaxText);
    }

    [Test]
    public void ALabelKeyChangesOnlyWithWhatIsDisplayed()
    {
        ColonyNeedsReading a = Task(45f);
        ColonyNeedsLines la = ColonyNeedsView.Evaluate(in a, Forward, Right, in Settings);

        ColonyNeedsReading sameDisplay = a;
        sameDisplay.TaskDistance = 12.2f;
        sameDisplay.TaskSecondsLeft = 45.3f;
        Assert.AreEqual(la.TaskKey, ColonyNeedsView.Evaluate(in sameDisplay, Forward, Right, in Settings).TaskKey);

        ColonyNeedsReading farther = a;
        farther.TaskDistance = 13f;
        Assert.AreNotEqual(la.TaskKey, ColonyNeedsView.Evaluate(in farther, Forward, Right, in Settings).TaskKey);

        ColonyNeedsReading later = a;
        later.TaskSecondsLeft = 44f;
        Assert.AreNotEqual(la.TaskKey, ColonyNeedsView.Evaluate(in later, Forward, Right, in Settings).TaskKey);

        ColonyNeedsReading turned = a;
        turned.TaskPosition = new float2(22f, 10f);
        Assert.AreNotEqual(la.TaskKey, ColonyNeedsView.Evaluate(in turned, Forward, Right, in Settings).TaskKey, "the glyph is part of the key");
    }

    [Test]
    public void OneAccentGoesToTheMoreUrgentRow()
    {
        ColonyNeedsReading hurried = Both(3f, 0.9f);
        Assert.AreEqual(ColonyNeedsRow.Task, ColonyNeedsView.Accent(in hurried, in Settings), "little time left");

        ColonyNeedsReading cold = Both(120f, 0.0f);
        Assert.AreEqual(ColonyNeedsRow.Site, ColonyNeedsView.Accent(in cold, in Settings), "an open building and time to spare");

        ColonyNeedsReading task = Task();
        Assert.AreEqual(ColonyNeedsRow.Task, ColonyNeedsView.Accent(in task, in Settings), "a lone row is the accent");
        ColonyNeedsReading site = Site();
        Assert.AreEqual(ColonyNeedsRow.Site, ColonyNeedsView.Accent(in site, in Settings));
        Assert.AreEqual(ColonyNeedsRow.None, ColonyNeedsView.Accent(default, in Settings));
    }

    [Test]
    public void MarksFollowTheReadingAndVanishWithIt()
    {
        ColonyNeedsReading both = Both(60f, 0.3f);
        Assert.IsTrue(ColonyNeedsView.TryTaskMark(in both, out float2 task));
        Assert.AreEqual(both.TaskPosition, task);
        Assert.IsTrue(ColonyNeedsView.TrySiteMark(in both, out float2 site));
        Assert.AreEqual(both.SiteTarget, site, "the next cell, not the anchor");

        ColonyNeedsReading noTarget = Site();
        noTarget.Flags &= unchecked((byte)~ColonyNeedsReading.TargetFlag);
        Assert.IsFalse(ColonyNeedsView.TrySiteMark(in noTarget, out _), "no cell, no mark");

        Assert.IsFalse(ColonyNeedsView.TryTaskMark(default, out _));
        Assert.IsFalse(ColonyNeedsView.TrySiteMark(default, out _));
    }

    [Test]
    public void EveryBuildResultHasItsOwnLineAndAnUnknownOneReadsUnknown()
    {
        var seen = new HashSet<string>();
        foreach (PlayerBuildResult result in System.Enum.GetValues(typeof(PlayerBuildResult)))
        {
            string text = HudText.BuildResult((byte)result);
            Assert.IsNotEmpty(text, result.ToString());
            Assert.AreNotEqual(HudText.UnknownResult, text, result.ToString());
            Assert.IsTrue(seen.Add(text), result + " shares a line");
        }
        Assert.AreEqual(HudText.UnknownResult, HudText.BuildResult(200));
        Assert.AreEqual(HudText.UnknownResult, HudText.BuildResult((byte)(System.Enum.GetValues(typeof(PlayerBuildResult)).Length)));
    }

    [Test]
    public void OnlyAPlacedOrMendedCellIsQuiet()
    {
        foreach (PlayerBuildResult result in System.Enum.GetValues(typeof(PlayerBuildResult)))
            Assert.AreEqual(result == PlayerBuildResult.Placed || result == PlayerBuildResult.Mended, HudText.BuildIsQuiet((byte)result), result.ToString());
        Assert.IsFalse(HudText.BuildIsQuiet(200));
    }

    [Test]
    public void EveryMarkKindHasAnAcceptedAndARefusedLine()
    {
        foreach (TaskKind kind in new[] { TaskKind.BringFuel, TaskKind.BringFood })
        {
            string ok = HudText.MarkResult((byte)kind, true), refused = HudText.MarkResult((byte)kind, false);
            Assert.AreNotEqual(HudText.UnknownResult, ok, kind.ToString());
            Assert.AreNotEqual(HudText.UnknownResult, refused, kind.ToString());
            Assert.AreNotEqual(ok, refused, kind.ToString());
        }
        Assert.AreEqual(HudText.UnknownResult, HudText.MarkResult((byte)TaskKind.None, true));
        Assert.AreEqual(HudText.UnknownResult, HudText.MarkResult(200, false));
    }

    [Test]
    public void TheHintRowForBuildingIsListedWithItsKeyAndFitsTheLabelCap()
    {
        ref readonly KeyHint hint = ref KeyHints.Of(HintAction.Build);
        Assert.AreEqual("Строить или чинить в колонии", hint.Label);
        Assert.AreEqual("N", hint.Keys);
        Assert.LessOrEqual(hint.Label.Length, ControlHintsView.MaxLabel);

        var state = new ControlHintsState(null);
        Assert.IsFalse(state.IsDone(HintAction.Build));
        Assert.IsTrue(state.Mark(HintAction.Build));
        Assert.IsTrue(state.IsDone(HintAction.Build));
    }
}
