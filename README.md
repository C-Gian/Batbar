# batbar

A personal Windows 10/11 app that shows the battery level of wireless devices right in the taskbar.
Requirements, constraints and roadmap: [`docs/batbar-context.md`](docs/batbar-context.md).

## Install (for users)
Download **batbar-setup-x.y.z.exe** from [Releases](https://github.com/C-Gian/Batbar/releases/latest) and run it.
No administrator rights and no .NET installation needed. The installer can enable "Start batbar when Windows starts".
Windows may show *"Windows protected your PC"* because the app is not code-signed: click **More info → Run anyway**.
After that, batbar updates itself: menu → **Check for updates** (it also checks on its own and notifies you).

## Requirements (for development)
- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (check with `dotnet --version`)

## Phase 0: device check
Turn on and connect your wireless devices, then from the repo folder:

```
dotnet run --project src/Batbar.Probe
```

The probe lists devices and the battery it can read, in these sections:
0. the PC's Bluetooth radio;
1. battery already known to Windows (same as Settings > Bluetooth);
2. paired classic Bluetooth devices and whether they are connected;
3. paired Bluetooth LE devices, with a direct battery read (GATT);
4. USB input devices (HID) grouped by vendor/product, to identify proprietary receivers;
5. Logitech HID++: battery read directly from Logitech receivers and headsets.

## Phase 1a: battery engine (live)
Shows the live list of devices from every provider, refreshed every 30 s and whenever a USB device is plugged/unplugged:

```
dotnet run --project src/Batbar.Watch
```

`R` refreshes now, `Q` quits. Log file: `%AppData%\batbar\logs\batbar.log`.

## Phase 1b: the app (taskbar widget, Windows 10)
```
dotnet run --project src/Batbar.App
```
One cell per connected device appears in the taskbar, left of the clock area. Hover for details, click for the menu.
Close it with **Exit** from the menu, so the taskbar gets its space back.

## Layout
```
Batbar.sln
docs/batbar-context.md      project context (source of truth)
src/Batbar.Probe/           phase 0: console device check (diagnostics for new devices)
src/Batbar.Core/            battery engine: models, providers (Logitech HID++, Bluetooth), monitor
src/Batbar.Watch/           phase 1a: console live view of the engine
src/Batbar.Taskbar/         taskbar embedding, isolated (the fragile part; Windows 10 now, 11 later)
src/Batbar.App/             the app: widget drawing, menu, settings, wiring (WinForms)
installer/batbar.iss        Inno Setup script (per-user installer)
assets/icon-source.png      icon artwork; tools/build_icon.py builds the .ico
.github/workflows/          build on every push; release on version tags (v*)
```

## Releasing
1. Add a `## x.y.z` section to [`CHANGELOG.md`](CHANGELOG.md): it becomes the release notes and the "What's new" text in the app's update window.
2. Run the *release* workflow with that version (or push a tag like `v0.2.0`): GitHub builds `batbar-setup-x.y.z.exe`
   and a portable `batbar-x.y.z-portable.exe` and attaches them to a GitHub Release.
3. Installed copies find it with **Check for updates** (or the automatic check) and update themselves.
