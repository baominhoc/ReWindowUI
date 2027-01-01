# ReWindow

ReWindow is a floating taskbar for Windows 10. Search and pin apps, switch between windows, or click the clock to open the calendar and start a focus timer.

![ReWindow floating above the calendar and a 25-minute focus timer](docs/images/rewindow.png)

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

Click the speaker to customize the glass effect, start ReWindow at sign-in, or hide the Windows taskbar. If GoTiengViet is running, click **V/E** to toggle Vietnamese input.

If the Windows taskbar stays hidden after a forced exit, run `.\out\ReWindow.exe --restore-taskbar`.

Run `.\test.cmd` for a quick test.
