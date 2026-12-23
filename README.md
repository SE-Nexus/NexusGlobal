# NexusGlobal

[![Build](https://github.com/SE-Nexus/NexusGlobal/actions/workflows/build.yml/badge.svg?branch=master)](https://github.com/SE-Nexus/NexusGlobal/actions/workflows/build.yml)

NexusGlobal is a server-side toolkit for Space Engineers communities running Torch. It includes a Torch plugin, desktop controller, web-based controller, and shared APIs for configuration, networking, and scripts.

Official releases are built and published by [GitHub Actions](.github/workflows/build.yml): the plugin to [torchapi.com](https://torchapi.com) and the controller to the Nexus release server. See [Continuous integration](#continuous-integration).

## Projects

- **NGPlugin** - Torch plugin that provides Nexus server features and game integration.
- **NGController** - Windows desktop controller for managing servers, configuration, scripts, and Discord integration.
- **NexusAPI** - Shared models, messages, and networking code used by the controller and plugin.
- **NexusScriptAPI** - API for scripts that integrate with Nexus.

## Requirements

- Windows
- Visual Studio 2022 with the .NET desktop and ASP.NET workloads, or the matching .NET SDKs and targeting packs
- .NET 8 SDK for the controller, web controller, and tests
- .NET Framework 4.8.1 Developer Pack for the Torch plugin
- Torch and the corresponding Space Engineers server assemblies to build and run the plugin
- PostgreSQL for controller features that use persistent server data

The Torch and game assemblies are not included. You need a local Torch server installation to build the plugin and script API.

## Setup

1. Clone the repository with its submodules: `git clone --recurse-submodules <repo-url>`.
2. From the repository root, run `Setup (run before opening solution).bat`.
3. When prompted, enter the path to the folder containing `Torch.Server.exe`. The script creates a `TorchBinaries` junction in the repository so the plugin projects can find the local Torch and game assemblies. It also initializes the [SeamlessClient](https://github.com/Casimir255/SeamlessClient) submodule and links it to `TorchBinaries\DedicatedServer64` and the shared `packages` folder.
4. Open `NexusGlobal.sln` in Visual Studio and restore NuGet packages.

**NGPlugin** references SeamlessClient as a project, so the submodule must be present to build the plugin. To update it later, run `git submodule update --remote SeamlessClient` and commit the new submodule pointer.

The setup script is Windows-only. Review it before running if you already have a `TorchBinaries` entry in the repository root.

## Build

Build the desktop controller and web controller with the .NET SDK:

```powershell
dotnet build NGController\NGController.csproj
dotnet build NGController.Web\NGController.Web.csproj
```

Build **NGPlugin** from Visual Studio after completing setup and restoring NuGet packages. Its project references assemblies from the local Torch installation.

## Continuous integration

[.github/workflows/build.yml](.github/workflows/build.yml) builds the solution on a self-hosted Windows runner (labels `self-hosted`, `windows`). Each run:

1. Downloads Torch from the Torch Jenkins server and installs or updates the Space Engineers dedicated server with SteamCMD into `C:\ci\torch`. SteamCMD itself lives in `C:\ci\steamcmd`, because it ignores the install folder when that folder contains it. Both folders are kept between runs, and each is updated only when a new Torch build or game build is out.
2. Runs the setup script with that folder.
3. Restores and builds `NexusGlobal.sln` with MSBuild and uploads the plugin and controller as artifacts.

Release builds also produce `NGPlugin_<version>.zip` and `NexusController-v<version>.zip` (artifact `release-zips`). To publish them, run the workflow manually on `master` with **publish** ticked. The `publish` job uploads the plugin to torchapi.com and copies the controller to the release server over SSH, skipping it if that version is already there.

Publishing reads its settings from a GitHub environment named `release` (**Settings → Environments**). Add required reviewers to it if publishing should need approval.

| Name | Kind | Value |
| --- | --- | --- |
| `TORCH_API_SECRET` | Secret | torchapi.com upload secret |
| `NEXUS_SSH_KEY` | Secret | Private key for the release server (OpenSSH format). Leave unset to use `NEXUS_SSH_KEY_FILE` |
| `TORCH_API_USERNAME` | Variable | torchapi.com author name |
| `NEXUS_SSH_HOST` | Variable | Release server host name |
| `NEXUS_SSH_USER` | Variable | SSH user |
| `NEXUS_RELEASE_PATH` | Variable | Folder for controller zips on the server |
| `NEXUS_SSH_KNOWN_HOSTS` | Variable | Output of `ssh-keyscan <host>`; the host key is checked strictly |
| `NEXUS_SSH_KEY_FILE` | Variable | Optional: path to a key already on the runner, instead of `NEXUS_SSH_KEY` |

Each publish that uploads something is tagged `release/<plugin version>-<controller version>`. When both uploads succeed, the tag also gets a [GitHub release](https://github.com/SE-Nexus/NexusGlobal/releases) with the plugin and controller zips attached and the commits since the previous tag listed as what changed.

### Discord notifications

The `notify` job posts to Discord when a publish runs, listing its commits, and when a build or publish fails, naming the failed step. To set it up, create a webhook in Discord (**Server Settings → Integrations → Webhooks**). Add its URL as the repository secret `DISCORD_WEBHOOK_URL` under **Settings → Secrets and variables → Actions**. To also post passing builds, add the repository variable `NOTIFY_BUILDS` with the value `true`. Pull request runs are never posted.

The runner needs Git and Visual Studio 2022 or later (or Build Tools) with the .NET desktop and ASP.NET workloads, the .NET 8 SDK, and the .NET Framework 4.8.1 Developer Pack.

## Tests

The lobby joining checks target Windows and exercise controller configuration, persistence, message handling, and the settings UI. Run them from the repository root:

```powershell
dotnet run --project Tests\LobbyJoiningChecks\LobbyJoiningChecks.csproj -- "$env:TEMP\NexusGlobalChecks"
```

These checks do not start PostgreSQL, Torch, or a game client. See [LOBBY-JOINING.md](LOBBY-JOINING.md) for additional verification details.

The sync group checks cover configs, per-group saves, backups and replay queues, the network message filter, and the setup pages. They run the same way and also need no database or game server. See [SYNC-GROUPS.md](SYNC-GROUPS.md) for how sync groups work and what still needs testing:

```powershell
dotnet run --project Tests\SyncGroupChecks\SyncGroupChecks.csproj -- "$env:TEMP\NexusSyncGroupChecks"
```

## License

Nexus is **source-available, not open source**. It's under the [PolyForm Noncommercial License 1.0.0](LICENSE). The [EULA](EULA.md) explains it in plain language:

- Free for personal and community use, including servers that take donations.
- You may modify it and share noncommercial forks under a different name, marked unofficial and linking back here.
- Selling it, or charging for access to its features, needs permission.

The name and logos are covered separately by the [name and logo policy](TRADEMARKS.md). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

**Please contribute to this repository** instead of keeping changes in a fork. See [CONTRIBUTING.md](CONTRIBUTING.md).

Not affiliated with or endorsed by Keen Software House. Space Engineers is a trademark of Keen Software House.
