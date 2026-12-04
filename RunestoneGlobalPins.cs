using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace UsefulRunestones;

internal static partial class UsefulRunestonesRuntime
{
    // These are private in the original 1.0.7 assembly. Resolve once, not per interaction/RPC.
    private static readonly Func<ZRoutedRpc, long> GetRunestoneServerPeerId =
        AccessTools.MethodDelegate<Func<ZRoutedRpc, long>>(AccessTools.DeclaredMethod(typeof(ZRoutedRpc), "GetServerPeerID", Type.EmptyTypes));
    private static readonly Func<ZRoutedRpc, long, ZNetPeer?> GetRunestonePeer =
        AccessTools.MethodDelegate<Func<ZRoutedRpc, long, ZNetPeer?>>(AccessTools.DeclaredMethod(typeof(ZRoutedRpc), "GetPeer", new[] { typeof(long) }));
    private static readonly AccessTools.FieldRef<ZRoutedRpc, bool> RunestoneRpcIsServer =
        AccessTools.FieldRefAccess<ZRoutedRpc, bool>("m_server");
    private static readonly AccessTools.FieldRef<ZRoutedRpc, long> RunestoneRpcId =
        AccessTools.FieldRefAccess<ZRoutedRpc, long>("m_id");
    private const int RunestoneGlobalPinRpcVersion = 1;
    private const string RunestoneGlobalPinRequestRpc = "UsefulRunestones Runestone GlobalPin Request";
    private const string RunestoneGlobalPinResponseRpc = "UsefulRunestones Runestone GlobalPin Response";
    private static readonly int RunestoneGlobalPinRequestRpcHash = RunestoneGlobalPinRequestRpc.GetStableHashCode();
    private static readonly int RunestoneGlobalPinResponseRpcHash = RunestoneGlobalPinResponseRpc.GetStableHashCode();
    private const float RunestoneGlobalPinRpcInteractionDistance = 10f;
    private const double RunestoneGlobalPinRpcRequestIntervalSeconds = 1d;
    private const float RunestoneGlobalPinServerRollCellSize = 16f;
    // Local selections belong to loaded RuneStone objects; throttling belongs to peer connections.
    private static readonly ConditionalWeakTable<RuneStone, RunestoneGlobalPinsRollState> RunestoneGlobalPinsRolls = new();
    private static readonly ConditionalWeakTable<ZNetPeer, RunestoneGlobalPinRequestState> RunestoneGlobalPinRequestStates = new();
    private static readonly object RunestoneGlobalPinsLock = new();
    private static readonly System.Random RunestoneGlobalPinsRandom = new();
    // This secret survives world changes while the plugin type remains loaded. It is not a world seed.
    private static readonly byte[] RunestoneGlobalPinServerRollSecret = CreateRunestoneGlobalPinServerRollSecret();
    private static readonly Dictionary<string, string> RunestoneGlobalPinDefaultPinNames = new(StringComparer.OrdinalIgnoreCase);
    private static RunestoneGlobalPinLocationIndex? RunestoneGlobalPinLocationIndexCache;
    private static ZRoutedRpc? RunestoneGlobalPinRegisteredRpcInstance;

    private sealed class RunestoneGlobalPinsRollState
    {
        public string DefinitionKey { get; set; } = "";
        public ResolvedRunestoneGlobalPin? Pin { get; set; }
    }

    private sealed class RunestoneGlobalPinRequestState
    {
        public long LastAcceptedTimestamp { get; set; }
    }

    private sealed class RunestoneGlobalPinCandidate
    {
        public float Chance { get; set; }
        public ResolvedRunestoneGlobalPin Pin { get; set; } = null!;
    }

    private sealed class ResolvedRunestoneGlobalPin
    {
        public string LocationName { get; set; } = "";
        public string PinName { get; set; } = "";
        public Minimap.PinType PinType { get; set; } = Minimap.PinType.Icon3;
        public Vector3 Position { get; set; }
    }

