using System;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.IO;
using System.Text;
using UnityEngine;

public class RavineLogger : IDisposable
{
    private readonly string logFilePath;
    private readonly Action<string> onMessageDisplayTerminal;
    public const int MaxLoggedErrors = 128;
    private readonly string[] loggedErrors = new string[MaxLoggedErrors];
    private int loggedErrorsNext;
    private int loggedErrorsCount;
    private byte criticalErrorNumber;
    private readonly byte maxCriticalNumber = 10;

    private const int FlushChars = 8192;
    private const long MaxFileChars = 16L * 1024 * 1024;

    private readonly StringBuilder pending = new(FlushChars * 2);
    private readonly object fileLock = new();
    private long fileChars;
    private long lastFlushTicks;
    private bool fileLimitReached;

    private readonly bool isDebugBuild = Debug.isDebugBuild;
    
    private const string ErrorPrefix = "[ERROR] ";
    private const string WarningPrefix = "[WARNING] ";
    private const string InfoPrefix = "[INFO] ";
    private const string CriticalPrefix = "[CRITICAL] ";

    public RavineLogger(Action<string> onMessageDisplayTerminal, string logFileName = "game_log.txt")
    {
        criticalErrorNumber = 0;
        this.onMessageDisplayTerminal = onMessageDisplayTerminal;
        logFilePath = Path.Combine(Application.persistentDataPath, logFileName);
        
        File.WriteAllText(logFilePath, $"Game Log Started: {DateTime.Now}\n");
        lastFlushTicks = Stopwatch.GetTimestamp();
        Application.quitting += Flush;
    }

    public int LoggedErrorCount => loggedErrorsCount;

    private bool WasLogged(string message)
    {
        for (int i = 0; i < loggedErrorsCount; i++)
        {
            if (string.Equals(loggedErrors[i], message, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void RememberError(string message)
    {
        loggedErrors[loggedErrorsNext] = message;
        loggedErrorsNext = (loggedErrorsNext + 1) % MaxLoggedErrors;
        if (loggedErrorsCount < MaxLoggedErrors)
            loggedErrorsCount++;
    }

    public void LogError(string message)
    {
        bool seen = WasLogged(message);
        if (seen)
        {
            criticalErrorNumber++;
        }

        string logMessage = ErrorPrefix + message;
        
        if (isDebugBuild)
        {
            Debug.LogError(logMessage);
        }
        
        WriteToFile(logMessage, true);
        DisplayInGameConsole(logMessage);

        if (!seen)
            RememberError(message);

        if (criticalErrorNumber > maxCriticalNumber)
            StopApplication();
    }

    public void LogWarning(string message)
    {
        string logMessage = WarningPrefix + message;
        
        if (isDebugBuild)
        {
            Debug.LogWarning(logMessage);
        }
        
        WriteToFile(logMessage);
        DisplayInGameConsole(logMessage);
    }

    public void LogInfo(string message) => LogInfo(message, true);

    public void LogInfo(string message, bool showInTerminal)
    {
        string logMessage = InfoPrefix + message;
        
        if (isDebugBuild)
        {
            Debug.Log(logMessage);
        }
        
        WriteToFile(logMessage);
        if (showInTerminal)
            DisplayInGameConsole(logMessage);
    }

    public void LogCritical(string message)
    {
        criticalErrorNumber++;
        
        string logMessage = CriticalPrefix + message;
        
        if (isDebugBuild)
        {
            Debug.LogError(logMessage);
        }
        
        WriteToFile(logMessage, true);
        DisplayInGameConsole(logMessage);

        if (criticalErrorNumber > maxCriticalNumber)
            StopApplication();
    }

    private void WriteToFile(string message, bool flushNow = false)
    {
        lock (fileLock)
        {
            if (fileLimitReached) return;

            int startLength = pending.Length;
            pending.Append(DateTime.Now);
            pending.Append(": ");
            pending.Append(message);
            pending.Append('\n');

            fileChars += pending.Length - startLength;
            if (fileChars > MaxFileChars)
            {
                pending.Length = startLength;
                fileLimitReached = true;
                pending.Append(DateTime.Now);
                pending.Append(": ");
                pending.Append(CriticalPrefix);
                pending.Append("Log size limit reached, file logging stopped\n");
                FlushLocked();
                return;
            }

            if (flushNow || pending.Length >= FlushChars || Stopwatch.GetTimestamp() - lastFlushTicks >= Stopwatch.Frequency)
                FlushLocked();
        }
    }

    public void Dispose()
    {
        Application.quitting -= Flush;
        Flush();
    }

    public void Flush()
    {
        lock (fileLock) FlushLocked();
    }

    private void FlushLocked()
    {
        lastFlushTicks = Stopwatch.GetTimestamp();
        if (pending.Length == 0) return;

        try
        {
            File.AppendAllText(logFilePath, pending.ToString());
        }
        catch (Exception ex)
        {
            string errorMsg = "Failed to write to log file: " + ex.Message;
            
            if (isDebugBuild)
            {
                Debug.LogError(ErrorPrefix + errorMsg);
            }
            
            onMessageDisplayTerminal?.Invoke(ErrorPrefix + errorMsg);
        }
        pending.Clear();
    }

    private void DisplayInGameConsole(string message)
    {
        if (onMessageDisplayTerminal == null)
        {
            string errorMsg = "onMessageDisplayTerminal action not exist";
            WriteToFile(ErrorPrefix + errorMsg);
        }
        else
        {
            onMessageDisplayTerminal.Invoke(message);
        }
    }

    private void StopApplication()
    {
        string criticalMsg = "Too many critical errors occurred. Application will now close.";
        
        Debug.LogError(criticalMsg);
        WriteToFile(CriticalPrefix + criticalMsg, true);
        
        onMessageDisplayTerminal?.Invoke(CriticalPrefix + criticalMsg);
        
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
