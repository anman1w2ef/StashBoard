# StashBoard

You want to use gun racks, but with lots of guns they take up space and are a hassle. This mod solves that.
An inventory system inspired by H3VR2 and Escape from Tarkov. Keep your guns, magazines, ammo and gear in the cells of a board; they come back exactly as you put them away.

![StashBoard](https://i.imgur.com/lrGad4Q.png)

Video: https://youtu.be/QU38dE35IAU

## Open / close

- Open: wrist menu → **Stash Board**
- Close: **CLOSE** on the page bar on top

## Store / take out

- Hold an item over the grid to see where it goes. Let go to store it.
- Items take cells by their real size. Fold the stock and it takes less room.
- Items keep the way you hold them, in any of 4 directions.
- To take one out, grab it, or point at it and grip.

## What is kept

- Attachments
- Magazines and chambered rounds
- Stocks (folded / collapsed)
- Bag and rig contents
- Ammo stacks

## Cards

- Top right: name
- Bottom left: caliber
- Bottom right: rounds in a stack. Magazines and guns: rounds loaded like `1+17`, and their capacity in blue
- Point at an item to see more about it.

## Ammo

- Hold several rounds and let go to store them as a stack.
- Hold a round or a magazine over a cell and press B / Y: puts in one round
- Rounds that do not fit drop in front of the cell.
- Taking a stack out gives you as many as you can hold.
- A cell can hold different kinds of the same caliber (FMJ, JHP ...). Pointing at it lists each kind with its count.

## Pages and sets

- From the bar on top. `<` `>`: change page, `+ PAGE` / `− PAGE`: add / remove a page
- Pages are grouped into page sets. Each set has its own grid size, table and ammo rule.
- Page sets and everything in them are the same in every mod profile.

## Options (gear)

Every setting has a **(?)**: point at it to see what it does.

- **SET OPTIONS**, for the set you choose:
  - **SIZE**: columns and rows, board size
  - **TABLE**: table under the board (length, depth, height, distance)
  - **AMMO**: rounds per cell
    - **H3VR**: as many as you can hold
    - **EFT LIKE**: per caliber (9x19: 100, 5.56: 80, 12 gauge: 25, 40 mm grenades: 5 ...)
    - **ALL 999**: 999 of anything
- **MANAGE SETS**: add, rename, reorder and delete sets
- **PERFORMANCE**, for all sets:
  - **PARALLEL**: how many items of a page load at the same time
  - **PRELOAD**: load nearby pages (and where your other sets open) in the background, so they open faster
  - **MEMORY**: keep the pages you leave ready, so going back is instant
  - **ICONS**: heavy items that are not loaded yet are shown as their item spawner picture. Point at one: trigger loads it, grip loads it into your hand
  - **DEBUG**: a stats panel, item MB on the cards, a detailed log

## Memory

- What the game loads for an item (its mod's models and textures) stays in memory until you restart the game. This is how H3VR works, with or without this mod.
- Preload pauses by itself while the PC has less than 3 GB of memory left (RAM + page file). If it stays paused, a bigger Windows page file helps.
- To save memory: turn off Preload, or lower **ICONS > Icon from** so more items wait as icons.

## Moving the board

- Side bars: up / down; side knobs: tilt
- Bottom bar: left / right; bottom knob: turn
- Clear boxes at the table's corners: table height; bar at the table's left end: forward / back
- Buttons at the top right: side panel, reset tilt, lock

## Other

- **TRASH**: let go over the bin to delete. **TRASH MODE**: while on, the trigger deletes.
- The board is restored with scene saves.
- The controller vibrates lightly as you use the board.

## Settings and data

- Settings: `BepInEx/config/anman.StashBoard.cfg`, per profile. It has the PERFORMANCE settings (one section per tab), where the board opens (`[Spawn]`), its colors (`[Color]`) and vibration (`[Haptics]`).
- Your stash, with its page sets and their settings, is in `StashBoard/stash.json` in the game's data folder, shared by all profiles (the log shows where; back it up).
- When reporting a problem, turn on **PERFORMANCE > DEBUG > Detailed log** and send the log.

## Notes

- Yellow card: the item, or one of its parts, is from a mod that is not installed. It is not loaded; point at it and the display on top says which mods are missing. Its data is kept, and it comes back when the mod is installed.
- Orange card: the item could not be loaded (see the log).

## Made with Claude

This mod, from the code to this README, was made entirely with Claude (Anthropic).

## Contact

For bug reports and requests, send me a DM on Discord: `annmann.`
