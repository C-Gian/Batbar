# batbar — Project context

## What it is
A personal Windows app that shows, **inside the taskbar**, the battery level of the wireless devices connected to the PC (mice, keyboards, headsets, controllers…).
It replaces Bluetooth Battery Monitor, whose free tier handles only one device. Personal use: no public distribution, no licensing, no accounts.

## Operating system
- Main PC: **Windows 10** (desktop, **no Bluetooth**).
- Goal: work on both **Windows 10** and **Windows 11**.

## Functional requirements

### Taskbar display
- The widget is **embedded in the taskbar**, in the space left of the notification area (icons near the clock), like TrafficMonitor and Bluetooth Battery Monitor do.
- **One rectangle per device**, side by side.
- Layout of each rectangle:
  ```
  ┌───────────────────┐
  │        │ [▮▮▮▯]   │
  │  ICON  │          │
  │        │   78%    │
  └───────────────────┘
  ```
  - **Left**: device type icon (mouse, keyboard, headset, controller, generic).
  - **Right, top**: battery icon filled in proportion to the charge, colored by charge level.
  - **Right, bottom**: percentage, text colored by charge level.
- Colors: **continuous gradient**, no thresholds: hue goes from red (0%) through orange/yellow to green (100%). Battery fill and percentage text use the same color.
- Rendering: per-pixel transparency (layered window) for clean edges on any taskbar; color-key fallback if Windows refuses it. Hover shows a soft rounded highlight like the taskbar buttons.
- App icon: battery with a wireless badge (designed by the owner, `assets/icon-source.png`; `tools/build_icon.py` builds `src/Batbar.App/Assets/batbar.ico`).
- Must adapt to: light/dark taskbar theme, DPI scaling (100%, 125%, 150%…), taskbar height.
- Device connected but battery unreadable → show "?" instead of the percentage.

### Robustness and device coverage
The app must keep working well **on any PC with any wireless device**, not only on the owner's setup.
- **Coverage, widest possible** (a universal method does not exist, so coverage grows by providers):
  1. **Generic Bluetooth** (classic + LE + Windows battery property): covers every brand that follows the standard.
  2. **Logitech HID++ generic**: every Logitech receiver (Lightspeed, Unifying, Bolt) and HID++ device, discovered through IRoot, not by a hard-coded model list. Known headset quirks (e.g. G PRO family) as small add-ons.
  3. **Brand/ecosystem providers** added over time: Sony DualSense/DualShock, Xbox (XInput / wireless adapter), Razer, SteelSeries, Corsair, HyperX… (references: HeadsetControl, OpenRazer, Solaar).
- **Never crash, never hang** because of a device: every provider call has a timeout and is isolated (an exception in one provider does not affect the others).
- **Hot-plug**: devices appearing/disappearing (receiver unplugged, headset turned off, PC resumed from sleep) are picked up automatically, without restarting the app.
- **Unknown or unreadable devices** are not silently lost: they show "?" in the widget (or are listed in settings as "battery not readable") so the user knows the app saw them.
- **Coexists with vendor software** (G HUB, Synapse, iCUE…): HID interfaces are opened in shared mode and replies are matched by software id.
- **Diagnostics**: a log file in `%AppData%\batbar\logs` and a "copy diagnostics" option, so a device that does not work can be added quickly.

### Click menu (implemented in phase 2)
Clicking a device (or the notification-area icon) opens a flat, theme-aware menu:
- Device header: name, battery, charging state
- Rename… / Restore original name
- Icon ▸ Automatic, Mouse, Keyboard, Headset, Controller, Generic
- Hide this device
- Refresh now
- Hidden devices ▸ Show … (only if something is hidden)
- Start with Windows (check)
- Settings… (full refresh interval, language, show devices that are off, low battery alert + threshold)
- Diagnostics ▸ Copy device report, Open log folder
- Exit
Low battery alert: Windows notification once per discharge, re-armed after charging.

### Localization
- All UI text (menus, settings, notifications) is localizable. **English is the default**, **Italian** is the first translation.
- Language follows the Windows UI language by default, overridable in settings.
- Implementation: `src/Batbar.App/Loc.cs`, one dictionary per language (simpler than .resx and keeps a single exe); no hard-coded UI strings.

