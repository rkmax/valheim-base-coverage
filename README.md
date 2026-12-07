# BaseCoverage

See where monsters can't spawn in your base, and how far your workbenches let you build. No more guessing where that Greydwarf got in.

## How it works

`F7` switches the layer:

1. **Protection** (in Spanish: "Protección"): paints the ground where monsters can't spawn (blue).
2. **Range** ("Alcance"): outlines where your workbenches let you build and repair (yellow).
3. **Off** ("Apagado").

The layer shows on the big map and on the ground around you (60 m). Unpainted ground next to your buildings is where monsters can still spawn.

On the big map, hover a point to see which pieces protect it and their range, or "Monsters can spawn here" ("Aquí pueden aparecer monstruos") when nothing does. Hover a workbench to see its own range.

It only sees what the game has loaded near you, so far away parts of the map stay empty.

## Settings

`BepInEx/config/rkmax.BaseCoverage.cfg`:

- `Key` (F7): the key that switches the layer.
- `[Ground] Enabled` (true): also paint the ground around you. `Radius` (60) is how far.
- `[Ground] OnTop` (true): paint over buildings and plants so they don't hide it.

## Install

Only you need it, nothing on the server. Needs [BepInExPack Valheim](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/).

Download `BaseCoverage-<version>.zip` from [Releases](../../releases), then:

- **r2modman / Thunderstore Mod Manager:** Settings > Import local mod, pick the zip.
- **Manual:** copy `plugins/BaseCoverage.dll` from the zip into `BepInEx/plugins` of your Valheim folder.

## Build

```sh
dotnet build src/BaseCoverage -c Release -p:Deploy=true   # close the game first
```

Valheim installed somewhere else: add `-p:ValheimDir=<path to Valheim>`. `scripts/package.sh` needs bash (Linux, macOS or WSL).

## More mods

Part of [NO fun mods](https://rkmax.github.io/valheim-no-fun-mods/), the index of my Valheim mods: each one removes something the game makes you suffer.

## Credits

Original mod: made from scratch, not based on or inspired by any other mod.

## License

[MIT](LICENSE)
