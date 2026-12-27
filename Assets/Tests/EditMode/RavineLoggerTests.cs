using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class RavineLoggerTests
{
    private string _fileName;
    private RavineLogger _logger;

    [SetUp]
    public void SetUp()
    {
        _fileName = "logger_test_" + Guid.NewGuid().ToString("N") + ".txt";
        _logger = new RavineLogger(null, _fileName);
    }

    [TearDown]
    public void TearDown()
    {
        _logger.Dispose();
        string path = Path.Combine(Application.persistentDataPath, _fileName);
        if (File.Exists(path)) File.Delete(path);
    }

    private void LogExpectedError(string message)
    {
        LogAssert.Expect(LogType.Error, "[ERROR] " + message);
        _logger.LogError(message);
    }

    [Test]
    public void LoggedErrorsAreBoundedByTheRingBuffer()
    {
        for (int i = 0; i < RavineLogger.MaxLoggedErrors + 1; i++)
            LogExpectedError("distinct error " + i);

        Assert.AreEqual(RavineLogger.MaxLoggedErrors, _logger.LoggedErrorCount);

        for (int i = 0; i < RavineLogger.MaxLoggedErrors * 4; i++)
            LogExpectedError("another distinct error " + i);

        Assert.AreEqual(RavineLogger.MaxLoggedErrors, _logger.LoggedErrorCount);
    }

    [Test]
    public void TerminalReceivesPlainPrefixesAndLiteralMessages()
    {
        _logger.Dispose();
        string output = null;
        _logger = new RavineLogger(line => output = line, _fileName);
        _logger.LogInfo("value < limit");
        Assert.AreEqual("[INFO] value < limit", output);
        LogExpectedError("missing file");
        Assert.AreEqual("[ERROR] missing file", output);
    }

    [Test]
    public void RepeatedMessageIsStoredOnce()
    {
        LogExpectedError("same");
        LogExpectedError("same");
        LogExpectedError("same");

        Assert.AreEqual(1, _logger.LoggedErrorCount);
    }
}