### Start with Windows
- Starts automatically at login (registry key `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, no admin rights needed).
- Toggle from the menu.

### In-app updates
- Menu item **Check for updates**: if GitHub Releases has a newer version, a window shows the new version and the changelog (every version being skipped), with **Update now** / **Later**.
- **Update now** downloads and installs in the background and batbar restarts by itself: the user sees no installer and no downloaded files (they go to `%TEMP%\batbar-update` and are deleted).
  - Installed copy: runs the new setup with `/VERYSILENT /relaunch=1`; the setup closes batbar (`--exit`), replaces the exe and starts it with `--after-update`. Settings are untouched (`%AppData%`).
  - Portable copy: renames the running exe to `.old`, puts the new one in place and restarts.
  - Integrity: file size and the SHA-256 digest GitHub publishes for each asset.
- Automatic check 1 minute after start and every 12 hours (setting, on by default): a notification, once per version; clicking it opens the update window.
- Changelog source: `CHANGELOG.md`; `release.yml` puts the version's section in the release notes (the app shows the part before `---`).
- Development builds are version 0.0.0 and never update.
- Chosen over Velopack/Squirrel: keeps the existing Inno Setup installer (no migration for installed copies), no extra tooling in CI.

### Fallback
- If taskbar embedding fails (e.g. after a Windows 11 update), the app shows **one notification-area icon per device** (colored battery with the number), so it stays usable.

## Known technical constraints
1. **No official API** to put custom content in the taskbar. The technique used by existing apps: create a borderless window and make it a "child" of the taskbar (Win32 `SetParent` on the `Shell_TrayWnd` window), then carve out space for it.
   - **Windows 10**: stable technique (shrink the task buttons area).
   - **Windows 11**: rewritten taskbar; the window is placed in free space. More fragile, may break with updates → isolated in its own module and treated as the delicate part of the project.
   - Open source reference: **TrafficMonitor** (GitHub: `zhongyang219/TrafficMonitor`), which does this on both systems.
2. **Not every device reports its battery to Windows**:
   - Bluetooth Low Energy (GATT Battery Service 0x180F) → usually yes.
   - Classic Bluetooth (e.g. headsets) → often yes, through a device property exposed by Windows.
   - Devices with a proprietary USB receiver (Logitech Unifying/Lightspeed, many gaming headsets) → Windows does not see them as Bluetooth; the battery is read by talking directly to the receiver with the vendor's protocol.
     - **There is no universal method** for USB receivers: every vendor has its own protocol (often different even between a mouse and a headset of the same brand). Commercial apps also support only a list of brands/models.
     - **Logitech**: **HID++ 2.0** protocol (battery features 0x1000 / 0x1001 / 0x1004). **First one to implement**, since the owner's devices are Logitech.
     - Open source references: **LGSTrayBattery** (C#, Windows), **Solaar** (mice/keyboards), **HeadsetControl** (headsets).

## Architecture: battery providers
The goal is to support **any wireless device** (Bluetooth or USB receiver, any brand). Since there is no single language for all of them, the app is split like this:
- **Common interface `IBatteryProvider`**: each provider finds "its" devices and reads their battery, always returning the same data shape (name, device type, percentage or "unknown", charging yes/no, connected yes/no).
- **Generic Bluetooth provider** (standard, works for every brand): Windows battery property + GATT Battery Service.
- **One provider per USB receiver family**: starting with **Logitech (HID++)**; other brands (e.g. Razer, SteelSeries, Corsair, HyperX) are added when needed, using HeadsetControl, OpenRazer, etc. as references.
- The widget and the menu do not know which provider the data comes from: adding a new brand = adding a provider, without touching the rest.
- A device no provider supports does not appear (or shows "?" if added manually).

## Stack
- **C# / .NET 8**, Windows desktop app (target `net8.0-windows10.0.19041.0` to access Windows WinRT APIs).
- Battery reading: separate providers (see Architecture). Logitech: **HID++** over USB receivers. Bluetooth: WinRT `Windows.Devices.Bluetooth` / `Windows.Devices.Enumeration` + PnP properties.
- Widget rendering: custom Win32 window (interop with `user32.dll`), icons and battery drawn manually.
- Settings stored as JSON in `%AppData%\batbar\settings.json`.
- Repo language (code, comments, commits, docs): **English**.
- Workflow: Claude commits directly to `main`; the owner pulls and tests on their PC.
- Editor: Visual Studio / VS Code.

## Roadmap
0. **Device check** ✅ (done 2026-12-05): console probe. On the owner's PC: G305 via Lightspeed 90% (HID++ 0x1000), PRO X Wireless headset 51% (HID++ G PRO voltage).
1. **Taskbar widget on Windows 10** with real data: `IBatteryProvider` core + Bluetooth and Logitech providers, polling + hot-plug, widget embedded in the taskbar.
2. **Menu, settings, start with Windows, localization (EN + IT)**.
3. **Installer**: Inno Setup per-user installer (no admin), self-contained single-file exe (no .NET needed), Start menu entry, "start with Windows" option, clean close on update/uninstall (`batbar.exe --exit`); built by `.github/workflows/release.yml` on `v*` tags and published as a GitHub Release (free: public repo).
4. **Fallback with notification-area icons**.
5. **Windows 11 support**.
6. **More providers** (DualSense, Xbox, Razer, SteelSeries, Corsair, HyperX…).
7. Extras: low battery notifications, charge history, other ideas.

Done outside the numbered phases: **in-app updates** (v0.2.0, see Functional requirements).

## My devices
- Logitech **G305** mouse via **Lightspeed receiver** (USB `046D:C53F`).
- **Logitech PRO X Wireless** headset, USB receiver (`046D:0ABA`, HID++ interface on usage page `0xFF43`).
- Also connected (candidates for future providers): Sony **DualSense** controller (`054C:0CE6`), an Xbox 360-compatible pad (`045E:028E`, readable via XInput if wireless).
- The desktop PC has no Bluetooth: every device goes through USB receivers.
