# Changelog

## 1.2.0

- **Vise** (OPTIONS > UNIVERSAL OPTIONS > VISE, on by default): a stand for a Modular Workshop platform at the table's front edge. Let a platform go on its ring and it snaps in; grab it to take it out. One vise for all sets: it stays when you change sets, and when the board closes or the vise is turned off, the platform and the gun on it are saved and come back next time.
- **CLEAR TABLE** (side panel): press twice to delete everything lying on the table. What is on the vise stays.
- **MINI PAGE** (top of the side panel): shows another page of any set, small, with its real items. Store, take, move and delete items there as on the board. **NONE** hides it.
- **Pointer**: you point at items only while holding B / Y, with the game's grab laser. To get the old way back, choose **ALWAYS** in OPTIONS > UNIVERSAL OPTIONS > POINTER.
- **Take by hand**: fixed how near your hand has to be to an item to take it.
- Items on the board are taken whole: touching a stock, bolt, magazine or attachment grabs the whole item, and nothing on it can be moved or poked while it is stored (a telescoping stock could be pushed past its end). A stored bag's slots are closed.
- An item goes where the part of it at the board is (pushed in muzzle first: where the muzzle is), not where its middle is. The mini page works the same way.
- Trash bin: an item is deleted only when your hand is over the bin and close to it (up to 15 cm in front, was 35 cm).
- OPTIONS: new tab **UNIVERSAL OPTIONS** (for all sets) with POINTER, VISE and LANGUAGE. Clearer help texts.
- **LANGUAGE**: mainly for the author's own checking: help texts, button hints and the TRASH MODE help can be shown in Japanese.

## 1.1.1

- **Fixed: Modular Workshop guns (ModulAR2 and others) did not load correctly.** Their sights could end up on other rails and the muzzle device inside the handguard, or the gun dropped loose and the page stopped loading. Guns that were stored again while broken keep their parts where they were; take a new one from the spawner. Sorry to everyone whose guns came out broken.
- More than one board: the wrist button opens a new board each time; **CLOSE** closes that board. A page open on another board is shown as icons there; trigger or grip one to use the page on this board.
- Items lying on the table move with it (table height, moving or turning the board, and when another set's table takes its place).
- Magazine sizes like Escape from Tarkov. Stored magazines are measured again once.
  - Drums take 1x2, large drums (70 rounds or more) 2x2. Smaller drums are 1 cell high (G3 X50, MP18, CBJ-MS).
  - Long magazines (PMAG 40, RPK 40 / 45, AUG 42, MAG5-100 ...) take 1x3 and are 1 cell high (a curved RPK or Saiga magazine is shown a little smaller). Slim ones such as the P90 magazine are not long magazines (1x2).
  - Round and pan magazines (DP28, Lewis, American-180, KP/-31, Thompson 50) take 2x2; drums for shotgun shells and grenades (AA-12, USAS, Saiga 20, CAWS, QLB-06, Mk 19) are 2 cells high; short magazines with 70 rounds or more (MP5 100, Mac-11 / Cobray 72) take 2x2.
  - Magazines from 14.7 cm long with 20 rounds or more (or 12 cm wide) take 2 cells (20-round SR-25, FAL, SCAR-H, G3, SVD, VAL; SCAR-L, MP7 30). The M82 speed magazine is 1x2; the Beta C-Mag 40 (.50 Beowulf) is 2x2.
- M134 ammo boxes show and keep the rounds they have left (not 10).
- New setting (PERFORMANCE > ICONS): **Modular as icons**, off by default. Modular Workshop guns wait as icons until you trigger or grip one.
- Magazine cards take the magazine color even when a mod files the magazine as a firearm.
- Fixed: if the game's loader stops with an error on an item, the half-built item is removed and its card shows the error, instead of the gun dropping out and the board waiting. The stored data is kept.
- Fixed: the wrist menu and other menus (Modular Workshop) were washed out when they were in front of the board.
- Fixed: an item that had not settled on the board when its page was left could be read again and saved (a gun still being built could be saved with parts in the wrong place).
- Modular guns load one at a time, and an item still loading is never loaded a second time.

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
