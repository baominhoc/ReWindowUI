# ReWindow

ReWindow is a floating taskbar for Windows 10. Search and pin apps, switch windows, and control playback. The [Dynamic Island](docs/dynamic-island.md) in the center automatically shows T3 Code activity and game sessions.

![ReWindow with Dynamic Island expanded to show media controls, a calendar and a focus timer](docs/images/rewindow.png)

<details>
<summary>View Start and Quick settings</summary>

<p align="center">
  <img src="docs/images/start.png" width="59%" alt="Start menu with app search and pin buttons">
  <img src="docs/images/quick-settings.png" width="38%" alt="Quick settings with volume, glass styles, transparency, and Gaussian blur">
</p>
</details>

## Quick start

Requires Windows 10 x64 (version 2004 or later) and .NET Framework 4.8. Run these commands in PowerShell from the project folder.

```powershell
.\build.cmd
.\out\ReWindow.exe
```

Click the center clock to open Dynamic Island, or scroll over it to change the volume. Click the speaker to customize the glass, start ReWindow at sign-in, or hide the Windows taskbar. If GoTiengViet is running, click **V/E** to toggle Vietnamese input.

If the bar is hidden, move the pointer to the middle of its screen edge or press **Ctrl+Alt+Shift+R**. The shortcut is available while ReWindow is running if the key combination is free. Opening ReWindow again also brings the bar back. To keep it visible, turn off **Hide when covered** in Quick settings.

Click [**Minimized windows**](docs/images/minimized.png) beside **Open windows** to find a minimized window. Click its title to restore it or **×** to request a normal close. For browsers this closes the whole window, including its tabs.

## Game overlay

Click the CPU/RAM meters or open **Quick settings → Performance** to pick a corner and toggle **Show in games**. The [click-through overlay](docs/dynamic-island.md#game-performance) shows FPS, frame time, CPU and GPU load, temperatures, RAM and VRAM. Enable **Auto-start MSI tools** for MSI Afterburner and RTSS. **PresentMon fallback** can supply FPS when RTSS has no reading.

The HUD uses your glass style, transparency and Gaussian blur from Quick settings. **Internet ping** shows latency to 8.8.8.8 as a connection reference. The game server may have a different ping.

## Discord presence

Click the speaker and open **Discord presence**. For first-time setup, paste your public **Application ID** from the [Discord Developer Portal](https://discord.com/developers/applications) and click **Enable**.

Edit **Activity name** to preview your status. Click **Save** or press Enter to update Discord. The reset arrow restores **Cafe with Homura** in the preview. Keep Discord Desktop running. ReWindow reconnects automatically and clears the activity on exit. Use **Turn off** to stop sharing.

The ID stays in your local settings. ReWindow uses [Discord's desktop RPC](https://docs.discord.com/developers/topics/rpc) without a user token and never shares Dynamic Island activity.

If the Windows taskbar stays hidden after a forced exit, run `.\out\ReWindow.exe --restore-taskbar`.

Run `.\test.cmd` for a quick test.
