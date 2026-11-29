# StashBoard

When you store lots of guns in Safehouse Progression, gun racks take up space, and all the data they load makes the game heavier. StashBoard solves that.
An inventory system inspired by H3VR2 and Escape from Tarkov. Vanilla and modded items alike come back exactly as you stored them.

![StashBoard](https://i.imgur.com/lrGad4Q.png)

## ▶ [Watch the video](https://youtu.be/QU38dE35IAU)

## How it works

- Each page is stored and loaded the way the game saves and loads a scene. Items on pages you do not open are not spawned, so your PC does not work for guns you are not looking at.
- An item is measured before it is stored, and gets the cells its size needs. A gun with its stock extended takes more room.
- Your stash is split into pages, and pages are grouped into page sets. Add and remove both as you like.
- The board is also restored with scene saves.

## Getting started

- **Back up your game saves before you start.** Once you use the board, back up its stash file too (see Data).
- Wrist menu → **Custom Buttons** → **Stash Board**. Each press opens another board.
- Hold an item over the grid and let go to store it. Grab it, or point at it and grip, to take it out.
- Change and add pages from the bar on top.

## Features

- Change the number of columns and rows, and the size of the whole board: a wall full of guns, or many items in a small space.
- A table under the board, with adjustable size and position. Items lying on it move with it.
- More than one board at a time.
- Choose how many rounds one cell holds.
- Speed-ups such as preloading, adjustable to your PC.
- Items keep their state: attachments, loaded magazines and chambered rounds, folded stocks, bag and rig contents.
- Sizes and stack limits are set automatically, for modded guns and ammo too. Magazines are sized like in Escape from Tarkov: drums 1x2 or 2x2, long magazines 1x3.
- Modular Workshop guns come back with every attachment on the mount it was stored on, even when the gun's list of mounts has changed since (Modular Workshop 1.3, Universal Muzzle Attachment Point).
- The card of each item shows its name (top right), caliber (bottom left), and rounds: in a stack, or loaded and capacity like `1+17` (bottom right).

## Controls

- The wide panel on top shows the name of what you point at, loading progress and more.
- Move the board by grabbing the bars on its left, right and bottom, and at the table's left end. Side bars: up / down. Bottom bar: left / right. Table bar: toward / away from you.
- Grab the knob in the middle of a bar to turn the board. Side knobs: tilt. Bottom knob: turn left / right.
- Clear boxes at the table's corners: table height.
- Three buttons at the top right: fold the side panel, reset the tilt, lock moving and turning.
- The bar on top: change, add and remove pages, and **CLOSE** (closes this board).
- You can open more than one board: each press of the wrist button opens another. When the same page is open on two boards, its items show as icons on the other board; trigger or grip one to use the page on this board.
- Gear button (top right): settings. Left of it: choose the page set.
- Trash bin (bottom right): let go of an item over it to delete it. **TRASH MODE**: while on, point at an item and pull the trigger to delete it.

## Settings

Everything can be set on the in-game panel (gear button). Every setting has a **(?)**: point at it to see what it does.

### SET OPTIONS (each page set has its own)

- **SIZE**: columns, rows and board size.
- **TABLE**: show or hide the table, its length, depth, height and distance.
- **AMMO**: how many rounds one cell holds.
  - **H3VR**: as many as you can hold in your hand (5.56x45mm: 11)
  - **EFT LIKE**: per caliber (5.56x45mm: 80, 9x19mm: 100, 12 gauge: 25 ...)
  - **ALL 999**: 999 of anything

### MANAGE SETS

- Add, delete, rename and reorder page sets.

### PERFORMANCE (for all sets)

The first time you open a page after starting the game, it takes a while. A page you have opened before opens much faster.

- **PARALLEL**: how many items load at the same time. Pages with many items open faster, but the load comes all at once, so the game may freeze for a moment.
- **PRELOAD**: loads pages you have not opened yet in the background, so they open faster when you go there. You choose the range. It may also load pages you never open, which uses memory for nothing. It pauses by itself while the PC is low on memory.
- **MEMORY**: pages you leave stay ready, hidden, so going back shows them at once instead of loading them again. You choose how many.
- **ICONS**: an item that is at least as heavy as **Icon from** and not loaded yet is not loaded. Its item spawner picture is shown instead. Point at it: trigger loads it, grip loads it into your hand. How heavy an item is gets measured while it is loaded on the board; until then, the size of its mod files is used. You can also always show only Modular Workshop guns as icons: turn on **Modular as icons** (off by default).

### DEBUG

Shows data that helps you choose the settings above.

- **Stats panel**: performance figures next to the board.
- **MB on cards**: top left of each card, about how heavy the item is. It is an estimate, not exact.
- **Detailed log**: writes more about this mod, such as item sizes, to the log. Turn it on when reporting a problem.

## Warnings

- **Yellow card**: the item, or one of its parts, is from a mod that is not installed. It is not loaded; point at it and the top panel says which mods are missing. Its data is kept, and it comes back once the mod is installed.
- **Orange card**: the item could not be loaded (see the log).
- **Red footprint** while placing: the item does not fit there. The top panel says why.
- **PC MEMORY LOW** on the top panel: Windows is low on memory (RAM + page file), so preloading is paused. A bigger Windows page file helps.

## Data

- Your stash (stored items, pages, page sets and their settings) is in `C:\Users\<you>\AppData\LocalLow\RUST LTD\Hot Dogs Horseshoes and Hand Grenades\StashBoard\stash.json`. It is shared by all mod profiles. The save before the last one is `stash.json.bak` in the same folder.
- Settings file: `BepInEx/config/anman.StashBoard.cfg` in each profile. It has the PERFORMANCE settings, where the board opens (`[Spawn]`), its colors (`[Color]`) and vibration (`[Haptics]`).

## Performance notes

- Modular guns and guns with many attachments are heavy: they need more memory and take longer to load. Items from 150 MB wait as icons by default (ICONS).
- With Sirdoggy's ModulWorkshop Optimizer, modular guns are likely to take longer to load. It loads modular parts only when a gun is spawned, so the parts of the guns on a page are loaded when you open it. In return, the game starts faster and uses less RAM. Whether to use it is up to you. With it, **ICONS > Modular as icons** keeps modular guns from loading until you take one.

## Source

The source is on [GitHub](https://github.com/anman1w2ef/StashBoard), under the MIT License.

## Made with Claude

This mod, from the code to this README, was made entirely with Claude (Anthropic).

## Contact

For bug reports and requests: [GitHub Issues](https://github.com/anman1w2ef/StashBoard/issues), or a DM on Discord: `annmann.`
