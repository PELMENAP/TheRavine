using System;
using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TheRavine.Base;
using UnityEngine.TestTools;

[Category("Core")]
public class RiveLanguageTests
{
    private RavineLogger _logger;
    private RiveRuntime _runtime;

    [SetUp]
    public void SetUp()
    {
        _logger = new RavineLogger(null);
        _runtime = new RiveRuntime(null, _logger);
    }

    [TearDown]
    public void TearDown()
    {
        _runtime.Dispose();
        _logger.Dispose();
    }

    private async UniTask Expect(int expected, string source)
    {
        Assert.IsNull(_runtime.LoadFile("script", source));
        var result = await _runtime.ExecuteScriptAsync("script");
        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.AreEqual(expected, result.ReturnValue);
    }

    private async UniTask<string> Fails(string source)
    {
        Assert.IsNull(_runtime.LoadFile("script", source));
        var result = await _runtime.ExecuteScriptAsync("script");
        Assert.IsFalse(result.Success);
        return result.ErrorMessage;
    }

    [UnityTest]
    public IEnumerator WhileBreakAndContinue() => UniTask.ToCoroutine(async () =>
    {
        await Expect(10, "int i = 0\nwhile i < 10\ni = i + 1\nend\n>> i");
        await Expect(3, "int i = 0\nwhile 1\ni = i + 1\nif i == 3\nbreak\nend\nend\n>> i");
        await Expect(8, "int s = 0\nfor i = 1 to 5\nif i == 3\ncontinue\nend\nif i == 5\nbreak\nend\ns = s + i\nend\n>> s + 1");
    });

    [UnityTest]
    public IEnumerator EndlessWhileStopsOnTheOperationBudget() => UniTask.ToCoroutine(async () =>
    {
        var program = new RiveParser(_logger).Parse("endless", "while 1\nend");
        var executor = new RiveExecutor(_runtime, new InputStreamManager(), new InteractorRegistry(_logger));
        var result = await executor.ExecuteAsync(program, Array.Empty<int>(), new RiveRun { OperationCount = 9900 });

        Assert.IsFalse(result.Success);
        StringAssert.Contains("Operation limit", result.ErrorMessage);
    });

    [UnityTest]
    public IEnumerator ElifTakesTheFirstTrueBranch() => UniTask.ToCoroutine(async () =>
    {
        const string source = "int x = {0}\nif x == 1\n>> 10\nelif x == 2\n>> 20\nelif x == 3\n>> 30\nelse\n>> 40\nend";
        for (int x = 1; x <= 4; x++) await Expect(x * 10, source.Replace("{0}", x.ToString()));
    });

    [UnityTest]
    public IEnumerator OperatorsAreDefinedForEveryInput() => UniTask.ToCoroutine(async () =>
    {
        await Expect(2, ">> 17 % 5");
        await Expect(0, ">> 17 % 0");
        await Expect(0, "int m = -2147483647 - 1\n>> m % -1");
        await Expect(int.MinValue, "int m = -2147483647 - 1\n>> m / -1");
        await Expect(0, ">> 0 && missing()");
        await Expect(1, ">> 1 || missing()");
    });

    [UnityTest]
    public IEnumerator ArrayAndMathFunctions() => UniTask.ToCoroutine(async () =>
    {
        await Expect(6, "int a = array(3, 2)\n>> sum(a)");
        await Expect(9, "int a = [4, 9, 2]\n>> max(a)");
        await Expect(2, "int a = [4, 9, 2]\n>> min(a)");
        await Expect(3, "int a = [4, 9, 2]\n>> len(a)");
        await Expect(5, ">> dist(0, 0, 3, 4)");
        await Expect(-1, ">> sign(-7)");
        StringAssert.Contains("array", await Fails("int a = array(100000)"));
    });

    [UnityTest]
    public IEnumerator SensorIsReadByName() => UniTask.ToCoroutine(async () =>
    {
        _runtime.RegisterSensor("rain", () => 42);
        await Expect(43, ">> sense(rain) + 1");
        StringAssert.Contains("nowhere", await Fails(">> sense(nowhere)"));
    });

