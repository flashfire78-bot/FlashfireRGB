# FlashfireRGB

A small native Windows control panel for RGB lighting. No effects engine, accounts, telemetry, background polling, or automatic control of fan speed. It uses the OpenRGB SDK as a separate hardware backend.

## Build and run

Requirements: Windows x64 and the .NET 10 SDK to build. The self-contained published client needs no separately installed .NET runtime.

1. For the complete portable ZIP, extract the full package to a folder and double-click FlashfireRGB.exe. It requests standard Windows administrator approval for privileged RGB buses, and opens without a command script. Use --standard-user for non-elevated hardware, or --demo for simulation. To build from source, run Build-Windows.ps1; it builds, tests and publishes both Windows clients.
2. If building from source without the portable bundle, obtain the official [OpenRGB 1.1 portable Windows x64 release](https://openrgb.org/releases.html). Extract its original OpenRGB Windows 64-bit directory into the repository-local backend folder (or select its executable manually in the app). OpenRGB is a separate GPL-2.0 program. The portable bundle contains its unchanged official files and matching upstream release source and license; the Git repository contains no third-party binaries.
3. Close other RGB apps that control the same devices, including SignalRGB. For RAM and privileged motherboard buses, install only the official signed [PawnIO](https://pawnio.eu/) driver as required by OpenRGB. The executable requests normal Windows elevation itself. Installing the signed driver and installing a startup service are separate explicit actions.
4. Click Start & detect (this launches the backend and scans; Refresh devices only checks an already running SDK server), then select devices and choose a color/brightness. Apply, Off and Apply to zone are explicit user actions. Click Stop backend before reopening other RGB software.

The tested detector profile in config/tested-detectors.json is an optional conservative starting profile for ASUS Aura X570, Corsair Vengeance RGB Pro DDR4, Lighting Node Core and Lighting Node Pro, and relevant graphics detectors. It intentionally excludes Logitech HID++ and other untested hardware to avoid conflicts. The app copies it only into a new runtime backend-config folder; it never replaces existing OpenRGB settings. Other systems may need their applicable detector configuration. The backend listens on 127.0.0.1 only. If the backend is not connected, the app distinguishes this from a connected server returning zero controllers; use Start & detect, and close an existing OpenRGB instance that is not running its SDK server. Use Configure LED count for a zone that advertises manual sizing. Enter the real connected LED count; the app validates the advertised bounds, applies a documented board-specific cap where known, explicitly requests the resize and checks real SDK readback. The app never guesses a count, automatically resizes, or performs firmware changes.

## Windows service (optional)

Use **Install as Service** to copy only the exact verified packaged backend and this self-contained executable into a protected, unique Program Files installation directory, then register an automatic startup Windows service. Accept the explicit confirmation and administrator permissions. The service runs as LocalSystem for privileged RGB bus access, with the SDK bound to localhost only; it must not be exposed across the network or installed on an untrusted shared PC. On installation only Boolean portable choices within the packaged tested enabled detector set are migrated; untested or unknown detectors cannot be enabled by a portable configuration. It refuses startup with competing RGB software and stops its own backend if SignalRGB appears. Disable competing RGB tool startup separately, and ensure BIOS or separate fan-speed control is configured. Every explicit successful Apply or Off records the last per-device or per-zone color and brightness in backend-config/lighting.json. Explicitly confirmed LED counts are also stored. On Windows startup the service waits for a stable verified inventory, restores the saved zone sizes first, then replays last whole-device and zone overrides only when both the hardware identity and complete layout match. Missing, changed, unsupported or ambiguous devices are skipped. The service uses a protected copy of lighting.json, migrated from the portable setup on installation and synchronized on explicit successful Apply. It never applies an unassigned device. The frontend blocks new writes while startup restoration is in progress. The frontend can run normally to select colors via the service, or start its own portable backend if no service is installed. **Remove as Service** stops and unregisters only the verified FlashfireRGB service, leaving its protected files and configuration in place. No automatic service registration, firmware or security-policy changes. Service registration and physical effects must be validated on the user's actual machine; development tests do not create services. If upgrading an installed earlier service, remove that service and install the new version from its extracted package. Reapply colors in this version to record them; earlier versions did not save startup lighting.

## Controls

- Check one or more hardware controllers; short hashed device identifiers distinguish identical names.
- Choose color and brightness, then explicitly apply or turn selected devices off.
- Select a configured per-LED zone to apply only to that zone, preserving other LED colors. Fixed-mode-only devices support whole-controller colors.
- Unsupported or ambiguous targets are skipped/refused; a successful command is transport evidence, not proof of physical LED output.
- Start-Demo.cmd uses synthetic devices only and never connects to hardware.

**Cooling:** FlashfireRGB does not control fan RPM or temperature curves. If replacing software that manages both RGB and cooling, independently verify safe BIOS or dedicated fan control before permanently disabling that software.

## Qualification

The client has passed 138 protocol, detector migration and startup simulator assertions (including actual loopback replay, zone resizing, persistence, order and bounds refusal) covering actual TCP framing, color byte order, brightness, zone preservation, stale/ambiguous identity rejection, unsupported targets and no writes on invalid requests. The standalone client has passed the real WinForms demo GUI probe. A separate elevated read-only OpenRGB 1.1 + signed PawnIO 2.2.0 hardware test detected one ASUS X570 RGB motherboard controller and four Corsair Vengeance RGB Pro DDR4 controllers; plus a separate Corsair Lighting Node CORE USB controller with two manually sized zones. A second physical Windows system independently detected the Lighting Node Pro, and service startup restored four controller colors and three verified zone counts with zero skipped commands; zero-sized zones need the actual connected LED count. Other GPUs or individual fan-header output are not guaranteed. Physical color output requires actual user confirmation.

For tests:
- dotnet build src/FlashfireRGB.csproj -c Release
- dotnet run --project tests/ProtocolTests.csproj -c Release
- standalone/FlashfireRGB.exe --gui-probe <scratch-image-path>

The portable ZIP includes the original OpenRGB release 1.1 binary files, matching 8e16de27858cf2be6af54a33ce003df74cb9fd3e source archive, and upstream license. [OpenRGB source](https://codeberg.org/OpenRGB/OpenRGB/src/tag/release_1.1), [Qt sources and licenses](https://www.qt.io/qt-licensing), [libusb source and license](https://github.com/libusb/libusb), and [hidapi source and license](https://github.com/libusb/hidapi).

SDK protocol reference: [OpenRGB SDK documentation](https://gitlab.com/CalcProgrammer1/OpenRGB/-/blob/master/Documentation/OpenRGBSDK.md). No PawnIO driver or unsigned software is redistributed.
To build the complete portable archive, run Build-Windows.ps1, then Build-Package.ps1 with the exact official OpenRGB 1.1 Windows x64 ZIP and matching release source ZIP. The packager verifies both locally recorded SHA-256 values, checks every backend file against the manifest, includes the upstream license and source, and creates a new ZIP without overwriting an existing package.
