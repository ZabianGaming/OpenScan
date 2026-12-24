# OpenScan

OpenScan is a Windows scanning workspace built on NAPS2. Choose a Windows (WIA) scanner, source, and output format in the left pane. **Show more** opens color, resolution, page size, and destination settings. Scanned or imported pages appear on the right for editing and saving. **Tools → Profiles** opens the NAPS2 profile workflow for other drivers such as TWAIN and eSCL.

Build the OpenScan workspace on Windows with the .NET 11 SDK:

```powershell
dotnet build NAPS2.App.Wpf -r win-x64
```

Use `win-arm64` on ARM64 Windows. Double-click `OpenScan.exe` in the repository root after building. Each successful Windows app build refreshes the root launcher's target.

## Install

1. Download [openscan-files.zip from OpenScan 1.0.0](https://github.com/ZabianGaming/OpenScan/releases/download/v1.0.0/openscan-files.zip). Later releases contain only changed files, so new installs always start from 1.0.0 and update in the app.
2. Unzip it into a folder of your choice, such as `Documents\OpenScan`.
3. Run `OpenScan.exe` in that folder.

OpenScan checks for updates when it starts and shows a notice when one is ready. You can also use **Tools → Check for updates**. Updates download only the files that changed, then OpenScan restarts itself. Turn off **Check for updates on launch** in that window to stop the automatic check.

## Releasing

1. Bump `OpenScanVersion` in `NAPS2.Setup/targets/OpenScanVersion.props`.
2. Preview: `.\tools\Release-OpenScan.ps1 -DryRun`. It builds the app and lists the files that changed since the latest release.
3. Publish: `.\tools\Release-OpenScan.ps1 -Notes "What changed"`. This needs the .NET 11 SDK and a signed-in `gh` CLI.

Each release has `openscan-manifest.json`, which lists every file and the release that holds it, plus `openscan-files.zip`, which holds only the files that are new or changed. The first release contains every file. Release builds leave out the commit ID and debug symbols, so a file is uploaded again only when its code changes. The script stops if any file still carries a commit ID.

## NAPS2 - Not Another PDF Scanner

<p align="center">
<img src="https://www.naps2.com/images/naps2-desktop-win.png?1" width="400" alt="NAPS2 on Windows" /> <img src="https://www.naps2.com/images/naps2-desktop-mac.png?1" width="400" alt="NAPS2 on Mac" /> <img src="https://www.naps2.com/images/naps2-desktop-linux.png?1" width="400" alt="NAPS2 on Linux" />
  <br/>
  <i>NAPS2 on Windows, Mac, and Linux</i>
</p>

NAPS2 is a document scanning application with a focus on simplicity and ease of use. Scan your documents from WIA, TWAIN, SANE, and ESCL scanners, organize the pages as you like, and save them as PDF, TIFF, JPEG, or PNG. Optical character recognition (OCR) is available using [Tesseract](https://github.com/tesseract-ocr/tesseract).

System requirements:
- Windows 7+ (x64, x86)
- macOS 10.15+ (x64, arm64)
- Linux (x64, arm64) (GTK 3.20+, glibc 2.27+, libsane)

Visit the NAPS2 home page at [www.naps2.com](http://www.naps2.com).

Other links:
- [Downloads](https://www.naps2.com/download)
- [Documentation](https://www.naps2.com/support)
- [Translations](https://translate.naps2.com/)
- [File a Ticket](https://sourceforge.net/p/naps2/tickets/)
- [Donate](https://www.naps2.com/donate?src=readme)

## NAPS2.Sdk (for developers)

[![NuGet](https://img.shields.io/nuget/v/NAPS2.Sdk)](https://www.nuget.org/packages/NAPS2.Sdk/)

[NAPS2.Sdk](https://github.com/cyanfish/naps2/tree/master/NAPS2.Sdk) is a fully-featured scanning library, supporting WIA, TWAIN, SANE, and ESCL scanners on Windows, Mac, and Linux.
[Read more.](https://github.com/cyanfish/naps2/tree/master/NAPS2.Sdk)

## Build Instructions
Looking to contribute to NAPS2 or NAPS2.Sdk? Have a look at the [Github wiki](https://github.com/cyanfish/naps2/wiki/1.-Building-&-Development-Environment) for build instructions and more.

## License

NAPS2 is licensed under the GNU GPL 2.0 (or later). Some projects have additional license options:
- NAPS2.Escl.* - GNU LGPL 2.1 (or later)
- NAPS2.Images.* - GNU LGPL 2.1 (or later)
- NAPS2.Internals - GNU LGPL 2.1 (or later)
- NAPS2.Sdk - GNU LGPL 2.1 (or later)
- NAPS2.Sdk.Samples - MIT
