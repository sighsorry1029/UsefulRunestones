using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace VegvisirRunestones;

internal static partial class VegvisirRunestonesRuntime
{
    private static readonly HashSet<string> InvalidEntryWarnings = new(StringComparer.OrdinalIgnoreCase);
    private static RunestoneGlobalPinsDefinition? _runestoneGlobalPins;
    private static VegvisirGlobalEffectsDefinition? _vegvisirGlobalEffects;
    private static VegvisirGlobalEffectsLocalizationDefinition? _localization;
    private static string? _configurationSignature;

    internal static void SetConfiguration(VegvisirRunestonesConfiguration configuration, string sourceYaml)
    {
        _runestoneGlobalPins = configuration.RunestoneGlobalPins;
        _vegvisirGlobalEffects = configuration.VegvisirGlobalEffects;
        _localization = configuration.Localization;
        _configurationSignature = ComputeConfigurationSignature(sourceYaml);
        InvalidEntryWarnings.Clear();
        RunestoneGlobalPinWarningLogs.Clear();
        VegvisirGlobalEffectMissingEffectPrefabWarnings.Clear();
        VegvisirGlobalEffectInvalidEffectPrefabWarnings.Clear();
        ResetRunestoneGlobalPinsRuntimeState();
    }

    private static string ComputeConfigurationSignature(string sourceYaml)
    {
        unchecked
        {
            int hash = 17;
            foreach (char value in sourceYaml ?? "")
            {
                hash = hash * 31 + value;
            }

            return hash.ToString("X8", CultureInfo.InvariantCulture);
        }
    }

    private static bool IsGameDataReady()
    {
        return ZoneSystem.instance != null && ZNetScene.instance != null && ObjectDB.instance != null;
    }

    private static bool HasRunestoneGlobalPinsOverride(RunestoneGlobalPinsDefinition? definition)
    {
        return definition?.TargetLocations != null && definition.TargetLocations.Count > 0;
    }

    private static bool HasVegvisirGlobalEffectsOverride(VegvisirGlobalEffectsDefinition? definition)
    {
        return definition?.Biomes != null && definition.Biomes.Count > 0;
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
        if (!InvalidEntryWarnings.Add(message))
        {
            return;
        }

        VegvisirRunestonesPlugin.VegvisirRunestonesLogger.LogWarning(message);
    }
}
