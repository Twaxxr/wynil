# Wynil

A live wallpaper for Windows 10 and 11 that turns whatever is playing into a turntable on your desk. It reads the Windows media session, so Spotify, browsers, YouTube, Apple Music, SoundCloud and other players work without signing in anywhere.

![The turntable scene](docs/scene.webp)

![The Wynil window](docs/screenshot.webp)

## Features

**The scene**

- A record at 33⅓ RPM, with a tonearm that follows the position in the song and lifts when music pauses
- Cover, title, artist, album and progress on the sleeve; the cover's colours light the desk
- Eight ready-made looks, your own saved ones, or a random combination
- Seven desks or your own image, five turntable finishes, seven vinyl colours, eight sleeve styles, and daylight, golden hour or a desk lamp
- Move, shrink or mirror the scene to keep desktop icons clear; add a clock and the date
- Optional audio-reactive light, tonearm and spectrum around the platter

**On the desktop**

- Sits behind the icons on every display, on one of them, or spanned across all
- Hold **Alt** over the wallpaper for playback controls; Alt-click the progress bar to seek
- Pauses only the display covered by a fullscreen app, and optionally on battery or on the lock screen
- Changes the look in the morning and in the evening, if you want
- Recovers by itself when Explorer restarts or displays change

**Players**

- Follows the player that is actually playing; every detected one can be preferred or ignored
- Browser extension for pages that tell Windows little or nothing
- Lively Wallpaper package that shows the same scene

**The app**

- Live preview next to every setting. Changes apply at once, save themselves and can be undone with **Ctrl+Z**
- Dark and light theme, with the accent taken from the album cover
- Mini player that stays on top of other windows, and a sleep timer
- Listening history with a weekly summary, kept only on this PC and easy to turn off
- Global shortcuts for playback, the wallpaper, looks and the mini player

## Install

Build the installer as described below, then run `artifacts/installer/Wynil-Setup-<version>.exe`. It contains the .NET runtime and installs Microsoft WebView2 only when it is missing. The installer is not code-signed, so SmartScreen may warn.

## Develop

Requires the .NET 8 SDK and Node.js 24.

```powershell
npm ci --prefix src/Wynil.Frontend
npm run build --prefix src/Wynil.Frontend
dotnet run --project src/Wynil.App/Wynil.App.csproj
```

Build the frontend first: the app copies its output.

| Command | Purpose |
| --- | --- |
| `npm run dev --prefix src/Wynil.Frontend` | The scene alone, at `/?demo` with made-up songs |
| `npm test --prefix src/Wynil.Frontend` | Frontend tests |
| `dotnet test Wynil.sln` | Application tests |
| `scripts/build.ps1` | Tests, release build and the Lively package |
| `scripts/build.ps1 -Installer` | The same, plus the installer (needs Inno Setup 6) |

Set `DeveloperSimulationMode` to `true` in the settings file to run with made-up songs, and the environment variable `WYNIL_DATA_DIR` to keep a test profile apart from your own. Keep the checkout in a short path: WebView2 cannot load files whose full path is longer than 260 characters.

Settings, history, logs, covers and the bridge token live in `%LocalAppData%\Wynil`. Defaults for a new profile are in `src/Wynil.App/appsettings.json`. See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for how the parts fit together.

## Browser extension

1. In Wynil, open **Players**, turn on **Local connection** if needed, and choose **Copy** next to **Browser token**.
2. In the browser's extension page, turn on developer mode and load the `browser-extension` folder.
3. Open the extension's options and paste the token.

The extension talks only to `127.0.0.1:17842`. The bridge requires the token, limits message size, checks that covers really are images and never runs anything it receives.

## Lively Wallpaper

Run `lively-package/configure-lively.ps1` after starting Wynil once, then import the `lively-package` folder into Lively and keep Wynil running. The script writes the token to `wynil-token.js`. Do not share that file.

## Troubleshooting

- **No song appears:** check that the player shows up in the Windows media flyout. If it does not, use the browser extension.
- **No wallpaper:** stop and start it from the tray. The end of the **App** page and the log in `%LocalAppData%\Wynil\Logs` say why it failed.
- **It is paused:** hold the mouse over the wallpaper button to see why. **Resume wallpaper** appears at the top of the window and in the tray menu when Wynil waits for you.
- **No cover:** the player did not provide one. Wynil does not look for covers online.
- **High GPU use:** choose 30 frames per second, a lower quality or low-power mode under **Motion**.

More in [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md).

## Privacy

Song details, covers and the listening history stay on the computer. The history holds the last 500 songs in `history.json`; turn it off or clear it under **History**. Audio-reactive mode measures sound levels in memory and records nothing. There are no analytics, cloud services or ports open to the network.
