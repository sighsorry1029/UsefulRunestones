using System;
using System.Collections.Generic;

namespace UsefulRunestones;

internal static partial class UsefulRunestonesRuntime
{
    private static readonly object RuntimeWarningLock = new();
    private static readonly HashSet<string> RuntimeWarningLogs = new(StringComparer.OrdinalIgnoreCase);
    private static UsefulRunestonesConfiguration _configuration = new();

    internal static void SetConfiguration(UsefulRunestonesConfiguration configuration)
    {
        _configuration = configuration;
        ClearRuntimeWarnings();
        ClearRunestoneGlobalPinLocationCaches();
    }

    private static void WarnInvalidEntry(string message)
    {
        WarnOnce(message, message);
    }

    private static void WarnOnce(string warningKey, string message)
    {
        lock (RuntimeWarningLock)
        {
            if (!RuntimeWarningLogs.Add(warningKey))
            {
                return;
            }
        }

        UsefulRunestonesPlugin.UsefulRunestonesLogger.LogWarning(message);
    }

    private static void ClearRuntimeWarnings()
    {
        lock (RuntimeWarningLock)
        {
            RuntimeWarningLogs.Clear();
        }
    }
}
