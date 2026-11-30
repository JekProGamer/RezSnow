# Workshop content for Snow

The Snow plugin creates the particle entity on the server, but the particle resource must also be mounted by the server and delivered to connecting clients. A working `.vpcf` path in `config.json` alone does not distribute the asset.

## Particle used by the reference implementation

The default configuration points to:

```text
particles/kolka/snow_more_snow.vpcf
```

The Pisex source repository contains one compiled particle file at:

```text
particles/kolka/snow_more_snow.vpcf_c
```

It is 3,036 bytes (upstream Git blob SHA: `2861c0f25a5dbc22212397d84e82f03721081bfd`). This is a resource file, not a ready-to-install Workshop addon. The upstream repository does not provide a license granting redistribution, so this repository records the asset's provenance and expected path but does not copy the binary. Obtain permission from the upstream author before redistributing it, or choose an asset that you are authorized to publish.

See [workshop/particles/kolka/README.md](workshop/particles/kolka/README.md) for the exact upstream file reference. Inspect the particle in Source 2 Viewer and include its required dependent materials/textures/other resources in the addon. Do not assume the single compiled particle file is sufficient.

## MultiAddonManager download and installation

MultiAddonManager is a separate MetaMod plugin; it is not compiled into the Snow DLL and does not need the .NET build. To make the Snow fix easier to install, use the official upstream release package:

- **Official latest release (v1.7.5):** https://github.com/Source2ZE/MultiAddonManager/releases/latest
- **Upstream source and GPL-3.0 license:** https://github.com/Source2ZE/MultiAddonManager

Download the Linux package from the release assets (select the SteamRT build that matches the server runtime), then extract its contents into the server's `game/csgo` directory, preserving the package folder structure. The package supplies the MetaMod plugin and its config. Restart the server and verify it appears in `meta list`.

This is intentionally linked to the official release instead of copying a third-party binary into this repository: that way you get the publisher's current build and original package layout. Release v1.7.5 was rebuilt for the CS2 update of 23 November 2026.

## Create and mount your own Workshop addon

1. Obtain an authorized copy of the particle resource and prepare a CS2 Workshop addon containing it at the matching path `particles/kolka/snow_more_snow.vpcf_c`, plus all required dependencies.
2. Build and publish the addon using the CS2 Workshop tools. Copy its numeric Workshop item ID.
3. Install and enable **MultiAddonManager** (a MetaMod plugin) on the dedicated server.
4. Open `game/csgo/cfg/multiaddonmanager/multiaddonmanager.cfg`.
5. Add the new ID to `mm_extra_addons`. Preserve any existing IDs and separate IDs with commas, for example:

   ```text
   mm_extra_addons "EXISTING_ID,NEW_SNOW_ADDON_ID"
   ```

6. Fully restart the server after changing the mounted addon list. If the addon was already mounted and its contents changed, change/reload the map as required by the server's addon manager.
7. Connect with a client that has not previously downloaded the addon and verify the snow effect. Test with two players: each should see only their own personal effect under the current per-player transmit policy.

## Server configuration

In the Snow plugin's `config.json`, keep the path aligned with the Workshop content:

```json
{
  "LocalParticlePath": "particles/kolka/snow_more_snow.vpcf",
  "GlobalParticlePath": "particles/kolka/snow_more_snow.vpcf"
}
```

The Workshop item ID is intentionally not hard-coded here: the source repository does not publish a verified Workshop ID for this particle addon. Use the ID of the addon you own or are authorized to mount.

## Troubleshooting

- Check `meta list` and confirm MultiAddonManager is loaded.
- Check the active value of `mm_extra_addons` in the server console.
- Check `mm_print_searchpaths` to confirm the addon is mounted.
- Confirm the compiled resource and all dependencies are present in the Workshop addon.
- Confirm the path in `config.json` matches the resource path exactly (without the `_c` suffix).
- Test with a fresh client or clear stale Workshop download state before concluding delivery works.
