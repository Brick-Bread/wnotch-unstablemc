# UnstableMC for WNotch

A plugin for [Brick-Bread/WNotch](https://github.com/Brick-Bread/WNotch) that keeps [UnstableMC](https://unstablemc.gg) in the pill all day. Needs **WNotch 0.20 or newer** (plugin API 10).

## Download

- **In WNotch:** Settings > Plugins, type `Brick-Bread/wnotch-unstablemc`, press **Install**, then **Save**.
- **By hand:** download the zip from the [latest release](https://github.com/Brick-Bread/wnotch-unstablemc/releases/latest), unzip it into `%AppData%\Notch\plugins\`, then tick **UnstableMC** in Settings and save.

## What it shows

In the pill, side by side whenever nothing else is using it:

| Item | Example |
|---|---|
| Players online | `10 online` (`UnstableMC down` when the server does not answer) |
| A server that is down | `Main down` |
| Next KOTH (every hour on the hour) | `KOTH 14m` |
| Daily restart (07:00 UTC), from 3 hours before | `Restart 1h 20m` |
| A store sale while it runs | `25% off store` |

Click any of them for the **UnstableMC** tab: players, next KOTH, restart and sale in your own time zone, each server's state, the latest news posts (click one to read it), the Java and Bedrock addresses with copy buttons, and Store, Vote, Discord and Website buttons.

It also adds a **UnstableMC** card on the Plugins tab, a widget for Home, and palette commands (copy the IP, open the store, vote, Discord, status).

Short notices in the pill when a new post goes up, when a server goes down or comes back, and 10 minutes before the daily restart. A notice 5 minutes before each KOTH can be switched on.

## Options

Under the plugin in WNotch Settings: which items show in the pill, how many hours before the restart it appears (0 hides it, 24 always shows it), the notices, and how often to check (every 60 seconds by default; 30 to 600).

## Privacy

The plugin declares `network`, `shell` and `clipboard`:

- **network:** one public call, `https://unstablemc.gg/api/notch.json`, with no key or account. It sends nothing about you.
- **shell:** opening links (news, store, vote, Discord) in your browser. Only `https://` links are opened.
- **clipboard:** the copy buttons put the server address on the clipboard with Windows' `clip.exe`.

## Build

Requires the .NET 10 SDK and a WNotch build with API 10 or newer. The default reference is the installed `%LocalAppData%\Programs\Notch\Notch.Core.dll`.

```powershell
.\build.ps1
```

For a source build of WNotch: `.\build.ps1 -NotchCorePath C:\path\to\Notch.Core.dll`. To try it without installing, quit Notch and run `Notch.exe --plugin=dist\brick-bread.unstablemc`.

- `ServerInfo.cs` reads `notch.json`.
- `UnstableMcPlugin.cs` polls, works out the countdowns, and fills the pill, card, page, widget and palette.
- `Format.cs` has the short times ("14m", "2h 05m").

## Releasing

Raise `version` in `plugin.json` and push a tag `v<version>`; the workflow builds the plugin and attaches the single zip to a release.

UnstableMC is a fan server of the Unstable SMP series and is not affiliated with it.
