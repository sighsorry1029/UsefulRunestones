#requires -Version 7.4
<#
Run in a fresh PowerShell 7 process after a separate build:
  pwsh -NoProfile -File Tests/SmokeTests.ps1 -Configuration Debug
This script reads the built DLL and original Valheim/Unity assemblies.
Non-public access uses the mod's cached Harmony accessors. It does not build,
deploy, or write files. Passing does not prove Mono access or Harmony activation.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$GameManagedPath,
    [string]$HarmonyPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
[xml]$environment = Get-Content -LiteralPath (Join-Path $repoRoot 'environment.props') -Raw
$managedPath = if ($GameManagedPath) { $GameManagedPath } else { Join-Path ([string]$environment.Project.PropertyGroup.ValheimGamePath) 'valheim_Data/Managed' }
$gameAssemblyPath = Join-Path $managedPath 'assembly_valheim.dll'
$corePath = Join-Path ([string]$environment.Project.PropertyGroup.ValheimGamePath) 'BepInEx/core'
if (!$HarmonyPath) {
    $cache = $env:NUGET_PACKAGES ?? (Join-Path $env:USERPROFILE '.nuget/packages')
    $HarmonyPath = Join-Path $cache 'harmonyx/2.9.0/lib/netstandard2.0/0Harmony.dll'
}
$modPath = Join-Path $repoRoot "bin/$Configuration/UsefulRunestones.dll"
$script:checks = 0

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "FAIL: $Message" }
    $script:checks++
}

foreach ($path in @(
    (Join-Path $managedPath 'UnityEngine.CoreModule.dll'),
    (Join-Path $managedPath 'UnityEngine.dll'),
    (Join-Path $corePath 'Mono.Cecil.dll'),
    (Join-Path $corePath 'MonoMod.Utils.dll'),
    (Join-Path $corePath 'MonoMod.RuntimeDetour.dll'),
    $HarmonyPath,
    (Join-Path $managedPath 'SoftReferenceableAssets.dll'),
    (Join-Path $managedPath 'assembly_utils.dll'),
    $gameAssemblyPath
)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Dependency not found: $path" }
    [void][Reflection.Assembly]::LoadFrom($path)
}
if (-not (Test-Path -LiteralPath $modPath -PathType Leaf)) { throw "Build the mod first: $modPath" }
$assembly = [Reflection.Assembly]::LoadFrom($modPath)
$staticFlags = [Reflection.BindingFlags]'Static, Public, NonPublic'
$configurationType = $assembly.GetType('UsefulRunestones.UsefulRunestonesConfiguration', $true)
$runtimeType = $assembly.GetType('UsefulRunestones.UsefulRunestonesRuntime', $true)
# The bundled MonoMod's default emitter expects older CLR internals.
$previousEmitter = $env:MONOMOD_DMD_TYPE
try {
    $env:MONOMOD_DMD_TYPE = 'cecil'
    [Runtime.CompilerServices.RuntimeHelpers]::RunClassConstructor($runtimeType.TypeHandle)
} finally {
    $env:MONOMOD_DMD_TYPE = $previousEmitter
}
$parseMethod = $configurationType.GetMethod('Parse', $staticFlags)

function Parse-Configuration([string]$Yaml) {
    return $parseMethod.Invoke($null, [object[]]@($Yaml))
}

function Assert-YamlRejected([string]$Yaml, [string]$Label) {
    try { $null = Parse-Configuration $Yaml }
    catch {
        $cause = $_.Exception
        while ($null -ne $cause.InnerException) { $cause = $cause.InnerException }
        Assert-True ($cause.GetType().Name -eq 'YamlException') "$Label must fail with YamlException, got $($cause.GetType().FullName)"
        return
    }
    throw "FAIL: $Label was accepted"
}

function Effect-Yaml([string]$Row) {
    return "vegvisirGlobalEffects:`n  - All:`n    - $Row"
}

