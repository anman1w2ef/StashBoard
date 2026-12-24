# StashBoard

A grid stash for H3VR, in the style of H3VR2 and Escape from Tarkov. Open a board from the wrist menu and store your guns, magazines, ammo and gear. They come back as you left them, attachments and loaded rounds included.

![StashBoard](https://i.imgur.com/iZaf9IC.jpeg)

**▶ Videos:** [Overview](https://youtu.be/QU38dE35IAU) | [Vise](https://youtu.be/ASIbWTxnNLE) | [AMMO](https://youtu.be/Zcp8jwuCI-k) (recorded before 1.4.0, so the board looks different)

> **Before you install**
> - Needs [Sodalite](https://thunderstore.io/c/h3vr/p/nrgill28/Sodalite/) 1.5.2 or later.
> - **All your mod profiles share one stash.** Use the same StashBoard version in every profile.

## New in 1.4.0

- **Bags:** bags and pouches you can carry, with a grid of their own ([Bags](#bags)).
- **AMMO tab:** see the velocity, energy and penetration of each round. **UNLOAD** puts a magazine's rounds back into your stash.
- **New look:** calmer colors, so your items stand out.
- **New OPTIONS:** all settings of a set in one place, with sliders. Point at a setting's name to read what it does.

Everything else is in the Changelog tab.

## Quick start

1. Wrist menu → **Custom Buttons** → **StashBoard** opens a board. Each press opens another one.
2. **Store:** let go of an item in front of the grid.
3. **Take:** reach for it and grab it. From farther away, hold **B / Y**, point at it and grip.
4. Change **pages** on the top bar. Change **sets** (groups of pages) with the name left of the gear button.
5. The gear button opens the settings. Point at a setting's name for a second to read about it.

![Take an item and store it again](https://raw.githubusercontent.com/anman1w2ef/StashBoard/main/docs/images/store-and-take.gif)

## Features

### Stash

- **Cells that fit:** each item is measured and gets the cells its size needs, modded items included.
- **Kept as stored:** attachments, loaded rounds, folded stocks, and what is in bags and rigs ([a few exceptions](#what-does-not-come-back-as-stored)).
- **Pages and sets:** make as many as you like, name them and put them in order. Each set has its own board size.
- **Table and vise:** a table for the items you are working on, and a vise that holds a Modular Workshop platform.
- **Backups** each time the game starts.

### AMMO: use your loose rounds

![Unload a magazine, then fill it from the stash](https://raw.githubusercontent.com/anman1w2ef/StashBoard/main/docs/images/ammo.gif)

- Lists the loose rounds of a set by caliber and kind.
- Put a magazine in and press **FULL** to fill it from your stash. **UNLOAD** takes the rounds out and puts them back.
- **USE CYCLE** loads several kinds in turn.
- Shows each round's velocity, energy, penetration and more.

### Bags

![Put guns into a bag and magazines into its pouch](https://raw.githubusercontent.com/anman1w2ef/StashBoard/main/docs/images/bag.gif)

- A grid stash you can carry. Wear it, open it, or lock it in the air.
- Add pouches, and fill magazines from the rounds in the bag.
- **You need a bag mod to use them.** Start with the [StashBoard bag system sample](https://thunderstore.io/c/h3vr/p/AnNmann_1w2ef/Stashboard_bagsystem_sample/): seven bags and two pouches.
- **You can turn any backpack into a bag if you know its ItemID.** Draw its panel in the editor that comes with the sample mod (a web page: no code, no Unity).

## Controls

With Standard (touchpad) controls, **B / Y** is touchpad up and **A / X** is touchpad down. To take items from far away, press the touchpad instead of holding **B / Y**.

### Board

| To | Do this |
|---|---|
| Store an item | Let go of it in front of the grid |
| Take an item | Grip within 10 cm of it. From far away: hold **B / Y**, point, grip |
| Delete an item | Let go of it over the trash bin. Or turn on **TRASH MODE** and pull the trigger on it |
| Store rounds one by one | Hold a magazine in front of the grid and press **B / Y** |
| Move the board | Grab a bar around it (side bars: up / down, bottom bar: left / right, bar at the table's left end: toward / away from you) |
| Tilt or turn the board | Grab the knob in the middle of a bar |
| Change the table's height | Drag the clear boxes under the table's front corners |
| Store the rounds on the table | **UNLOAD TABLE** |
| Delete what is on the table | **CLEAR TABLE**, twice |

### Vise

| To | Do this |
|---|---|
| Set a platform in, or take it out | Let go of it on the ring, or grab it |
| Move the vise | Short bar in front: turn. Clear cylinder under it: left / right. Small blocks at its sides: toward / away from you |

### Side panel

| Tab | What it has |
|---|---|
| **SIDE** | A second, smaller page, to move items between pages and sets. Put a bag into the **BAG** slot to see and take out everything in it |
| **AMMO** | Your loose rounds. With your hand at a kind's name, grip takes a handful and **B / Y** one round. Let go of rounds in front of the tab to put them back |
| **DELETED** | The last 300 items you deleted. Take them back as from the grid |

### Bags (holding the bag)

| To | Do this |
|---|---|
| Open or close the panel | **B / Y** |
| Lock the bag in the air, or unlock it | **A / X** |
| Turn or move it | Grab a hand mark under the panel |
| Look into a pouch | Trigger on the pouch in its slot, and again to close it |
| Open the ammo panel (Ammo pouch and others) | Trigger on the bar at the side of its panel |

## Card colors and marks

| You see | It means |
|---|---|
| **Mod missing** | The item needs a mod that is not installed. Its data is kept, and it comes back once the mod is installed |
| **Orange card** | The item could not be loaded. The log (`BepInEx\LogOutput.log`) says why |
| **Pink card** | An update made the item need more cells than there are here. It still works. Make room and open the page again, or put it somewhere else |
| **Only a picture** | A heavy item that is not loaded yet. Trigger loads it |
| **PC MEMORY LOW** | Your PC is almost out of memory, so preloading is paused |

## If it runs slowly

Choose a preset at the left of **OPTIONS > PERFORMANCE**.

| Preset | For |
|---|---|
| **LIGHT** | Little memory, or stutter |
| **STANDARD** | Most PCs (the default) |
| **FAST** | Plenty of memory |

- The first time you open a page after starting the game takes a while. After that it is much faster.
- Modular Workshop guns, and guns with many attachments, are the heaviest.
- With ModulWorkshop Optimizer, the first modular gun can take several GB of memory. That is why modular guns show as icons until their parts are loaded.

## What does not come back as stored

- **Fired casings in the chamber:** gone in most guns (revolvers, break-action guns and derringers keep them).
- **The chamber of a few special guns:** revolving shotguns, mortars, the PIAT, air guns and the like.
- **Armed explosives:** a grenade with its pin pulled, for example, comes back as a new one.
- **Guns in the game's own bags and rigs:** they do not keep a folded stock.
- **Guns with several chambers:** the rounds can move up to the first chambers.

## Your data and backups

Your stash is in this folder:

`C:\Users\<you>\AppData\LocalLow\RUST LTD\Hot Dogs Horseshoes and Hand Grenades\StashBoard\`

- **To go back to a backup:** close the game, choose a date in `backups`, and copy its files over the ones in the folder above. The 5 newest backups are kept, and the newest of each of the last 7 days.
- **With different versions in your profiles**, an older one drops the data it does not know (such as what is on the vise) when it saves. From 1.3.2 on, StashBoard keeps a copy first and warns you.
- PERFORMANCE settings, colors and vibration are in `BepInEx\config\anman.StashBoard.cfg` of each profile.

## Links

- Bug reports and requests: [GitHub Issues](https://github.com/anman1w2ef/StashBoard/issues), or a DM on Discord: `annmann.`
- Source code: [GitHub](https://github.com/anman1w2ef/StashBoard) (MIT)

This mod, from the code to this README, was made entirely with Claude (Anthropic).
