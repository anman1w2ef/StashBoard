# StashBoard

Grid stash board for H3VR, inspired by H3VR2 and Escape from Tarkov. Open it from the wrist menu and keep guns, magazines, ammo stacks, bags and gear in cells; they come back exactly as you put them away (attachments, loaded rounds, folded stocks).

- Download / install: [Thunderstore](https://thunderstore.io/c/h3vr/p/AnNmann_1w2ef/StashBoard/) (use a mod manager such as Gale or r2modman)
- Usage: see the Thunderstore page
- Videos: [Overview](https://youtu.be/QU38dE35IAU), [Vise](https://youtu.be/ASIbWTxnNLE), [AMMO](https://youtu.be/Zcp8jwuCI-k)

## Repository

- `src/`: the plugin's source
- `package/`: the Thunderstore package files (manifest, icon, README, changelog)
- [CHANGELOG.md](CHANGELOG.md)

The source here starts with version 1.1.0. Earlier versions (1.0.0, 1.0.1) are available as binaries only, on Thunderstore and under Releases.

## Building

StashBoard is a BepInEx 5 plugin built against .NET Framework 3.5 (Unity 5.6), with the .NET SDK:

```
dotnet build -c Release -p:H3VRManaged=<folder> -p:GaleProfile=<folder>
```

`H3VRManaged` is the game's `Managed` folder; `GaleProfile` is the mod profile that has BepInEx and Sodalite (see `StashBoard.csproj`). The result is `bin/StashBoard.dll`. It is built against these assemblies:

- `mscorlib.dll`, `System*.dll`, `UnityEngine.dll`, `Assembly-CSharp.dll`: from `H3VR/h3vr_Data/Managed`
- `BepInEx.dll`, `0Harmony.dll`: from your BepInEx install (`BepInEx/core`)
- `Sodalite.dll`: from the [Sodalite](https://thunderstore.io/c/h3vr/p/nrgill28/Sodalite/) package

These assemblies are not included in this repository.

To make the Thunderstore package, zip `StashBoard.dll` with the files in `package/` and `LICENSE`.

## Contact

Bug reports and requests: [GitHub Issues](https://github.com/anman1w2ef/StashBoard/issues), or a DM on Discord: `annmann.`

## Made with Claude

This mod, from the code to this README, was made entirely with Claude (Anthropic).

## License

[MIT](LICENSE)
