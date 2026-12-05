# In-game smoke test

After building and installing the plugin:

1. Confirm `css_plugins list` shows Snow as loaded.
2. Confirm the configured snowfall particle appears after a player spawns and is removed on death/disconnect.
3. Set the three model paths in `config.json` to mounted `.vmdl` resources.
4. As a root admin, run `css_snow_add tree`, `css_snow_add garland`, and `css_snow_add gift`.
5. Change map and return; confirm placed decorations are restored from `map_data/<mapname>.json`.
6. Run `css_snow_remove` and confirm the last placed decoration is removed and not restored after a map change.
