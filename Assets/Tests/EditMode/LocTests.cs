using System;
using System.Globalization;
using NUnit.Framework;
using TheRavine.Base;

public abstract class RussianUiTests
{
    private string previousLanguage;

    [OneTimeSetUp]
    public void SelectRussian()
    {
        previousLanguage = Loc.Current;
        Loc.Set("ru");
    }

    [OneTimeTearDown]
    public void RestoreLanguage() => Loc.Init(previousLanguage);
}

[Category("Core")]
public class LocTests
{
    private string previous;

    [SetUp]
    public void Remember() => previous = Loc.Current;

    [TearDown]
    public void Restore() => Loc.Init(previous);

    [TestCase("en", "Settings", "Language")]
    [TestCase("ru", "Настройки", "Язык")]
    [TestCase("ru++", "Предписания божьи", "Слово")]
    [TestCase("es", "Ajustes", "Idioma")]
    [TestCase("zh-Hans", "设置", "语言")]
    public void MenuTableLoadsAsTextAsset(string code, string settings, string language)
    {
        var asset = UnityEngine.Resources.Load<UnityEngine.TextAsset>("Localization/" + code);
        Assert.IsNotNull(asset, $"Missing TextAsset for {code}");
        Assert.AreEqual(settings, Loc.Parse(asset.text)["menu.settings"]);
        Loc.Init(code);
        Assert.AreEqual(settings, Loc.Get("menu.settings"));
        Assert.AreEqual(language, Loc.Get("settings.language"));
        Assert.AreEqual("1920 × 1080", Loc.Format("settings.size", 1920, 1080));
    }

    [Test]
    public void TableEscapesAreDecodedOnce()
    {
        var table = Loc.Parse("\uFEFF# comment\r\n\nkey\tя\\n\\t\\\\n\r\n");
        Assert.AreEqual(1, table.Count);
        Assert.AreEqual("я\n\t\\n", table["key"]);
        Assert.Throws<FormatException>(() => Loc.Parse("bad row"));
        Assert.Throws<ArgumentException>(() => Loc.Parse("k\ta\nk\tb"));
    }

    [Test]
    public void MissingTrailingSpacesAreRestoredFromReference()
    {
        var reference = Loc.Parse("a\tWith one \nb\tWith two  \nc\tPlain\nd\tAlready ");
        var table = Loc.Parse("a\tОдна\nb\tДве\nc\tБез\nd\tЕсть ");
        Loc.RestoreTrailingSpaces(table, reference);
        Assert.AreEqual("Одна ", table["a"]);
        Assert.AreEqual("Две  ", table["b"]);
        Assert.AreEqual("Без", table["c"]);
        Assert.AreEqual("Есть ", table["d"]);
    }

    [Test]
    [Category("Performance")]
    public void FirstAvailableTranslationWins()
    {
        var overlay = Loc.Parse("a\t++");
        var ru = Loc.Parse("a\tа\nb\tб");
        var en = Loc.Parse("a\tA\nb\tB\nc\tC");
        Assert.AreEqual("++", Loc.Resolve("a", overlay, ru, en));
        Assert.AreEqual("б", Loc.Resolve("b", overlay, ru, en));
        Assert.AreEqual("C", Loc.Resolve("c", overlay, ru, en));
        Assert.AreEqual("d", Loc.Resolve("d", overlay, ru, en));
        Loc.Init("ru++");
        Assert.AreEqual("Изыти с игры", Loc.Get("menu.quit"));
        Assert.AreEqual("Слово", Loc.Get("settings.language"));
        AllocationAssert.Zero(() =>
        {
            Loc.Get("menu.quit");
            Loc.Get("settings.language");
            Loc.Get("missing");
        }, 1000, "Loc.Get");
    }

    [TestCase(1, "мир", "world")]
    [TestCase(2, "мира", "worlds")]
    [TestCase(5, "миров", "worlds")]
    [TestCase(11, "миров", "worlds")]
    [TestCase(12, "миров", "worlds")]
    [TestCase(21, "мир", "worlds")]
    public void PluralForms(int count, string russian, string english)
    {
        foreach (var code in Loc.Available)
        {
            Loc.Set(code);
            string expected = code switch
            {
                "en" => english,
                "es" => count == 1 ? "mundo" : "mundos",
                "zh-Hans" => "个世界",
                _ => russian
            };
            Assert.AreEqual(expected, Loc.Plural("worlds.count", count));
        }
    }

    [Test]
    public void FormattingIsInvariant()
    {
        Loc.Set("ru");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            Assert.AreEqual("1.25", Loc.Format("worlds.speed", 1.25f));
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Test]
    public void OnlyChangesNotifyAndCachedLabelsFollowSelection()
    {
        Loc.Set("en");
        Assert.AreEqual("Low", GraphicsOptions.Labels[0]);
        int calls = 0;
        void Record() => calls++;
        Loc.Changed += Record;
        try
        {
            Loc.Set("ru");
            Loc.Set("ru");
            Assert.AreEqual("Низкое", GraphicsOptions.Labels[0]);
        }
        finally { Loc.Changed -= Record; }
        Loc.Set("en");
        Assert.AreEqual(1, calls);
    }

    [Test]
    public void LanguageSurvivesSettingsCopies()
    {
        var defaults = new TheRavine.Base.GlobalSettings();
        Assert.AreEqual("", defaults.language);
        var selected = defaults.Clone();
        selected.language = "ru++";
        Assert.IsFalse(defaults.Equals(selected));
        Assert.AreEqual("ru++", selected.Clone().language);
    }

    [TestCase(HintList.HintCategory.Irony, 9)]
    [TestCase(HintList.HintCategory.Philosophy, 8)]
    [TestCase(HintList.HintCategory.Mechanics, 8)]
    [TestCase(HintList.HintCategory.Meta, 12)]
    public void HintCategoryKeysAreContiguousInAllLanguages(HintList.HintCategory category, int expectedCount)
    {
        string prefix = HintList.GetCategoryPrefix(category);
        Assert.IsNotNull(prefix);
        foreach (var code in Loc.Available)
        {
            Loc.Set(code);
            for (int i = 0; i < expectedCount; i++)
                Assert.IsTrue(Loc.Contains(prefix + i), $"Missing {prefix}{i} in {code}");
            Assert.IsFalse(Loc.Contains(prefix + expectedCount), $"Unexpected {prefix}{expectedCount} in {code}");
        }
    }

    [Test]
    public void HintListResolvesTextFromActiveLanguage()
    {
        var list = UnityEngine.ScriptableObject.CreateInstance<HintList>();
        try
        {
            var groupsField = typeof(HintList).GetField("groups",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var groupType = typeof(HintList).GetNestedType("HintGroup", System.Reflection.BindingFlags.NonPublic);
            var array = Array.CreateInstance(groupType, 1);
            object group = Activator.CreateInstance(groupType);
            groupType.GetField("category").SetValue(group, HintList.HintCategory.Meta);
            array.SetValue(group, 0);
            groupsField.SetValue(list, array);

            Loc.Set("en");
            string enText = list.GetRandom(HintList.HintCategory.Meta).Text;
            Assert.IsNotEmpty(enText);

            Loc.Set("ru");
            string ruText = list.GetRandom(HintList.HintCategory.Meta).Text;
            Assert.IsNotEmpty(ruText);
            Assert.AreNotEqual(enText, ruText);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(list);
        }
    }
}
