# Third-Party Notices

LanCamDesk is licensed under the [MIT License](LICENSE). It depends on the
open-source projects below, which remain under their own licenses. We are
grateful to their authors and contributors.

LanCamDesk's repository does **not** vendor or redistribute any of these
packages: .NET packages are restored from NuGet at build time and Python
packages are installed by the user with `pip`. Versions below are the ones
pinned/resolved for v0.1.

---

## Desktop application (NuGet)

### LibVLCSharp 3.10.2 & LibVLCSharp.Avalonia 3.10.2
- **Repository:** https://code.videolan.org/videolan/LibVLCSharp
- **Author:** VideoLAN and contributors
- **License:** GNU Lesser General Public License v2.1 or later (LGPL-2.1-or-later)
- **License text:** https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html
- **Usage:** RTSP live playback and the Avalonia `VideoView` control. Used unmodified as separate, dynamically loaded assemblies.

### LibVLC — VideoLAN.LibVLC.Windows 3.0.24
- **Repository:** https://code.videolan.org/videolan/libvlc-nuget (LibVLC: https://code.videolan.org/videolan/vlc)
- **Author:** VideoLAN and contributors
- **License:** GNU Lesser General Public License v2.1 or later (LGPL-2.1-or-later)
- **License text:** https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html
- **Notes:** LanCamDesk uses the **LGPL** build (`VideoLAN.LibVLC.Windows`), never the GPL variant
  (`VideoLAN.LibVLC.Windows.GPL`). The native `libvlc.dll` / plugins are loaded dynamically at runtime and can be
  replaced by the user with another compatible LibVLC 3.x build. Source code for LibVLC is available from VideoLAN at
  the URLs above.

### Avalonia UI 11.3.24
Packages: `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent` and their transitive packages
(`Avalonia.Skia`, `Avalonia.Win32`, `Avalonia.Native`, `Avalonia.X11`, `Avalonia.FreeDesktop`,
`Avalonia.Remote.Protocol`, `Avalonia.BuildServices` 11.3.2).
- **Repository:** https://github.com/AvaloniaUI/Avalonia
- **License:** MIT License
- **Copyright:** Copyright (c) AvaloniaUI OÜ and .NET Foundation and Contributors

### Avalonia.Angle.Windows.Natives 2.1.25547.20250602 (transitive)
- **Repository:** https://github.com/AvaloniaUI/angle (ANGLE: https://chromium.googlesource.com/angle/angle)
- **License:** BSD-3-Clause (ANGLE)
- **Copyright:** Copyright 2018 The ANGLE Project Authors

### SkiaSharp 2.88.9 & HarfBuzzSharp 8.3.1.1 (transitive, incl. `*.NativeAssets.*`)
- **Repository:** https://github.com/mono/SkiaSharp
- **License:** MIT License
- **Copyright:** Copyright (c) 2015-2016 Xamarin, Inc.; Copyright (c) 2017-2018 Microsoft Corporation
- **Notes:** Bundles Skia (BSD-3-Clause, Google) and HarfBuzz (MIT "Old MIT") native libraries.

### MicroCom.Runtime 0.11.0 (transitive)
- **Repository:** https://github.com/kekekeks/MicroCom
- **License:** MIT License

### Tmds.DBus.Protocol 0.21.3 (transitive, Linux only)
- **Repository:** https://github.com/tmds/Tmds.DBus
- **License:** MIT License
- **Copyright:** Copyright (c) Tom Deseyn

### CommunityToolkit.Mvvm 8.4.2
- **Repository:** https://github.com/CommunityToolkit/dotnet
- **License:** MIT License
- **Copyright:** Copyright (c) .NET Foundation and Contributors

### System.Security.Cryptography.ProtectedData 10.0.16
- **Repository:** https://github.com/dotnet/runtime
- **License:** MIT License
- **Copyright:** Copyright (c) .NET Foundation and Contributors
- **Usage:** Windows DPAPI encryption of stored passwords.

### Test-only (not shipped): xunit 2.9.3, xunit.runner.visualstudio 3.1.5, Microsoft.NET.Test.Sdk 18.13.0
- xunit: https://github.com/xunit/xunit — Apache-2.0 (runner: Apache-2.0)
- Microsoft.NET.Test.Sdk: https://github.com/microsoft/vstest — MIT

---

## Camera worker (pip)

### pytapo 3.4.18
- **Repository:** https://github.com/JurajNyiri/pytapo
- **Author:** Juraj Nyíri and contributors
- **License:** MIT License
- **Copyright:** Copyright (c) 2020 Juraj Nyíri
- **Usage:** Local authentication, device info and Pan/Tilt control of Tapo cameras.

### Transitive dependencies of pytapo 3.4.18 (installed by pip, not distributed)

| Package | Version | License |
| --- | --- | --- |
| python-kasa | 0.10.2 | **GPL-3.0-or-later** |
| requests | 2.34.2 | Apache-2.0 |
| urllib3 | 2.7.0 | MIT |
| certifi | 2026.6.17 | MPL-2.0 |
| charset-normalizer | 3.4.9 | MIT |
| idna | 3.18 | BSD-3-Clause |
| pycryptodome | 3.23.0 | BSD-2-Clause / Public Domain |
| rtp | 0.0.4 | Apache-2.0 |
| aiohttp | 3.14.1 | Apache-2.0 AND MIT |
| aiohappyeyeballs | 2.7.1 | PSF-2.0 |
| aiosignal | 1.4.0 | Apache-2.0 |
| attrs | 26.1.0 | MIT |
| frozenlist | 1.8.0 | Apache-2.0 |
| multidict | 6.7.1 | Apache-2.0 |
| propcache | 0.5.2 | Apache-2.0 |
| yarl | 1.24.2 | Apache-2.0 |
| asyncclick | 8.4.2.1 | BSD-3-Clause |
| colorama | 0.4.6 | BSD-3-Clause |
| cryptography | 49.0.0 | Apache-2.0 OR BSD-3-Clause |
| cffi | 2.1.0 | MIT-0 |
| pycparser | 3.0 | BSD-3-Clause |
| mashumaro | 3.22 | Apache-2.0 |
| typing_extensions | 4.16.0 | PSF-2.0 |
| tzdata | 2026.3 | Apache-2.0 |

> **Note on python-kasa (GPL-3.0-or-later):** it is a dependency of `pytapo`, installed separately by the user and
> loaded only inside the separate Python worker process. LanCamDesk does not include or redistribute it. Anyone who
> redistributes a bundled worker (for example a frozen/packaged Python executable that includes `python-kasa`) must
> comply with the GPL-3.0 for that bundle.

---

## Icons

UI icons are glyphs from the **Segoe Fluent Icons / Segoe MDL2 Assets** fonts that ship with Windows. The fonts are
referenced by name from the operating system and are not redistributed.

## Trademarks

TP-Link and Tapo are trademarks of TP-Link Corporation Limited. LanCamDesk is not affiliated with or endorsed by
TP-Link. VLC and VideoLAN are trademarks of VideoLAN.
