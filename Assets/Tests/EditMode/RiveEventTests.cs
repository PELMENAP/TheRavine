using System;
using System.IO;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine;

[Category("Core")]
public class RiveEventTests
{
    private static readonly int[] None = Array.Empty<int>();

    private RavineLogger _logger;
    private RiveRuntime _runtime;
    private string _commands;
    private bool _storm;

    [SetUp]
    public void SetUp()
    {
        _commands = "";
        _storm = false;
        _logger = new RavineLogger(null);
        _runtime = new RiveRuntime(command =>
        {
            _commands += command + ";";
            return UniTask.FromResult(true);
        }, _logger);
        _runtime.DefineEvent("storm", "", _ => _storm);
        _runtime.DefineEvent("wound", "");
        _runtime.LoadFile("hide", "(n)\n~hide {n}");
    }

    [TearDown]
    public void TearDown()
    {
        _runtime.Dispose();
        _logger.Dispose();
    }

    [Test]
    public void ScriptGesturesOnlyCallLoadedNamesAndKeepTerminalValidation()
    {
        Assert.IsNull(_runtime.LoadFile("alarm", "~mark 7"));
        var bus = Type.GetType("TheRavine.Extensions.GestureCommandBus, Assembly-CSharp", true);
        var route = bus.GetMethod("Route", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        string line = null, error = null;
        void Draw(string name)
        {
            Action<string> terminal = value => line = value;
            Action<string> fail = value => error = value;
            var task = (UniTask)route.Invoke(null, new object[] { name, _runtime, null, terminal, fail });
            task.GetAwaiter().GetResult();
        }

        Draw("rive:alarm");
        Assert.AreEqual("~mark 7;", _commands);
        Assert.IsNull(line);
        Draw("rive:alarm ~mark 8");
        Assert.IsNotNull(error);
        Assert.AreEqual("~mark 7;", _commands);
        Assert.IsNull(line);
        Draw("~execute alarm");
        Assert.AreEqual("~execute alarm", line);
    }

    [Test]
    public void StateEventFiresOnceWhenTheStateBegins()
    {
        Assert.IsNull(_runtime.AddHandler("storm", "hide", new[] { 7 }));
        _runtime.PollEvents(null);
        Assert.AreEqual("", _commands);

        _storm = true;
        _runtime.PollEvents(null);
        _runtime.PollEvents(null);
        Assert.AreEqual("~hide 7;", _commands);
        Assert.AreEqual(1, _runtime.Handlers[0].Runs);
    }

    [Test]
    public void StateThatHeldBeforeTheHandlerIsNotABeginning()
    {
        _storm = true;
        _runtime.PollEvents(null);
        _runtime.AddHandler("storm", "hide", new[] { 1 });
        _runtime.PollEvents(null);
        _runtime.PollEvents(null);
        Assert.AreEqual("", _commands);
    }

    [Test]
    public void StateSeesItsPreviousAnswer()
    {
        float charge = 0f;
        _runtime.DefineEvent("charged", "", on => charge >= (on ? 0.2f : 0.5f));
        _runtime.AddHandler("charged", "hide", new[] { 1 });
        _runtime.PollEvents(null);

        foreach (float value in new[] { 0.6f, 0.3f, 0.6f })
        {
            charge = value;
            _runtime.PollEvents(null);
        }
        Assert.AreEqual(1, _runtime.Handlers[0].Runs + _runtime.Handlers[0].Skipped);
    }

    [Test]
    public void FrequentEventIsHeldBack()
    {
        _runtime.AddHandler("wound", "hide", new[] { 2 });
        _runtime.RaiseEvent("wound", null);
        _runtime.RaiseEvent("wound", null);
        Assert.AreEqual(1, _runtime.Handlers[0].Runs);
        Assert.AreEqual(1, _runtime.Handlers[0].Skipped);
    }

    [Test]
    public void FailedScriptIsReportedAndKeepsItsHandler()
    {
        string failed = null;
        _runtime.AddHandler("wound", "absent", None);
        _runtime.RaiseEvent("wound", (name, _) => failed = name);
        Assert.AreEqual("absent", failed);
        Assert.AreEqual(1, _runtime.Handlers.Count);
    }

    [Test]
    public void HandlersAreReplacedCappedAndRemoved()
    {
        Assert.IsNotNull(_runtime.AddHandler("nowhere", "hide", None));
        Assert.IsNull(_runtime.AddHandler("wound", "hide", new[] { 1 }));
        Assert.IsNull(_runtime.AddHandler("wound", "hide", new[] { 2 }));
        Assert.AreEqual(1, _runtime.Handlers.Count);
        Assert.AreEqual(2, _runtime.Handlers[0].Args[0]);

        for (int i = 1; i < RiveRuntime.MaxHandlers; i++) Assert.IsNull(_runtime.AddHandler("storm", "s" + i, None));
        Assert.IsNotNull(_runtime.AddHandler("storm", "extra", None));

        Assert.AreEqual(1, _runtime.RemoveHandlers(null, "hide"));
        Assert.AreEqual(RiveRuntime.MaxHandlers - 1, _runtime.RemoveHandlers("storm", null));
        Assert.AreEqual(0, _runtime.Handlers.Count);
    }

    [Test]
    public void LanguageGuideParsesAndNamesEveryFunction()
    {
        string guide = File.ReadAllText(Path.Combine(Application.dataPath, "../docs/RIVE.md")).Replace("\r", "");
        var examples = Regex.Matches(guide, "```rive\n(.*?)```", RegexOptions.Singleline);
        Assert.Greater(examples.Count, 0);
        foreach (Match example in examples)
            Assert.IsNull(_runtime.LoadFile("example", example.Groups[1].Value), example.Groups[1].Value);

        foreach (string function in RiveBuiltInFunctions.GetFunctionNames())
            StringAssert.Contains("`" + function + "(", guide);
    }
}
