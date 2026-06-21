using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace VegvisirRunestones;

internal sealed class VegvisirRunestonesConfiguration
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    [YamlMember(Order = 1)]
    public RunestoneGlobalPinsDefinition? RunestoneGlobalPins { get; set; }

    [YamlMember(Order = 2)]
    public VegvisirGlobalEffectsDefinition? VegvisirGlobalEffects { get; set; }
    [YamlMember(Order = 3)]
    public VegvisirGlobalEffectsLocalizationDefinition? Localization { get; set; }

    internal static bool TryParse(
        string yaml,
        string source,
        out VegvisirRunestonesConfiguration configuration)
    {
        configuration = new VegvisirRunestonesConfiguration();
        try
        {
            configuration = string.IsNullOrWhiteSpace(yaml)
                ? new VegvisirRunestonesConfiguration()
                : Deserializer.Deserialize<VegvisirRunestonesConfiguration>(yaml) ?? new VegvisirRunestonesConfiguration();
            Normalize(configuration);
            VegvisirRunestonesPlugin.VegvisirRunestonesLogger.LogInfo($"Loaded VegvisirRunestones YAML from {source}.");
            return true;
        }
        catch (Exception ex)
        {
            VegvisirRunestonesPlugin.VegvisirRunestonesLogger.LogError(
                $"Rejected VegvisirRunestones YAML from {source}. Keeping the previous configuration. {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void Normalize(VegvisirRunestonesConfiguration configuration)
    {
        NormalizeRunestoneGlobalPins(configuration.RunestoneGlobalPins);
        NormalizeVegvisirGlobalEffects(configuration.VegvisirGlobalEffects);
        NormalizeLocalization(configuration.Localization);
    }

    private static void NormalizeRunestoneGlobalPins(RunestoneGlobalPinsDefinition? definition)
    {
        if (definition?.TargetLocations == null)
        {
            return;
        }

        foreach (RunestoneGlobalPinTargetDefinition target in definition.TargetLocations)
        {
            target.LocationName = (target.LocationName ?? "").Trim();
            target.PinName = NormalizeOptionalString(target.PinName);
            target.PinType = NormalizeOptionalString(target.PinType);
            target.SourceBiomes = target.SourceBiomes?
                .Select(value => (value ?? "").Trim())
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            target.Chance = Mathf.Clamp01(target.Chance ?? 1f);
        }
    }

    private static void NormalizeVegvisirGlobalEffects(VegvisirGlobalEffectsDefinition? definition)
    {
        if (definition?.Biomes == null)
        {
            return;
        }

        foreach (VegvisirGlobalEffectsBiomeDefinition biome in definition.Biomes)
        {
            string biomeName = (biome.Biome ?? "").Trim();
            biome.Biome = string.Equals(biomeName, nameof(Heightmap.Biome.All), StringComparison.OrdinalIgnoreCase)
                ? null
                : biomeName.Length > 0 ? biomeName : null;

            if (biome.StatusEffects == null)
            {
                continue;
            }

            foreach (VegvisirGlobalEffectDefinition effect in biome.StatusEffects)
            {
                NormalizeVegvisirGlobalEffect(effect);
            }
        }
    }

    private static void NormalizeVegvisirGlobalEffect(VegvisirGlobalEffectDefinition effect)
    {
        effect.StatusEffect = (effect.StatusEffect ?? "").Trim();

        if (effect.Weight.HasValue)
        {
            effect.Weight = Mathf.Max(0f, effect.Weight.Value);
        }

        if (effect.DurationSeconds.HasValue && effect.DurationSeconds.Value <= 0f)
        {
            effect.DurationSeconds = null;
        }

        effect.EffectPrefab = NormalizeOptionalString(effect.EffectPrefab);
    }

    private static void NormalizeLocalization(VegvisirGlobalEffectsLocalizationDefinition? localization)
    {
        if (localization == null)
        {
            return;
        }

        localization.MessageVegvisirEffectReceived = NormalizeOptionalString(localization.MessageVegvisirEffectReceived);
        localization.MessageVegvisirClearStatus = NormalizeOptionalString(localization.MessageVegvisirClearStatus);
        localization.MessageVegvisirBuffCooldown = NormalizeOptionalString(localization.MessageVegvisirBuffCooldown);
        localization.MessageVegvisirAlreadyActive = NormalizeOptionalString(localization.MessageVegvisirAlreadyActive);
    }

    private static string? NormalizeOptionalString(string? value)
    {
        string trimmed = (value ?? "").Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    internal static string BuildDefaultYaml()
    {
        return """
# VegvisirRunestones
#
# runestoneGlobalPins: pinless RuneStones can add map pins for configured locations.
# Row: locationName, chance, pinName, pinType, sourceBiomes
# ex) Vendor_BlackForest, 0.5, Some pin name, Icon3, [Meadows]
# chance is the final selection chance. Remaining chance means no pin; totals over 1 are normalized.
# normalized ex) three targets at 0.5 total 1.5, so each selected target has 0.5 / 1.5 = 33.3%.
# sourceBiomes adds extra RuneStone source biomes; [] means only the target location's own biome.
# pinName defaults to target Location.m_discoverLabel, then child Teleport.m_enterText, then locationName.
# pinType defaults to Icon3. Options: Icon0, Icon1, Icon2, Icon3, Death, Bed, Icon4, Shout, None, Boss, Player, RandomEvent, Ping, EventArea, Hildir1, Hildir2, Hildir3.
runestoneGlobalPins:
  - Vendor_BlackForest, 0.5
  - CombatRuin01, 0.5
  - Hildir_camp, 0.5
  - BogWitch_Camp, 0.5
  - SunkenCrypt4, 0.5
  - MountainCave02, 0.5
  - StoneHenge1, 0.5
  - StoneHenge3, 0.5
  - StoneHenge4, 0.5
  - StoneHenge5, 0.5
  - Mistlands_DvergrTownEntrance1, 0.5
  - Mistlands_DvergrTownEntrance2, 0.5
  - Mistlands_Excavation1, 0.5
  - Mistlands_Excavation2, 0.5
  - Mistlands_Excavation3, 0.5
  - PlaceofMystery1, 0.5
  - PlaceofMystery2, 0.5
  - PlaceofMystery3, 0.5

# vegvisirGlobalEffects: weighted rewards when a normal Vegvisir interaction succeeds.
# Row: StatusEffect, durationSeconds, cooldownSeconds, weight, effectPrefab
# All is pooled with the current biome row; every other key must be one biome name.
# Each loaded Vegvisir locks one weighted pick until unload; unload/load resets its pick and cooldown state.
# Omitted duration/cooldown use StatusEffect prefab values; omitted weight defaults to 1.
# cooldown 0 = none; cooldown < 0 = once per loaded Vegvisir/player.
# VRS_ClearStatus ignores duration, clears current status effects, and shows "You got bamboozled".
# If the selected StatusEffect is already active, it is not reapplied and no cooldown/fx starts.
# effectPrefab is optional and must start with vfx_, sfx_, or fx_ case-insensitively.
vegvisirGlobalEffects:
  - All:
    - CorpseRun, 60, 120, 0.1, vfx_StaminaUpgrade
    - SoftDeath, 120, 240, 0.5, vfx_HealthUpgrade
    - VRS_ClearStatus, 0, 5, 0.1, sfx_goblin_idle
  - Meadows:
    - Rested, 240, 480, 1, vfx_HealthUpgrade
    - BeltStrength, 120, 240, 1, vfx_HealthUpgrade
    - AdrenalineRush, 120, 240, 1
    # - Lightning, 5, 10, 1000, fx_eikthyr_stomp
  - BlackForest:
    - GP_Eikthyr, 120, 240, 1
    - Potion_health_minor
    - Potion_stamina_minor
    - Potion_tasty, 10, 20, 1, vfx_StaminaUpgrade
    - SetEffect_BerserkerArmor, 120, 240, 1, vfx_HealthUpgrade
    - SetEffect_TrollArmor, 120, 240, 1, vfx_StaminaUpgrade
    - TrinketBronzeHealth, 60, 120, 1, fx_Adrenaline1
    - TrinketBronzeStamina, 60, 120, 1, fx_Adrenaline1
    - AdrenalineRush, 120, 240, 1
    - Wet, 60, -1, 0.5, sfx_gdking_scream
  - Swamp:
    - GP_TheElder, 120, 240, 1
    - Potion_hasty, 120, 240, 1
    - Potion_strength, 120, 240, 1
    - Potion_swimmer, 240, 360, 1
    - Potion_TrollPheromones, 240, 360, 1
    - Potion_poisonresist, 120, 240, 1
    - Potion_health_medium
    - Potion_stamina_minor
    - SetEffect_RootArmor, 120, 240, 1
    - TrinketIronHealth, 60, 120, 0.5, fx_Adrenaline1
    - TrinketIronStamina, 60, 120, 0.5, fx_Adrenaline1
    - AdrenalineRush2, 120, 240, 1, fx_Adrenaline1
    - Puke, 5, 10, 0.5, fx_Bonemass_aoe_start
  - Mountain:
    - GP_Bonemass, 120, 240, 1
    - Potion_frostresist, 120, 240, 1
    - Potion_tamer, 240, 480, 1
    - SetEffect_FenringArmor, 120, 240, 1, vfx_StaminaUpgrade
    - SetEffect_WolfArmor, 120, 240, 1, vfx_HealthUpgrade
    - SetEffect_FishingHat, 240, 480, 1, vfx_StaminaUpgrade
    - SetEffect_HarvesterArmor, 240, 480, 1, vfx_StaminaUpgrade
    - TrinketChitinSwim, 120, 240, 0.5, fx_Adrenaline1
    - TrinketSilverDamage, 60, 120, 0.5, fx_Adrenaline1
    - TrinketSilverResist, 60, 120, 0.5, fx_Adrenaline1
    - AdrenalineRush2, 120, 240, 1, fx_Adrenaline1
    - Frost, 5, 10, 0.5, sfx_dragon_scream
  - Plains:
    - GP_Moder, 120, 240, 1
    - Potion_BugRepellent, 120, 240, 1
    - Potion_bzerker, 30, 60, 1
    - Potion_barleywine, 120, 240, 1
    - Potion_stamina_medium
    - SetEffect_BerserkerUndeadArmor, 120, 240, 1, vfx_StaminaUpgrade
    - TrinketBlackDamageHealth, 60, 120, 0.5, fx_Adrenaline1
    - TrinketBlackStamina, 60, 120, 0.5, fx_Adrenaline1
    - AdrenalineRush3, 120, 240, 1, fx_Adrenaline1
    - Tared, 5, 10, 0.5, sfx_goblinking_taunt
  - Mistlands:
    - GP_Yagluth, 120, 240, 1
    - Potion_eitr_minor
    - Potion_health_major
    - Potion_LightFoot, 120, 240, 1
    - Potion_stamina_lingering, 120, 240, 1
    - SetEffect_MageArmor, 120, 240, 1, vfx_StaminaUpgrade
    - SE_Dvergr_buff, 60, 120, 1, vfx_HealthUpgrade
    - SlowFall, 60, 120, 1, vfx_StaminaUpgrade
    - Staff_shield, 120, 240, 1, vfx_HealthUpgrade
    - TrinketCarapaceEitr, 60, 120, 0.5, fx_Adrenaline1
    - TrinketScaleStaminaDamage, 60, 120, 0.5, fx_Adrenaline1
    - Demister, 120, 240, 1
    - AdrenalineRush3, 120, 240, 1, fx_Adrenaline1
    - Slimed, 5, 10, 0.5, sfx_HiveQueen_callout
  - AshLands:
    - GP_Queen, 120, 240, 1
    - Potion_eitr_lingering, 120, 240, 1
    - Potion_health_lingering, 120, 240, 1
    - SetEffect_AshlandsMediumArmor, 120, 240, 1, vfx_StaminaUpgrade
    - WindRun, 120, 240, 1, vfx_StaminaUpgrade
    - TrinketFlametalEitr, 60, 120, 0.5, fx_Adrenaline1
    - TrinketFlametalStaminaHealth, 60, 120, 0.5, fx_Adrenaline1
    - Warm, 60, 120, 0.5, vfx_HealthUpgrade
    - AdrenalineRush4, 120, 240, 1, fx_Adrenaline1
    - Immobilized, 5, 10, 0.5, sfx_fader_taunt
  - DeepNorth:
    - GP_Fader, 120, 240, 1
    - AdrenalineRush4, 120, 240, 1, fx_Adrenaline1

localization:
  messageVegvisirEffectReceived: "You have received {name}"
  messageVegvisirClearStatus: "You got bamboozled"
  messageVegvisirBuffCooldown: "Buff Cooldown {seconds}s"
  messageVegvisirAlreadyActive: "Already active {name}"
""";
    }
}

internal sealed class RunestoneGlobalPinsDefinition : IYamlConvertible
{
    [YamlMember(Order = 1)]
    public List<RunestoneGlobalPinTargetDefinition>? TargetLocations { get; set; }

    void IYamlConvertible.Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
    {
        List<RunestoneGlobalPinTargetDefinition> targetLocations = new();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            RunestoneGlobalPinTargetDefinition? target =
                (RunestoneGlobalPinTargetDefinition?)nestedObjectDeserializer(
                    typeof(RunestoneGlobalPinTargetDefinition));
            if (target != null)
            {
                targetLocations.Add(target);
            }
        }

        parser.Consume<SequenceEnd>();
        TargetLocations = targetLocations;
    }

    void IYamlConvertible.Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
    {
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (RunestoneGlobalPinTargetDefinition target in TargetLocations ?? Enumerable.Empty<RunestoneGlobalPinTargetDefinition>())
        {
            nestedObjectSerializer(target);
        }

        emitter.Emit(new SequenceEnd());
    }
}

internal sealed class RunestoneGlobalPinTargetDefinition : IYamlConvertible
{
    [YamlMember(Order = 1)]
    public string LocationName { get; set; } = "";
    [YamlMember(Order = 2)]
    public float? Chance { get; set; }
    [YamlMember(Order = 3)]
    public List<string>? SourceBiomes { get; set; }
    [YamlMember(Order = 4)]
    public string? PinName { get; set; }
    [YamlMember(Order = 5)]
    public string? PinType { get; set; }

    void IYamlConvertible.Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
    {
        if (!parser.TryConsume<Scalar>(out Scalar? scalar))
        {
            throw new YamlException(
                "runestoneGlobalPins rows must use scalar shorthand: locationName, chance, pinName, pinType, sourceBiomes.");
        }

        ReadShorthand(scalar.Value);
    }

    void IYamlConvertible.Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
    {
        emitter.Emit(new Scalar(FormatShorthand()));
    }

    private void ReadShorthand(string? rawValue)
    {
        List<string> parts = SplitShorthand(rawValue);
        if (parts.Count > 5)
        {
            throw new YamlException(
                "runestoneGlobalPins rows support at most five comma-separated values: locationName, chance, pinName, pinType, sourceBiomes.");
        }

        LocationName = parts.Count > 0 ? parts[0].Trim() : "";
        Chance = parts.Count > 1
            ? ShorthandScalar.ParseOptionalFloat(parts[1], "chance", "runestoneGlobalPins", acceptNullLiteral: true)
            : null;
        PinName = parts.Count > 2 ? ShorthandScalar.ParseOptionalString(parts[2], acceptNullLiteral: true) : null;
        PinType = parts.Count > 3 ? ShorthandScalar.ParseOptionalString(parts[3], acceptNullLiteral: true) : null;
        SourceBiomes = parts.Count > 4 ? ParseSourceBiomes(parts[4]) : null;
    }

    private string FormatShorthand()
    {
        List<string> parts = new() { LocationName ?? "" };
        bool hasSourceBiomes = SourceBiomes is { Count: > 0 };
        int lastValueIndex = hasSourceBiomes
            ? 4
            : !string.IsNullOrWhiteSpace(PinType) ? 3
            : !string.IsNullOrWhiteSpace(PinName) ? 2
            : Chance.HasValue ? 1 : 0;

        if (lastValueIndex >= 1)
        {
            parts.Add(ShorthandScalar.FormatOptionalFloat(Chance));
        }

        if (lastValueIndex >= 2)
        {
            parts.Add(PinName ?? "");
        }

        if (lastValueIndex >= 3)
        {
            parts.Add(PinType ?? "");
        }

        if (lastValueIndex >= 4)
        {
            parts.Add(FormatSourceBiomes(SourceBiomes));
        }

        return string.Join(", ", parts);
    }

    private static List<string> SplitShorthand(string? rawValue)
    {
        List<string> parts = new();
        StringBuilder current = new();
        int bracketDepth = 0;
        foreach (char character in rawValue ?? "")
        {
            switch (character)
            {
                case '[':
                    bracketDepth++;
                    current.Append(character);
                    break;
                case ']':
                    bracketDepth--;
                    if (bracketDepth < 0)
                    {
                        throw new YamlException("runestoneGlobalPins sourceBiomes has an unmatched ']'.");
                    }

                    current.Append(character);
                    break;
                case ',' when bracketDepth == 0:
                    parts.Add(current.ToString().Trim());
                    current.Clear();
                    break;
                default:
                    current.Append(character);
                    break;
            }
        }

        if (bracketDepth != 0)
        {
            throw new YamlException("runestoneGlobalPins sourceBiomes has an unmatched '['.");
        }

        parts.Add(current.ToString().Trim());
        return parts;
    }

    private static List<string>? ParseSourceBiomes(string? rawValue)
    {
        string trimmed = (rawValue ?? "").Trim();
        if (trimmed.Length == 0 ||
            string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (trimmed.StartsWith("[", StringComparison.Ordinal) ||
            trimmed.EndsWith("]", StringComparison.Ordinal))
        {
            if (!trimmed.StartsWith("[", StringComparison.Ordinal) ||
                !trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                throw new YamlException("runestoneGlobalPins sourceBiomes must use [Biome] or [Biome, Biome] when brackets are used.");
            }

            string inner = trimmed.Substring(1, trimmed.Length - 2).Trim();
            if (inner.Length == 0)
            {
                return new List<string>();
            }

            return inner
                .Split(',')
                .Select(value => value.Trim())
                .Where(value => value.Length > 0)
                .ToList();
        }

        return new List<string> { trimmed };
    }

    private static string FormatSourceBiomes(List<string>? sourceBiomes)
    {
        if (sourceBiomes == null || sourceBiomes.Count == 0)
        {
            return "[]";
        }

        return $"[{string.Join(", ", sourceBiomes)}]";
    }
}

internal sealed class VegvisirGlobalEffectsDefinition : IYamlConvertible
{
    [YamlMember(Order = 1)]
    public List<VegvisirGlobalEffectsBiomeDefinition>? Biomes { get; set; }

    void IYamlConvertible.Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
    {
        List<VegvisirGlobalEffectsBiomeDefinition> biomes = new();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            parser.Consume<MappingStart>();
            while (!parser.Accept<MappingEnd>(out _))
            {
                string biomeKey = (parser.Consume<Scalar>().Value ?? "").Trim();
                List<VegvisirGlobalEffectDefinition>? statusEffects =
                    (List<VegvisirGlobalEffectDefinition>?)nestedObjectDeserializer(
                        typeof(List<VegvisirGlobalEffectDefinition>));

                biomes.Add(new VegvisirGlobalEffectsBiomeDefinition
                {
                    Biome = ParseVegvisirGlobalEffectsBiomeKey(biomeKey),
                    StatusEffects = statusEffects
                });
            }

            parser.Consume<MappingEnd>();
        }

        parser.Consume<SequenceEnd>();
        Biomes = biomes;
    }

    void IYamlConvertible.Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
    {
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (VegvisirGlobalEffectsBiomeDefinition biome in Biomes ?? Enumerable.Empty<VegvisirGlobalEffectsBiomeDefinition>())
        {
            emitter.Emit(new MappingStart(null, null, false, MappingStyle.Block));
            emitter.Emit(new Scalar(FormatVegvisirGlobalEffectsBiomeKey(biome.Biome)));
            nestedObjectSerializer(biome.StatusEffects ?? new List<VegvisirGlobalEffectDefinition>());
            emitter.Emit(new MappingEnd());
        }

        emitter.Emit(new SequenceEnd());
    }

    private static string? ParseVegvisirGlobalEffectsBiomeKey(string rawKey)
    {
        string trimmed = rawKey.Trim();
        if (trimmed.Length == 0)
        {
            throw new YamlException("vegvisirGlobalEffects biome key cannot be empty. Use All to match every biome.");
        }

        if (trimmed.StartsWith("[", StringComparison.Ordinal) ||
            trimmed.EndsWith("]", StringComparison.Ordinal))
        {
            throw new YamlException(
                $"vegvisirGlobalEffects biome key '{trimmed}' is invalid. Use one biome name per row, or All to match every biome.");
        }

        if (trimmed.Contains(','))
        {
            throw new YamlException(
                $"vegvisirGlobalEffects biome key '{trimmed}' is invalid. Use one biome name per row instead of comma-separated biome names.");
        }

        if (trimmed == "*")
        {
            throw new YamlException("vegvisirGlobalEffects uses '*' as a biome wildcard. Use All instead.");
        }

        return string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    private static string FormatVegvisirGlobalEffectsBiomeKey(string? biome)
    {
        string trimmed = (biome ?? "").Trim();
        return trimmed.Length == 0 ? "All" : trimmed;
    }
}

internal sealed class VegvisirGlobalEffectsLocalizationDefinition
{
    [YamlMember(Order = 1)]
    public string? MessageVegvisirEffectReceived { get; set; }
    [YamlMember(Order = 2)]
    public string? MessageVegvisirClearStatus { get; set; }
    [YamlMember(Order = 3)]
    public string? MessageVegvisirBuffCooldown { get; set; }
    [YamlMember(Order = 4)]
    public string? MessageVegvisirAlreadyActive { get; set; }
}

internal sealed class VegvisirGlobalEffectsBiomeDefinition
{
    [YamlMember(Order = 1)]
    public string? Biome { get; set; }
    [YamlMember(Order = 2)]
    public List<VegvisirGlobalEffectDefinition>? StatusEffects { get; set; }
}

internal sealed class VegvisirGlobalEffectDefinition : IYamlConvertible
{
    [YamlIgnore]
    public string StatusEffect { get; set; } = "";
    [YamlIgnore]
    public float? Weight { get; set; }
    [YamlIgnore]
    public float? CooldownSeconds { get; set; }
    [YamlIgnore]
    public float? DurationSeconds { get; set; }
    [YamlIgnore]
    public string? EffectPrefab { get; set; }

    void IYamlConvertible.Read(IParser parser, Type expectedType, ObjectDeserializer nestedObjectDeserializer)
    {
        if (!parser.TryConsume<Scalar>(out Scalar? scalar))
        {
            throw new YamlException(
                "vegvisirGlobalEffects status effect rows must use scalar shorthand: StatusEffect, durationSeconds, cooldownSeconds, weight, effectPrefab.");
        }

        ReadShorthand(scalar.Value);
    }

    void IYamlConvertible.Write(IEmitter emitter, ObjectSerializer nestedObjectSerializer)
    {
        emitter.Emit(new Scalar(FormatShorthand()));
    }

    private void ReadShorthand(string? rawValue)
    {
        string[] parts = (rawValue ?? "").Split(',');
        if (parts.Length > 5)
        {
            throw new YamlException(
                "vegvisirGlobalEffects status effect rows support at most five comma-separated values: StatusEffect, durationSeconds, cooldownSeconds, weight, effectPrefab.");
        }

        StatusEffect = parts.Length > 0 ? parts[0].Trim() : "";
        DurationSeconds = parts.Length > 1
            ? ShorthandScalar.ParseOptionalFloat(parts[1], "durationSeconds", "vegvisirGlobalEffects", acceptNullLiteral: false)
            : null;
        CooldownSeconds = parts.Length > 2
            ? ShorthandScalar.ParseOptionalFloat(parts[2], "cooldownSeconds", "vegvisirGlobalEffects", acceptNullLiteral: false)
            : null;
        Weight = parts.Length > 3
            ? ShorthandScalar.ParseOptionalFloat(parts[3], "weight", "vegvisirGlobalEffects", acceptNullLiteral: false)
            : null;
        EffectPrefab = parts.Length > 4 ? ShorthandScalar.ParseOptionalString(parts[4], acceptNullLiteral: false) : null;
    }

    private string FormatShorthand()
    {
        List<string> parts = new() { StatusEffect ?? "" };
        int lastValueIndex = !string.IsNullOrWhiteSpace(EffectPrefab)
            ? 4
            : Weight.HasValue ? 3 : CooldownSeconds.HasValue ? 2 : DurationSeconds.HasValue ? 1 : 0;
        if (lastValueIndex >= 1)
        {
            parts.Add(ShorthandScalar.FormatOptionalFloat(DurationSeconds));
        }

        if (lastValueIndex >= 2)
        {
            parts.Add(ShorthandScalar.FormatOptionalFloat(CooldownSeconds));
        }

        if (lastValueIndex >= 3)
        {
            parts.Add(ShorthandScalar.FormatOptionalFloat(Weight));
        }

        if (lastValueIndex >= 4)
        {
            parts.Add(EffectPrefab ?? "");
        }

        return string.Join(", ", parts);
    }

}

internal static class ShorthandScalar
{
    internal static float? ParseOptionalFloat(
        string? rawValue,
        string fieldName,
        string context,
        bool acceptNullLiteral)
    {
        string trimmed = (rawValue ?? "").Trim();
        if (trimmed.Length == 0 ||
            (acceptNullLiteral && string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
        {
            return value;
        }

        throw new YamlException($"{context} value '{trimmed}' is not a valid {fieldName} number.");
    }

    internal static string FormatOptionalFloat(float? value)
    {
        return value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "";
    }

    internal static string? ParseOptionalString(string? rawValue, bool acceptNullLiteral)
    {
        string trimmed = (rawValue ?? "").Trim();
        return trimmed.Length == 0 ||
               (acceptNullLiteral && string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            ? null
            : trimmed;
    }
}
