# HaxInventory

**Space Engineers 2 · Single-player preview** · [Contribute](CONTRIBUTING.md) · [Report a problem](https://github.com/haxwagon/SE2-HaxInventory/issues) · [MIT license](LICENSE)

[Print the quick guide](QuickGuide.html) · [Player guide](Workshop/PlayerGuide.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859904996) · [Release checklist](Workshop/Checklist.md)

[Feature roadmap and in-game acceptance checks](ROADMAP.md)

A local inventory manager for **Space Engineers 2 on Steam, build 4.1.1.97**. It sorts connected cargo, maintains loadouts, plans production, and publishes stock counts. It starts automatically when the manager is powered and enabled. The [dashboard](preview.html) includes sample cargo and runs offline.

The [Mod SDK project](Mod/HaxInventory/HaxInventory.vrgproj) contains two conveyor controllers. [View the wide board](models/InventoryBoard.png) or [check its port layout](models/InventoryBoard-ports.png). Use the companion plugin for automation and live displays.

[Front view](models/InventoryManager.png) · [Rear and underside](models/InventoryManager-ports.png) · [Blender model](models/blocks/InventoryManager/InventoryManager.blend)

**Upgrading from the 2.5 m prototype?** Back up your world and use the previous build to empty and remove it first. The new block keeps the same ID but has a smaller footprint and different ports. It uses the small connector's 4,200 kg inventory in place of the 67,200 kg container.

## Install with Pulsar

1. Subscribe to the [HaxInventory blocks on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859904996). Wait for Steam to finish downloading them.
2. Enable **HaxInventory** in Pulsar Modern once [the catalog submission](https://github.com/StarCpt/PluginHub-SE2/pull/66) is merged. Until then the Workshop download supplies the blocks alone. Developers can use the local build instructions in the README.
3. Launch through Pulsar and activate the Workshop item under **Edit Settings → Mods** on a copy of your world. Leave any local copy of the same block project disabled. Pulsar supplies the plugin code, so leave off the `-plugins:` argument.

If the plugin reports missing or incomplete blocks, check that Steam finished updating and the item is active in this world, then reload. No placed block is required for this check.

## Build and start

Use Windows, PowerShell 7, .NET 9 SDK, Node.js 20 or newer, the retail game, and the matching Mod SDK. From this repository run the following commands.

```powershell
./Build-Mod.ps1
./Test.ps1 -Plugin
./Start-Mod.ps1 -WithPlugin -CheckOnly
```

The model, icon, and collision are included. After an art change, regenerate them with `blender -b --factory-startup --python-exit-code 1 --python models/manager.py` from this folder and repeat with `-- --board` before rebuilding.

The SDK builder uses the installed Editor and stages the required SDK inputs under the ignored `bin` folder. Use `-SdkRoot` to specify another Steam library or `-FullSdk` for a complete reference scan. The plugin check uses the local game assemblies. Use `-Game2Dir` with Test.ps1 to override discovery. The final command verifies paths without launching.

Close SE2. Start **Start-HaxInventory.cmd** or run `./Start-Mod.ps1 -WithPlugin`. Use a disposable single-player creative world for the first trial. The inventory and production operations change your world. The offline tests and assembly checks cannot confirm how transfers, saves and controls behave during a live session.

## First transfer

1. Enable HaxInventory in a Creative test world and launch with the companion plugin. Both blocks work as conveyor storage with SDK content alone. The panel controls, activity lights, live board and automation require the plugin.
2. In **G**, find **Hax Inventory Manager**. Pick the 50 cm cube or **Hax Inventory Board** (1.5 × 1 × 0.5 m). Both have small ports on the rear, top, bottom, left and right. Connecting several sides joins those conveyor runs.
3. Finish construction on a powered grid you own. Connect two cargo containers. The manager checks cargo and conveyor routes every two seconds even when its Control Panel is closed. It moves up to one physical stack per pass.
4. Open **Grid → Control Panel** and select the manager. Under **Storage**, give one bin **Ores** and the other **Ores + Ingots**, both at **Normal** priority. Choose **Apply rules** for each.
5. Put 100 units of iron ore in one bin. Once the network settles, expect 50 in each. Ingots go to the second bin. Choose **First** on a bin when it should fill before its peers. **Activity** shows verified transfers.

The **On** or **Off** button shows this manager’s current state. Click to change it. **Last scan** shows the local time of the last completed scan. **Activity** timestamps verified transfers. Incoming items stack with matching items and item data. Idle passes also consolidate compatible stacks in unlocked local bins when SE2 allows the internal move.

**Auto-assign** starts on. It assigns missing roles to eligible empty containers. Turn this off to choose roles yourself. A change to the network invalidates old plans. The manager rechecks routes before moving cargo, keeps disconnected bin rules, and resumes when power or connections return.

## Two kinds of quota

**Targets** sets the desired total across the network. Choose an item, enter a quantity and select **Set target**. Set zero to remove a target. You can track up to 64 items. Try a target of 20 Medikits, 10 Oxygen Recharges, 10 Suit Batteries or 5 Jetpack Fuel Tanks. Use **Select item** to filter the game catalog by category or search. Choose **Consumable** to find supplies even when there are none in storage.

**Storage** controls one container. Use **Find inventory**, select a bin, then use **Item rules → Select item**. Choose a quantity preset or enter an amount, choose a mode and select **Apply rules**. A loadout moves existing stock. Add a network target if you want it replenished through production.

- **Keep** fills to the requested amount and returns surplus to eligible storage.
- **Minimum** fills a reserve and leaves extra units there.
- **Limit** sends out excess without requesting more.
- **All** collects available units after finite loadouts. It can later supply a specific minimum or exact request when the bin permits exports.
- **Export** releases this item to matching destinations. The item stays here if there is nowhere to send it.
- **Remove** clears that item rule. Unlisted items in a loadout stay put.

## Equipment on the conveyor network

**Storage → Find inventory** lists reachable inventories on your own grid. Filter by role or search by block name. A machine with several inventory slots has separate entries. The panel shows current contents, the rule source and any conflict. Only actions that fit the selected item and direction are available. New machines are protected by default. An explicitly advertised output can supply a matching destination immediately. Configured fuel and refinery services still work on eligible inputs without an individual rule.

For a mill, select a raw material and **Minimum** 4, then select its finished product and **Export**. Choose **Apply rules** once. Set up a destination with **All** for that product or a machine that consumes it with **Minimum**. A participating storage block can use **Collect compatible items** to catch leftovers in its declared item set. Other equipment can request finite amounts from that store. The manager moves physical items and leaves the work queue to the machine. Equipment stays out of automatic bin assignment, stack consolidation and dock exchange.

### Rules that travel with a block

You can configure the entire network with the manager's buttons. Those settings live in the manager profile. For a portable default, put optional tags in the equipment's **Control Panel name**. Use exact item names in your game language. The guided picker saves stable IDs.

| Example block name | Result |
| --- | --- |
| `Pump [Ice=10M]` | Maintain at least 10 units of ice. |
| `Mill [Sun wheat=4M] [Flour=0L]` | Refill wheat and release flour to matching destinations. |
| `Rack [#2 Orbit tomato cartridge=1M]` | Top up slot 2 only. The panel shows the slot number. |
| `Locker [Collect]` | Collect compatible items if the block advertises storage. |
| `Rack [#2 Locked]` | Protect slot 2. Use `[Locked]` or `!manual` to protect the entire machine. |

A multi-inventory block ignores item tags without a slot number. **Apply rules** saves an override per inventory. **Use block rules** removes that override. A lock on the equipment takes priority. Confirm a block's slot number before typing its tag. Applying a rule does not rename equipment. Keep a free destination and enough mass capacity at both ends. If a single-stack feed already contains a different variety, empty it before switching.

### Optional integration for other plugins

Native inventory names, stockpiling permissions and whitelists supply the baseline. No other plugin is required. Mixed machines can publish more precise item directions with a process-local .NET value in `AppContext`. This is a voluntary convention for plugins sharing a runtime.

```csharp
var key = $"SE2.Logistics.v1/{blockDefinitionGuid:N}/{inventoryDefinitionGuid:N}";
AppContext.SetData(key, (inputGuids, outputGuids, slotAlias, isStorage));
```

Use two `Guid[]` arrays of up to 2,048 item IDs each, a distinct ASCII alphanumeric string of up to 48 characters per slot and a bool. An empty string uses the block's primary profile key. A single-inventory block may use `Guid.Empty` for the inventory definition. An empty input array with listed outputs declares an open output. Leave storage false unless compatible inputs should be collected as a group. Supply unique aliases for sibling inventories. Clear the provider's own entries on session close. Native transfer permissions, conveyor routes, owned-grid checks, filters and available stack space still apply.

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

## Container rules

Set tags in the manager, use displayed container names or import a profile. The [example profile](HaxInventory.example.json) uses illustrative coordinates and English item names. A container ID takes precedence over a name match. New local IDs use Local/ followed by minimum block coordinates. Legacy profiles can use a grid name prefix. Review the profile when renaming, copying, splitting or merging grids. Two worlds with the same grid name and coordinates can match the same profile.

| Rule | Behavior |
| --- | --- |
| `[Ores]`, `[Ingots]`, `[Components]` | Sort ores, materials and components. Combine tags to accept multiple groups. |
| `[Tools]`, `[Ammo]`, `[Bottles]`, `[Consumables]`, `[Other]` | Additional groups. Tool, ammo and bottle matching uses English item-name hints. Check the reported category when using another language. |
| `[P1]` to `[P9999]` | Smaller numbers fill first. The default priority is 1000. |
| `[Any]` | Overflow storage. Specific categories take precedence. |
| `[Balance]` | Legacy tag. Matching categories at equal priority balance automatically. Use this tag for overflow bins that should share stock. |
| `[Locked]` or `[No Sorting]` | Exclude this container from receiving and sending. |
| `[Hidden]` | Omit from reported stock totals and production stock counts. Add Locked to prevent moves. |
| `[Special] [Steel Plate=20]` | Fill to 20, then return excess to eligible storage. Unlisted items stay in place. |
| `[Steel Plate=20M]` | Maintain at least 20 and retain any excess. |
| `[Steel Plate=20L]` | Return quantities above 20 without requesting stock. |
| `[Steel Plate=All]` | Collect this item after finite loadouts have been filled. |

Replace an item name with its GUID from the report to distinguish similarly named items. Use a dot for decimal quantities. Item-specific rules make a container special. Keep ordinary category tags on separate containers. An existing compatible stack can receive items even when every slot is occupied, provided there is enough mass capacity.

While the manager panel is open, periodic scans write `HaxInventory-report.html` and `HaxInventory-report.json` in `%APPDATA%/SpaceEngineers2/HaxInventory/`. Save `HaxInventory.json` here to import it from Services. If you use `-appData`, look under that profile instead. Services shows the exact folder. Move any old profiles you want to keep out of the plugin build folder. Dashboard changes take effect after import.

## Compatibility with Isy's Inventory Manager

This is an independent implementation informed by [Isy's published guide](https://steamcommunity.com/workshop/filedetails/?id=1226261795). The SE1 programmable-block script, its custom data and its LCD layouts cannot be imported directly.

| Area | Current scope |
| --- | --- |
| Docked ships | Explicit owned connector pairs only. Single-player only. |
| Storage | Automatic roles are optional. No renaming or internal stack ordering. |
| Production | Preload ingredients. No queue reordering, blueprint learning, disassembly or new jobs for native automatic converters. |
| Fuel | Input top-ups only. No bottle refill. |
| Displays | The board, local reports and one opt-in stock LCD. No multi-screen layouts. |

A scan is bounded to 256 inventories, 1,024 stacks and one scheduled move per pass. Large conveyor graphs and production scans can stop at their safety limits. A fresh scan rechecks actual server objects, ownership, route, capacity and configuration. If a transfer produces unexpected counts, the manager switches off. Inspect the inventories before continuing. The plugin does not attempt a compensating transfer.

## Development

`native/HaxInventory.Core` contains the sorter, settings and report generator. `native/HaxInventory.Production` contains the queue planner. `Plugin/Game` is the SE2 integration. The project has no sibling repository dependencies. The bundled prototype helpers use [Keen's license](licenses/Keen-prototype.txt).

## Source distribution

This is a development build for Windows. Use a copy of your world. The SDK project supplies the block content. The companion plugin supplies the live behavior. The [contributor guide](CONTRIBUTING.md) explains how to build and test with a local Pulsar source folder. PluginHub and Workshop publication are separate steps.

Original Hax work is available under the [MIT license](LICENSE). Retain the [Keen prototype notice](licenses/Keen-prototype.txt) for the bundled helpers. External dependencies, the game, the SDK and assets referenced from the game keep their own terms.


## Control panel groups

Use Power for individual managers or a selection. Network choices and shared stock targets apply once per running network. Set target uses the entered quantity on each network. Storage rules belong to the individual inventory you are editing. Mixed means the selected blocks have different settings. Choose a value to apply it to the group.
