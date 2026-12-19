# UnstableMC for WNotch

A plugin for [Brick-Bread/WNotch](https://github.com/Brick-Bread/WNotch) that keeps [UnstableMC](https://unstablemc.gg) in the pill all day. Needs **WNotch 0.24 or newer** (plugin API 12).

## Download

- **In WNotch:** Settings > Plugins, type `Brick-Bread/wnotch-unstablemc`, press **Install**, then **Save**.
- **By hand:** download the zip from the [latest release](https://github.com/Brick-Bread/wnotch-unstablemc/releases/latest), unzip it into `%AppData%\Notch\plugins\`, then tick **UnstableMC** in Settings and save.

## Closed pill (owner)

With the purchase alert key and **Pill shows: Owner**, the closed pill is drawn as one strip: the logo, players online with a small 24-hour graph, main's TPS (green, amber under 18, red under 15), today's takings, reports waiting and staff online. Music, timers and alerts take the pill as usual and the strip comes back after them. **Closed pill: Glance row** uses Notch's separate glance items instead.

**Info strip segments** (Settings > Pill, info strip on, place *Plugin segments*): players, TPS, today's takings with a bar for the month's goal, and reports, beside whatever has the pill. Without the key: players, next KOTH, the restart and the sale.

## What it shows

In the pill, side by side whenever nothing else is using it:

| Item | Example |
|---|---|
| Players online | `10 online` (`UnstableMC down` when the server does not answer) |
| A server that is down | `Main down` |
| Next KOTH (every hour on the hour) | `KOTH 14m` |
| Daily restart (07:00 UTC), from 3 hours before | `Restart 1h 20m` |
| A store sale while it runs | `25% off store` |

Click any of them for the **UnstableMC** tab, drawn in the server's own colours: the player count with a 24-hour graph and the peak, who is online (with a purchase alert key), next KOTH, the restart, players and new players today, the sale, each server's state, the latest news (click one to read it), the top 3 of every leaderboard, the store's month against the goal and the latest purchases, plus Copy IP, Store, Vote, Discord and Website. **Classic look** in Settings switches the tab and widget back to Notch's plain style.

It also adds a **UnstableMC** card on the Plugins tab, a widget for Home, and palette commands (copy the IP, open the store, vote, Discord, status).

Short notices in the pill when a new post goes up, when a server goes down or comes back, and 10 minutes before the daily restart. A notice 5 minutes before each KOTH can be switched on.

## Purchase alerts

With a **purchase alert key** (Settings, under the plugin), every store purchase plays an alert: the buyer's head and what they bought in the pill ("Steve bought Flame Rank · $20.40") and an animation on the glow around it. Purchases of $20 or more get a longer, wider show. More than three at once arrive as one alert.

| Animation | Looks like |
|---|---|
| **Orbital** (default) | A target lock blinks in the middle, the strike hits with a white flash, and a magenta shockwave runs out to both ends. |
| **Confetti** | Coloured sparks popping all along the pill. |
| **Gold** | A gold shimmer sweeping across a gold glow. |
| **Rainbow** | A rainbow racing along the pill. |
| **Fireworks** | Bursts blooming out from points along the pill. |
| **Cash** | Two quick green flashes and a green glow. |

**Test alert** on the UnstableMC tab (or "Test UnstableMC purchase alert" in the palette) plays it for a pretend purchase, with or without a key. With a key the tab also shows today's takings, this month against the goal, and the latest purchases.

The key only reads `unstablemc.gg/api/notch/purchases.json`; it is encrypted for your Windows account on first start. Purchases already made when alerts are switched on are not announced, and nothing older than six hours is.

## Options

Under the plugin in WNotch Settings: which items show in the pill, how many hours before the restart it appears (0 hides it, 24 always shows it), the notices, and how often to check (every 60 seconds by default; 30 to 600).

## Privacy

The plugin declares `network`, `shell` and `clipboard`:

- **network:** `https://unstablemc.gg/api/notch.json` (public, no key), and with a purchase alert key `https://unstablemc.gg/api/notch/purchases.json`; buyer heads come from crafthead.net without the key.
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
