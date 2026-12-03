# Repository Guidelines

This workspace is being set up for a Terraria mod using tModLoader. The layout and commands below apply once the mod skeleton is generated.

## Project Structure

- Keep the generated C# project, main `Mod` class, and `build.txt` at the mod root. Update the version and dependency metadata in `build.txt`.
- Group game content under `Content/`, such as `Content/NPCs/` for NPC classes and their sprites. For default texture lookup, match the sprite path and filename case to the class namespace and name.
- Put shared world generation and save logic in `Common/Systems/` when needed. Keep player-facing text in `Localization/` using HJSON. [tModLoader ExampleMod](https://github.com/tModLoader/tModLoader/tree/stable/ExampleMod)

## Build and Run

1. Install Terraria, the tModLoader release you are targeting, and its matching .NET SDK. Check installed SDKs with `dotnet --list-sdks`.
2. Use **Workshop → Develop Mods → Create Mod** for initial setup. **Open Sources** locates the local `ModSources/` directory.
3. Use **Build + Reload** in **Develop Mods** to package the `.tmod` and load it for playtesting. [tModLoader modding guide](https://github.com/tModLoader/tModLoader/wiki/Basic-tModLoader-Modding-Guide)
4. Run `dotnet build` from the mod root for a terminal build once the generated project can resolve its tModLoader MSBuild targets. [tModLoader build targets](https://github.com/tModLoader/tModLoader/blob/stable/patches/tModLoader/Terraria/release_extras/tMLMod.targets)

## Coding Style

Use tabs displayed at four columns for C#, PascalCase for types and methods, and camelCase for locals and parameters. Match filenames to their primary types. Review tModLoader analyzer diagnostics during builds.

## Testing

Use disposable worlds for in-game smoke tests. For world-generation changes, generate a fresh world and record its seed and size. For NPC changes, test both eligible and ineligible spawn conditions. Reopen the world to verify changes to saved state. For multiplayer changes, reproduce the affected behavior from a connected client.

## Commits and Pull Requests

Start with short, imperative commit subjects, such as `Validate NPC housing`. In pull requests, describe the behavior change, link related issues when available, and record the tModLoader version and playtest results. Include screenshots for visible changes.
