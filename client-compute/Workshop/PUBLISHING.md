# Compute Shaders · Steam Workshop

Use the **ComputeShaders** folder beside this guide as the upload payload. The ZIP is a transport copy. Keep this guide and the two BBCode text files outside the mod folder. Stationeers reads the listing and release notes from `About/About.xml`. The PNG files are promotional cover art.

## Before updating

1. Check the changelog and compare the live listing before updating it. The payload includes the client add-on only. No map is required.
2. With Stationeers closed, back up the existing local add-on outside the mods directory. Copy the **contents** of the payload into that existing folder, usually `Documents/My Games/Stationeers/mods/MillersSphereCompute`. Preserve its folder name for LaunchPad profiles. Avoid a second copy.
3. Test a stock planet and a custom world with no map integration. Watch F9 at a busy base. After testing settles, allow 15 seconds per view, toggle standard graphics with F8, then save with F10. Check the report for both samples. Verify Performance skips all extra graphics and that Balanced restores effects on Miller's Tide and Spherical Worlds.
4. Open **Workshop → Manage → Compute Shaders** and confirm the existing Workshop ID is `3859816054`. Use **Update** only when ready to publish.

## After publishing

- Confirm the updated listing still has Workshop ID `3859816054`. Keep the internal ModID unchanged.
- Verify the public listing and subscribe from a clean client pack. Check the mod loads once and that joining a server without the add-on works.

[LaunchPad mod structure](https://stationeerslaunchpad.github.io/docs/modding/structure/) · [LaunchPad installation](https://stationeerslaunchpad.github.io/docs/slp/install/) · [Steam Workshop content and preview](https://partner.steamgames.com/doc/api/ISteamUGC#SetItemContent)
