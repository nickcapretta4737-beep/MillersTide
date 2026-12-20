# Compute Shaders · Steam Workshop

Use the **ComputeShaders** folder beside this guide as the upload payload. The ZIP is a transport copy. Keep this guide and the two BBCode text files outside the mod folder. Stationeers reads the listing and release notes from `About/About.xml`. The PNG files are promotional cover art.

## Before the first upload

1. Check the supported version of Miller's Tide or Spherical Worlds is available to players. The release notes describe the shader add-on only. It does not distribute either world.
2. With Stationeers closed, back up the existing local add-on outside the mods directory. Copy the **contents** of the payload into that existing folder, usually `Documents/My Games/Stationeers/mods/MillersSphereCompute`. Preserve its folder name for LaunchPad profiles. Avoid a second copy.
3. In LaunchPad, enable Compute Shaders alongside one supported world. Check the shore, underwater sunlight and the view from orbit. Compare with F8, use F9 for the monitor and confirm the map also runs with the add-on disabled.
4. For a new public listing, open **Workshop → Manage → Compute Shaders**. Check the wave cover, title, description and LaunchPad tag. Select **Publish** only when ready to make it public. Keep both maps optional. If the entry already has a Workshop ID, check that listing before doing anything else.

## After publishing

- Save the Steam ID assigned to Compute Shaders from the installed `About/About.xml`. Copy it into the source metadata and update the expected handle in `checks/Test-Plugin.ps1` before packaging again. Keep the internal ModID unchanged.
- Future versions should use **Update** for the same listing. Do not overwrite the assigned handle with the zero from this first-upload package.
- Verify the public listing and subscribe from a clean client pack. Check the mod loads once and that joining a server without the add-on works.

[LaunchPad mod structure](https://stationeerslaunchpad.github.io/docs/modding/structure/) · [LaunchPad installation](https://stationeerslaunchpad.github.io/docs/slp/install/) · [Steam Workshop content and preview](https://partner.steamgames.com/doc/api/ISteamUGC#SetItemContent)
