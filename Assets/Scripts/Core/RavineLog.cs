using System;

public static class RavineLog
{
    private static RavineLogger _logger;

    public static bool IsInitialized => _logger != null;

    public static void Initialize(RavineLogger logger)
    {
        if (logger == null)
            throw new ArgumentNullException(nameof(logger));

        _logger = logger;
    }

    public static void Shutdown()
    {
        _logger = null;
    }

    public static void Error(string message)
    {
        if (_logger != null) _logger.LogError(message);
        else UnityEngine.Debug.LogError(message);
    }

    public static void Warning(string message)
    {
        if (_logger != null) _logger.LogWarning(message);
        else UnityEngine.Debug.LogWarning(message);
    }

    public static void Info(string message, bool showInTerminal = true)
    {
        _logger?.LogInfo(message, showInTerminal);
    }

    public static void Critical(string message)
    {
        _logger?.LogCritical(message);
    }
}