    private sealed class RunestoneGlobalPinLocationIndex
    {
        public int ZoneSystemId { get; set; }
        public int LocationInstanceCount { get; set; }
        public Dictionary<string, List<ZoneSystem.LocationInstance>> InstancesByName { get; } =
            new(StringComparer.OrdinalIgnoreCase);
    }

    internal static void TryApplyRunestoneGlobalPins(RuneStone? runestone, bool hold, string? originalLocationName)
    {
        if (hold ||
            runestone == null ||
            runestone.TryGetComponent(out BossStone _) ||
            !UsefulRunestonesPlugin.IsRunestoneGlobalPinsEnabled())
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(originalLocationName ?? runestone.m_locationName))
        {
            return;
        }

        if (TryRequestServerResolvedRunestoneGlobalPin(runestone, originalLocationName))
        {
            return;
        }

        RunestoneGlobalPinsDefinition? definition = _configuration.RunestoneGlobalPins;
        if (definition?.TargetLocations == null || definition.TargetLocations.Count == 0)
        {
            return;
        }

        ResolvedRunestoneGlobalPin? pin = GetOrRollRunestoneGlobalPin(runestone, definition);
        if (pin != null)
        {
            AddOrShowRunestoneGlobalPin(pin);
        }
    }

    internal static void EnsureRunestoneGlobalPinRpcRegistered()
    {
        ZRoutedRpc? rpc = ZRoutedRpc.instance;
        if (rpc == null || ReferenceEquals(rpc, RunestoneGlobalPinRegisteredRpcInstance))
        {
            return;
        }

        if (RunestoneGlobalPinRegisteredRpcInstance != null)
        {
            ClearRunestoneGlobalPinLocationCaches();
        }

        rpc.Register<ZPackage>(RunestoneGlobalPinRequestRpc, OnRunestoneGlobalPinRequestRpc);
        rpc.Register<ZPackage>(RunestoneGlobalPinResponseRpc, OnRunestoneGlobalPinResponseRpc);
        RunestoneGlobalPinRegisteredRpcInstance = rpc;
    }

    // Does not reset local selections, peer throttling, or the server selection secret.
    private static void ClearRunestoneGlobalPinLocationCaches()
    {
        lock (RunestoneGlobalPinsLock)
        {
            RunestoneGlobalPinDefaultPinNames.Clear();
            RunestoneGlobalPinLocationIndexCache = null;
        }
    }

    private static ResolvedRunestoneGlobalPin? GetOrRollRunestoneGlobalPin(
        RuneStone runestone,
        RunestoneGlobalPinsDefinition definition)
    {
        if (ShouldWaitForRunestoneGlobalPinSourceBiomeResolution(definition))
        {
            return null;
        }

        string definitionKey = CreateRunestoneGlobalPinsDefinitionKey(definition);
        lock (RunestoneGlobalPinsLock)
        {
            if (!RunestoneGlobalPinsRolls.TryGetValue(runestone, out RunestoneGlobalPinsRollState state))
            {
                state = new RunestoneGlobalPinsRollState();
                RunestoneGlobalPinsRolls.Add(runestone, state);
            }

            if (state.DefinitionKey == definitionKey)
            {
                return state.Pin;
            }

            state.DefinitionKey = definitionKey;
            state.Pin = RollRunestoneGlobalPin(runestone.transform.position, definition);
            return state.Pin;
        }
    }

    private static ResolvedRunestoneGlobalPin? RollServerRunestoneGlobalPin(
        Vector3 runestonePosition,
        RunestoneGlobalPinsDefinition definition)
    {
        if (ShouldWaitForRunestoneGlobalPinSourceBiomeResolution(definition))
        {
            return null;
        }

        double selectionRoll = CreateRunestoneGlobalPinServerSelectionRoll(runestonePosition, definition);
        lock (RunestoneGlobalPinsLock)
        {
            return RollRunestoneGlobalPin(runestonePosition, definition, selectionRoll);
        }
    }

    private static ResolvedRunestoneGlobalPin? RollRunestoneGlobalPin(
        Vector3 runestonePosition,
        RunestoneGlobalPinsDefinition definition,
        double? selectionRoll = null)
    {
        if (definition.TargetLocations == null || ZoneSystem.instance == null)
        {
            return null;
        }

        List<RunestoneGlobalPinCandidate> candidates = new();
        Heightmap.Biome runestoneBiome = GetRunestoneGlobalPinBiome(runestonePosition);
        foreach (RunestoneGlobalPinTargetDefinition target in definition.TargetLocations)
        {
            float chance = target.Chance ?? 0f;
            if (target.LocationName.Length == 0 || chance <= 0f)
            {
                continue;
            }

            Heightmap.Biome allowedSourceBiomeMask = ResolveRunestoneGlobalPinSourceBiomeMask(target);
            if (!TryFindClosestRunestoneGlobalPinLocation(
                    target.LocationName,
                    runestonePosition,
                    runestoneBiome,
                    allowedSourceBiomeMask,
                    out ZoneSystem.LocationInstance locationInstance))
            {
                continue;
            }

            ResolvedRunestoneGlobalPin pin = CreateResolvedRunestoneGlobalPin(target, locationInstance);
            candidates.Add(new RunestoneGlobalPinCandidate
            {
                Chance = chance,
                Pin = pin
            });
        }

        return SelectRunestoneGlobalPinCandidate(candidates, selectionRoll);
    }

    private static ResolvedRunestoneGlobalPin? SelectRunestoneGlobalPinCandidate(
        List<RunestoneGlobalPinCandidate> candidates,
        double? selectionRoll)
    {
        float totalChance = 0f;
        foreach (RunestoneGlobalPinCandidate candidate in candidates)
        {
            totalChance += candidate.Chance;
        }

        if (totalChance <= 0f)
        {
            return null;
        }

        if (totalChance > 1f)
        {
            WarnOnce(
                $"globalpin|chance-total-over-1|{totalChance.ToString("R", CultureInfo.InvariantCulture)}",
                $"Runestone global pin chance values add up to {totalChance.ToString("0.###", CultureInfo.InvariantCulture)} after filtering. Normalizing them, so exactly one candidate can be selected.");
        }

        float rollRange = Math.Max(1f, totalChance);
        double roll = (selectionRoll ?? RunestoneGlobalPinsRandom.NextDouble()) * rollRange;
        float cursor = 0f;
        foreach (RunestoneGlobalPinCandidate candidate in candidates)
        {
            cursor += candidate.Chance;
            if (roll < cursor)
            {
                return candidate.Pin;
            }
        }

        return null;
    }

    private static ResolvedRunestoneGlobalPin CreateResolvedRunestoneGlobalPin(
        RunestoneGlobalPinTargetDefinition target,
        ZoneSystem.LocationInstance locationInstance)
    {
        string pinName;
        if (!string.IsNullOrWhiteSpace(target.PinName))
        {
            pinName = target.PinName!.Trim();
        }
        else
        {
            string configuredPinName = GetRunestoneGlobalPinConfiguredDefaultName(target.LocationName);
            pinName = configuredPinName.Length > 0 ? configuredPinName : target.LocationName;
        }

        Minimap.PinType pinType = ParseRunestoneGlobalPinType(target.PinType, target.LocationName);

        return new ResolvedRunestoneGlobalPin
        {
            LocationName = target.LocationName,
            PinName = pinName,
            PinType = pinType,
            Position = locationInstance.m_position
        };
    }

    private static void AddOrShowRunestoneGlobalPin(ResolvedRunestoneGlobalPin pin)
    {
        Minimap.instance?.DiscoverLocation(pin.Position, pin.PinType, pin.PinName, showMap: true);
    }

    private static bool TryFindClosestRunestoneGlobalPinLocation(
        string locationName,
        Vector3 runestonePosition,
        Heightmap.Biome runestoneBiome,
        Heightmap.Biome allowedSourceBiomeMask,
        out ZoneSystem.LocationInstance closest)
    {
        closest = default;
        if (!TryGetRunestoneGlobalPinLocationInstances(locationName, out List<ZoneSystem.LocationInstance> candidates))
        {
            return false;
        }

        float bestDistance = float.MaxValue;
        bool found = false;
        foreach (ZoneSystem.LocationInstance candidate in candidates)
        {
            Heightmap.Biome targetBiome = GetRunestoneGlobalPinBiome(candidate.m_position);
            if (!RunestoneGlobalPinBiomesMatch(targetBiome, runestoneBiome) &&
                !RunestoneGlobalPinAllowsSourceBiome(runestoneBiome, allowedSourceBiomeMask))
            {
                continue;
            }

            float distance = Utils.DistanceXZ(runestonePosition, candidate.m_position);
            if (!found || distance < bestDistance)
            {
                bestDistance = distance;
                closest = candidate;
                found = true;
            }
        }

        return found;
    }

    private static bool TryGetRunestoneGlobalPinLocationInstances(
        string locationName,
        out List<ZoneSystem.LocationInstance> instances)
    {
        instances = null!;
        string normalizedLocationName = (locationName ?? "").Trim();
        if (normalizedLocationName.Length == 0 ||
            !TryGetRunestoneGlobalPinLocationIndex(out RunestoneGlobalPinLocationIndex index))
        {
            return false;
        }

        return index.InstancesByName.TryGetValue(normalizedLocationName, out instances) &&
               instances.Count > 0;
    }

    private static bool TryGetRunestoneGlobalPinLocationIndex(out RunestoneGlobalPinLocationIndex index)
    {
        index = null!;
        ZoneSystem? zoneSystem = ZoneSystem.instance;
        if (zoneSystem == null)
        {
            RunestoneGlobalPinLocationIndexCache = null;
            return false;
        }

        int zoneSystemId = zoneSystem.GetInstanceID();
        int locationInstanceCount = zoneSystem.m_locationInstances.Count;
        if (RunestoneGlobalPinLocationIndexCache != null &&
            RunestoneGlobalPinLocationIndexCache.ZoneSystemId == zoneSystemId &&
            RunestoneGlobalPinLocationIndexCache.LocationInstanceCount == locationInstanceCount)
        {
            index = RunestoneGlobalPinLocationIndexCache;
            return true;
        }

        RunestoneGlobalPinLocationIndex rebuiltIndex = new()
        {
            ZoneSystemId = zoneSystemId,
            LocationInstanceCount = locationInstanceCount
        };

        foreach (ZoneSystem.LocationInstance locationInstance in zoneSystem.m_locationInstances.Values)
        {
            string candidateName = GetZoneLocationPrefabName(locationInstance.m_location);
            if (candidateName.Length == 0)
            {
                continue;
            }

            if (!rebuiltIndex.InstancesByName.TryGetValue(candidateName, out List<ZoneSystem.LocationInstance>? instances))
            {
                instances = new List<ZoneSystem.LocationInstance>();
                rebuiltIndex.InstancesByName[candidateName] = instances;
            }

            instances.Add(locationInstance);
        }

        RunestoneGlobalPinLocationIndexCache = rebuiltIndex;
        index = rebuiltIndex;
        return true;
    }

    private static Heightmap.Biome ResolveRunestoneGlobalPinSourceBiomeMask(RunestoneGlobalPinTargetDefinition target)
    {
        if (target.SourceBiomes == null || target.SourceBiomes.Count == 0)
        {
            return Heightmap.Biome.None;
        }

        if (BiomeResolutionSupport.TryResolveBiomeMask(target.SourceBiomes, out Heightmap.Biome biomeMask))
        {
            return biomeMask;
        }

        WarnOnce(
            $"globalpin|invalid-source-biome|{target.LocationName}|{string.Join(",", target.SourceBiomes)}",
            $"Runestone global pin target '{target.LocationName}' has invalid sourceBiomes value. Matching-biome RuneStones can still target it.");
        return Heightmap.Biome.None;
    }

    private static bool ShouldWaitForRunestoneGlobalPinSourceBiomeResolution(RunestoneGlobalPinsDefinition definition)
    {
        if (definition.TargetLocations == null)
        {
            return false;
        }

        foreach (RunestoneGlobalPinTargetDefinition target in definition.TargetLocations)
        {
            if (BiomeResolutionSupport.ShouldWaitForExpandWorldDataBiomeResolution(target.SourceBiomes))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RunestoneGlobalPinBiomesMatch(Heightmap.Biome targetBiome, Heightmap.Biome runestoneBiome)
    {
        return targetBiome == runestoneBiome ||
               (targetBiome != Heightmap.Biome.None &&
                runestoneBiome != Heightmap.Biome.None &&
                (targetBiome & runestoneBiome) != 0);
    }

    private static bool RunestoneGlobalPinAllowsSourceBiome(Heightmap.Biome runestoneBiome, Heightmap.Biome allowedSourceBiomeMask)
    {
        return allowedSourceBiomeMask == Heightmap.Biome.All ||
               (allowedSourceBiomeMask != Heightmap.Biome.None &&
                runestoneBiome != Heightmap.Biome.None &&
                (allowedSourceBiomeMask & runestoneBiome) != 0);
    }

    private static Heightmap.Biome GetRunestoneGlobalPinBiome(Vector3 position)
    {
        return WorldGenerator.instance != null
            ? WorldGenerator.instance.GetBiome(position)
            : Heightmap.FindBiome(position);
    }

    private static string GetRunestoneGlobalPinConfiguredDefaultName(string locationName)
    {
        if (RunestoneGlobalPinDefaultPinNames.TryGetValue(locationName, out string? cached))
        {
            return cached;
        }

        string label = "";
        if (ZoneSystem.instance != null)
        {
            foreach (ZoneSystem.ZoneLocation location in ZoneSystem.instance.m_locations)
            {
                string candidateName = GetZoneLocationPrefabName(location);
                if (!string.Equals(candidateName, locationName, StringComparison.OrdinalIgnoreCase) ||
                    !location.m_prefab.IsValid)
                {
                    continue;
                }

                location.m_prefab.Load();
                try
                {
                    label = GetRunestoneGlobalPinConfiguredDefaultName(location.m_prefab.Asset);
                }
                finally
                {
                    location.m_prefab.Release();
                }

                break;
            }
        }

        RunestoneGlobalPinDefaultPinNames[locationName] = label;
        return label;
    }

    private static string GetZoneLocationPrefabName(ZoneSystem.ZoneLocation? location)
    {
        return (location?.m_prefabName ?? location?.m_prefab.name ?? "").Trim();
    }

    private static string GetRunestoneGlobalPinConfiguredDefaultName(GameObject? locationPrefab)
    {
        if (locationPrefab == null)
        {
            return "";
        }

        string discoverLabel = (locationPrefab.GetComponent<Location>()?.m_discoverLabel ?? "").Trim();
        if (discoverLabel.Length > 0)
        {
            return discoverLabel;
        }

        foreach (Teleport teleport in locationPrefab.GetComponentsInChildren<Teleport>(includeInactive: true))
        {
            string enterText = (teleport?.m_enterText ?? "").Trim();
            if (enterText.Length > 0)
            {
                return enterText;
            }
        }

        return "";
    }

    private static Minimap.PinType ParseRunestoneGlobalPinType(string? rawPinType, string locationName)
    {
        string pinTypeName = string.IsNullOrWhiteSpace(rawPinType) ? Minimap.PinType.Icon3.ToString() : rawPinType!.Trim();
        if (Enum.TryParse(pinTypeName, ignoreCase: true, out Minimap.PinType pinType) &&
            Enum.IsDefined(typeof(Minimap.PinType), pinType))
        {
            return pinType;
        }

        WarnOnce(
            $"globalpin|invalid-pintype|{locationName}|{pinTypeName}",
            $"Runestone global pin target '{locationName}' has invalid pinType '{pinTypeName}'. Using Icon3.");
        return Minimap.PinType.Icon3;
    }

    private static bool TryRequestServerResolvedRunestoneGlobalPin(RuneStone runestone, string? runestoneLocationName)
    {
        EnsureRunestoneGlobalPinRpcRegistered();
        if (ZRoutedRpc.instance == null ||
            ZNet.instance == null ||
            ZNet.instance.IsServer())
        {
            return false;
        }

        ZPackage package = new();
        package.Write(RunestoneGlobalPinRpcVersion);
        package.Write(runestone.transform.position);
        package.Write(runestoneLocationName ?? runestone.m_locationName ?? "");
        long serverPeerId = GetRunestoneServerPeerId(ZRoutedRpc.instance);
        if (serverPeerId != 0L)
        {
            ZRoutedRpc.instance.InvokeRoutedRPC(serverPeerId, RunestoneGlobalPinRequestRpc, package);
        }

        return true;
    }

    internal static bool ShouldProcessRunestoneGlobalPinRoutedRpc(
        ZRoutedRpc routedRpc,
        ZRpc connection,
        ZPackage package)
    {
        int position = package.GetPos();
        // Routed header: message ID, sender, target (8 bytes each), ZDOID (12), method hash (4).
        // Leave unidentifiable packets to Valheim's parser, preserving other RPC behavior.
        if (package.Size() - position < 40)
        {
            return true;
        }

        try
        {
            package.ReadLong();
            long sender = package.ReadLong();
            long target = package.ReadLong();
            long targetZdoUser = package.ReadLong();
            uint targetZdoId = package.ReadUInt();
            int method = package.ReadInt();
            // Constructing a ZDOID consults Valheim's user-ID table, so do it only for our method hashes.
            if ((method != RunestoneGlobalPinRequestRpcHash && method != RunestoneGlobalPinResponseRpcHash) ||
                !new ZDOID(targetZdoUser, targetZdoId).IsNone())
            {
                return true;
            }

            // The routed sender is payload data. Authenticate it against the actual receiving connection.
            ZNetPeer? peer = GetRunestonePeer(routedRpc, sender);
            if (peer == null || !peer.IsReady() || !ReferenceEquals(peer.m_rpc, connection))
            {
                return false;
            }

            if (RunestoneRpcIsServer(routedRpc))
            {
                // Never relay client-originated responses or requests addressed to another client.
                return method == RunestoneGlobalPinRequestRpcHash && target == RunestoneRpcId(routedRpc);
            }

            return method == RunestoneGlobalPinResponseRpcHash &&
                   target == RunestoneRpcId(routedRpc) &&
                   peer.m_server &&
                   sender == GetRunestoneServerPeerId(routedRpc);
        }
        finally
        {
            package.SetPos(position);
        }
    }

    private static void OnRunestoneGlobalPinRequestRpc(long sender, ZPackage package)
    {
        if (ZRoutedRpc.instance == null ||
            ZNet.instance == null ||
            !ZNet.instance.IsServer() ||
            !TryReadRunestoneGlobalPinRequest(package, out Vector3 runestonePosition, out string runestoneLocationName) ||
            !TryResolveServerRunestoneGlobalPin(sender, runestonePosition, runestoneLocationName, out ResolvedRunestoneGlobalPin? pin))
        {
            return;
        }

        // Only accepted requests receive a response. A valid roll with no pin still uses the v1 false payload.
        ZPackage response = new();
        WriteRunestoneGlobalPinResponse(response, pin);
        ZRoutedRpc.instance.InvokeRoutedRPC(sender, RunestoneGlobalPinResponseRpc, response);
    }

    private static bool TryResolveServerRunestoneGlobalPin(
        long sender,
        Vector3 runestonePosition,
        string? runestoneLocationName,
        out ResolvedRunestoneGlobalPin? pin)
    {
        pin = null;
        if (!UsefulRunestonesPlugin.IsRunestoneGlobalPinsEnabled() ||
            !IsValidServerRunestoneGlobalPinRequest(sender, runestonePosition, runestoneLocationName))
        {
            return false;
        }

        RunestoneGlobalPinsDefinition? definition = _configuration.RunestoneGlobalPins;
        if (definition?.TargetLocations == null || definition.TargetLocations.Count == 0)
        {
            return false;
        }

        pin = RollServerRunestoneGlobalPin(runestonePosition, definition);
        return true;
    }

    private static bool IsValidServerRunestoneGlobalPinRequest(
        long sender,
        Vector3 runestonePosition,
        string? runestoneLocationName)
    {
        ZRoutedRpc? rpc = ZRoutedRpc.instance;
        ZNetPeer? peer = rpc == null ? null : GetRunestonePeer(rpc, sender);
        if (peer == null ||
            !peer.IsReady() ||
            !IsFiniteRunestoneGlobalPinVector3(peer.GetRefPos()) ||
            Vector3.Distance(peer.GetRefPos(), runestonePosition) > RunestoneGlobalPinRpcInteractionDistance ||
            !string.IsNullOrWhiteSpace(runestoneLocationName))
        {
            return false;
        }

        long now = Stopwatch.GetTimestamp();
        lock (RunestoneGlobalPinsLock)
        {
            RunestoneGlobalPinRequestState state = RunestoneGlobalPinRequestStates.GetOrCreateValue(peer);
            if (state.LastAcceptedTimestamp != 0 &&
                (now - state.LastAcceptedTimestamp) / (double)Stopwatch.Frequency <
                RunestoneGlobalPinRpcRequestIntervalSeconds)
            {
                return false;
            }

            state.LastAcceptedTimestamp = now;
            return true;
        }
    }

    private static bool TryReadRunestoneGlobalPinRequest(
        ZPackage package,
        out Vector3 runestonePosition,
        out string runestoneLocationName)
    {
        runestonePosition = default;
        runestoneLocationName = "";
        try
        {
            int version = package.ReadInt();
            if (version != RunestoneGlobalPinRpcVersion)
            {
                return false;
            }

            runestonePosition = package.ReadVector3();
            runestoneLocationName = package.ReadString();
            return IsFiniteRunestoneGlobalPinVector3(runestonePosition);
        }
        catch (Exception ex)
        {
            WarnOnce(
                "globalpin|rpc-request-invalid",
                $"Received invalid runestone global pin request RPC. Ignoring it. {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void WriteRunestoneGlobalPinResponse(ZPackage package, ResolvedRunestoneGlobalPin? pin)
    {
        package.Write(RunestoneGlobalPinRpcVersion);
        package.Write(pin != null);
        if (pin == null)
        {
            return;
        }

        package.Write(pin.LocationName ?? "");
        package.Write(pin.PinName ?? "");
        package.Write((int)pin.PinType);
        package.Write(pin.Position);
    }

    private static void OnRunestoneGlobalPinResponseRpc(long sender, ZPackage package)
    {
        if (ZNet.instance == null ||
            ZNet.instance.IsServer() ||
            Minimap.instance == null ||
            Player.m_localPlayer == null ||
            !UsefulRunestonesPlugin.IsRunestoneGlobalPinsEnabled() ||
            _configuration.RunestoneGlobalPins?.TargetLocations is not { Count: > 0 } ||
            !IsRunestoneGlobalPinServerRoutedSender(sender) ||
            !TryReadRunestoneGlobalPinResponse(package, out ResolvedRunestoneGlobalPin? pin) ||
            pin == null)
        {
            return;
        }

        AddOrShowRunestoneGlobalPin(pin);
    }

    private static bool IsRunestoneGlobalPinServerRoutedSender(long sender)
    {
        return ZRoutedRpc.instance != null &&
               sender == GetRunestoneServerPeerId(ZRoutedRpc.instance);
    }

    private static bool TryReadRunestoneGlobalPinResponse(ZPackage package, out ResolvedRunestoneGlobalPin? pin)
    {
        pin = null;
        try
        {
            int version = package.ReadInt();
            if (version != RunestoneGlobalPinRpcVersion || !package.ReadBool())
            {
                return true;
            }

            string locationName = package.ReadString();
            string pinName = package.ReadString();
            Minimap.PinType pinType = (Minimap.PinType)package.ReadInt();
            Vector3 position = package.ReadVector3();
            if (!Enum.IsDefined(typeof(Minimap.PinType), pinType) ||
                !IsFiniteRunestoneGlobalPinVector3(position))
            {
                return false;
            }

            pin = new ResolvedRunestoneGlobalPin
            {
                LocationName = locationName,
                PinName = pinName,
                PinType = pinType,
                Position = position
            };
            return true;
        }
        catch (Exception ex)
        {
            WarnOnce(
                "globalpin|rpc-response-invalid",
                $"Received invalid runestone global pin response RPC. Ignoring it. {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static bool IsFiniteRunestoneGlobalPinVector3(Vector3 value)
    {
        return !float.IsNaN(value.x) &&
               !float.IsInfinity(value.x) &&
               !float.IsNaN(value.y) &&
               !float.IsInfinity(value.y) &&
               !float.IsNaN(value.z) &&
               !float.IsInfinity(value.z);
    }

    private static string CreateRunestoneGlobalPinsDefinitionKey(
        RunestoneGlobalPinsDefinition definition)
    {
        // Row order and display fields are part of the current selection contract, not just probabilities.
        StringBuilder builder = new();
        if (definition.TargetLocations != null)
        {
            foreach (RunestoneGlobalPinTargetDefinition target in definition.TargetLocations)
            {
                builder.Append(target.LocationName).Append('|')
                    .Append(target.Chance?.ToString("R", CultureInfo.InvariantCulture) ?? "").Append('|')
                    .Append(target.SourceBiomes == null ? "" : string.Join(",", target.SourceBiomes)).Append('|')
                    .Append(target.PinName ?? "").Append('|')
                    .Append(target.PinType ?? "").Append('\n');
            }
        }

        return builder.ToString();
    }

    private static double CreateRunestoneGlobalPinServerSelectionRoll(
        Vector3 runestonePosition,
        RunestoneGlobalPinsDefinition definition)
    {
        // A cell shares a percentile; candidate filtering and closest-location lookup still run per request.
        string input = string.Concat(
            Mathf.FloorToInt(runestonePosition.x / RunestoneGlobalPinServerRollCellSize)
                .ToString(CultureInfo.InvariantCulture),
            "|",
            Mathf.FloorToInt(runestonePosition.z / RunestoneGlobalPinServerRollCellSize)
                .ToString(CultureInfo.InvariantCulture),
            "\n",
            CreateRunestoneGlobalPinsDefinitionKey(definition));
        byte[] bytes = Encoding.UTF8.GetBytes(input);
        byte[] hash;
        using (HMACSHA256 hmac = new(RunestoneGlobalPinServerRollSecret))
        {
            hash = hmac.ComputeHash(bytes);
        }

        ulong value = BitConverter.ToUInt64(hash, 0) >> 11;
        return value / (double)(1UL << 53);
    }

    private static byte[] CreateRunestoneGlobalPinServerRollSecret()
    {
        byte[] secret = new byte[32];
        using (RandomNumberGenerator random = RandomNumberGenerator.Create())
        {
            random.GetBytes(secret);
        }

        return secret;
    }

}
