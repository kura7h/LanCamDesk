# LanCamDesk

A lightweight local desktop client for managing Tapo IP cameras on Windows without emulators or cloud-imposed clip download limits.

> **Status:** Early development (MVP in progress). Currently targeting **Tapo C520WS** over LAN.

## Planned MVP Scope

- Reliable local authentication and connection to Tapo C520WS
- Live video stream viewing (RTSP via LibVLCSharp)
- Pan/Tilt camera movement controls
- Local SD card video recording downloads

## Tech Stack

- **Desktop UI:** C# / Avalonia UI
- **Camera Backend:** Python (`pytapo`)
- **Video Playback:** LibVLCSharp (`LibVLCSharp.Avalonia` + `VideoLAN.LibVLC.Windows`)

## License & Attribution

This project is licensed under the [MIT License](LICENSE).

Third-party libraries and their respective licenses are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Disclaimer

LanCamDesk is an independent, unofficial open-source project and is not affiliated with, endorsed by, or connected to TP-Link or Tapo. All product names, logos, and trademarks are the property of their respective owners.
