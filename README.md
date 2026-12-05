# Snow — RezTop

A lightweight CounterStrikeSharp plugin for a Christmas atmosphere.

## Included

- Continuous snowfall using a configured `.vpcf` particle.
- Christmas tree model.
- Garland model.
- Gift model.
- Per-map persistence for placed decorations.

## Removed from the old HolidaysManager

Snowballs and Decoy conversion, snowball damage/refill, SkyBox replacement, other holiday modes, player cookies/MySQL, geolocation, automatic signature downloads, generic resource scanning, and the old multi-purpose edit system are not included.

## Requirements

- CounterStrikeSharp 1.0.381
- .NET 10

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

The three model paths are empty until the actual asset paths are supplied.

## Admin commands

Commands require `@css/root`.

- `css_snow_add tree` — place a tree in front of you.
- `css_snow_add garland` — place a garland in front of you.
- `css_snow_add gift` — place a gift in front of you.
- `css_snow_remove` — remove the last placed decoration.

Decorations are saved automatically in `map_data/<mapname>.json` and restored when the map starts.

## Build

```bash
dotnet restore
dotnet build -c Release
```

Output: `bin/Release/addons/counterstrikesharp/plugins/Snow/`
