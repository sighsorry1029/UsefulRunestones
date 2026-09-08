using System;
using System.IO;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using ServerSync;
using UnityEngine;

namespace UsefulRunestones;

[BepInPlugin(ModGUID, ModName, ModVersion)]
[BepInDependency("expand_world_data", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class UsefulRunestonesPlugin : BaseUnityPlugin
{
    internal const string ModName = "UsefulRunestones";
    internal const string ModVersion = "1.0.2";
    internal const string Author = "sighsorry";
    internal const string ModGUID = $"{Author}.{ModName}";
    internal const string YamlFileName = $"{ModName}.yml";
    private const float FileReloadDebounceSeconds = 0.25f;

    internal static UsefulRunestonesPlugin? Instance { get; private set; }
    internal static readonly ManualLogSource UsefulRunestonesLogger = BepInEx.Logging.Logger.CreateLogSource(ModName);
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
    private int _yamlReloadQueued;
    private ConfigEntry<Toggle> _lockConfiguration = null!;
    private ConfigEntry<Toggle> _enableRunestoneGlobalPins = null!;
    private ConfigEntry<Toggle> _enableVegvisirGlobalEffects = null!;

    public enum Toggle
    {
        On = 1,
        Off = 0
    }

    private static string ConfigDirectoryPath => Paths.ConfigPath;
    private static string YamlFilePath => Path.Combine(ConfigDirectoryPath, YamlFileName);
    private static bool IsSourceOfTruth => Sync.IsSourceOfTruth;

    internal static bool IsRunestoneGlobalPinsEnabled() =>
        Instance?._enableRunestoneGlobalPins?.Value == Toggle.On;

    internal static bool IsVegvisirGlobalEffectsEnabled() =>
        Instance?._enableVegvisirGlobalEffects?.Value == Toggle.On;

    private void Awake()
    {
        Directory.CreateDirectory(ConfigDirectoryPath);
        EnsureDefaultYamlExists();
        BindConfiguration();
        Instance = this;

        _syncedYaml = new CustomSyncedValue<string>(Sync, "configuration-yaml", "", priority: 50);
        _syncedYaml.ValueChanged += HandleSyncedYamlChanged;
        Sync.SourceOfTruthChanged += HandleSourceOfTruthChanged;

        LoadLocalYamlAndPublish("startup");
        _harmony.PatchAll(typeof(UsefulRunestonesPlugin).Assembly);
        InitializeWatcher();
        Config.Save();
    }

    private void Update()
    {
        UsefulRunestonesRuntime.EnsureRunestoneGlobalPinRpcRegistered();
        ProcessQueuedYamlReload();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }

        if (_syncedYaml != null)
        {
            _syncedYaml.ValueChanged -= HandleSyncedYamlChanged;
        }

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
            _lockConfiguration = BindOrderedSyncedConfigEntry(
                "1 - General",
                "Lock Configuration",
                Toggle.On,
                "If on, synced configuration can be changed by server admins only.",
                configManagerOrder: 300);
            _enableRunestoneGlobalPins = BindOrderedSyncedConfigEntry(
                "1 - General",
                "Enable Runestone Global Pins",
                Toggle.On,
                $"If on, pinless RuneStones can reveal one saved map pin from {YamlFileName} runestoneGlobalPins rows. Single-player and host selections belong to each loaded RuneStone. Remote clients use a stable roll per 16m XZ cell and pin configuration while the server plugin stays loaded; matching locations are resolved for each request.",
                configManagerOrder: 200);
            _enableVegvisirGlobalEffects = BindOrderedSyncedConfigEntry(
                "1 - General",
                "Enable Vegvisir Global Effects",
                Toggle.On,
                $"If on, Vegvisirs can grant weighted status effects from {YamlFileName} vegvisirGlobalEffects rows when a Vegvisir interaction succeeds. The selected effect, optional shared visual effect, and per-player cooldowns live on the loaded Vegvisir instance and reset when it unloads.",
                configManagerOrder: 100);

            _ = Sync.AddLockingConfigEntry(_lockConfiguration);
        }
        finally
        {
            Config.SaveOnConfigSet = saveOnSet;
        }
    }

    private ConfigEntry<T> BindOrderedSyncedConfigEntry<T>(
        string group,
        string name,
        T value,
        string description,
        int configManagerOrder)
    {
        ConfigDescription extendedDescription = new(
            description + " [Synced with Server]",
            null,
            new object[]
            {
                new ConfigurationManagerAttributes
                {
                    Order = configManagerOrder
                }
            });
        ConfigEntry<T> configEntry = Config.Bind(group, name, value, extendedDescription);
        SyncedConfigEntry<T> syncedConfigEntry = Sync.AddConfigEntry(configEntry);
        syncedConfigEntry.SynchronizedConfig = true;
        return configEntry;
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

        File.WriteAllText(YamlFilePath, UsefulRunestonesConfiguration.BuildDefaultYaml());
        UsefulRunestonesLogger.LogInfo($"Created {YamlFilePath}.");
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
        Interlocked.Exchange(ref _yamlReloadQueued, 1);
    }

    private void ProcessQueuedYamlReload()
    {
        if (Interlocked.Exchange(ref _yamlReloadQueued, 0) == 1)
        {
            if (!IsSourceOfTruth)
            {
                _reloadDueAt = -1f;
                return;
            }

            _reloadDueAt = Time.realtimeSinceStartup + FileReloadDebounceSeconds;
        }

        if (_reloadDueAt < 0f)
        {
            return;
        }

        if (!IsSourceOfTruth)
        {
            _reloadDueAt = -1f;
            return;
        }

        if (Time.realtimeSinceStartup < _reloadDueAt)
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
            UsefulRunestonesLogger.LogError($"Failed to read {YamlFilePath}. {ex.GetType().Name}: {ex.Message}");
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
        UsefulRunestonesConfiguration configuration;
        try
        {
            configuration = UsefulRunestonesConfiguration.Parse(yaml);
        }
        catch (Exception ex)
        {
            UsefulRunestonesLogger.LogError(
                $"Rejected UsefulRunestones YAML from {source}. Keeping the previous configuration. {ex.GetType().Name}: {ex.Message}");
            return false;
        }

        UsefulRunestonesRuntime.SetConfiguration(configuration);
        UsefulRunestonesLogger.LogInfo($"Loaded UsefulRunestones YAML from {source}.");
        return true;
    }
}
