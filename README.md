# Local Wallpaper

Animates a still photo as the Windows desktop background, behind the icons, on every monitor.
Built to stay light: 30 fps, and each monitor stops drawing whenever it can't be seen.

It uses the Direct3D that ships with Windows, so there are no third-party packages.

## Run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Windows 10.

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\LocalWallpaper.exe
```

It animates your current Windows wallpaper. To pause or quit, right-click its icon in the system tray.

## When it pauses

- A monitor pauses when less than 5% of it is visible.
- Everything pauses for full-screen apps, the lock screen, and when the screens turn off.

## Settings

Optional. Create `settings.json` in this folder and build again:

```json
{ "image": "C:\\Pictures\\car.jpg", "fps": 30, "pauseBelowVisible": 0.05 }
```

## Adding a photo

Create `scenes/<photo name>.json`; `scenes/m4.json` is an example. All positions are in the photo's own pixels.

| Setting | What it does |
| --- | --- |
| `sky` | Finds the sky above `horizon` (a fraction of the height) so the clouds can move |
| `clouds` | Cloud `speed` and `amount` |
| `cloudShadows` | Strength of the soft shadows crossing the scene |
| `dust` | Drifting ground dust |
| `lights` | Glowing points: x, y, radius |
| `subject` | Outline that dust passes behind |

A photo without a scene file only gets the soft moving shadows.

## Checking a scene without the desktop

```powershell
.\bin\Release\net10.0-windows\LocalWallpaper.exe --snapshot out --size 3440x1440 --times 0,10,20
```

This saves frames, the detected sky and the outline as PNGs. `--log file.log` records frame rates and pauses while running.
