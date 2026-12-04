using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace UsefulRunestones;

internal static partial class UsefulRunestonesRuntime
{
    // ResetTime is virtual: SE_Rested recomputes TTL and SE_Stats repeats startup effects.
    // Preserve the existing duration-only reset without invoking those additional policies.
    private static readonly AccessTools.FieldRef<StatusEffect, float> VegvisirEffectElapsedTime =
        AccessTools.FieldRefAccess<StatusEffect, float>("m_time");
    private const string VegvisirGlobalEffectClearStatusKey = "VRS_ClearStatus";
    private static readonly object VegvisirGlobalEffectsLock = new();
    private static readonly System.Random VegvisirGlobalEffectsRandom = new();
    // Selection and cooldowns belong to the loaded managed Vegvisir object, not its world position.
    // A recreated object gets new state; old state is released when the old object is collected.
    private static readonly ConditionalWeakTable<Vegvisir, VegvisirGlobalEffectSelectionState> VegvisirGlobalEffectSelections = new();

    private sealed class VegvisirGlobalEffectCandidate
    {
        public VegvisirGlobalEffectDefinition Definition { get; set; } = null!;
        public StatusEffect? StatusEffect { get; set; }
        public float Weight { get; set; }
        public bool ClearsStatusEffects { get; set; }
        public string EffectKey { get; set; } = "";
    }

    private sealed class VegvisirGlobalEffectSelectionState
    {
        public string CandidateSignature { get; set; } = "";
        public int SelectedIndex { get; set; } = -1;
        public Dictionary<long, DateTime> LastGrantedByPlayer { get; } = new();
    }

    internal static void TryApplyVegvisirGlobalEffects(
        Vegvisir? vegvisir,
        Humanoid? character,
        bool hold,
        bool interactionSucceeded)
    {
        VegvisirGlobalEffectsDefinition? definition = _configuration.VegvisirGlobalEffects;
        if (!interactionSucceeded ||
            hold ||
            vegvisir == null ||
            character is not Player player ||
            player != Player.m_localPlayer ||
            !UsefulRunestonesPlugin.IsVegvisirGlobalEffectsEnabled() ||
            !IsGameDataReady() ||
            !VegvisirCanOpenMap(vegvisir) ||
            definition?.Biomes == null ||
            definition.Biomes.Count == 0)
        {
            return;
        }

        TryApplyVegvisirGlobalEffects(player, vegvisir, definition);
    }

    private static void TryApplyVegvisirGlobalEffects(
        Player player,
        Vegvisir vegvisir,
        VegvisirGlobalEffectsDefinition definition)
    {
        if (ShouldWaitForVegvisirGlobalEffectsBiomeResolution(definition))
        {
            return;
        }

        Heightmap.Biome sourceBiome = GetVegvisirGlobalEffectBiome(vegvisir.transform.position);
        List<VegvisirGlobalEffectCandidate> candidates = BuildVegvisirGlobalEffectCandidates(sourceBiome, definition);
        VegvisirGlobalEffectSelectionState state = VegvisirGlobalEffectSelections.GetOrCreateValue(vegvisir);
        VegvisirGlobalEffectCandidate? selected = SelectVegvisirGlobalEffectCandidate(state, candidates);
        if (selected == null)
        {
            return;
        }

        long playerId = player.GetPlayerID();
        if (IsVegvisirGlobalEffectOnCooldown(
                state,
                playerId,
                selected,
                out int remainingCooldownSeconds,
                out bool alreadyReceived))
        {
            if (alreadyReceived)
            {
                QueueVegvisirGlobalEffectMessage(player, selected);
                return;
            }

            QueueVegvisirGlobalEffectCooldownMessage(player, remainingCooldownSeconds);
            return;
        }

        if (!TryGrantVegvisirGlobalEffect(
                player,
                selected,
                out bool alreadyActive))
        {
            if (alreadyActive && selected.StatusEffect != null)
            {
                QueueVegvisirGlobalEffectAlreadyActiveMessage(player, selected.StatusEffect);
            }

            return;
        }

        SetVegvisirGlobalEffectLastGranted(state, playerId, selected);
        SpawnVegvisirGlobalEffectPrefab(vegvisir, selected.Definition);
        QueueVegvisirGlobalEffectMessage(player, selected);
    }

