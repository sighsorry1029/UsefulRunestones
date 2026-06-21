# VegvisirRunestones

Standalone RuneStone and Vegvisir utility behavior for Valheim.

## Features

- Pinless RuneStones can reveal configured world locations as saved map pins.
- Dedicated servers resolve RuneStone global pins server-side, then reply to the interacting client.
- Vegvisirs can grant one weighted status-effect reward from the current biome table plus the `All` table.
- Each loaded Vegvisir keeps one selected reward and per-player cooldown state until that Vegvisir unloads.
- Optional shared `vfx_`, `sfx_`, or `fx_` prefab effects can play at the Vegvisir when a reward is granted.

## Files

The mod creates:

- `BepInEx/config/VegvisirRunestones.yml`
- `BepInEx/config/sighsorry.VegvisirRunestones.cfg`

Server admins should edit the YAML on the server or host. The full YAML text is synced to clients with ServerSync.

## YAML

Top-level fields:

- `runestoneGlobalPins`: shorthand rows for locations that pinless RuneStones can reveal.
- `vegvisirGlobalEffects`: biome reward tables.
- `localization`: optional message overrides.

RuneStone global pin row format:

```yaml
- Vendor_BlackForest, 0.5, Some pin name, Icon3, [Meadows]
```

Fields are `locationName, chance, pinName, pinType, sourceBiomes`.
Omitted `pinName` uses the target location's discover label, then child teleport enter text, then `locationName`.
Omitted `pinType` is `Icon3`. Omitted `sourceBiomes` only allows RuneStones in the target location's own biome.

Vegvisir reward row format:

```yaml
- Rested, 240, 480, 1, vfx_HealthUpgrade
```

Fields are `StatusEffect, durationSeconds, cooldownSeconds, weight, effectPrefab`.
Omitted duration/cooldown use the StatusEffect prefab values. Omitted weight is `1`.
Cooldown `0` means no cooldown; cooldown below `0` means once per loaded Vegvisir per player.

`VRS_ClearStatus` is a built-in miss reward that clears current status effects and shows `You got bamboozled`.

Localization fields:

```yaml
localization:
  messageVegvisirEffectReceived: "You have received {name}"
  messageVegvisirClearStatus: "You got bamboozled"
  messageVegvisirBuffCooldown: "Buff Cooldown {seconds}s"
  messageVegvisirAlreadyActive: "Already active {name}"
```
