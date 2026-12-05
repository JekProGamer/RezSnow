# Required Christmas assets

Set these four paths in the plugin's `config.json` once the models are available:

- `TreeModel`: Christmas tree model ending in `.vmdl` (asset name supplied: `xmas_tree`)
- `GarlandModel`: garland model ending in `.vmdl` (asset name supplied: `wire_lights`)
- `GiftModel`: present/gift model ending in `.vmdl` (asset name supplied: `gift_big_1`)
- `SnowmanModel`: snowman model ending in `.vmdl` (asset name supplied: `snowman`)

The snowfall particle defaults to `particles/reztop/snowing/snowing.vpcf` (asset name supplied: `snowing`).

## Workshop mounting

The models and particle are provided by Workshop addon `3851041621`. Mount that addon on the server through MultiAddonManager before the map loads. Snow does not download, extract, or mount Workshop content itself.

The plugin registers every configured model and particle path in its resource manifest. Keep the full resource paths (including folders and extensions) in `config.json`; bare filenames are not sufficient.

## Collision

Snow creates decorations as `prop_dynamic` entities and explicitly enables their collision. Each compiled model must contain a valid collision mesh/hull. If a model has no collision data, the plugin cannot make its visible geometry block players just by enabling collision. In particular, verify the garland's collision shape in the model asset so it does not create an unexpectedly large invisible blocker.
