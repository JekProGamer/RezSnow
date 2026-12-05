# Required Christmas assets

Set these three paths in the plugin's `config.json` once the models are available:

- `TreeModel`: Christmas tree model ending in `.vmdl`
- `GarlandModel`: garland model ending in `.vmdl`
- `GiftModel`: present/gift model ending in `.vmdl`

The snowfall particle defaults to `particles/reztop/snowing/snowing.vpcf`.

All model and particle resources must be mounted by the server before CounterStrikeSharp precaches them. The plugin registers the configured resources in its resource manifest.