$defaultYaml = $configurationType.GetMethod('BuildDefaultYaml', $staticFlags).Invoke($null, $null)
$defaults = Parse-Configuration $defaultYaml
Assert-True ($defaults.RunestoneGlobalPins.TargetLocations.Count -eq 18) 'Default YAML contains 18 pin rows'
Assert-True ($defaults.VegvisirGlobalEffects.Biomes.Count -gt 0) 'Default YAML contains effect tables'
Assert-True ($defaults.Localization.MessageVegvisirEffectReceived -eq 'You have received {name}') 'Default localization is preserved'
foreach ($yaml in @('', '  ', '{}')) {
    $empty = Parse-Configuration $yaml
    Assert-True ($null -eq $empty.RunestoneGlobalPins -and $null -eq $empty.VegvisirGlobalEffects) 'Empty configuration has no feature definitions'
}

$minimal = Parse-Configuration "runestoneGlobalPins:`n  - Vendor_BlackForest"
$pin = $minimal.RunestoneGlobalPins.TargetLocations[0]
Assert-True ($pin.Chance -eq 1 -and $null -eq $pin.PinName -and $null -eq $pin.PinType) 'Omitted pin values retain their defaults'
$nullPin = (Parse-Configuration "runestoneGlobalPins:`n  - Vendor_BlackForest, null, null, null, null").RunestoneGlobalPins.TargetLocations[0]
Assert-True ($nullPin.Chance -eq 1 -and $null -eq $nullPin.PinName -and $null -eq $nullPin.SourceBiomes) 'Pin shorthand accepts null literals'
$biomes = (Parse-Configuration "runestoneGlobalPins:`n  - Vendor_BlackForest, 0.5, Name, Icon3, [Meadows, meadows, Swamp]").RunestoneGlobalPins.TargetLocations[0].SourceBiomes
Assert-True ($biomes.Count -eq 2 -and $biomes[0] -eq 'Meadows' -and $biomes[1] -eq 'Swamp') 'Bracketed biomes preserve order and remove case-insensitive duplicates'
foreach ($case in @(@('-2', 0), @('2', 1))) {
    $pin = (Parse-Configuration "runestoneGlobalPins:`n  - Vendor_BlackForest, $($case[0])").RunestoneGlobalPins.TargetLocations[0]
    Assert-True ($pin.Chance -eq $case[1]) 'Pin chance is clamped to [0, 1]'
}

$effect = (Parse-Configuration (Effect-Yaml 'Rested')).VegvisirGlobalEffects.Biomes[0].StatusEffects[0]
Assert-True ($null -eq $effect.DurationSeconds -and $null -eq $effect.CooldownSeconds -and $null -eq $effect.Weight) 'Omitted effect numbers remain unset for prefab defaults'
$effect = (Parse-Configuration (Effect-Yaml 'Rested, 0, -1, -2, null')).VegvisirGlobalEffects.Biomes[0].StatusEffects[0]
Assert-True ($null -eq $effect.DurationSeconds -and $effect.CooldownSeconds -eq -1 -and $effect.Weight -eq 0) 'Effect normalization preserves negative cooldown and clamps weight'
Assert-True ($effect.EffectPrefab -eq 'null') 'Effect prefab null text remains literal, unlike pin shorthand'

foreach ($number in @('NaN', 'Infinity', '-Infinity')) {
    Assert-YamlRejected "runestoneGlobalPins:`n  - Vendor_BlackForest, $number" "Non-finite pin chance $number"
    foreach ($fieldIndex in 1..3) {
        $row = @('Rested', '60', '120', '1')
        $row[$fieldIndex] = $number
        Assert-YamlRejected (Effect-Yaml ($row -join ', ')) "Non-finite effect field $fieldIndex ($number)"
    }
}
foreach ($fieldIndex in 1..3) {
    $row = @('Rested', '60', '120', '1')
    $row[$fieldIndex] = 'null'
    Assert-YamlRejected (Effect-Yaml ($row -join ', ')) "Effect numeric field $fieldIndex rejects null text"
}
foreach ($biomeText in @('[Meadows', 'Meadows]')) {
    Assert-YamlRejected "runestoneGlobalPins:`n  - Vendor_BlackForest, 1, Name, Icon3, $biomeText" 'Unmatched biome brackets'
}
Assert-YamlRejected "runestoneGlobalPins:`n  - locationName: Vendor_BlackForest" 'Mapping pin rows are outside the shorthand contract'

