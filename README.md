# LanCamDesk

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=for-the-badge)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6.svg?style=for-the-badge)](#requirements)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg?style=for-the-badge)](#requirements)
[![Python 3.10+](https://img.shields.io/badge/Python-3.10%2B-3776AB.svg?style=for-the-badge)](#requirements)

A lightweight Windows desktop client for viewing and controlling Tapo IP cameras over your local network — no Android emulator, no cloud dependency.

> **Status:** Early release (v0.1). Tested with **TP-Link Tapo C520WS** over LAN and private VPN.

<!-- Uncomment after adding a screenshot (blur any private IP/video first)
![LanCamDesk Main Window](docs/screenshot.png)
-->

## Features

- **Live RTSP Stream** — Watch your camera in **HD** (`stream1`) or **SD** (`stream2`) with low-latency LibVLC playback, Play / Stop / Reconnect, and audio mute.
- **Pan & Tilt Controls** — 4-way directional camera control with configurable step size.
- **Easy Camera Setup** — Dedicated Settings window with a **Test Connection** check before saving.
- **Private & Local by Design** — Passwords stay on your PC and are encrypted with Windows **DPAPI** (`CurrentUser`).

**Planned next (Phase 2):**
- Local SD-card video recording downloads (currently shown as a placeholder button)
- Camera presets, privacy mode, and device settings
- Support for additional Tapo camera models

## Requirements

- **Windows 10 / 11** (64-bit)
- **[.NET 10 SDK](https://dotnet.microsoft.com/download)**
- **[Python 3.10+](https://www.python.org/downloads/windows/)** (tested with Python 3.14)

## Step 1: Prepare Your Camera (Tapo Mobile App)

Before your first connection, check these three settings in the official Tapo mobile app:

1. **Create a Camera Account** *(used for the live RTSP video stream)*:
   *Camera Settings → Advanced Settings → Camera Account*
2. **Enable Third-Party Compatibility** *(if shown on your firmware)*:
   *Tapo App → Me → Third-Party Services → Third-Party Compatibility*
3. **Note your camera's local IP address**:
   *Camera Settings → Device Info → IP Address* *(a static DHCP lease on your router is recommended)*

> **Tip:** Local Pan/Tilt control uses your **TP-Link Cloud password** (paired automatically with the local username `admin`), while the live video stream uses your separate **Camera Account** username and password.

## Step 2: Install & Run

Run these commands from the repository root in **PowerShell**:

```powershell
# 1. Create the Python worker environment (detected automatically by LanCamDesk)
python -m venv src\worker\.venv
src\worker\.venv\Scripts\python.exe -m pip install -r src\worker\requirements.txt

# 2. Build and launch LanCamDesk
dotnet build LanCamDesk.sln
dotnet run --project src\LanCamDesk.Desktop
```

## Step 3: Connect Your Camera

1. Click the **Settings** (gear) icon in the bottom-right corner.
2. Enter your **Camera IP**, **TP-Link Cloud Password**, and **Camera Account** credentials.
3. Click **Test Connection**, then **Save & Connect**.

## Privacy & Network Security

- **Local encrypted storage:** Settings are saved to `%APPDATA%\LanCamDesk\settings.json`, with both passwords encrypted using Windows DPAPI (readable only by your Windows user account).
- **Redacted logs:** Diagnostic logs are stored in `%LOCALAPPDATA%\LanCamDesk\logs` with passwords and RTSP credentials automatically stripped.
- **Remote access:** Use LanCamDesk on your **LAN** or over a **private VPN** (such as Tailscale or WireGuard). **Never** expose camera ports (`443` or `554`) to the public internet via router port forwarding.

## Troubleshooting

| Symptom / Message | What to check |
| --- | --- |
| **Authentication failed** | Make sure you entered your **TP-Link Cloud password** (not your email and not the Camera Account password). |
| **Privacy Mode is ON** | Turn off Privacy Mode in the Tapo app — it physically blocks motor movement. |
| **Stream could not be opened** | Verify your **Camera Account** username/password and RTSP port `554`, or try switching to **SD (`stream2`)**. |
| **Python could not be started / `pytapo` not installed** | Re-run Step 2 above, or point `LANCAMDESK_PYTHON` to your `python.exe`. |

---

## Development

<details>
<summary>Architecture, environment overrides, and running tests</summary>

### Architecture

- **Desktop UI (`src/LanCamDesk.Desktop`)** — C# / Avalonia UI (MVVM) + LibVLCSharp for direct RTSP playback (`:554`).
- **Camera Worker (`src/worker`)** — Python `pytapo` child process communicating with the UI via JSON Lines over `stdin`/`stdout` (keeps one authenticated HTTPS `:443` session alive and exits cleanly via a Windows Job Object when the app closes).
- **IPC Contract** — Documented in [docs/IPC.md](docs/IPC.md).

### Optional Environment Overrides

- `LANCAMDESK_PYTHON` — custom path to `python.exe`
- `LANCAMDESK_WORKER_DIR` — custom path to `src\worker`

### Running Tests

```powershell
# C# unit tests
dotnet test LanCamDesk.sln

# Python worker unit tests (mocked Tapo client, no physical camera required)
cd src\worker; .venv\Scripts\python.exe -m unittest discover -s tests -t . -v
```

</details>

## License & Attribution

LanCamDesk is licensed under the [MIT License](LICENSE).
Third-party components and their licenses (including `pytapo`, Avalonia UI, and LGPL LibVLC / LibVLCSharp) are documented in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Disclaimer

LanCamDesk is an independent, unofficial open-source project and is not affiliated with, endorsed by, or connected to TP-Link or Tapo. All product names, logos, and trademarks belong to their respective owners.
