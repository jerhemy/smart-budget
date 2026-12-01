# SmartBudget

A desktop budgeting app built with [Avalonia](https://avaloniaui.net/) and .NET 10. Import bank
statements (OFX/QFX), categorize transactions, track budgets and see recurring bills and cash flow
on a dashboard. Data is stored in a local SQLite database in a folder you choose on first run.

## Install

SmartBudget is portable: there's no installer. Download the file for your platform from the
[latest release](https://github.com/jerhemy/smart-budget/releases/latest), unzip it anywhere and run it:

| Platform | File |
| --- | --- |
| Windows | `SmartBudget-win-x64-Portable.zip` (`win-arm64` for ARM); run `SmartBudget.exe` |
| macOS | `SmartBudget-osx-arm64-Portable.zip` (Apple silicon) or `osx-x64` (Intel); contains `SmartBudget.app` |
| Linux | `SmartBudget-linux-x64.AppImage` or `linux-arm64`; `chmod +x` it and run it |

The `releases.*.json` and `.nupkg` files in each release are the update feed the app reads; you
don't need to download them.

The builds aren't code-signed yet, so Windows SmartScreen and macOS Gatekeeper will warn the first
time you open them.

## Updates

A downloaded copy checks GitHub for a newer release 15 seconds after it starts and then every four
hours. When there is one, the bottom of the side navigation shows **Update available** with a
**What's new** link and an **Update and restart** button. Updating downloads the new version, closes
the app, swaps in the new files and starts it again. Your database and settings are stored outside
the app's folder, so updates never touch them. A copy built from source can't update and doesn't
check.

Updates are packaged with [Velopack](https://velopack.io/). To build the same packages locally
(each platform's packages only build on that OS):

```powershell
./build/package.ps1 -Version 0.0.1-local -Runtime win-x64
```

To try an update without publishing one, pack an older and a newer version into two folders, run
the older one, and point it at the newer folder:

```powershell
./build/package.ps1 -Version 0.0.1 -Runtime win-x64 -OutputDir artifacts/old
./build/package.ps1 -Version 0.0.2 -Runtime win-x64 -OutputDir artifacts/new
$env:SMARTBUDGET_UPDATE_SOURCE = (Resolve-Path artifacts/new).Path
# then unzip artifacts/old/SmartBudget-win-x64-Portable.zip and run SmartBudget.exe from it
```

## Building from source

Needs the .NET 10 SDK.

```powershell
dotnet build SmartBudget.slnx
dotnet test SmartBudget.slnx
dotnet run --project SmartBudget.Desktop
```

## Commits and releases

Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/), and
[semantic-release](https://semantic-release.gitbook.io/) turns them into versions:

| Commit | Release |
| --- | --- |
| `fix: ...`, `perf: ...` | patch (0.1.**1**) |
| `feat: ...` | minor (0.**2**.0) |
| `feat!: ...` or a `BREAKING CHANGE:` footer | major (**1**.0.0) |
| `docs:`, `chore:`, `refactor:`, `test:`, `ci:`, `build:`, `style:` | no release |

Run `npm install` once after cloning. It installs a git hook that rejects commit messages that
don't follow the format (needs Node.js 22.14 or newer).

On every push to `main`, the [Release workflow](.github/workflows/release.yml) works out the next
version, tests and packages the app on Windows, Linux and macOS, then tags `v<version>`, publishes
a GitHub release with the portable builds, update feed and release notes, and commits the updated
`CHANGELOG.md`. Pull requests run the same build plus a check of their commit messages and title.

## Logs

The app writes a log to `%APPDATA%\SmartBudget\logs` on Windows (`~/.config/SmartBudget/logs` on
Linux, `~/Library/Application Support/SmartBudget/logs` on macOS), one file per day, kept for 14
days. Include the latest one when reporting a crash.
