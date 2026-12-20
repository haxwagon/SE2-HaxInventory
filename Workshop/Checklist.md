# HaxInventory publishing checklist

**Draft** · HaxInventory | Cargo Manager

Suggested Mod HUB tag — **Other**. Use a more specific block category if the installed Hub offers one. The illustrations are promotional artwork. Add real gameplay images before release.

## Content and screenshots

- [ ] Open the isolated SDK project in VRAGE3 Mod HUB and check its project GUID against the source. Use a fresh Creative world without plugins.
- [ ] Load a world with all five desktop mods. Check the game log for definition validation failures. The manager uses one rigid collider without individual fracture pieces. Verify mount points, grinding and collisions on a disposable grid.
- [ ] Search for **Hax Inventory Manager**, place the manager beside a small gyroscope, inspect the 50 cm collision, front terminal, and all five conveyor faces on both variants, then save, reload and remove it.
- [ ] Show the manager beside a conveyor junction. In a separate plugin capture show one proposed move and its verified destination, with private grid names removed.
- [ ] Use `thumbnail.jpg` as the square cover and `01-content.jpg` as the first info card. Use `02-plugin.jpg` only if the companion is available, keeping the separate-plugin label visible.
- [ ] If the plugin is unavailable, remove the companion pitch from the listing before release. Keep the scope notice. Check title, links, credits and visibility in the final preview.

## Companion test

- [ ] Place two managers on separate conveyor runs on the same grid. Confirm each scans only its own cargo. Join the runs, verify only one sorter acts, then split and verify both previous runs resume. Add, disconnect and reconnect a cargo bin mid-run and verify roles and routes refresh automatically. Repeat with auto-assign disabled.
- [ ] Verify one ore transfer, then repeat with a locked destination and a broken conveyor. Confirm no transfer occurs in the latter two cases. Reload with one manager off and one on. Check that only the enabled manager resumes. Test Push surplus with both switches off, then automate unloading with Auto-pull on the base and Auto-push on the ship. Check a ship reserve, undocking mid-transfer, metadata-safe merging, time of last scan, stock colors and picking an item with zero stock. Verify shared tasks, a zero-stock Medikit quota, a two-bin reserve, power loss, grid rename, network split and reconnect, and an opt-in dock route.
- [ ] Check the plugin alone and with the other Hax mods. Verify rollback on a copied save.
- [ ] Review origin, redistribution permissions and required notices for every release file. Retain the independent-project attribution and verify that no SE1 code or assets have been bundled.

## Release record

Keep the published item ID and the Hub-managed project together. Record the tested game build, date, source revision, Workshop URL, selected visibility and any companion version in the release log. Use that same item for updates.
