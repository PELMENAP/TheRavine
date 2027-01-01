using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

[Category("Core")]
public class SpeechMeaningTests
{
    private const int Colony = 3;
    private const int Danger = 1 << 0;
    private const int Food = 1 << 1;

    private SimulationRules _rules;
    private SpeechLexicon _lexicon;

    [SetUp]
    public void SetUp()
    {
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        SimulationRules.Bind(_rules);
        _lexicon = ScriptableObject.CreateInstance<SpeechLexicon>();
        SpeechMetrics.Reset();
    }

    [TearDown]
    public void TearDown()
    {
        SpeechMetrics.Reset();
        SimulationRules.Bind(null);
        Object.DestroyImmediate(_lexicon);
        Object.DestroyImmediate(_rules);
    }

    private static Utterance Said(int token, int context, int speaker = 1)
        => new Utterance { Tokens = Utterance.SetToken(0, 0, token), Len = 1, Context = (byte)context, Speaker = speaker };

    private static Utterance Heard(int token)
        => new Utterance { Tokens = Utterance.SetToken(0, 0, token), Len = 1, Speaker = 1, Flags = Utterance.FlagKin };

    private static void Say(int token, int context, int times, int colony = Colony)
    {
        var u = Said(token, context);
        for (int i = 0; i < times; i++) SpeechMetrics.RecordEmission(in u, colony);
    }

    private static void Hear(int token, EntityAction action, int times, int colony = Colony)
    {
        var u = Heard(token);
        for (int i = 0; i < times; i++) SpeechMetrics.RecordHeard(in u, (int)action, colony);
    }

