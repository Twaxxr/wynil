# Architecture

```text
Windows media sessions ─┐
                        ├─ Wynil.Media ── MediaTrack ── Wynil.App (settings, tray)
Browser extension ──────┘        │                            │
                                 │                     Wynil.Wallpaper
                         local WebSocket                      │ JSON messages
                                 ▼                            ▼
                          Lively package            WebView2 on the desktop and in the preview
                                 └──── the same scene: Wynil.Frontend ────┘
```

| Project | Responsibility |
| --- | --- |
| `Wynil.Core` | Settings, looks, undo, listening history, sleep timer, pause rules, message format, logging. No Windows UI dependencies |
| `Wynil.Media` | Windows sessions, player selection, browser bridge, covers, audio levels, simulation |
| `Wynil.Wallpaper` | Windows behind the desktop icons, WebView2, pausing, Alt interaction |
| `Wynil.Settings` | Starting with Windows |
| `Wynil.App` | Startup, tray, main window, mini player, theme, global shortcuts |
| `Wynil.Frontend` | The scene, in TypeScript without a framework |

## Decisions

**One message format.** `RendererProtocol` creates every message for the desktop, the preview and Lively, so the three cannot drift apart. `src/Wynil.Frontend/src/protocol.ts` is its counterpart: change both together.

**Position is calculated, not streamed.** Players report a position now and then. `LiveTrack` keeps it with the time it was received, and every consumer derives the current position. A scene opened or resumed in the middle of a song is therefore right at once.

**The frame loop owns all continuous movement.** CSS animations composite at the monitor's refresh rate, up to 240 Hz, and ignore the frame limit. The loop honours the limit and stops when nothing moves, so a paused wallpaper requests no frames. Dust moves at 12 steps per second because each step recomposites the whole screen.

**Pausing is per display.** `RuntimePausePolicy` decides from fullscreen apps, battery, lock state and settings. A fullscreen app pauses only the display it covers.

**The desktop layer is requested once per start.** Asking Explorer again can recreate the layer and destroy the wallpaper windows already in it. `WorkerWInterop` holds all Explorer-specific code, and gives the keyboard focus back after attaching.

**Settings apply, then save, and can be undone.** Controls write straight into `AppOptions`. After 80 ms without input the change is applied everywhere and recorded in `UndoHistory`; after 700 ms it is written to disk. There is no Save button, so every action that replaces much at once (a look, an import, a reset) must go through `ReplaceOptionsAsync`.

**A look is only decoration.** `SceneLook` holds materials, light and effects. It never carries performance, layout or display settings, because those belong to the computer. The schedule applies a look once per change of period, so a choice made by hand stays until the next one.

**Nothing may overlap the preview.** WebView2 is a window of its own and always draws above WPF. Messages therefore appear in the title bar, and the preview is one instance that lives as long as the main window.

**The main window is created on first use.** A start with `--background` needs neither the window nor the browser process of its preview.

**Failures stay contained.** A wallpaper that cannot start removes its windows, a broken media source shows an idle record, and an invalid settings file or browser message is rejected whole.
