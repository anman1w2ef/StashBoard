# StashBoard

A grid stash for H3VR, inspired by H3VR2 and Escape from Tarkov. Keep your guns, magazines, ammo and gear on a board instead of gun racks: they come back as you stored them (with [a few exceptions](#what-does-not-come-back-as-stored)). Only the page you are looking at is in the scene: however big your stash is, the rest is not drawn (pages around it may be loaded into memory ahead, so they open fast).

![StashBoard](https://i.imgur.com/iZaf9IC.jpeg)

## ▶ Videos: [Overview](https://youtu.be/QU38dE35IAU) | [Vise](https://youtu.be/ASIbWTxnNLE) | [AMMO](https://youtu.be/Zcp8jwuCI-k)

> **Requires** [Sodalite](https://thunderstore.io/c/h3vr/p/nrgill28/Sodalite/) 1.5.2 or later.
> **All your mod profiles share one stash:** use the same StashBoard version in every profile (see [Your data](#your-data)).

**New in 1.3:** **AMMO** finds your loose rounds and fills magazines with them. **DELETED** keeps the items you deleted, so you can take them back. MINI PAGE is now called SIDE PAGE.

**New in 1.3.2:** your stash is **backed up** each time the game starts, and a profile with an older StashBoard keeps a copy before it can lose anything. Opening a board turns off **leaderboard scores** until you load another scene. See the Changelog tab.

## Quick start

1. **Back up your game saves first.** Once you use the board, back up its stash file too (see [Your data](#your-data)).
2. Wrist menu → **Custom Buttons** → **StashBoard**. Each press opens another board.
3. **Store:** hold an item at the grid and let go. It goes where the part of it at the board is, so a long gun can go in muzzle first.
4. **Take:** grab it, or bring your hand within 10 cm of it and grip. From farther away, hold **B / Y**, point at it with the game's grab laser and grip.
5. Add and change pages on the top bar; choose the set left of the gear button (the list shows how many pages and items each set holds).

## Features

- **Pages and sets:** your stash is split into pages, and pages are grouped into sets. Add, rename and reorder them as you like.
- **Sized like Tarkov:** each item is measured and gets the cells its size needs, modded items included. A gun with its stock extended takes more room; drums are 1x2 or 2x2, long magazines 1x3.
- **Kept as stored:** attachments, loaded magazines and chambered rounds, folded stocks, bag and rig contents. Nothing on a stored item can be moved by accident, and stored items take no damage.
- **Modular Workshop guns** come back with every part on the mount it was stored on, even if the gun's list of mounts has changed since.
- **Your own layout:** columns, rows and the size of the whole board, from a wall of guns to a small box.
- **Table** under the board for items you are working on; they move with it.
- **Vise** at the table's edge that holds a Modular Workshop platform, so you can build a gun next to your stash ([video](https://youtu.be/ASIbWTxnNLE)).
- **Side panel:** another page at hand (SIDE PAGE), your loose rounds (AMMO) and the items you deleted (DELETED). See [Side panel](#side-panel).
- **Ammo stacks:** choose how many rounds one cell holds.
- **More than one board** at a time.
- **Fast pages:** preloading, pages kept ready and icons for heavy items, adjustable to your PC.
- **Comes back with your scene save:** each board where it was, on its page, with its side panel and the vise as they were. The board's help texts can be shown in English or Japanese.
- **Backups** of your stash each time the game starts (see [Your data](#your-data)).

Each card shows the item's name (top right), caliber (bottom left) and rounds (bottom right): how many are in a stack, or how full a magazine or gun is, like `17/30` (`1+17/30`: one more in the chamber). Fuel tanks and batteries show a percentage, like `35%`.

## Controls

| To | Do this |
|---|---|
| Store an item | Let go of it at the grid. |
| Take an item | Grab it, or reach within 10 cm and grip. From far away: hold **B / Y** (touchpad press with classic controls), point, grip. |
| Delete an item | Let go of it over the trash bin (bottom right), or turn on **TRASH MODE** and pull the trigger on it. |
| Clear the table | **CLEAR TABLE**, twice. What is on the vise stays. |
| Store the rounds on the table | **UNLOAD TABLE**. Loose rounds, and those in magazines, clips, speedloaders and ammo boxes, go into the open set (with the AMMO tab open: the set chosen there). |
| Move the board | Grab a bar: side bars move it up / down, the bottom bar left / right, the bar at the table's left end toward / away from you. |
| Turn the board | Grab the knob in the middle of a bar: side knobs tilt it, the bottom knob turns it left / right. |
| Table height | Drag the clear boxes under the table's front corners. |
| Use the vise | Let a platform go on its ring to set it in; grab the platform to take it out. Short bar in front: turn. Clear cylinder under it: left / right. Small blocks at its sides: toward / away from you. What cannot be loaded there (such as a gun whose mod is missing) goes to **DELETED**. |
| Pages | Top bar: change pages, **+PAGE**, **-PAGE**, **CLOSE** (closes this board). |
| Top right | Fold the side panel, reset the tilt, lock moving and turning (board, table and vise), and the gear button (**OPTIONS**). |
| Take one round out of a magazine | Hold a magazine, clip or speedloader over the grid and press **B / Y** (touchpad up with classic controls): one round goes into the cell under your hand. |

- The wide panel on top shows the name of what you point at or hold, why an item does not fit, loading progress and more.
- Buttons and handles work with the normal pointer or your hand. Handles are grabbed only when your hand is right at them.
- When the same page is open on two boards (or on a board and SIDE PAGE), each item is on one of them and the other shows its icon. Trigger on an icon brings that item over, grip takes it into your hand.

## Side panel

Four tabs on the panel right of the grid. It starts with **OFF** each time you open a board.

| Tab | What it shows |
|---|---|
| **SIDE** | SIDE PAGE: another page of any set, small. Use it like the board, for example to move items between pages and sets. |
| **AMMO** | The loose rounds of a set, by caliber and kind. |
| **DELETED** | The last 300 items you deleted. |
| **OFF** | Nothing. |

### AMMO

▶ [Video](https://youtu.be/Zcp8jwuCI-k)

| To | Do this |
|---|---|
| Find rounds | Choose the set and the caliber at the top. |
| Take a handful | Hold **B / Y**, point at a kind and grip. Or put your hand at its name and grip. |
| Take one round | Put your hand at its name and press **B / Y** (touchpad up with classic controls). |
| Put rounds back | Let go of them in front of the tab. Or press **B / Y** there while you hold rounds, a magazine, a clip or a speedloader. They go into the set chosen at the top. |
| Fill a magazine | Put it into the slot, choose a kind with the trigger, then press **FULL**, **+1** or **+5**. Clips, speedloaders, belt boxes and M134 ammo boxes work too, and so do used single-use launchers (M72, and mod launchers such as AT4 and RPG-26). |
| Fill it with several kinds | Turn on **USE CYCLE** and choose a kind for each row. Rows are loaded from the bottom up, again and again, so the top row is fired first. The buttons become **+1 CYCLE** and **+3 CYCLE**. |

Rounds put back go onto stacks of the same kind first, then into the first free cells. Rounds that do not fit stay where they are; only the ones you let go of fall.

### DELETED

| To | Do this |
|---|---|
| Take an item back | As from the grid: reach it and grip, or hold **B / Y**, point and grip. |
| Delete one for good | Turn on **TRASH MODE** and pull the trigger on it. |
| Delete all for good | **DELETE ALL**, twice. |

Fired casings, and items deleted with a whole set, are not kept.

## OPTIONS

Gear button, top right. Every setting has a **(?)**: point at it to see what it does and its default. Settings under one that is OFF are grayed out.

### SET OPTIONS (each set has its own)

| Tab | Settings |
|---|---|
| **SIZE** | Columns, Rows, Board size. Press **APPLY** to use them. |
| **TABLE** | Table on / off, Length, Depth, Height, Toward you. |
| **AMMO** | Rounds per cell. **H3VR**: as many as you can hold in one hand (5.56x45mm: 11). **EFT LIKE**: by caliber (5.56x45mm: 80, 9x19mm: 100, 12 gauge: 25 ...); a round that takes more than one cell is not stacked. **ALL 999**: 999 of anything. |

### UNIVERSAL OPTIONS (the same for all sets and profiles)

| Tab | Settings |
|---|---|
| **POINTER** | **HOLD B / Y** (default): point at items only while holding B / Y, with the game's grab laser. **ALWAYS**: the normal pointer works on items too. |
| **VISE** | Show or hide the vise (shown by default), Left / right, Toward you. |
| **LANGUAGE** | Help texts, button hints and messages in English or Japanese. **AUTO** follows your PC. |

### MANAGE SETS

Add, delete, rename and reorder sets.

### PERFORMANCE (for all sets, saved in each mod profile)

The first time you open a page after starting the game, it takes a while; a page you have opened before opens much faster.

**Not sure what to choose?** Under the settings of LOADING, PRELOAD, MEMORY and ICONS, **Preset** sets them all at once:

| Preset | For | Sets |
|---|---|---|
| **LIGHT** | Less memory and stutter | 4 at once, no preload, 2 pages kept, icons from 100 MB, Modular as icons ON |
| **STANDARD** | Most PCs (the defaults) | The defaults in the table below |
| **FAST** | Lots of RAM | 16 at once, 2 pages around (1 around other sets), 6 kept, icons from 300 MB |

**CUSTOM** lights up when you changed a value yourself.

| Tab | Setting | Default | What it does |
|---|---|---|---|
| **LOADING** | Items at once | 8 | Items loaded at the same time (1 - 16). More fills pages faster, but the game may stutter more. |
| **PRELOAD** | Preload | ON | Loads nearby pages in the background, so they open fast. Starts once the page and the vise have loaded. Uses more memory; pauses by itself while the PC has less than 1 GB of memory left. |
| | Pages around | 1 | Pages before and after the current one (0 - 10). |
| | Other sets | ON | Also the page each other set opens on. |
| | Around other sets | 0 | Pages before and after those (0 - 10). |
| **MEMORY** | Keep pages | ON | Pages you leave stay ready, so going back is instant. |
| | How many | 3 | Pages kept ready (1 - 20); the oldest goes first. |
| | Last page of each set | ON | The page you leave when switching sets stays ready too. |
| **ICONS** | Use icons | ON | Heavy items show as their item spawner picture until you press them. Trigger loads one, grip loads it into your hand. It then stays loaded until you close the game. |
| | Icons from | 150 MB | How heavy an item must be to show as an icon (0 = all). The whole item counts, attachments included. |
| | Modular as icons | OFF | Every Modular Workshop gun shows as an icon until you use it. |
| **DEBUG** | Stats panel | OFF | Memory and loading figures next to the board. |
| | MB on cards | OFF | About how heavy each item is, top left of its card (an estimate). |
| | Detailed log | OFF | More in the log, such as item sizes, and every 30 s a line about the whole game (fps, graphics card), even with the board closed. Turn it on when reporting a problem. |

## What does not come back as stored

StashBoard keeps most of what the game's own saves forget, but not everything yet:

- **Fired casings in the chamber** of bolt-action rifles, pistols and most other guns are gone when the gun comes back. Revolvers, break-action guns and derringers keep them.
- **What is in the chamber** of a few special guns is not kept, such as revolving shotguns, mortars, the PIAT and air guns.
- **Armed explosives** (a grenade with its pin pulled, its lever let go or its fuse lit, a lit stick grenade, armed C4) are stored as new ones: the pin is back in. The armed one you let go of is replaced by a new one on the board.
- **Guns in a bag or rig** do not keep a folded stock, or how far a break-action gun was open (fired casings in them are kept).
- **Guns with several chambers** (revolvers ...): with empty chambers between loaded ones and no fired casing in them, the rounds can move up to the first chambers.
- **The Carl Gustaf's handle** comes back pushed in.

Found something else? Please report it (see [Links](#links)).

## Card colors and warnings

| You see | It means |
|---|---|
| **Yellow card** | The item, or a part of it, is from a mod that is not installed. It is not loaded; point at it to see which mods are missing. Its data is kept and it comes back once the mod is installed. |
| **Orange card** | The item could not be loaded (see the log). |
| **Red footprint** while placing | The item does not fit there; the top panel says why. |
| **PC MEMORY LOW** on the top panel | Windows has less than 1 GB of memory left (RAM + page file), so preloading is paused. A bigger page file helps. |

## Your data

- **Stash** (items, pages, sets and their settings): `C:\Users\<you>\AppData\LocalLow\RUST LTD\Hot Dogs Horseshoes and Hand Grenades\StashBoard\stash.json`. The save before the last one is `stash.json.bak` in the same folder.
- **Deleted items** (the DELETED list): `deleted.json` in the same folder.
- **The AMMO tab** (what is in its slot, and the cycles): `ammo.json` in the same folder.
- **Backups:** each time the game starts, these files (and `sizes.json`) are copied into `backups\<date_time>\` in the same folder, if they changed since the last copy. The 5 newest copies and the newest of each of the last 7 days are kept. To go back to one, close the game and copy its files over the ones in the StashBoard folder.
- **All mod profiles share this stash.** Use the same StashBoard version in all of them: an older version leaves out what it does not know (such as the vise and what is on it) when it saves.
  - From 1.3.2 on, a profile with an older StashBoard notices this. It keeps a copy of the files first (in `backups`, in a folder ending with `_from-<version>`) and warns you on the board and in the log. Versions before 1.3.2 cannot do this.
- **Settings file:** `BepInEx/config/anman.StashBoard.cfg` in each profile. It has the PERFORMANCE settings, where the board opens (`[Spawn]`: by default 1.25 m in front of your head and 0.125 m above it), its colors (`[Color]`) and vibration (`[Haptics]`).

## Performance tips

- Modular guns and guns with many attachments are heavy: they need more memory and take longer to load. Items from 150 MB wait as icons by default (ICONS).
- To use less memory, preload fewer pages (PRELOAD) or show more items as icons (ICONS). Pages kept ready (MEMORY) add little.
- With Sirdoggy's ModulWorkshop Optimizer, modular guns are likely to take longer to load: it loads modular parts only when a gun is spawned, so the parts of the guns on a page load when you open it. In return, the game starts faster and uses less RAM. Whether to use it is up to you.

## Links

- Source code: [GitHub](https://github.com/anman1w2ef/StashBoard) (MIT License)
- Bug reports and requests: [GitHub Issues](https://github.com/anman1w2ef/StashBoard/issues), or a DM on Discord: `annmann.`

## Made with Claude

This mod, from the code to this README, was made entirely with Claude (Anthropic).
