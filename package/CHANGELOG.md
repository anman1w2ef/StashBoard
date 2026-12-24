# Changelog

Newest first. Dates are the Thunderstore upload dates (JST).

## 1.4.0 - 2026-12-25

Details of every change are in the [GitHub release notes](https://github.com/anman1w2ef/StashBoard/releases/tag/v1.4.0).

### Added

- **Bags:** bags and pouches with a grid panel of their own. They need a bag mod, such as the StashBoard bag system sample (seven bags and two pouches). The README shows how to use them.
- **AMMO tab, UNLOAD:** takes the rounds out of a magazine and puts them back into the set.
- **AMMO tab, figures:** the chosen kind's bullet, velocity, energy, penetration and weight. Penetration is how many of the game's plywood panels in a row it goes through.

### Changed

- Changed and improved the UI.
- Changed the size rules for backpacks.
- **Items on a board touch nothing:** what you throw or drop passes through them. To put a magazine into a gun, take the gun out first.
- **ModulWorkshop Optimizer:** modular guns show as icons until their parts are in memory. PERFORMANCE > ICONS > **Modular as icons** changes this.
- Big modular guns no longer hold up the rest of the page.
- When PC memory is low, the board asks before it loads an icon.

### Fixed

- Fixed several bugs and unexpected behaviors.

## 1.3.2 - 2026-12-07

### Added

- **Backups:** each time the game starts, StashBoard copies its files (`stash.json`, `deleted.json`, `ammo.json`, `sizes.json`) into `backups\<date_time>\` in its folder, if they changed since the last copy. The 5 newest copies and the newest of each of the last 7 days are kept; older ones are deleted.
- **Detailed log:** every 30 s, also a line about the whole game, even with no board open: frame times, how many garbage collections ran (and in how many of the slow frames), how many objects the game updates each frame, and the graphics card (memory used by the game and by all programs, how busy its 3D engine is). It helps tell whether StashBoard has a part in a slowdown.
- **Used single-use launchers can be loaded again:** M72, and mod launchers such as AT4, RPG-26 and RPO "Shmel", now go into the AMMO tab's slot. Choose a rocket from the set and press **FULL** or **+1**: the launcher comes back as new, loaded. Its moving parts are as from the spawner (an RPG-26 has its pin in again); an M72 stays folded out if it was. Before, a used one could only be kept or thrown away.
- **Older versions in other profiles:** the files now say which StashBoard saved them. When a profile with an older version opens files saved by a newer one, it keeps a copy first (in `backups`, in a folder ending with `_from-<version>`), and warns you on the board and in the log. This works between 1.3.2 and later versions; older versions cannot do it.

### Changed

- **Leaderboards:** once you open a board in a scene, no scores are sent to the Steam leaderboards until you load another scene. In Take and Hold, the board says so when you open it. The board still opens everywhere.
- **Settings:** the (?) of each number setting now shows its range under its default, and the descriptions in the settings file give it too. In a mod manager, the values are still typed in (no sliders). Palette and GhostStyle have a list of choices, so a mod manager can show them as a drop-down list.
- **Preload:** now starts once the page and the vise have finished loading, and pauses when the PC has less than 1 GB of memory left (RAM + page file). Before, it started as soon as the page was in (the game could freeze for a moment while everything loaded), and paused below 3 GB.
- **Taking rounds:** with the game's Smart Ammo Palming on, a handful from the AMMO tab, a cell or DELETED is now only what the magazine, clip, speedloader or gun in your other hand still takes, as when you take rounds from a quickbelt slot. The rest stays where it was. With nothing (or something full) in the other hand, you still get as many as you can hold. Before, you always got as many as you can hold.
- **Loading is easy to see:** an item that is still loading now has a turning ring on its card (also on the side page and in the AMMO slot). Point at it to see for how many seconds it has been loading. Before, its card looked like an icon or an item that is not shown.
- **Setting range:** Length (SET OPTIONS > TABLE) now goes up to 20 m (before: 6 m).
- **Name window:** its notes (mod missing, icon, on another board, DELETE) now follow LANGUAGE, like the list of missing mods under them.
- **Used launchers on a board:** mods that remove a used launcher after a while (AT4, RPO "Shmel" ...) no longer do it while it is on a board or in the AMMO slot, so it can be loaded there. Taken off the board, it is removed after a while again. Before, a used AT4 disappeared from the board after a while.
- **README:** a new section lists what does not come back exactly as stored yet. The introduction now says more exactly what is loaded: only the page you are looking at is in the scene, and pages around it may be loaded into memory ahead.

### Fixed

- **Several boards open, a setting changed on one of them:** Stats panel, MB on cards, Icons from, Keep pages, How many, Last page of each set and the presets now take effect on every open board. Before, the other boards kept the old look (for example, their stats panel stayed) until they were opened again.
- **Scene saves with several boards:** each board now comes back with its side panel as it was (open or folded away, its tab, the SIDE PAGE's set and page), and the vise comes back on the board that had it. Before, every board took the side panel last used on any board, its tab was OFF, and the vise went to the first board. Scene saves made with an earlier version open as before.
- **Changing the set on one of several boards:** its side panel stays as it was on that board. Before, it took the one last used on any board.
- **Deleting a set with several boards open:** if another board added, moved or deleted sets while DELETE SET was asking, pressing DELETE could delete a different set. It now deletes the set it asked about (or says why it cannot). Also, when the set a board showed was deleted, the other open boards could lose track of which set they show.
- **Deleting a page with its items while another board deletes pages:** if another board deleted pages of the same set while DELETE (TRASH MODE) was asking, pressing DELETE could delete another page with its items (they went to DELETED), or leave the set with no page at all, so the board stopped working. It now deletes the page it asked about, keeps the page if it has become the set's only one, and tells you if that page was deleted meanwhile.
- **OPTIONS window with several boards open:** if another board moved, deleted or renamed sets while the OPTIONS window was open, its buttons (APPLY, the TABLE and AMMO settings, RENAME, DELETE, the arrows of MANAGE SETS) could act on another set than the one it showed, or do nothing. The window now keeps to its sets and shows the change at once; so does an open set list.
- **Grapple gun:** stored with its magazine in, it came back without it, and the magazine was lost. It now comes back with its magazine and its bolts as they were.
- **Grenades with the pin pulled:** let go of on a board, such a grenade went off there, and the board then loaded a new one from its data. Armed explosives (pin pulled, lever let go or fuse lit, a lit stick grenade, armed C4) are now stored as new ones with the pin back in, and the one you let go of is replaced by a new one on the board.
- **Rockets put back by themselves (UNLOAD TABLE, the AMMO tab):** a round longer than one cell now also goes in standing up, where it does not fit lying down but fits that way. Before, it went in only lying down, so it went to a later page, or did not go in, even with room for it standing up.
- **Pieces that came off an item:** a piece that came off but still belongs to the item in the game (a pin pulled out of a grenade, and the like) no longer counts toward its size. An XM84 flashbang with both pins pulled took 2x4 cells, and a fired RPO "Shmel" was measured up to 3 m long, so the board showed no place for it.
- **Memory:** what the boards draw with (meshes and materials) is now freed when it is no longer used. Before, a little of it stayed in memory until the scene changed each time a board was opened, rebuilt or switched its side panel tab, each click in the OPTIONS window and each time the table was rebuilt.

## 1.3.1 - 2026-12-04

### Fixed

- **Rockets held by the handful:** taking RPG-7, Panzerfaust 3 or M72 rockets out of the AMMO tab or a cell could put up to 6 of them into one hand. You now get one at a time, as in the game itself. With Rounds per cell **H3VR**, a cell now holds one of them.
  - Also fixed: guided missiles, Meat Fortress microrockets and mod rounds that the game does not let you collect in one hand.
  - Stacks you already have stay as they are. Take the rockets out one by one.
- **Used launchers came back ready to fire:** a fired M72 or Stinger taken out of the stash or DELETED was loaded again. It now stays used. Ones stored or deleted before this version still come back loaded once.
- **Loaded launchers came back empty:** the round in an RPG-7, Carl Gustaf, RGM-40, remote missile launcher, potato cannon, Meat Fortress rocket launcher and similar was lost when you stored the launcher. It is now kept.
- **Launchers folded up by themselves:** an extended M72, a remote missile launcher that is switched on and an open Carl Gustaf now come back that way.
- **Loaded RPG-7:** the whole warhead now counts toward its size. Before, the part more than 20 cm past the launcher did not, so it took one cell too few. One already on a board keeps its size until you store it again.
- **Fuel tanks and batteries came back full:** flamethrower tanks, the Stinger's battery and the laser pistol's cells now keep what is left. Their cards show it as a percentage, like **35%** (before: always 0).
- **EFT LIKE:** a round that takes more than one cell is no longer stacked. This affects only large mod calibers; the game's own rockets were already one per place.

## 1.3.0 - 2026-12-03

### Added

- **AMMO** (new tab on the side panel): shows all loose rounds of a set, by caliber and kind, with how many there are.
  - **Take rounds:** hold **B / Y**, point at a kind and grip to take a handful. With your hand at its name, grip takes a handful and **B / Y** takes one round.
  - **Fill a magazine:** put it into the slot, choose a kind with the trigger, then press **FULL**, **+1** or **+5**. Clips, speedloaders, belt boxes and M134 ammo boxes work too (an M134 box takes only its own kind of round). What is in the slot stays there when you close the board.
  - **USE CYCLE:** fills the magazine with several kinds in an order you choose, such as tracer, FMJ, FMJ. The bottom row is loaded first, so the top row is fired first. The buttons become **+1 CYCLE** and **+3 CYCLE**.
  - **Put rounds back:** let go of rounds in front of the tab, or press **B / Y** there while you hold rounds, a magazine, a clip or a speedloader. They go into the set chosen in the tab.
- **UNLOAD TABLE** (new button above CLEAR TABLE): puts the rounds on the table into the open set: loose ones, and those in magazines, clips, speedloaders and ammo boxes. With the AMMO tab open, they go into the set chosen there. Guns, bags and fired casings are left alone.
- **Where these rounds go:** first onto stacks of the same kind, then into the first free cells. Rounds that do not fit stay where they are; only the ones you let go of in front of the AMMO tab fall.
- **DELETED** (new tab on the side panel): keeps the last 300 items you deleted, even after you restart the game. Point at one to see its name and how it was deleted. Grip takes it back into your hand.
  - Kept: what you drop on TRASH, and what you delete in TRASH MODE, with CLEAR TABLE or with a page. Also what was in the vise but could not be loaded (for example, because its mod is not installed).
  - Not kept: fired casings, and items deleted with a whole set.
  - To delete for good: **DELETE ALL** (press twice) empties the list; in **TRASH MODE**, trigger deletes one item.
- **B / Y** over the grid now also takes rounds out of clips and speedloaders (before: only magazines).

### Changed

- MINI PAGE is now called **SIDE PAGE** (its tab: SIDE).
- The side panel starts with **OFF** each time you open a board. SIDE PAGE still remembers its set and page.
- Cards of magazines and guns show how full they are as one number, like **17/30** (a gun with one more in the chamber: **1+17/30**). Icons show it too.
- **Icons of heavy items** load only when you press them (trigger or grip). Before, some loaded by themselves when a similar gun was already loaded (mostly Modular Workshop guns). Once loaded, an item stays real until you close the game.
- Trigger also loads an icon with your hand right at it (before: only when pointing).
- **The same page on two boards** (or on a board and SIDE PAGE): pressing an icon brings over only that item, not the whole page. You can store, take and delete items on both.
- **Missing mods:** point at an item whose mods are not installed, and its nameplate lists them, one per line.
- The vise takes a platform only when you let go of it there. One that falls or lies near the vise stays where it is.
- A bag you drop on TRASH, or delete with CLEAR TABLE, goes together with what is in it.
- Saving is lighter: only the pages that changed are prepared again (before: the whole stash, every time).

### Fixed

- What was in the vise (the platform and the gun on it) was not saved: it was lost when the scene changed or the game closed. It is now saved and comes back.
- On the top display, long texts could cover each other, so you could not read them (the missing mods of an item, for example). Now they are shortened instead.

## 1.2.2 - 2026-12-03

### Fixed

- Empty stripper clips came back full when their page was loaded again, which gave free rounds. They now stay empty. Thanks for the report!
- Partly filled stripper clips (3 of 8 rounds, for example) did not load and their card showed an error. They now come back with the rounds they had; clips already stored this way load again.
- Speedloaders with some or no rounds could come back with more rounds than they had. They now come back with the rounds they had.
- Fired casings came back as live rounds, also the ones in speedloaders, drums, bags and the chambers of revolvers and break-action guns. They now stay fired. Casings stored with an earlier version still come back live.
- Break-action guns stored half open fell fully open on the board, and came back closed when the page was loaded again. They now stay open as far as they were. Guns stored open with an earlier version still come back closed. Guns inside bags still come back closed, too.

## 1.2.1 - 2026-12-02

### Added

- **PERFORMANCE presets:** three settings, **LIGHT** / **STANDARD** / **FAST**.
- The set list shows how many pages and items each set holds.

### Changed

- Some work to make the mod lighter; it should run a little better.
- The mini page is a little easier to use.
- Many names were changed:
  - Wrist menu button: **StashBoard** (was Stash Board).
  - MINI PAGE: **OFF** (was NONE).
  - SET OPTIONS > AMMO: **Rounds per cell** (was Stack limit).
  - SET OPTIONS > TABLE: **Toward you** (was Forward), as on the vise.
  - PERFORMANCE: tab **LOADING** (was PARALLEL); **How many** (was Pages kept), **Last page of each set** (was One per set), **Around other sets** (was Around those), **Icons from** (was Icon from).
- Settings under one that is OFF are grayed out and cannot be changed (PRELOAD, MEMORY, ICONS, TABLE, VISE).
- Every **(?)** also shows the setting's default.
- When the stash file cannot be written, an item is not stored (as before); the top display now says so.

### Fixed

- With a Board size other than 100 %, stacks of rounds were off: the rounds the card did not show (6 shells: the 6th) and the ones added one by one on the board came out too big, and the rounds of a stack were too close together (bigger boards) or too far apart (smaller boards), on the board and in the hand. Stacks are put right when they are stored or taken out.
- Rounds on the board could be set off by hitting them hard (a tomahawk on the primer): they fired and vanished from their card. Items on a board now take no damage (rounds, jerry cans, Molotovs, fuses ...).
- An item on the board destroyed by something else (a clean-up, another mod) is loaded again, instead of leaving its card empty until the page is shown again.
- Taking part of a stack out turned the rounds left in the cell to lie pointing right; they now stay the way the stack lay.

## 1.2.0 - 2026-12-02

### Added

- **Vise** (OPTIONS > UNIVERSAL OPTIONS > VISE, on by default): a stand for a Modular Workshop platform at the table's front edge. Let a platform go on its ring and it snaps in; grab it to take it out. One vise for all sets: it stays when you change sets, and when the board closes or the vise is turned off, the platform and the gun on it are saved and come back next time.
- **CLEAR TABLE** (side panel): press twice to delete everything lying on the table. What is on the vise stays.
- **MINI PAGE** (top of the side panel): shows another page of any set, small, with its real items. Store, take, move and delete items there as on the board.
- OPTIONS tab **UNIVERSAL OPTIONS** (for all sets) with POINTER, VISE and LANGUAGE.
- **LANGUAGE**: mainly for the author's own checking: help texts, button hints and the TRASH MODE help can be shown in Japanese.

### Changed

- **Pointer:** you point at items only while holding B / Y, with the game's grab laser. To get the old way back, choose **ALWAYS** in OPTIONS > UNIVERSAL OPTIONS > POINTER.
- **Take by hand:** changed how near your hand has to be to an item to take it (10 cm).
- An item goes where the part of it at the board is (pushed in muzzle first: where the muzzle is), not where its middle is. The mini page works the same way.
- Trash bin: an item is deleted only when your hand is over the bin and close to it (up to 15 cm in front, was 35 cm).
- Clearer help texts.

### Fixed

- Items on the board are taken whole: touching a stock, bolt, magazine or attachment grabs the whole item, and nothing on it can be moved or poked while it is stored (a telescoping stock could be pushed past its end). A stored bag's slots are closed.

## 1.1.1 - 2026-11-29

### Fixed

- **Modular Workshop guns (ModulAR2 and others) did not load correctly.** Their sights could end up on other rails and the muzzle device inside the handguard, or the gun dropped loose and the page stopped loading. Guns that were stored again while broken keep their parts where they were; take a new one from the spawner. Sorry to everyone whose guns came out broken.
- If the game's loader stops with an error on an item, the half-built item is removed and its card shows the error, instead of the gun dropping out and the board waiting. The stored data is kept.
- The wrist menu and other menus (Modular Workshop) were washed out when they were in front of the board.
- An item that had not settled on the board when its page was left could be read again and saved (a gun still being built could be saved with parts in the wrong place).
- M134 ammo boxes show and keep the rounds they have left (not 10).
- Magazine cards take the magazine color even when a mod files the magazine as a firearm.

### Added

- More than one board: the wrist button opens a new board each time; **CLOSE** closes that board. A page open on another board is shown as icons there; trigger or grip one to use the page on this board.
- PERFORMANCE > ICONS: **Modular as icons**, off by default. Modular Workshop guns wait as icons until you trigger or grip one.

### Changed

- Items lying on the table move with it (table height, moving or turning the board, and when another set's table takes its place).
- Magazine sizes like Escape from Tarkov. Stored magazines are measured again once.
  - Drums take 1x2, large drums (70 rounds or more) 2x2. Smaller drums are 1 cell high (G3 X50, MP18, CBJ-MS).
  - Long magazines (PMAG 40, RPK 40 / 45, AUG 42, MAG5-100 ...) take 1x3 and are 1 cell high (a curved RPK or Saiga magazine is shown a little smaller). Slim ones such as the P90 magazine are not long magazines (1x2).
  - Round and pan magazines (DP28, Lewis, American-180, KP/-31, Thompson 50) take 2x2; drums for shotgun shells and grenades (AA-12, USAS, Saiga 20, CAWS, QLB-06, Mk 19) are 2 cells high; short magazines with 70 rounds or more (MP5 100, Mac-11 / Cobray 72) take 2x2.
  - Magazines from 14.7 cm long with 20 rounds or more (or 12 cm wide) take 2 cells (20-round SR-25, FAL, SCAR-H, G3, SVD, VAL; SCAR-L, MP7 30). The M82 speed magazine is 1x2; the Beta C-Mag 40 (.50 Beowulf) is 2x2.
- Modular guns load one at a time, and an item still loading is never loaded a second time.

## 1.1.0 - 2026-11-29

### Added

- **Preload:** items of the pages around the one you are on, and where your other sets open, load in the background. Pauses by itself while the PC is low on memory.
- **Keep pages:** pages you leave stay ready, so going back shows them at once.
- **Icons:** heavy items that are not loaded yet are shown as their item spawner picture until you load them (trigger, or grip to take it). The whole item counts, attachments too.
- OPTIONS > **PERFORMANCE** tab (PARALLEL / PRELOAD / MEMORY / ICONS / DEBUG), and a **(?)** on every setting that explains it. The other tabs are now SET OPTIONS and MANAGE SETS.
- Items whose mods are not installed are not loaded (their stored data stays as it is); pointing at one shows which mods are missing.
- A cell holding several kinds of rounds lists each kind with its count.

### Changed

- Faster pages: up to 8 items load at the same time (PERFORMANCE > PARALLEL).
- Page sets keep their own size and table, the same in every mod profile. The settings file now has only the PERFORMANCE settings (one section per tab), where the board opens, its colors and vibration; older entries are moved or removed once.
- Item sizes adjusted: items may reach a little past their cards, so some items take fewer cells (sizes.json is updated once; the old file is kept as a .bak).
- Items sit a little in front of the board; card texts come in front of an item that would hide them.
- Less in the log; turn on PERFORMANCE > DEBUG > Detailed log for more.
- Saving is done in the background.

### Fixed

- An item could be stored as "cannot be picked up" when a page was left with a window open (repaired when it is shown).
- Mr.Zippy's grab-laser change could not be applied with StashBoard installed.
- Modular guns were saved again on every page change.

## 1.0.1 - 2026-11-27

### Changed

- The stash is shared by all mod profiles.
- Storing goes by the item itself: push any part of it (a muzzle) to the grid; long guns count from a little farther, small items must nearly touch it.
- Adjusted item sizes: most pistols now take 2x1.
- Slightly stronger card backgrounds; the back of the board is the housing color.

### Fixed

- The player could stand on / climb onto the board and its table.
- Guns with a laser (e.g. HPoint 380 Tactical) were measured meters long.

## 1.0.0 - 2026-11-27

- First release.
