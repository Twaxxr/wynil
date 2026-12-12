# Known limitations

- **The desktop layer is undocumented.** Wynil uses Explorer's `WorkerW` window, which a Windows update can change. Wynil only adds and removes its own windows.
- **Players decide what they share.** Covers, album names, seeking and skipping can be missing. Private sessions and older players may share nothing.
- **Fullscreen is judged by window size.** An ordinary window that covers a whole display also pauses that display.
- **Global shortcuts are first come, first served.** If another program already holds a combination, Wynil says so and the shortcut does nothing.
- **The sleep timer pauses the player Wynil follows,** and "at the end of this song" acts when the next song begins.
- **Lively needs Wynil running.** The package holds a token for one Windows account and cannot be handed to another computer once configured.
- **The local bridge uses a fixed port,** `127.0.0.1:17842`. If another program holds it, the extension and Lively cannot connect.
- **Long paths fail.** WebView2 cannot load scene files whose full path is longer than 260 characters.
- **The installer is not signed.** Sign the application and installer before distributing them widely.