    [Test]
    public void RepeatedCooccurrenceWithAContextYieldsAStableMeaning()
    {
        Say(5, Danger, 40);
        Say(9, Food, 40);

        Assert.AreEqual(Danger, SpeechMetrics.MeaningContextMask(SpeechMetrics.Meaning(Colony, 5)));
        Assert.AreEqual(Food, SpeechMetrics.MeaningContextMask(SpeechMetrics.Meaning(Colony, 9)));
        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));
        Assert.AreEqual("food", SpeechLexicon.Meaning(Colony, 9));

        Say(5, Food, 6);
        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));
        Say(5, Danger, 10);
        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));
    }

    [Test]
    public void MeaningBelongsToTheColonyThatObservedIt()
    {
        Say(5, Danger, 40);
        Say(9, Food, 40);
        Say(5, Food, 40, Colony + 1);
        Say(9, Danger, 40, Colony + 1);

        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));
        Assert.AreEqual("food", SpeechLexicon.Meaning(Colony + 1, 5));
        Assert.AreEqual(string.Empty, SpeechLexicon.Meaning(Colony + 2, 5));
        Assert.AreEqual(0, SpeechMetrics.Meaning(-1, 5));
        Assert.AreEqual(0, SpeechMetrics.Meaning(Colony, -1));
        Assert.AreEqual(0, SpeechMetrics.Meaning(int.MaxValue, 5));
    }

    [Test]
    public void FewSamplesGiveNoMeaning()
    {
        Say(5, Danger, _rules.SpeechMeaningMinSamples - 1);
        Assert.AreEqual(0, SpeechMetrics.Meaning(Colony, 5));
    }

    [Test]
    public void AContextPresentWithEveryTokenCarriesNoMeaning()
    {
        Say(5, Danger | Food, 30);
        Say(9, Food, 30);

        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));
        Assert.AreEqual(string.Empty, SpeechLexicon.Meaning(Colony, 9));
    }

    [Test]
    public void ReflexAndExternalUtterancesAreNotObserved()
    {
        var reflex = Said(5, Danger);
        reflex.Flags = Utterance.FlagReflex;
        var external = Said(5, Danger, Utterance.External);
        for (int i = 0; i < 40; i++)
        {
            SpeechMetrics.RecordEmission(in reflex, Colony);
            SpeechMetrics.RecordEmission(in external, Colony);
        }
        Assert.AreEqual(0, SpeechMetrics.Meaning(Colony, 5));
    }

    [Test]
    public void ListenerActionsAfterAKinTokenYieldAStableActionMeaning()
    {
        Hear(7, EntityAction.Eat, 20);
        Hear(8, EntityAction.MoveTo, 20);

        int key = SpeechMetrics.Meaning(Colony, 7);
        Assert.AreEqual((int)EntityAction.Eat, SpeechMetrics.MeaningAction(key));
        Assert.AreEqual(0, SpeechMetrics.MeaningContextMask(key));
        Assert.AreEqual(">eat", SpeechLexicon.Meaning(Colony, 7));
        Assert.AreEqual(">moveto", SpeechLexicon.Meaning(Colony, 8));

        Hear(7, EntityAction.MoveTo, 4);
        Assert.AreEqual(">eat", SpeechLexicon.Meaning(Colony, 7));
    }

    [Test]
    public void StrangerTokensDoNotShapeTheListenersMeaning()
    {
        var stranger = Heard(7);
        stranger.Flags = 0;
        for (int i = 0; i < 40; i++) SpeechMetrics.RecordHeard(in stranger, (int)EntityAction.Attack, Colony);
        Assert.AreEqual(0, SpeechMetrics.Meaning(Colony, 7));
    }

    [Test]
    public void ContextAndActionJoinInOneMeaning()
    {
        Say(5, Danger, 30);
        Say(9, Food, 30);
        Hear(5, EntityAction.Attack, 30);
        Hear(9, EntityAction.Eat, 30);

        Assert.AreEqual("danger >attack", SpeechLexicon.Meaning(Colony, 5));
        Assert.AreEqual("food >eat", SpeechLexicon.Meaning(Colony, 9));
    }

    [Test]
    public void OldUsageFadesWhenTheColonyChangesItsLanguage()
    {
        Say(5, Danger, 40);
        Say(9, 0, 40);
        Assert.AreEqual("danger", SpeechLexicon.Meaning(Colony, 5));

        for (int i = 0; i < 600; i++)
        {
            Say(5, Food, 1);
            Say(9, 0, 1);
        }
        Assert.AreEqual("food", SpeechLexicon.Meaning(Colony, 5));
    }

    [Test]
    public void ResetForgetsEveryMeaning()
    {
        Say(5, Danger, 40);
        Hear(5, EntityAction.Attack, 40);
        SpeechMetrics.Reset();
        Assert.AreEqual(0, SpeechMetrics.Meaning(Colony, 5));
    }

    [Test]
    [Category("Performance")]
    public void RecordingOnTheTickPathAllocatesNothing()
    {
        var said = Said(5, Danger | Food);
        said.Tokens = Utterance.SetToken(said.Tokens, 1, 11);
        said.Len = 2;
        var heard = Heard(5);
        int step = 0;

        AllocationAssert.Zero(() =>
        {
            SpeechMetrics.RecordEmission(in said, Colony);
            SpeechMetrics.RecordHeard(in heard, step++ % ActionCatalog.Count, Colony);
            SpeechMetrics.Meaning(Colony, 5);
        }, 2000, "speech meaning tables");
    }

    [Test]
    public void WorldLabelShowsTokensAndObservedMeaning()
    {
        Say(5, Danger, 40);
        Say(9, Food, 40);
        ushort tokens = Utterance.SetToken(Utterance.SetToken(0, 0, 5), 1, 9);
        var sb = new StringBuilder();

        _lexicon.AppendWorldLabel(sb, Colony, tokens, 2, 64);
        Assert.AreEqual("t5 t9 : danger / food", sb.ToString());

        _lexicon.AppendWorldLabel(sb, Colony + 1, tokens, 2, 64);
        Assert.AreEqual("t5 t9", sb.ToString());

        _lexicon.AppendWorldLabel(sb, Colony, tokens, 1, 64);
        Assert.AreEqual("t5 : danger", sb.ToString());
    }

    [Test]
    public void WorldLabelIsOneLineAndNeverLongerThanTheCap()
    {
        var so = new SerializedObject(_lexicon);
        var labels = so.FindProperty("tokenLabels");
        labels.arraySize = SimulationRules.SpeechVocab;
        labels.GetArrayElementAtIndex(3).stringValue = "<b>a\nb\r\tc</b>" + new string('x', 200);
        so.ApplyModifiedPropertiesWithoutUndo();

        ushort tokens = Utterance.SetToken(Utterance.SetToken(0, 0, 3), 1, 3);
        var sb = new StringBuilder();
        for (int cap = 0; cap <= 40; cap += 4)
        {
            int length = _lexicon.AppendWorldLabel(sb, Colony, tokens, 2, cap);
            Assert.LessOrEqual(length, cap);
            Assert.AreEqual(length, sb.Length);
            for (int i = 0; i < sb.Length; i++) Assert.IsFalse(char.IsControl(sb[i]), $"control char at {i}, cap {cap}");
        }
    }

    [Test]
    public void WorldLabelIgnoresOutOfRangeTokensAndColonies()
    {
        var sb = new StringBuilder();
        Assert.DoesNotThrow(() => _lexicon.AppendWorldLabel(sb, -5, ushort.MaxValue, 99, 16));
        Assert.DoesNotThrow(() => _lexicon.AppendWorldLabel(sb, int.MaxValue, 0, 0, 16));
        Assert.AreEqual(string.Empty, sb.ToString());
        Assert.AreEqual(string.Empty, SpeechLexicon.MeaningText(-1));
        Assert.AreEqual(string.Empty, SpeechLexicon.MeaningText(int.MaxValue));
    }
}