# Exercise the actual private weighted picker without instantiating Unity objects.
# Broad statistical bands avoid treating the random sequence as a stable contract.
$candidateType = $runtimeType.GetNestedType('VegvisirGlobalEffectCandidate', [Reflection.BindingFlags]::NonPublic)
$definitionType = $assembly.GetType('UsefulRunestones.VegvisirGlobalEffectDefinition', $true)
$candidateListType = [Collections.Generic.List``1].MakeGenericType([type[]]@($candidateType))
$selectMethod = $runtimeType.GetMethod('SelectVegvisirGlobalEffectCandidateIndex', $staticFlags)

function New-CandidateList([single[]]$Weights) {
    $list = [Activator]::CreateInstance($candidateListType)
    foreach ($weight in $Weights) {
        $candidate = [Activator]::CreateInstance($candidateType, $true)
        $candidate.Definition = [Activator]::CreateInstance($definitionType, $true)
        $candidate.Weight = $weight
        $list.Add($candidate)
    }
    return ,$list
}

function Select-Candidate($Candidates) {
    $arguments = [object[]]::new(1)
    $arguments[0] = $Candidates
    return [int]$selectMethod.Invoke($null, $arguments)
}

Assert-True ((Select-Candidate (New-CandidateList @())) -eq -1) 'Empty candidate list produces no effect'
Assert-True ((Select-Candidate (New-CandidateList @(0, 0))) -eq -1) 'Zero total weight produces no effect'
$single = New-CandidateList @(0, 1, 0)
foreach ($iteration in 1..32) {
    Assert-True ((Select-Candidate $single) -eq 1) 'Only the positive-weight candidate is selected'
}
foreach ($case in @(
    @{ Weights = [single[]]@(3e38, 3e38); Minimum = 0.35; Maximum = 0.65; Label = 'Large finite weights do not overflow' },
    @{ Weights = [single[]]@(1, 3); Minimum = 0.15; Maximum = 0.35; Label = 'Weights 1:3 retain their relative probability' }
)) {
    $candidates = New-CandidateList $case.Weights
    $first = 0
    $draws = 6000
    for ($i = 0; $i -lt $draws; $i++) {
        $selected = Select-Candidate $candidates
        if ($selected -lt 0 -or $selected -ge $candidates.Count) { throw 'FAIL: Weighted picker returned an invalid index' }
        if ($selected -eq 0) { $first++ }
    }
    $fraction = $first / [double]$draws
    Assert-True ($fraction -gt $case.Minimum -and $fraction -lt $case.Maximum) "$($case.Label): first-candidate fraction $fraction"
}

# The current server contract is cell-based and process-local, not world-persistent.
$vectorType = [Reflection.Assembly]::LoadFrom((Join-Path $managedPath 'UnityEngine.CoreModule.dll')).GetType('UnityEngine.Vector3', $true)
$rollMethod = $runtimeType.GetMethod('CreateRunestoneGlobalPinServerSelectionRoll', $staticFlags)
function Server-Roll([single]$X, [single]$Y, [single]$Z) {
    $point = [Activator]::CreateInstance($vectorType, [object[]]@($X, $Y, $Z))
    return [double]$rollMethod.Invoke($null, [object[]]@($point, $defaults.RunestoneGlobalPins))
}
$baseline = Server-Roll 1 0 1
Assert-True ($baseline -ge 0 -and $baseline -lt 1) 'HMAC selection roll lies in [0, 1)'
Assert-True ((Server-Roll 1 0 1) -eq $baseline) 'The same position repeats its HMAC roll'
Assert-True ((Server-Roll 15 200 15) -eq $baseline) 'The same 16m XZ cell shares its roll regardless of height'
Assert-True ((Server-Roll 17 0 1) -ne $baseline) 'A different cell changes the HMAC roll'
foreach ($cell in -16..16) {
    $roll = Server-Roll ($cell * 16 + 1) 0 1
    Assert-True ($roll -ge 0 -and $roll -lt 1) 'Positive and negative cell rolls remain in [0, 1)'
}

