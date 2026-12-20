# HaxInventory roadmap

The [current feature list](README.md) covers the single-player plugin. The following items still need integration or live verification.

## Prototype work

- [ ] Verify a single transfer, continuous sorting, automatic crafting and the tagged LCD in a disposable world. Reconcile stock, pending jobs and outputs after reload. Test filters, full cargo, power loss and locked loadouts.
- [ ] Verify suggested destinations and add optional naming and internal stack ordering. Preview changes and preserve manual labels.
- [ ] Test periodic updates and add multi-screen layouts. Stop when a player edits a panel and leave unrelated screens untouched.

## When SE2 exposes the required logistics and production controls

- [ ] Supply ingredients through verified routes, unload finished items and improve refinery input balancing beyond the initial 10%. Reserve stock across machines. Add recipe discovery, queue priorities and optional surplus disassembly while preserving manual jobs.
- [ ] Test fuel and ice supply and add bottle refills when supported. Protect emergency reserves. When pressurized rooms are supported, check life support demand before diverting supplies.
- [ ] Verify opt-in dock loading and unloading and add per-ship exclusions. Use verified connector routes, including compatible docks. Keep cargo moving during normal hatch and pressure cycles. Cancel pending work on unlock.
- [ ] Use supported mod controls and world-scoped block IDs. Migrate profiles without applying them to a similarly named grid in a different save.

## When multiplayer and dedicated servers support automation

- [ ] Authorize each actor, endpoint, machine and display on the server. Keep one owner for each job even if several controllers see the same network.
- [ ] Race two sorters, change ownership, disconnect mid-transfer and restart after a partial batch. Verify exact item conservation, no replayed jobs and no private stock reports sent to visitors.
- [ ] Test unattended operation on a dedicated server and check that reconnecting users cannot start a second automation loop.

## Recording a pass

Keep each box open until the behavior works in game. Record the SE2 build, mod revision, test world, steps and observed result here or in a linked test log. For multiplayer, include host and client observations. Test a dedicated server separately before claiming support.
