# Dynamic Island

Click the middle of the bar to see playback controls, the calendar and the focus timer. Click again to close it. Scroll over the island to adjust the volume.

The clock expands for music, focus sessions and short alerts. When the bar is hidden, an alert appears for a few seconds without taking keyboard focus. A pink dot marks a muted default microphone. ReWindow reads its mute setting without recording audio.

Playback controls depend on what the active player shares with Windows. Turn off **Show now playing** in Quick settings to disconnect the player and hide its title.

## Automatic detection

**Detect AI activity** and **Detect games** are on by default. Click the speaker to turn either one off in Quick settings. Both run inside ReWindow. Click the arrow on a detected card to switch to its window, or **×** to dismiss that session.

- **T3 Code** shows a running task, a pending input request, or the result of a task the island observed. A request for input takes priority over other jobs. ReWindow queries local run status and timing in read-only mode. It never queries prompts, conversation text or credentials. If the local database format changes, detailed status may be unavailable.
- **Other AI apps** such as Claude, ChatGPT, Cursor and Windsurf get an **AI app** badge while focused. Browser tabs need a recognizable product title. A badge alone does not indicate that a model is generating a response.
- **Games** appear when you focus a recognized game window. Examples include Roblox, VALORANT, Minecraft and many games in Steam, Epic, Xbox and GOG libraries. Alt+Tab keeps the session in the panel as **Game open**. The timer measures elapsed session time including time away. Closing the game ends the session after a short delay.

ReWindow checks window identity locally. For browsers and Java it also checks the window title. It displays a product name and discards the title. Custom installations and games that hide their window identity can go undetected.

## Optional script integration

With ReWindow running, use PowerShell from the project folder. Send one command at each stage of your task.

```powershell
.\out\ReWindow.exe --island ai start "Updating the UI"
.\out\ReWindow.exe --island ai review "Check the changes"
.\out\ReWindow.exe --island ai done "Ready to test"
```

| Topic | Supported states |
| --- | --- |
| `ai` | `start`, `review`, `done`, `failed`, `clear` |
| `build` | `start`, `done`, `failed`, `clear` |
| `game` | `start`, `update`, `done`, `clear` |

The label is optional. Only send text you want on screen. Each topic keeps its latest status in memory. Finished tasks leave the panel after two minutes. Use `clear` to remove one immediately.

An explicit script status takes priority over automatic detection for that topic until it finishes or is cleared. To see this project's compiler status, run `.\build.cmd --island` with the installed copy of ReWindow running from `%LOCALAPPDATA%\ReWindowUI`.
