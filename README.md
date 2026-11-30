<div align="center">
  <img src="github-banner.png" alt="Wallpaper Absolute — Your desktop. Your atmosphere. 130 curated wallpapers across six categories, multi-monitor support, day/night themes and dynamic accent colours" width="100%" />

  # Wallpaper Absolute

  **Your desktop. Your atmosphere.**

  A local-first wallpaper manager for Windows 10 and Windows 11, with a curated official collection and a separate personal library.

  [Download Beta 1](https://github.com/DaddyTrxck/Wallpaper-Absolute/releases) · [Report a bug](https://github.com/DaddyTrxck/Wallpaper-Absolute/issues/new?template=bug_report.yml) · [Request a feature](https://github.com/DaddyTrxck/Wallpaper-Absolute/issues/new?template=feature_request.yml)

  ![Status: Beta](https://img.shields.io/badge/status-beta-805ad5)
  ![Platform: Windows 10/11](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-2563eb)
  ![Wallpapers: 130](https://img.shields.io/badge/official%20wallpapers-130-4f46e5)
  ![Categories: 6](https://img.shields.io/badge/categories-6-0ea5e9)
  ![License: All rights reserved](https://img.shields.io/badge/source%20license-all%20rights%20reserved-lightgrey)
</div>

> **Beta software:** Wallpaper Absolute Beta 1 is an early public release. Features and behaviour may change, and you may encounter defects. Back up important personal files before testing new builds.

## What it is

Wallpaper Absolute helps you organise and apply desktop wallpapers without requiring an account or a cloud library. It combines a read-only official collection with a personal library that stays on your PC.

The official Beta 1 collection contains **130 curated wallpapers** organised into six categories: **Nature, People, Coding, Gaming, Places and Animals**.

## Highlights

- **Official collection:** browse 130 curated, bundled wallpapers. Official items are read-only in the app.
- **Personal library:** import and manage your own wallpaper files separately from the official collection.
- **Six clear categories:** Nature, People, Coding, Gaming, Places and Animals.
- **Multi-monitor support:** choose where to apply a wallpaper, with display-aware sizing and scaling.
- **Large preview:** inspect a wallpaper before applying it; use the available preview and image-adjustment controls.
- **Search and favourites:** find wallpapers and keep a shortlist of favourites.
- **Day/night appearance:** switch the app's appearance with the time of day.
- **Dynamic accent colours:** derive interface accents from wallpaper colours.
- **Optional daily rotation:** schedule changes using the official collection, with repeat avoidance until the collection has been cycled.
- **Local management tools:** access library/cache management, backups and diagnostics from the application.

The application supports still wallpapers. Animated wallpaper playback is not part of Beta 1.

## Download and build

The public Beta 1 release provides the **builder package**. It contains the build launcher, instructions and application source; it is not a precompiled installer.

1. Open the [latest release](https://github.com/DaddyTrxck/Wallpaper-Absolute/releases) and download the Beta 1 builder ZIP.
2. Extract the complete ZIP to a normal writable folder on a Windows 10 or Windows 11 PC.
3. Install Python 3.8 or newer and the .NET 8 SDK or newer. The .NET SDK must include the Windows desktop/WPF build targets.
4. Open the extracted folder in Windows Terminal or Command Prompt.
5. Run the source/catalogue validation first:

   ```powershell
   python build.py --self-test
   ```

6. When validation passes, build the application:

   ```powershell
   python build.py
   ```

7. When the build completes successfully, launch **`Wallpaper Absolute.exe`** from the builder folder.

The builder uses Python's standard library; no `pip` packages are required. The first build may need internet access to restore the .NET Framework 4.8 reference assemblies from NuGet. The application targets .NET Framework 4.8 and Windows 10/11.

For full prerequisites and troubleshooting, see [`docs/INSTALLATION.md`](docs/INSTALLATION.md) and the builder's included `README.txt`.

## Privacy and network use

Wallpaper Absolute is designed to keep its wallpaper library, settings, cache, backups and diagnostics on the local PC. The app does not require a Wallpaper Absolute account or a project-operated cloud service.

The **build process** is separate: it may contact NuGet to restore build-time reference assemblies. Optional Windows Defender scanning uses the security configuration supplied by Windows. Windows' own Defender cloud-protection settings are controlled by the operating system and are not a Wallpaper Absolute account or upload feature.

Read [`docs/PRIVACY.md`](docs/PRIVACY.md) for the practical data-handling summary. Do not attach diagnostic logs publicly until you have checked them for personal paths or other information you do not want to share.

## Preview

The banner above is project branding and a feature overview, not a screenshot of the running application. Current Beta 1 application screenshots will be added here after they are captured from the final public build. Older development screenshots are deliberately not used because they show an earlier 35-wallpaper catalogue and outdated categories.

See [`docs/screenshots/README.md`](docs/screenshots/README.md) for the exact screenshot set to add.

## Releases and versioning

- **Beta 1** is the first public beta line.
- Future beta releases will include their own release notes, asset list and SHA-256 checksum where provided.
- Development versions use the project's versioning convention: increment the major number for feature additions/removals; use a patch suffix for fixes only.

See [`CHANGELOG.md`](CHANGELOG.md) for the public release history and [`docs/KNOWN-ISSUES.md`](docs/KNOWN-ISSUES.md) for current Beta 1 limitations. Always use the official Releases page for downloads rather than third-party mirrors.

## Credits and permissions

The official collection contains 130 curated image assets. The publisher has confirmed distribution rights for all 130 wallpapers. The public repository does not claim that the publisher created every underlying image; source/permission records are maintained separately from this public source tree.

Project branding artwork is created specifically for Wallpaper Absolute. Build-time .NET Framework reference assemblies are restored from NuGet and are not bundled as application wallpaper content.

See [`CREDITS.md`](CREDITS.md). If an upstream asset licence requires a specific public attribution, that attribution must be included in the relevant release materials; a general collection credit does not override an individual licence condition.

## Source code and licence

The source is published for inspection and development transparency. **No open-source licence is currently granted.** Unless the repository owner publishes a separate licence or gives written permission, do not copy, modify, redistribute or repackage the source code or artwork.

Any use of a compiled release is subject to the terms supplied with that release. See [`LICENSE.md`](LICENSE.md) for the current source-repository notice. This notice is not a substitute for any third-party licence that applies to an included dependency or asset.

## Support and feedback

- [Report a reproducible bug](https://github.com/DaddyTrxck/Wallpaper-Absolute/issues/new?template=bug_report.yml)
- [Suggest an improvement](https://github.com/DaddyTrxck/Wallpaper-Absolute/issues/new?template=feature_request.yml)
- For security-sensitive reports, follow [`SECURITY.md`](SECURITY.md) rather than opening a public issue.

When reporting a problem, include the app version, Windows version, exact steps, expected result and actual result. Redact your Windows username, personal folder names and any other private data from logs before sharing them.

---

<div align="center">
  **Wallpaper Absolute** · Beta 1 · Windows 10 / Windows 11

  *Your desktop. Your atmosphere.*
</div>