    [UnityTest]
    public IEnumerator ErrorNamesTheScriptAndTheSourceLine() => UniTask.ToCoroutine(async () =>
    {
        StringAssert.StartsWith("script:4:", await Fails("& comment\n\nint x = 1\nint y = missing()"));
    });

    internal static void ExpectParseError(string reason, string file = null)
    {
        string failure = @"Line \d+: " + Regex.Escape(reason) + "$";
        LogAssert.Expect(LogType.Error, new Regex(@"^\[ERROR\] " + failure));
        if (file != null)
            LogAssert.Expect(LogType.Error, new Regex(@"^\[ERROR\] Failed to load " + Regex.Escape(file) + ": " + failure));
    }

    [Test]
    public void ParseErrorNamesTheSourceLine()
    {
        LogAssert.Expect(LogType.Error, "[ERROR] Line 3: Expected variable name");
        Assert.AreEqual(3, Assert.Throws<RiveParseException>(() => new RiveParser(_logger).Parse("p", "& comment\n\nint = 1")).Line);
        ExpectParseError("'break' outside a loop", "p");
        StringAssert.Contains("outside a loop", _runtime.LoadFile("p", "break"));
        ExpectParseError("Unexpected 'else' outside an if block", "p");
        StringAssert.Contains("outside an if", _runtime.LoadFile("p", "int x = 1\nelse\n>> 1"));
        Assert.IsNull(_runtime.LoadFile("empty", ""));
    }

    [Test]
    public void LongElifChainIsRejected()
    {
        var source = new System.Text.StringBuilder("if 1\n");
        for (int i = 0; i < 4000; i++) source.Append("elif 1\n");
        ExpectParseError($"Nesting is deeper than {RiveParser.MaxNestingDepth} levels", "chain");
        StringAssert.Contains("Nesting", _runtime.LoadFile("chain", source.Append("end").ToString()));
    }

    [UnityTest]
    public IEnumerator ScheduleRepeatsTheNewestVersionUntilStopped() => UniTask.ToCoroutine(async () =>
    {
        int last = 0, runs = 0;
        using var runtime = new RiveRuntime(command =>
        {
            last = int.Parse(command.Split(' ')[1]);
            runs++;
            return UniTask.FromResult(true);
        }, _logger);
        runtime.LoadFile("tick", "~mark 1");

        Assert.IsNull(runtime.StartSchedule("tick", RiveRuntime.MinScheduleIntervalMs, Array.Empty<int>(), null));
        Assert.AreEqual(1, runs);
        Assert.AreEqual(1, last);

        runtime.LoadFile("tick", "~mark 2");
        for (int i = 0; i < 10000 && runs < 2; i++) await UniTask.Yield();
        Assert.AreEqual(2, last);

        Assert.IsTrue(runtime.StopSchedule("tick"));
        Assert.AreEqual(0, runtime.Schedules.Count);
        Assert.IsFalse(runtime.StopSchedule("tick"));
    });

    [Test]
    public void ScheduleRefusesBadRequestsAndStopsOnFailure()
    {
        var none = Array.Empty<int>();
        _runtime.LoadFile("bad", ">> missing()");
        Assert.IsNotNull(_runtime.StartSchedule("absent", 1000, none, null));
        Assert.IsNotNull(_runtime.StartSchedule("bad", RiveRuntime.MinScheduleIntervalMs - 1, none, null));

        string failed = null;
        Assert.IsNull(_runtime.StartSchedule("bad", 1000, none, (name, _) => failed = name));
        Assert.AreEqual("bad", failed);
        Assert.AreEqual(0, _runtime.Schedules.Count);
    }

    [Test]
    public void CancelAllEndsSchedulesAndTheirNumberIsCapped()
    {
        var none = Array.Empty<int>();
        for (int i = 0; i <= RiveRuntime.MaxSchedules; i++) _runtime.LoadFile("s" + i, ">> 1");
        for (int i = 0; i < RiveRuntime.MaxSchedules; i++) Assert.IsNull(_runtime.StartSchedule("s" + i, 60000, none, null));
        Assert.IsNotNull(_runtime.StartSchedule("s" + RiveRuntime.MaxSchedules, 60000, none, null));

        _runtime.CancelAll();
        Assert.AreEqual(0, _runtime.Schedules.Count);
    }
}
