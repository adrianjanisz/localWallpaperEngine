# Local Wallpaper

Animates a photo, or plays a video, as the Windows desktop background, behind the icons, on every monitor.
Built to stay light: 30 fps, and each monitor stops drawing whenever it can't be seen.

It uses the Direct3D and Media Foundation that ship with Windows, so there are no third-party packages.

## Run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Windows 10.

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\LocalWallpaper.exe
```

It starts with your current Windows wallpaper and opens the dashboard. Closing the dashboard leaves the wallpaper running.

To get back to it, click the icon next to the clock or start the app again. Right-clicking the icon offers "Show dashboard" and "Quit".

## Dashboard

| Setting | What it does |
| --- | --- |
| Choose wallpaper | Picks a picture or video for the selected monitor, or for all of them. Dropping a file on a monitor works too |
| Motion | Calm, Normal or Strong |
| Rain | Off, Light or Heavy |
| Depth follows the mouse | Near and far parts of the photo shift slightly |
| Brighter lights | Stronger glow. Only shown for photos with `lights` set up |
| Pause | Freezes the picture until you resume it |
| 60 frames per second | Twice as many frames, for about twice the graphics use |
| Start with Windows | Off until you turn it on. Starts without opening the dashboard |

Choices apply right away and are kept in `settings.json` next to the app. The photo effects do nothing for videos.

The dashboard is a separate process, so it uses no memory once it is closed.

## When it pauses

- A monitor pauses when less than 5% of it is visible (`pauseBelowVisible` in `settings.json`).
- Everything pauses for full-screen games and apps, even after clicking over to another monitor.
- Everything pauses on the lock screen and when the screens turn off.

## Photos

Any photo works. A bright sky is found automatically and its clouds drift; without one, only soft shadows, rain and depth move.

For more control, create `scenes/<photo name>.json` and build again. `scenes/m4.json` is an example.
All positions are in the photo's own pixels.

| Setting | What it does |
| --- | --- |
| `sky` | Finds the sky above `horizon` (a fraction of the height) so the clouds can move |
| `clouds` | Cloud `speed` and `amount` |
| `cloudShadows` | Strength of the soft shadows crossing the scene |
| `dust` | Drifting ground dust |
| `lights` | Glowing points: x, y, radius |
| `subject` | Outline that dust passes behind, and that moves as one piece in the depth effect |

## Videos

MP4 works best. Others (`.mov`, `.wmv`, `.avi`, `.mkv`, `.webm`) work if Windows has a decoder for them.
They loop without sound, and stop decoding while hidden.

## Testing

Save frames without touching the desktop:

```powershell
.\bin\Release\net10.0-windows\LocalWallpaper.exe --snapshot out --size 3440x1440 --times 0,10,20
```

For photos this also saves the detected sky and the distances. Other options:

- `--image <file>` uses a picture or video for this run only.
- `--settings <file>` uses other settings than the ones next to the app.
- `--mouse 1,-1` puts the mouse in a corner for a snapshot, from -1 to 1 each way.
- `--log <file>` records frame rates and pauses while running.
- `--quiet` starts without opening the dashboard, and `--dashboard` opens only the dashboard.
- `--seconds 30` quits by itself after that long.
