# LanCamDesk

A lightweight Windows desktop client for Tapo IP cameras on your local network — no Android emulator, no cloud.

> **Status:** v0.1 (first vertical slice). Targets the **Tapo C520WS** over LAN or a private VPN.

## Features (v0.1)

- Camera Setup & Settings window with **Test Connection** (`pytapo` `getBasicInfo()`), Save & Connect, Disconnect
- Live **RTSP** view (HD `stream1` / SD `stream2`) via LibVLC with low-latency options, Play / Stop / Reconnect, mute
- **Pan/Tilt** directional pad with configurable step size
- Credentials stored only in your Windows profile, encrypted with **DPAPI**
- Downloads button is a placeholder — **SD-card video downloads are planned for Phase 2**

## Architecture

```
LanCamDesk.Desktop (C# / Avalonia, MVVM)  ──JSON Lines over stdin/stdout──►  src/worker (Python / pytapo)
        │                                                                         │
        └── LibVLCSharp ── RTSP :554 ──► camera ◄── HTTPS :443 (control) ─────────┘
```

The UI starts the Python worker as a child process and keeps one authenticated `pytapo` session alive across
clicks. The worker is bound to a Windows Job Object and exits when its stdin closes, so no orphaned `python.exe`
remains. Protocol details: [docs/IPC.md](docs/IPC.md).

```
LanCamDesk.sln
src/LanCamDesk.Desktop/     Avalonia app (Views, ViewModels, Services)
src/worker/                 Python worker (lancamdesk_worker), requirements.txt, tests/
tests/LanCamDesk.Desktop.Tests/  xUnit tests
docs/IPC.md                 UI <-> worker protocol
```

## Prerequisites (Windows 10/11 x64)

- [.NET SDK 10](https://dotnet.microsoft.com/download) (`dotnet --list-sdks`)
- [Python 3.10+](https://www.python.org/downloads/windows/) (tested with 3.14)
- Tapo app setup on the camera:
  - **Camera Account** (Camera Settings › Advanced Settings › Camera Account) — used for RTSP
  - **Third-Party Compatibility** enabled, if your firmware shows this option
  - Your **TP-Link Cloud password** — used for local control with the fixed username `admin`

## Setup & run

From the repository root (PowerShell):

```powershell
# 1. Python worker environment (LanCamDesk picks up src\worker\.venv automatically)
python -m venv src\worker\.venv
src\worker\.venv\Scripts\python.exe -m pip install -r src\worker\requirements.txt

# 2. Build and run the desktop app
dotnet build LanCamDesk.sln
dotnet run --project src\LanCamDesk.Desktop
```

Then click the **gear** icon, enter the camera IP, the TP-Link Cloud password and the Camera Account, press
**Test Connection**, then **Save & Connect**.

Optional overrides: `LANCAMDESK_PYTHON` (path to `python.exe`) and `LANCAMDESK_WORKER_DIR` (path to `src\worker`).

## Tests

```powershell
dotnet test LanCamDesk.sln
cd src\worker; .venv\Scripts\python.exe -m unittest discover -s tests -t . -v
```

The Python tests use a mocked `Tapo` client; no camera is needed.

## Security

- Settings live in `%APPDATA%\LanCamDesk\settings.json`; the Cloud and RTSP passwords are encrypted with Windows DPAPI
  (current user). Logs live in `%LOCALAPPDATA%\LanCamDesk\logs` and are redacted (no passwords, no RTSP credentials).
- Nothing personal is stored in this repository. Never commit settings files, recordings or `.env` files.
- Access the camera only on your **LAN** or through a **private VPN** such as Tailscale or WireGuard.
  **Do not** expose ports 443/554 with router port-forwarding — RTSP and the camera's local API were not designed
  for the open internet.

## Troubleshooting

| Message | What to check |
| --- | --- |
| Authentication failed | Use the TP-Link **Cloud** password (not your email, not the Camera Account). |
| Privacy Mode is ON | Turn Privacy Mode off in the Tapo app; it blocks motor movement. |
| Stream could not be opened | Camera Account username/password, RTSP port 554, try SD (`stream2`). |
| Python could not be started / pytapo not installed | Re-run the setup commands above or set `LANCAMDESK_PYTHON`. |

## License & attribution

LanCamDesk is licensed under the [MIT License](LICENSE). Third-party components (including LibVLC / LibVLCSharp under
LGPL-2.1-or-later) are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Disclaimer

LanCamDesk is an independent, unofficial open-source project and is not affiliated with, endorsed by, or connected
to TP-Link or Tapo. All product names, logos, and trademarks are the property of their respective owners.