    private static List<VegvisirGlobalEffectCandidate> BuildVegvisirGlobalEffectCandidates(
        Heightmap.Biome sourceBiome,
        VegvisirGlobalEffectsDefinition definition)
    {
        List<VegvisirGlobalEffectCandidate> candidates = new();
        foreach (VegvisirGlobalEffectsBiomeDefinition biome in definition.Biomes ?? Enumerable.Empty<VegvisirGlobalEffectsBiomeDefinition>())
        {
            if (!MatchesVegvisirGlobalEffectBiome(sourceBiome, biome))
            {
                continue;
            }

            foreach (VegvisirGlobalEffectDefinition effect in biome.StatusEffects ?? Enumerable.Empty<VegvisirGlobalEffectDefinition>())
            {
                float weight = effect.Weight ?? 1f;
                if (weight <= 0f)
                {
                    continue;
                }

                string effectName = (effect.StatusEffect ?? "").Trim();
                if (IsVegvisirGlobalClearStatusEffect(effectName))
                {
                    candidates.Add(new VegvisirGlobalEffectCandidate
                    {
                        Definition = effect,
                        ClearsStatusEffects = true,
                        EffectKey = VegvisirGlobalEffectClearStatusKey,
                        Weight = weight
                    });
                    continue;
                }

                StatusEffect? statusEffect = ResolveStatusEffect(effectName, "vegvisirGlobalEffects/statusEffects/statusEffect");
                if (statusEffect == null)
                {
                    continue;
                }

                candidates.Add(new VegvisirGlobalEffectCandidate
                {
                    Definition = effect,
                    StatusEffect = statusEffect,
                    EffectKey = GetVegvisirGlobalEffectNameKey(statusEffect),
                    Weight = weight
                });
            }
        }

        return candidates;
    }