# Authenticate the existing 40-byte routed header without opening sockets or starting Unity.
# Uninitialized transport/peer objects are identity tokens; IsReady only needs a nonzero UID.
$gameAssembly = [Reflection.Assembly]::LoadFrom($gameAssemblyPath)
$routedType = $gameAssembly.GetType('ZRoutedRpc', $true)
$rpcType = $gameAssembly.GetType('ZRpc', $true)
$peerType = $gameAssembly.GetType('ZNetPeer', $true)
$packageType = $gameAssembly.GetType('ZPackage', $true)
$packageGetPos = $packageType.GetMethod('GetPos')
$packageSetPos = $packageType.GetMethod('SetPos')
$packageSize = $packageType.GetMethod('Size')
$instanceFlags = [Reflection.BindingFlags]'Instance, Public, NonPublic'
$ingressMethod = $runtimeType.GetMethod('ShouldProcessRunestoneGlobalPinRoutedRpc', $staticFlags)
$requestHash = $runtimeType.GetField('RunestoneGlobalPinRequestRpcHash', $staticFlags).GetValue($null)
$responseHash = $runtimeType.GetField('RunestoneGlobalPinResponseRpcHash', $staticFlags).GetValue($null)
$connectionA = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($rpcType)
$connectionB = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($rpcType)

function New-Peer([long]$Uid, $Connection, [bool]$IsServer) {
    $peer = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($peerType)
    $peer.m_uid = $Uid
    $peer.m_rpc = $Connection
    $peer.m_server = $IsServer
    return $peer
}
function New-Router([bool]$IsServer, [long]$Uid, [object[]]$Peers) {
    $router = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($routedType)
    $routedType.GetField('m_server', $instanceFlags).SetValue($router, $IsServer)
    $routedType.GetField('m_id', $instanceFlags).SetValue($router, $Uid)
    $listType = [Collections.Generic.List``1].MakeGenericType([type[]]@($peerType))
    $peersList = [Activator]::CreateInstance($listType)
    foreach ($peer in $Peers) { $null = $listType.GetMethod('Add').Invoke($peersList, [object[]]@($peer)) }
    $routedType.GetField('m_peers', $instanceFlags).SetValue($router, $peersList)
    return $router
}
function New-RoutedPackage([long]$Sender, [long]$Target, [int]$Method, [long]$ZdoUser = 0, [uint32]$ZdoId = 0, [int]$Offset = 0) {
    $package = [Activator]::CreateInstance($packageType)
    for ($i = 0; $i -lt $Offset; $i++) { Write-PackageValue $package ([byte]42) }
    foreach ($value in @([long]1, $Sender, $Target, $ZdoUser, $ZdoId, $Method)) { Write-PackageValue $package $value }
    Assert-True ($packageSize.Invoke($package, $null) - $Offset -eq 40) 'Routed header fixture is exactly 40 bytes'
    $null = $packageSetPos.Invoke($package, [object[]]@($Offset))
    return $package
}
# Explicit reflection selects the exact wire type instead of an adapter-selected overload.
function Write-PackageValue($Package, $Value) {
    $method = $packageType.GetMethod('Write', [type[]]@($Value.GetType()))
    $null = $method.Invoke($Package, [object[]]@($Value))
}
function Assert-Ingress($Router, $Connection, $Package, [bool]$Expected, [string]$Label) {
    $position = $packageGetPos.Invoke($Package, $null)
    $actual = $ingressMethod.Invoke($null, [object[]]@($Router, $Connection, $Package))
    Assert-True ($actual -eq $Expected) $Label
    Assert-True ($packageGetPos.Invoke($Package, $null) -eq $position) "$Label preserves the package cursor"
}

