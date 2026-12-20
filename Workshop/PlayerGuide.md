# HaxInventory · Cargo Manager

Windows single-player prototype for Space Engineers 2 build 4.1.1.97. Back up your save before testing.

## Install with Pulsar

1. Subscribe to the [HaxInventory blocks on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859904996). Wait for Steam to finish downloading them.
2. Enable **HaxInventory** in Pulsar Modern once [the catalog submission](https://github.com/StarCpt/PluginHub-SE2/pull/66) is merged. Until then the Workshop download supplies the blocks alone. Developers can use the local build instructions in the README.
3. Launch through Pulsar and activate the Workshop item under **Edit Settings → Mods** on a copy of your world. Leave any local copy of the same block project disabled. Pulsar supplies the plugin code, so leave off the `-plugins:` argument.

If the plugin reports missing or incomplete blocks, check that Steam finished updating and the item is active in this world, then reload. No placed block is required for this check.

## First transfer

1. Enable HaxInventory in a Creative test world and launch with the companion plugin. Both blocks work as conveyor storage with Workshop content alone. The panel controls, activity lights, live board and automation require the plugin.
2. In **G**, find **Hax Inventory Manager**. Pick the 50 cm cube or **Hax Inventory Board** (1.5 × 1 × 0.5 m). Both have small ports on the rear, top, bottom, left and right. Connecting several sides joins those conveyor runs.
3. Finish construction on a powered grid you own. Connect two cargo containers. The manager checks cargo and conveyor routes every two seconds even when its Control Panel is closed. It moves up to one physical stack per pass.
4. Open **Grid → Control Panel** and select the manager. Under **Storage**, give one bin **Ores** and the other **Ores + Ingots**, both at **Normal** priority. Choose **Apply rules** for each.
5. Put 100 units of iron ore in one bin. Once the network settles, expect 50 in each. Ingots go to the second bin. Choose **First** on a bin when it should fill before its peers. **Activity** shows verified transfers.

The **On** or **Off** button shows this manager’s current state. Click to change it. **Last scan** shows the local time of the last completed scan. **Activity** timestamps verified transfers. Incoming items stack with matching items and item data. Idle passes also consolidate compatible stacks in unlocked local bins when SE2 allows the internal move.

**Auto-assign** starts on. It assigns missing roles to eligible empty containers. Turn this off to choose roles yourself. A change to the network invalidates old plans. The manager rechecks routes before moving cargo, keeps disconnected bin rules, and resumes when power or connections return.

## Two kinds of quota

**Targets** sets the desired total across the network. Choose an item, enter a quantity and select **Set target**. Set zero to remove a target. You can track up to 64 items. Try a target of 20 Medikits, 10 Oxygen Recharges, 10 Suit Batteries or 5 Jetpack Fuel Tanks. Use **Select item** to filter the game catalog by category or search. Choose **Consumable** to find supplies even when there are none in storage.

**Storage** controls one container. Select a separate bin, open **Loadout → Select item**, choose an item, enter an amount, choose a mode and select **Apply rules**. A loadout moves existing stock. Add a network target if you want it replenished through production.

- **Keep** fills to the requested amount and returns surplus to eligible storage.
- **Minimum** fills a reserve and leaves extra units there.
- **Limit** sends out excess without requesting more.
- **All** collects available units after finite loadouts.
- **Remove** clears that item rule. Unlisted items in a loadout stay put.

For example, set a network target of 20 Medikits and a Minimum of 5 in each of two supply bins. Those ten count toward the 20. For an even split of all consumables, give both ordinary storage bins **Consumables** and equal priority. **Locked** prevents transfers. **Hidden** excludes stock from counts and can make production request more.

## Production and warnings

The Targets page compares actual stock with each goal. The board cycles through shortages and tasks. Stock counts are green at target, amber from 50% to below target and red below 50%. Used capacity turns amber at 80% and red at 95%. Moving lights indicate a transfer. **Activity** shows recent moves, stock and up to 16 tasks. Long lines can be clipped on the physical display.

Choose **Preview production** and **Queue batch** within 30 seconds. Enable **Auto-craft** to retry every ten seconds when moves are idle. The planner considers reachable machine inventories and pending work. Preload recipe ingredients. Missing inputs, output space or a compatible machine can prevent a job. Items without recipes still show shortages. A whole batch can overshoot a target.

## Services

- **Fuel** feeds supported reactors and ice consumers. **Ore** supplies refineries and smelters. The emptiest eligible inputs receive stock first, up to 10% of their mass capacity. Processing still requires a job. Add `!manual` to a machine name to skip automatic supply and new jobs.
- **Docked cargo** requires a powered manager on each owned grid and a locked conveyor connection. In **Services** on the sending ship, select **Push surplus** beside the destination. This works even with both automatic switches off and leaves them unchanged. For automatic unloading, turn on **Auto-push** on the ship and **Auto-pull** at the base. If both sides request automatic transfers in both directions, choose the sender manually.
- **Ship reserves** come from the sending network’s **Targets**. With a target of 20 Medikits and 32 aboard, up to 12 can leave. Supplies in protected loadouts count toward that target. A higher protected amount stays aboard. Locked and hidden bins do not export. The two grids sort independently. Manual unloading ends when the connection changes or no more surplus can move.
- **Publish LCD** writes a snapshot to one standalone vanilla LCD on your grid. Choose Text and Image, clear the images and enter only `[HaxStock]`. **Live LCD** refreshes during sorting. Reset the tag after an edit or reload.

## Several controllers

Enabled managers on the same reachable network elect one sorter. When a network splits, each side with a powered manager resumes independently. Each block has its own **Manager on/off** control. Switch off every manager on the network to pause all sorting. Changing a rule through a linked panel edits the shared configuration.

The enabled state, settings and tasks save with completed blocks. New and legacy managers default to on. Review rules after replacing blocks or splitting grids. **Import HaxInventory.json** replaces the profile and switches auto-craft off.

## Update or remove

Upgrading from the 2.5 m test block? Back up your world, empty the old manager and remove it with the previous build before installing this smaller version. The block ID stays the same, but its size, ports and capacity have changed.

Keep a separate backup before changing mods. Switch off all connected managers, then empty the manager into stock containers. Remove the custom blocks on a copy of your save while the content is still enabled. Save, exit and reopen that copy with the mod disabled. Check the grid before unsubscribing. To disable the local plugin, quit the game and start normally through Steam without the plugin launch option.
