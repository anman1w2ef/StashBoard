# Changelog

## 1.1.0

- Faster pages: up to 8 items load at the same time (PERFORMANCE > PARALLEL).
- Preload: items of the pages around the one you are on, and where your other sets open, load in the background. Pauses by itself while the PC is low on memory.
- Keep pages: pages you leave stay ready, so going back shows them at once.
- Icons: heavy items that are not loaded yet are shown as their item spawner picture until you load them (trigger, or grip to take it). The whole item counts, attachments too.
- New OPTIONS > PERFORMANCE tab (PARALLEL / PRELOAD / MEMORY / ICONS / DEBUG), and a (?) on every setting that explains it. The other tabs are now SET OPTIONS and MANAGE SETS.
- Items whose mods are not installed are not loaded (their stored data stays as it is); pointing at one shows which mods are missing.
- A cell holding several kinds of rounds lists each kind with its count.
- Page sets keep their own size and table, the same in every mod profile. The settings file now has only the PERFORMANCE settings (one section per tab), where the board opens, its colors and vibration; older entries are moved or removed once.
- Item sizes adjusted: items may reach a little past their cards, so some items take fewer cells (sizes.json is updated once; the old file is kept as a .bak).
- Items sit a little in front of the board; card texts come in front of an item that would hide them.
- Less in the log; turn on PERFORMANCE > DEBUG > Detailed log for more.
- Fixed: an item could be stored as "cannot be picked up" when a page was left with a window open (repaired when it is shown).
- Fixed: Mr.Zippy's grab-laser change could not be applied with StashBoard installed.
- Fixed: modular guns were saved again on every page change.
- Saving is done in the background.

## 1.0.1

- Fixed: the player could stand on / climb onto the board and its table.
- Fixed: guns with a laser (e.g. HPoint 380 Tactical) were measured meters long.
- The stash is shared by all mod profiles.
- Slightly stronger card backgrounds.
- Storing goes by the item itself: push any part of it (a muzzle) to the grid; long guns count from a little farther, small items must nearly touch it.
- Adjusted item sizes: most pistols now take 2x1.
- The back of the board is the housing color.

## 1.0.0

- First release.