$server = New-Router $true 100 @((New-Peer 200 $connectionA $false), (New-Peer 201 $connectionB $false), (New-Peer 0 $connectionB $false))
$client = New-Router $false 200 @((New-Peer 100 $connectionA $true), (New-Peer 300 $connectionB $false), (New-Peer 301 $connectionB $true))
foreach ($case in @(
    @($server, $connectionA, 200, 100, $requestHash, $true, 'Server accepts an authenticated request'),
    @($server, $connectionA, 201, 100, $requestHash, $false, 'Server rejects a spoofed sender'),
    @($server, $connectionB, 200, 100, $requestHash, $false, 'Server rejects a different receiving connection'),
    @($server, $connectionA, 999, 100, $requestHash, $false, 'Server rejects an unknown sender'),
    @($server, $connectionB, 0, 100, $requestHash, $false, 'Server rejects a peer that is not ready'),
    @($server, $connectionA, 200, 100, $responseHash, $false, 'Server rejects inbound responses'),
    @($server, $connectionA, 200, 0, $requestHash, $false, 'Server rejects broadcast requests'),
    @($server, $connectionA, 200, 201, $requestHash, $false, 'Server rejects requests targeting another client'),
    @($client, $connectionA, 100, 200, $responseHash, $true, 'Client accepts its actual server response'),
    @($client, $connectionB, 100, 200, $responseHash, $false, 'Client rejects a different receiving connection'),
    @($client, $connectionA, 100, 201, $responseHash, $false, 'Client rejects a response for another target'),
    @($client, $connectionA, 100, 0, $responseHash, $false, 'Client rejects broadcast responses'),
    @($client, $connectionA, 100, 200, $requestHash, $false, 'Client rejects inbound requests'),
    @($client, $connectionB, 300, 200, $responseHash, $false, 'Client rejects an untrusted peer'),
    @($client, $connectionB, 301, 200, $responseHash, $false, 'Client rejects a peer other than its selected server')
)) {
    $package = New-RoutedPackage $case[2] $case[3] $case[4] -Offset 3
    Assert-Ingress $case[0] $case[1] $package $case[5] $case[6]
}
Assert-Ingress $server $connectionB (New-RoutedPackage 999 0 ($requestHash -bxor 1)) $true 'Unrelated global RPCs pass through'
Assert-Ingress $client $connectionB (New-RoutedPackage 999 0 $responseHash -ZdoUser 1234567) $true 'ZDO-targeted methods pass through even with a matching method hash'
$shortPackage = [Activator]::CreateInstance($packageType)
Write-PackageValue $shortPackage ([long]123)
$null = $packageSetPos.Invoke($shortPackage, [object[]]@(2))
Assert-Ingress $server $connectionB $shortPackage $true 'Short unidentified packets pass through'

$pinType = $runtimeType.GetNestedType('ResolvedRunestoneGlobalPin', [Reflection.BindingFlags]::NonPublic)
$writeResponse = $runtimeType.GetMethod('WriteRunestoneGlobalPinResponse', $staticFlags)
$readResponse = $runtimeType.GetMethod('TryReadRunestoneGlobalPinResponse', $staticFlags)
$resolvedPin = [Activator]::CreateInstance($pinType, $true)
$resolvedPin.LocationName = 'Vendor_BlackForest'
$resolvedPin.PinName = 'Haldor'
$resolvedPin.PinType = [Enum]::Parse($pinType.GetProperty('PinType').PropertyType, 'Icon3')
$resolvedPin.Position = [Activator]::CreateInstance($vectorType, [object[]]@([single]10, [single]20, [single]30))
foreach ($expectedPin in @($null, $resolvedPin)) {
    $package = [Activator]::CreateInstance($packageType)
    $null = $writeResponse.Invoke($null, [object[]]@($package, $expectedPin))
    $null = $packageSetPos.Invoke($package, [object[]]@(0))
    Assert-True ($packageType.GetMethod('ReadInt').Invoke($package, $null) -eq 1) 'Response wire version remains 1'
    $null = $packageSetPos.Invoke($package, [object[]]@(0))
    $arguments = [object[]]@($package, $null)
    Assert-True ([bool]$readResponse.Invoke($null, $arguments)) 'Response reader accepts the written v1 payload'
    $actualPin = $arguments[1]
    if ($null -eq $expectedPin) { Assert-True ($null -eq $actualPin) 'No-pin response round-trips as null' }
    else {
        Assert-True ($actualPin.LocationName -eq $expectedPin.LocationName -and $actualPin.PinName -eq $expectedPin.PinName -and $actualPin.PinType -eq $expectedPin.PinType -and $actualPin.Position.Equals($expectedPin.Position)) 'Pin response fields round-trip unchanged'
    }
}