    private static VegvisirGlobalEffectCandidate? SelectVegvisirGlobalEffectCandidate(
        VegvisirGlobalEffectSelectionState state,
        List<VegvisirGlobalEffectCandidate> candidates)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        string candidateSignature = BuildVegvisirGlobalEffectCandidateSignature(candidates);
        lock (VegvisirGlobalEffectsLock)
        {
            if (string.Equals(state.CandidateSignature, candidateSignature, StringComparison.Ordinal) &&
                state.SelectedIndex >= 0 &&
                state.SelectedIndex < candidates.Count)
            {
                return candidates[state.SelectedIndex];
            }

            state.CandidateSignature = candidateSignature;
            state.SelectedIndex = SelectVegvisirGlobalEffectCandidateIndex(candidates);
            state.LastGrantedByPlayer.Clear();
            return state.SelectedIndex >= 0 ? candidates[state.SelectedIndex] : null;
        }
    }

    private static int SelectVegvisirGlobalEffectCandidateIndex(List<VegvisirGlobalEffectCandidate> candidates)
    {
        double totalWeight = 0.0;
        foreach (VegvisirGlobalEffectCandidate candidate in candidates)
        {
            totalWeight += candidate.Weight;
        }

        if (totalWeight <= 0f)
        {
            return -1;
        }

        double roll = VegvisirGlobalEffectsRandom.NextDouble() * totalWeight;

        double cursor = 0.0;
        for (int index = 0; index < candidates.Count; index++)
        {
            cursor += candidates[index].Weight;
            if (roll < cursor)
            {
                return index;
            }
        }

        return candidates.Count - 1;
    }

    private static string BuildVegvisirGlobalEffectCandidateSignature(List<VegvisirGlobalEffectCandidate> candidates)
    {
        // Ordered keys, weights, effective cooldowns, durations and FX define the selection lifetime.
        // A changed signature resets selection and cooldowns; localization is deliberately excluded.
        StringBuilder builder = new();
        foreach (VegvisirGlobalEffectCandidate candidate in candidates)
        {
            builder
                .Append('|')
                .Append(candidate.EffectKey)
                .Append(':')
                .Append(candidate.Weight.ToString("R", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(
                    GetEffectiveVegvisirGlobalEffectCooldownSeconds(candidate)
                        .ToString("R", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(candidate.Definition.DurationSeconds?.ToString("R", CultureInfo.InvariantCulture) ?? "")
                .Append(':')
                .Append(candidate.Definition.EffectPrefab ?? "");
        }

        return builder.ToString();
    }

    private static bool MatchesVegvisirGlobalEffectBiome(
        Heightmap.Biome sourceBiome,
        VegvisirGlobalEffectsBiomeDefinition definition)
    {
        string configuredBiome = (definition.Biome ?? "").Trim();
        if (configuredBiome.Length == 0)
        {
            return true;
        }

        if (!BiomeResolutionSupport.TryResolveBiomeToken(configuredBiome, out Heightmap.Biome biomeMask))
        {
            WarnInvalidEntry($"vegvisirGlobalEffects uses unknown biome '{configuredBiome}'. That biome block is ignored.");
            return false;
        }

        return biomeMask == Heightmap.Biome.All || (sourceBiome & biomeMask) != 0;
    }

    private static bool ShouldWaitForVegvisirGlobalEffectsBiomeResolution(VegvisirGlobalEffectsDefinition definition)
    {
        foreach (VegvisirGlobalEffectsBiomeDefinition biome in definition.Biomes ?? Enumerable.Empty<VegvisirGlobalEffectsBiomeDefinition>())
        {
            string configuredBiome = (biome.Biome ?? "").Trim();
            if (configuredBiome.Length == 0)
            {
                continue;
            }

            if (BiomeResolutionSupport.ShouldWaitForExpandWorldDataBiomeResolution(new[] { configuredBiome }))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryGrantVegvisirGlobalEffect(
        Player player,
        VegvisirGlobalEffectCandidate candidate,
        out bool alreadyActive)
    {
        alreadyActive = false;
        SEMan seMan = player.GetSEMan();

        if (candidate.ClearsStatusEffects)
        {
            ClearVegvisirGlobalStatusEffects(player, seMan);
            return true;
        }

        StatusEffect? statusEffect = candidate.StatusEffect;
        if (statusEffect == null)
        {
            return false;
        }

        StatusEffect? existing = seMan.GetStatusEffect(statusEffect.NameHash());
        if (existing != null)
        {
            alreadyActive = true;
            return false;
        }

        List<StatusEffect> categoryConflicts = new();
        string category = statusEffect.m_category;
        if (!string.IsNullOrWhiteSpace(category))
        {
            int selectedHash = statusEffect.NameHash();
            foreach (StatusEffect current in seMan.GetStatusEffects())
            {
                if (current != null &&
                    current.NameHash() != selectedHash &&
                    string.Equals(current.m_category, category, StringComparison.Ordinal))
                {
                    categoryConflicts.Add(current);
                }
            }
        }

        StatusEffect? added = seMan.AddStatusEffect(statusEffect, resetTime: true, itemLevel: 0, skillLevel: 0f, variant: -1);
        StatusEffect? granted = added ?? seMan.GetStatusEffect(statusEffect.NameHash());
        if (granted == null)
        {
            return false;
        }

        foreach (StatusEffect conflict in categoryConflicts)
        {
            if (ReferenceEquals(seMan.GetStatusEffect(conflict.NameHash()), conflict))
            {
                seMan.RemoveStatusEffect(conflict, quiet: true);
            }
        }

        ApplyVegvisirGlobalEffectDuration(granted, candidate.Definition);
        return true;
    }

    private static void ClearVegvisirGlobalStatusEffects(Player player, SEMan seMan)
    {
        player.ClearHardDeath();
        seMan.RemoveAllStatusEffects(quiet: true);
    }

    private static void ApplyVegvisirGlobalEffectDuration(
        StatusEffect activeStatusEffect,
        VegvisirGlobalEffectDefinition definition)
    {
        float durationSeconds = definition.DurationSeconds.HasValue && definition.DurationSeconds.Value > 0f
            ? definition.DurationSeconds.Value
            : activeStatusEffect.m_ttl > 0f ? activeStatusEffect.m_ttl : 0f;
        if (durationSeconds <= 0f)
        {
            return;
        }

        activeStatusEffect.m_ttl = durationSeconds;
        VegvisirEffectElapsedTime(activeStatusEffect) = 0f;
    }

    private static void SpawnVegvisirGlobalEffectPrefab(
        Vegvisir vegvisir,
        VegvisirGlobalEffectDefinition definition)
    {
        string effectPrefabName = (definition.EffectPrefab ?? "").Trim();
        if (effectPrefabName.Length == 0 || ZNetScene.instance == null)
        {
            return;
        }

        if (!IsAllowedVegvisirGlobalEffectPrefabName(effectPrefabName))
        {
            WarnOnce(
                $"vegvisir|invalid-effect-prefab|{effectPrefabName}",
                $"vegvisirGlobalEffects effectPrefab '{effectPrefabName}' is ignored. effectPrefab must start with vfx_, sfx_, or fx_ (case-insensitive).");
            return;
        }

        GameObject? prefab = ZNetScene.instance.GetPrefab(effectPrefabName);
        if (prefab == null)
        {
            WarnOnce(
                $"vegvisir|missing-effect-prefab|{effectPrefabName}",
                $"vegvisirGlobalEffects references unknown effect prefab '{effectPrefabName}'.");
            return;
        }

        ZNetScene.instance.SpawnObject(
            vegvisir.transform.position,
            vegvisir.transform.rotation,
            prefab);
    }

    private static bool IsAllowedVegvisirGlobalEffectPrefabName(string effectPrefabName)
    {
        return effectPrefabName.StartsWith("vfx_", StringComparison.OrdinalIgnoreCase) ||
               effectPrefabName.StartsWith("sfx_", StringComparison.OrdinalIgnoreCase) ||
               effectPrefabName.StartsWith("fx_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVegvisirGlobalEffectOnCooldown(
        VegvisirGlobalEffectSelectionState state,
        long playerId,
        VegvisirGlobalEffectCandidate candidate,
        out int remainingCooldownSeconds,
        out bool alreadyReceived)
    {
        remainingCooldownSeconds = 0;
        alreadyReceived = false;

        float cooldownSeconds = GetEffectiveVegvisirGlobalEffectCooldownSeconds(candidate);
        if (cooldownSeconds == 0f)
        {
            return false;
        }

        DateTime lastGrantedAt;
        lock (VegvisirGlobalEffectsLock)
        {
            if (!state.LastGrantedByPlayer.TryGetValue(playerId, out lastGrantedAt))
            {
                return false;
            }
        }

        if (cooldownSeconds < 0f)
        {
            alreadyReceived = true;
            return true;
        }

        double elapsedSeconds = (GetVegvisirGlobalEffectNow() - lastGrantedAt).TotalSeconds;
        if (elapsedSeconds < 0)
        {
            remainingCooldownSeconds = Mathf.CeilToInt(cooldownSeconds);
            return true;
        }

        double remainingSeconds = cooldownSeconds - elapsedSeconds;
        if (remainingSeconds <= 0.0)
        {
            return false;
        }

        remainingCooldownSeconds = Mathf.Max(1, Mathf.CeilToInt((float)remainingSeconds));
        return true;
    }

    private static void SetVegvisirGlobalEffectLastGranted(
        VegvisirGlobalEffectSelectionState state,
        long playerId,
        VegvisirGlobalEffectCandidate candidate)
    {
        if (GetEffectiveVegvisirGlobalEffectCooldownSeconds(candidate) == 0f)
        {
            lock (VegvisirGlobalEffectsLock)
            {
                state.LastGrantedByPlayer.Remove(playerId);
            }

            return;
        }

        lock (VegvisirGlobalEffectsLock)
        {
            state.LastGrantedByPlayer[playerId] = GetVegvisirGlobalEffectNow();
        }
    }

    private static float GetEffectiveVegvisirGlobalEffectCooldownSeconds(VegvisirGlobalEffectCandidate candidate)
    {
        if (candidate.Definition.CooldownSeconds.HasValue)
        {
            return candidate.Definition.CooldownSeconds.Value;
        }

        float prefabCooldown = candidate.StatusEffect?.m_cooldown ?? 0f;
        return prefabCooldown > 0f ? prefabCooldown : 0f;
    }

    private static string GetVegvisirGlobalEffectNameKey(StatusEffect statusEffect)
    {
        return string.IsNullOrWhiteSpace(statusEffect.name)
            ? statusEffect.m_name
            : statusEffect.name;
    }

    private static bool IsGameDataReady()
    {
        return ZoneSystem.instance != null && ZNetScene.instance != null && ObjectDB.instance != null;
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

    private static bool IsVegvisirGlobalClearStatusEffect(string? statusEffectName)
    {
        string trimmedName = (statusEffectName ?? "").Trim();
        return string.Equals(trimmedName, VegvisirGlobalEffectClearStatusKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool VegvisirCanOpenMap(Vegvisir vegvisir)
    {
        return vegvisir.m_locations != null && vegvisir.m_locations.Any(location => location != null && location.m_showMap);
    }

    private static DateTime GetVegvisirGlobalEffectNow()
    {
        return ZNet.instance != null ? ZNet.instance.GetTime() : DateTime.UtcNow;
    }

    private static Heightmap.Biome GetVegvisirGlobalEffectBiome(Vector3 position)
    {
        return WorldGenerator.instance != null
            ? WorldGenerator.instance.GetBiome(position)
            : Heightmap.FindBiome(position);
    }

    private static void QueueVegvisirGlobalEffectMessage(Player player, VegvisirGlobalEffectCandidate candidate)
    {
        VegvisirGlobalEffectsLocalizationDefinition? localization = _configuration.Localization;
        if (candidate.ClearsStatusEffects)
        {
            QueueVegvisirGlobalEffectCenterMessage(
                player,
                GetVegvisirGlobalEffectLocalizedText(localization?.MessageVegvisirClearStatus, "You got bamboozled"));
            return;
        }

        if (candidate.StatusEffect == null)
        {
            return;
        }

        QueueVegvisirGlobalEffectCenterMessage(
            player,
            FormatVegvisirGlobalEffectNamedMessage(
                GetVegvisirGlobalEffectLocalizedText(localization?.MessageVegvisirEffectReceived, "You have received {name}"),
                GetVegvisirGlobalEffectDisplayName(candidate.StatusEffect)));
    }

    private static void QueueVegvisirGlobalEffectCooldownMessage(Player player, int remainingCooldownSeconds)
    {
        VegvisirGlobalEffectsLocalizationDefinition? localization = _configuration.Localization;
        QueueVegvisirGlobalEffectCenterMessage(
            player,
            FormatVegvisirGlobalEffectCooldownMessage(
                GetVegvisirGlobalEffectLocalizedText(localization?.MessageVegvisirBuffCooldown, "Buff Cooldown {seconds}s"),
                Mathf.Max(1, remainingCooldownSeconds)));
    }

    private static void QueueVegvisirGlobalEffectAlreadyActiveMessage(Player player, StatusEffect statusEffect)
    {
        VegvisirGlobalEffectsLocalizationDefinition? localization = _configuration.Localization;
        QueueVegvisirGlobalEffectCenterMessage(
            player,
            FormatVegvisirGlobalEffectNamedMessage(
                GetVegvisirGlobalEffectLocalizedText(localization?.MessageVegvisirAlreadyActive, "Already active {name}"),
                GetVegvisirGlobalEffectDisplayName(statusEffect)));
    }

    private static string GetVegvisirGlobalEffectLocalizedText(string? configuredText, string fallbackText)
    {
        string trimmedText = (configuredText ?? "").Trim();
        return trimmedText.Length == 0 ? fallbackText : trimmedText;
    }

    private static string FormatVegvisirGlobalEffectNamedMessage(string message, string displayName)
    {
        return message.IndexOf("{name}", StringComparison.Ordinal) >= 0
            ? message.Replace("{name}", displayName)
            : $"{message} \"{displayName}\"";
    }

    private static string FormatVegvisirGlobalEffectCooldownMessage(string message, int remainingCooldownSeconds)
    {
        string seconds = remainingCooldownSeconds.ToString(CultureInfo.InvariantCulture);
        if (message.IndexOf("{seconds}", StringComparison.Ordinal) >= 0)
        {
            return message.Replace("{seconds}", seconds);
        }

        if (message.IndexOf('N') >= 0)
        {
            return message.Replace("N", seconds);
        }

        return $"{message} {seconds}s";
    }

    private static void QueueVegvisirGlobalEffectCenterMessage(Player player, string message)
    {
        UsefulRunestonesPlugin.Instance?.StartCoroutine(ShowVegvisirGlobalEffectCenterMessageAfterDelay(
            player.GetPlayerID(),
            message));
    }

    private static IEnumerator ShowVegvisirGlobalEffectCenterMessageAfterDelay(long playerId, string message)
    {
        yield return new WaitForSeconds(1f);

        Player? player = Player.m_localPlayer;
        if (player == null || player.GetPlayerID() != playerId)
        {
            yield break;
        }

        player.Message(MessageHud.MessageType.Center, message);
    }

    private static string GetVegvisirGlobalEffectDisplayName(StatusEffect statusEffect)
    {
        string rawName = string.IsNullOrWhiteSpace(statusEffect.m_name)
            ? GetVegvisirGlobalEffectNameKey(statusEffect)
            : statusEffect.m_name;
        string localizedName = Localization.instance != null
            ? Localization.instance.Localize(rawName)
            : rawName;
        return string.IsNullOrWhiteSpace(localizedName)
            ? GetVegvisirGlobalEffectNameKey(statusEffect)
            : localizedName;
    }
}
