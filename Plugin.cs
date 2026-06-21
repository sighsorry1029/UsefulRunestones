using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using ServerSync;
using UnityEngine;

namespace VegvisirRunestones;

[BepInPlugin(ModGUID, ModName, ModVersion)]
[BepInDependency("expand_world_data", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class VegvisirRunestonesPlugin : BaseUnityPlugin
{
    internal const string ModName = "VegvisirRunestones";
    internal const string ModVersion = "1.0.0";
    internal const string Author = "sighsorry";
    internal const string ModGUID = $"{Author}.{ModName}";
    internal const string YamlFileName = $"{ModName}.yml";
    private const float FileReloadDebounceSeconds = 0.25f;

    internal static VegvisirRunestonesPlugin? Instance { get; private set; }
    internal static readonly ManualLogSource VegvisirRunestonesLogger = BepInEx.Logging.Logger.CreateLogSource(ModName);
    private static readonly ConfigSync Sync = new(ModGUID)
    {
        DisplayName = ModName,
        CurrentVersion = ModVersion,
        MinimumRequiredVersion = ModVersion
    };

    private readonly Harmony _harmony = new(ModGUID);
    private CustomSyncedValue<string> _syncedYaml = null!;
    private FileSystemWatcher? _watcher;
    private float _reloadDueAt = -1f;
    private ConfigEntry<Toggle> _lockConfiguration = null!;
    private ConfigEntry<Toggle> _enableRunestoneGlobalPins = null!;
    private ConfigEntry<Toggle> _enableVegvisirGlobalEffects = null!;

    public enum Toggle
    {
        On = 1,
        Off = 0
    }

    internal static string ConfigDirectoryPath => Paths.ConfigPath;
    internal static string YamlFilePath => Path.Combine(ConfigDirectoryPath, YamlFileName);
    internal static bool IsSourceOfTruth => Sync.IsSourceOfTruth;

    internal static bool IsRunestoneGlobalPinsEnabled() =>
        Instance?._enableRunestoneGlobalPins.Value != Toggle.Off;

    internal static bool IsVegvisirGlobalEffectsEnabled() =>
        Instance?._enableVegvisirGlobalEffects.Value != Toggle.Off;

    private void Awake()
    {
        Instance = this;
        Directory.CreateDirectory(ConfigDirectoryPath);
        EnsureDefaultYamlExists();
        BindConfiguration();

        _syncedYaml = new CustomSyncedValue<string>(Sync, "configuration-yaml", "", priority: 50);
        _syncedYaml.ValueChanged += HandleSyncedYamlChanged;
        Sync.SourceOfTruthChanged += HandleSourceOfTruthChanged;

        LoadLocalYamlAndPublish("startup");
        _harmony.PatchAll(typeof(VegvisirRunestonesPlugin).Assembly);
        InitializeWatcher();
        Config.Save();
    }

    private void Update()
    {
        VegvisirRunestonesRuntime.EnsureRunestoneGlobalPinRpcRegistered();
        ProcessQueuedYamlReload();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }

        _syncedYaml.ValueChanged -= HandleSyncedYamlChanged;
        Sync.SourceOfTruthChanged -= HandleSourceOfTruthChanged;
        _watcher?.Dispose();
        _watcher = null;
        _harmony.UnpatchSelf();
        Config.Save();
    }

    private void BindConfiguration()
    {
        bool saveOnSet = Config.SaveOnConfigSet;
        Config.SaveOnConfigSet = false;
        try
        {
            _lockConfiguration = BindConfigEntry(
                "1 - General",
                "Lock Configuration",
                Toggle.On,
                "If on, synced configuration can be changed by server admins only.",
                synchronizedSetting: true,
                configManagerOrder: 300);
            _enableRunestoneGlobalPins = BindConfigEntry(
                "1 - General",
                "Enable Runestone Global Pins",
                Toggle.On,
                $"If on, pinless RuneStones can reveal one saved map pin from {YamlFileName} runestoneGlobalPins rows. The selected target rolls once per loaded RuneStone instance, and zone unload/reload can roll again.",
                synchronizedSetting: true,
                configManagerOrder: 200);
            _enableVegvisirGlobalEffects = BindConfigEntry(
                "1 - General",
                "Enable Vegvisir Global Effects",
                Toggle.On,
                $"If on, Vegvisirs can grant weighted status effects from {YamlFileName} vegvisirGlobalEffects rows when a Vegvisir interaction succeeds. The selected effect, optional shared visual effect, and per-player cooldowns live on the loaded Vegvisir instance and reset when it unloads.",
                synchronizedSetting: true,
                configManagerOrder: 100);

            _ = Sync.AddLockingConfigEntry(_lockConfiguration);
        }
        finally
        {
            Config.SaveOnConfigSet = saveOnSet;
        }
    }

    internal ConfigEntry<T> BindConfigEntry<T>(
        string group,
        string name,
        T value,
        string description,
        bool synchronizedSetting = true,
        int? configManagerOrder = null)
    {
        ConfigDescription extendedDescription = new(
            description + (synchronizedSetting ? " [Synced with Server]" : " [Not Synced with Server]"),
            null,
            BuildConfigDescriptionTags(configManagerOrder));
        ConfigEntry<T> configEntry = Config.Bind(group, name, value, extendedDescription);
        SyncedConfigEntry<T> syncedConfigEntry = Sync.AddConfigEntry(configEntry);
        syncedConfigEntry.SynchronizedConfig = synchronizedSetting;
        return configEntry;
    }

    private static object[] BuildConfigDescriptionTags(int? configManagerOrder)
    {
        if (!configManagerOrder.HasValue)
        {
            return Array.Empty<object>();
        }

        return new object[]
        {
            new ConfigurationManagerAttributes
            {
                Order = configManagerOrder.Value
            }
        };
    }

    private sealed class ConfigurationManagerAttributes
    {
        public int? Order = null;
    }

    private void EnsureDefaultYamlExists()
    {
        if (File.Exists(YamlFilePath))
        {
            return;
        }

        File.WriteAllText(YamlFilePath, VegvisirRunestonesConfiguration.BuildDefaultYaml());
        VegvisirRunestonesLogger.LogInfo($"Created {YamlFilePath}.");
    }

    private void InitializeWatcher()
    {
        _watcher = new FileSystemWatcher(ConfigDirectoryPath, YamlFileName)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
        };
        _watcher.Changed += QueueYamlReload;
        _watcher.Created += QueueYamlReload;
        _watcher.Renamed += QueueYamlReload;
        _watcher.EnableRaisingEvents = true;
    }

    private void QueueYamlReload(object sender, FileSystemEventArgs args)
    {
        if (!IsSourceOfTruth)
        {
            return;
        }

        _reloadDueAt = Time.realtimeSinceStartup + FileReloadDebounceSeconds;
    }

    private void ProcessQueuedYamlReload()
    {
        if (_reloadDueAt < 0f || Time.realtimeSinceStartup < _reloadDueAt)
        {
            return;
        }

        _reloadDueAt = -1f;
        LoadLocalYamlAndPublish("file change");
    }

    private void HandleSourceOfTruthChanged(bool sourceOfTruth)
    {
        if (sourceOfTruth)
        {
            LoadLocalYamlAndPublish("authority change");
            return;
        }

        ApplyYaml(_syncedYaml.Value ?? "", "server sync");
    }

    private void HandleSyncedYamlChanged()
    {
        if (IsSourceOfTruth)
        {
            return;
        }

        ApplyYaml(_syncedYaml.Value ?? "", "server sync");
    }

    private void LoadLocalYamlAndPublish(string source)
    {
        EnsureDefaultYamlExists();
        string yaml;
        try
        {
            yaml = File.ReadAllText(YamlFilePath);
        }
        catch (Exception ex)
        {
            VegvisirRunestonesLogger.LogError($"Failed to read {YamlFilePath}. {ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (!ApplyYaml(yaml, source))
        {
            return;
        }

        if (!string.Equals(_syncedYaml.Value ?? "", yaml, StringComparison.Ordinal))
        {
            _syncedYaml.AssignLocalValue(yaml);
        }
    }

    private static bool ApplyYaml(string yaml, string source)
    {
        if (!VegvisirRunestonesConfiguration.TryParse(yaml, source, out VegvisirRunestonesConfiguration configuration))
        {
            return false;
        }

        VegvisirRunestonesRuntime.SetConfiguration(configuration, yaml);
        return true;
    }
}