# Check the actual 1.0 game contracts; a publicized fixture must not pass these checks.
$everybody = $routedType.GetField('Everybody', $staticFlags)
Assert-True ($everybody.IsLiteral -and $everybody.GetRawConstantValue() -eq 0) 'Everybody is the native 1.0 broadcast constant'
foreach ($fieldName in @('m_server', 'm_id')) {
    Assert-True ($routedType.GetField($fieldName, $instanceFlags).IsPrivate) "ZRoutedRpc.$fieldName retains its original access level"
}
foreach ($methodName in @('GetServerPeerID', 'GetPeer', 'RPC_RoutedRPC')) {
    Assert-True ($routedType.GetMethod($methodName, $instanceFlags).IsPrivate) "ZRoutedRpc.$methodName retains its original access level"
}
$rpcTarget = $routedType.GetMethod('RPC_RoutedRPC', $instanceFlags, $null, [type[]]@($rpcType, $packageType), $null)
Assert-True ($null -ne $rpcTarget -and $rpcTarget.ReturnType -eq [void]) 'Routed RPC Harmony target retains its signature'
foreach ($typeName in @('RuneStone', 'Vegvisir')) {
    $interact = $gameAssembly.GetType($typeName, $true).GetMethod('Interact', [type[]]@($gameAssembly.GetType('Humanoid', $true), [bool], [bool]))
    Assert-True ($interact.ReturnType -eq [bool] -and ($interact.GetParameters().Name -join ',') -ceq 'character,hold,alt') "$typeName retains its Harmony interaction contract"
}

# Seed the soft reference's cached name so the fallback needs no Unity asset loader.
$lookup = $runtimeType.GetMethod('GetZoneLocationPrefabName', $staticFlags)
$locationType = $lookup.GetParameters()[0].ParameterType
$location = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($locationType)
$prefabField = $locationType.GetField('m_prefab')
$prefab = $prefabField.GetValue($location)
$prefabField.FieldType.GetField('m_name', $instanceFlags).SetValue($prefab, ' Vendor_BlackForest ')
$prefabField.SetValue($location, $prefab)
Assert-True ($lookup.Invoke($null, @($location)) -ceq 'Vendor_BlackForest') 'Location lookup falls back to SoftReference.name'
$location.m_prefabName = ' Override '
Assert-True ($lookup.Invoke($null, @($location)) -ceq 'Override') 'Configured location name takes precedence'
Assert-True ($lookup.Invoke($null, @($null)) -ceq '') 'Missing location has no name'

# No Unity constructors or virtual ResetTime calls: both derived effects have extra
# reset behavior that must not run when merely overriding the granted duration.
$statusEffectType = $gameAssembly.GetType('StatusEffect', $true)
$elapsedField = $statusEffectType.GetField('m_time', $instanceFlags)
$ttlField = $statusEffectType.GetField('m_ttl', $instanceFlags)
Assert-True $elapsedField.IsFamily 'StatusEffect elapsed time remains protected in the original game'
$applyDuration = $runtimeType.GetMethod('ApplyVegvisirGlobalEffectDuration', $staticFlags)
foreach ($typeName in @('StatusEffect', 'SE_Stats', 'SE_Rested')) {
    foreach ($case in @(@('Rested, 45', 100, 45, 0), @('Rested', 100, 100, 0), @('Rested', 0, 0, 25))) {
        $effectInstance = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($gameAssembly.GetType($typeName, $true))
        $ttlField.SetValue($effectInstance, [single]$case[1])
        $elapsedField.SetValue($effectInstance, [single]25)
        $definition = (Parse-Configuration (Effect-Yaml $case[0])).VegvisirGlobalEffects.Biomes[0].StatusEffects[0]
        $null = $applyDuration.Invoke($null, [object[]]@($effectInstance, $definition))
        Assert-True ($ttlField.GetValue($effectInstance) -eq $case[2]) "$typeName preserves duration override/default behavior"
        Assert-True ($elapsedField.GetValue($effectInstance) -eq $case[3]) "$typeName preserves elapsed time without virtual reset side effects"
    }
}

Write-Host "PASS: $script:checks managed smoke checks ($Configuration). Unity lifecycle and network behavior require in-game validation."
