# FlashfireRGB

A small native Windows control panel for RGB lighting. No effects engine, accounts, telemetry, background polling, or automatic control of fan speed. It uses the OpenRGB SDK as a separate hardware backend.

## Build and run

Requirements: Windows x64 and the .NET 10 SDK to build. The self-contained published client needs no separately installed .NET runtime.

1. Run Build-Windows.ps1 from PowerShell. This builds the app, runs the synthetic protocol tests and publishes both framework-dependent and self-contained Windows clients.
2. Obtain the official [OpenRGB 1.1 portable Windows x64 release](https://openrgb.org/releases.html). Extract its original OpenRGB Windows 64-bit directory into the repository-local backend folder (or select its executable manually in the app). OpenRGB is a separate GPL-2.0 program; it is not bundled, installed or downloaded by this application.
3. Close other RGB apps that control the same devices, including SignalRGB. For RAM and privileged motherboard buses, install only the official signed [PawnIO](https://pawnio.eu/) driver as required by OpenRGB. Run Start-FlashfireRGB-Admin.cmd and accept the normal Windows elevation prompt. Standard-user Start-FlashfireRGB.cmd is also supported for hardware that does not need elevation. Neither script installs services or changes Windows security settings.
4. Click Start & detect (this launches the backend and scans; Refresh devices only checks an already running SDK server), then select devices and choose a color/brightness. Apply, Off and Apply to zone are explicit user actions. Click Stop backend before reopening other RGB software.

The tested detector profile in config/tested-detectors.json is an optional conservative starting profile for ASUS Aura X570, Corsair Vengeance RGB Pro DDR4 and relevant graphics detectors. It intentionally excludes Logitech HID++ and other untested hardware to avoid conflicts. The app copies it only into a new runtime backend-config folder; it never replaces existing OpenRGB settings. Other systems may need their applicable detector configuration. The backend listens on 127.0.0.1 only. If the backend is not connected, the app distinguishes this from a connected server returning zero controllers; use Start & detect, and close an existing OpenRGB instance that is not running its SDK server. Zero-size addressable zones must be configured in OpenRGB separately with the exact physically connected LED count. The app makes no automatic zone resize, firmware changes or persistent hardware writes.

## Controls

- Check one or more hardware controllers; short hashed device identifiers distinguish identical names.
- Choose color and brightness, then explicitly apply or turn selected devices off.
- Select a configured per-LED zone to apply only to that zone, preserving other LED colors. Fixed-mode-only devices support whole-controller colors.
- Unsupported or ambiguous targets are skipped/refused; a successful command is transport evidence, not proof of physical LED output.
- Start-Demo.cmd uses synthetic devices only and never connects to hardware.

**Cooling:** FlashfireRGB does not control fan RPM or temperature curves. If replacing software that manages both RGB and cooling, independently verify safe BIOS or dedicated fan control before permanently disabling that software.

## Qualification

The client has passed 39 protocol simulator assertions covering actual TCP framing, color byte order, brightness, zone preservation, stale/ambiguous identity rejection, unsupported targets and no writes on invalid requests. The standalone client has passed the real WinForms demo GUI probe. A separate elevated read-only OpenRGB 1.1 + signed PawnIO 2.2.0 hardware test detected one ASUS X570 RGB motherboard controller and four Corsair Vengeance RGB Pro DDR4 controllers; other GPUs or addressable fan headers are not guaranteed. Physical color output requires actual user confirmation.

For tests:
- dotnet build src/FlashfireRGB.csproj -c Release
- dotnet run --project tests/ProtocolTests.csproj -c Release
- standalone/FlashfireRGB.exe --gui-probe <scratch-image-path>

SDK protocol reference: [OpenRGB SDK documentation](https://gitlab.com/CalcProgrammer1/OpenRGB/-/blob/master/Documentation/OpenRGBSDK.md). No OpenRGB source code or driver redistribution is included.
