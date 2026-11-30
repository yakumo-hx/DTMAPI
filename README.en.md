# DTMAPI

DTMAPI provides a Mod runtime and optional authoring tools for Doloc Town. Game assemblies target `netstandard2.0`; source tools and tests use the .NET 8 SDK pinned by this repository.

The current version is `0.7.7`. This directory contains the public source; installable packages are available from [Releases](https://github.com/yakumo-hx/DTMAPI/releases). See the [changelog](CHANGELOG.md) for changes and migration guidance.

Start with the [Chinese guide](README.md), [author guide](docs/authors/README.md), [migration guide](docs/authors/MIGRATION.md), or [contribution guide](CONTRIBUTING.md). Ordinary projects can reference the API directly. The SDK is optional; `pack` archives existing directories without rebuilding them.

## What is here

The Runtime, the optional author SDK, the built-in animal and audio modules, audio preparation tools, the installer, and source for the first-party Mods.

0.7.7 removes a set of public interfaces. Mods that use them must be changed and recompiled; the [migration guide](docs/authors/MIGRATION.md) lists each one.

## Build and test

Install the .NET SDK pinned by `global.json` and run from the source root:

```powershell
./build/build.ps1 -Configuration Release -SkipTests
./build/test-unit.ps1 -Configuration Release
./build/test-architecture.ps1 -Configuration Release
```

Use `test-unit.ps1 -List` to list existing default suites, or `-Focus <name>` to run one. Built-in game modules and first-party Mods need references generated from a local game installation. See the [build guide](build/README.md), [NOTICE](NOTICE.md), and [MIT license](LICENSE).
