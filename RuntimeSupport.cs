using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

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
        ResetRunestoneGlobalPinsRuntimeState();
    }

    private static bool IsGameDataReady()
    {
        return ZoneSystem.instance != null && ZNetScene.instance != null && ObjectDB.instance != null;
    }

    private static string GetZoneLocationPrefabName(ZoneSystem.ZoneLocation? location)
    {
        return (location?.m_prefabName ?? location?.m_prefab.Name ?? "").Trim();
    }

    private static StatusEffect? ResolveStatusEffect(string? statusEffectName, string? warnContext)
    {
        string trimmedName = (statusEffectName ?? "").Trim();
        if (trimmedName.Length == 0)
        {
            return null;
        }

        StatusEffect? statusEffect = ObjectDB.instance?.GetStatusEffect(trimmedName.GetStableHashCode());
        if (statusEffect != null)
        {
            return statusEffect;
        }

        statusEffect = ObjectDB.instance?.m_StatusEffects.FirstOrDefault(effect =>
            string.Equals(effect.name, trimmedName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(effect.m_name, trimmedName, StringComparison.OrdinalIgnoreCase));
        if (statusEffect != null)
        {
            return statusEffect;
        }

        if (!string.IsNullOrWhiteSpace(warnContext))
        {
            WarnInvalidEntry($"Entry '{warnContext}' references unknown status effect '{trimmedName}'.");
        }

        return null;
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
