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

## Game performance

![Example performance overlay with simulated sensor readings](images/game-hud.png)

The HUD follows the foreground game's client area and hides on Alt+Tab. It works best in windowed and borderless modes. Exclusive fullscreen may hide external overlays. Open **Performance** from the CPU/RAM meters, Quick settings or a game card. Choose a corner or switch off **Show in games** without disabling game detection.

The HUD shares the bar's **Violet** or **Frost** style, **Transparency** and **Gaussian blur** settings. Adjust them in Quick settings. The background changes while the text and graph stay sharp.

- FPS and mean frame time come from a recent RivaTuner Statistics Server (RTSS) sample for that game's process. The line shows up to 30 samples. A dash means the source is missing, stale or unsupported.
- Windows provides total CPU and RAM use. The NVIDIA driver provides load, temperature and VRAM for the first NVIDIA GPU. Memory values show used capacity in GB.
- MSI Afterburner supplies CPU temperature, using the hottest reported core if the overall reading is missing. It can also supply GPU data when the driver interface is unavailable.
- **Internet ping** measures the network round trip to the displayed address, 8.8.8.8. This is a reference for your connection. Game servers can have different latency. When enabled, ReWindow sends one ICMP ping per second while the HUD or Performance panel is active. A timeout displays a dash.

**Start tools** opens the installed utilities on demand. **Auto-start MSI tools** starts missing utilities from their standard installation folders once per detected game session. Windows may request administrator approval. ReWindow uses read-only monitoring data and leaves tuning profiles, startup settings and running utilities alone. If you cancel a prompt, use **Start tools** to retry.

If RTSS reports no FPS for five consecutive samples, **PresentMon fallback** can launch Intel PresentMon 2.3.1 from the RTSS installation. It requests Windows administrator approval for PresentMon only. It reads presentation timing for that game process, disables input tracking, and streams the results through a local pipe without saving a CSV. ReWindow uses RTSS whenever it has a fresh reading.

The fallback process exits with the game or after six hours. Alt+Tab hides the HUD without restarting the measurement. Disabling the fallback stops using its data and prevents new launches. An already started process may stay open until the game ends.

If a measurement is missing, check Afterburner's CPU temperature monitoring and whether RTSS reports the game. Games can restrict FPS monitoring. ReWindow never substitutes display refresh rate for FPS.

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
