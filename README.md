# Snow — RezTop

A lightweight CounterStrikeSharp plugin for a Christmas atmosphere.

## Included

- Continuous snowfall using a configured `.vpcf` particle.
- Christmas tree, garland, gift and snowman models.
- Per-map persistence for placed decorations.
- Solid collision enabled for all four placed decorations (the compiled model must include collision geometry).

## Removed from the old HolidaysManager

Snowballs and Decoy conversion, snowball damage/refill, SkyBox replacement, other holiday modes, player cookies/MySQL, geolocation, automatic signature downloads, generic resource scanning, and the old multi-purpose edit system are not included.

## Requirements

- CounterStrikeSharp 1.0.381
- .NET 10

## Workshop assets

Workshop addon ID: `3851041621`.

Mount it on the server with MultiAddonManager before the map loads. Snow only precaches and uses configured resource paths; it does not mount or download Workshop addons itself.

## Configuration

Edit `config.json` in the plugin directory.

| Setting | Meaning |
|---|---|
| `SnowEnabled` | Enable or disable snowfall |
| `SnowParticle` | Particle resource path |
| `SnowHeight` | Particle height above each player |
| `TreeModel` | Christmas tree `.vmdl` path |
| `GarlandModel` | Garland `.vmdl` path |
| `GiftModel` | Gift `.vmdl` path |
| `SnowmanModel` | Snowman `.vmdl` path |

The four model paths remain empty until their full resource paths (including folders and extensions) are confirmed from the Workshop addon.

## Admin commands

Commands require `@css/root`.

- `css_snow_add tree` — place a tree in front of you.
- `css_snow_add garland` — place a garland in front of you.
- `css_snow_add gift` — place a gift in front of you.
- `css_snow_add snowman` — place a snowman in front of you.
- `css_snow_remove` — remove the last placed decoration.

Decorations are saved automatically in `map_data/<mapname>.json` and restored when the map starts.

## Build

```bash
dotnet restore
dotnet build -c Release
```

Output: `bin/Release/addons/counterstrikesharp/plugins/Snow/`
