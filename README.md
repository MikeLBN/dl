# dl

`dl.exe` downloads with [aria2](https://aria2.github.io/) and shows it the way [rc](https://github.com/MikeLBN/rc) shows copying: a progress window with a speed graph, a queue where every download has its own pause and x, a **shelf** to drop links on, and a small floating circle while you do something else.

It takes web and FTP links (http, https, ftp, sftp), **magnet links**, and **.torrent** and **.metalink** files. aria2 does the downloading - several connections per file, resuming, torrents - and comes with dl, so there's nothing else to install.

Native Windows only: C# on .NET Framework 4.8 (built into Windows 10/11), compiled with Windows' own compiler. Windows 11 style controls in light and dark mode, no console window.

## Install

1. Download `dl.zip` from **Releases** and unzip it (keep `aria2c.exe` next to `dl.exe`).
2. Double-click **`dl.exe`**. The **Setup** window opens: pick the folder (default `%LOCALAPPDATA%\Programs\dl`) and what dl adds to Windows, then click **Install**:
   - **Magnet links** - clicking a magnet link in the browser hands it to dl (the browser may ask once which app to use). If another app had magnet links, dl remembers it and gives them back when you switch this off or uninstall
   - **.torrent and .metalink files** - dl shows up in *Open with* and in Settings > Apps > Default apps
   - **Start menu** - a **dl** entry
   - **Add dl to PATH** - type `dl <link>` in any new Command Prompt or PowerShell window (your user's PATH only)
   - **Installed apps** - dl shows up in Windows Settings > Apps, so it can be uninstalled from there

No admin rights needed - everything is per user.

**Change what's installed:** dl > **Settings** > **Open Setup** (or `dl -setup`).
**Update:** `dl -update`, or **Check for updates** in Settings (works once the repository is public).
**Uninstall:** Windows Settings > Apps > Installed apps > **dl**, **Uninstall** in Setup, or `dl -uninstall`. It stops dl and removes what Setup added and dl's program files. Downloaded files are never touched.

## The shelf

Start menu **dl** (or `dl` on its own, or **Add links…** in the downloads window) opens the shelf. Put links on it, as many times as you like:

- **drop** them: links dragged out of Firefox or Chrome, selected text with links in it, `.torrent` / `.metalink` files, internet shortcuts (`.url`), text files with links
- **paste** with Ctrl+V or **Paste** - every link in the copied text lands on the shelf
- **type** one into the field and press Enter
- **Catch copied links**: while it's on and the shelf is open, every link you copy (Copy link, Ctrl+C) lands on the shelf by itself

Then choose:

| | |
|---|---|
| **Download** | into your downloads folder (Settings) |
| **Download to…** | choose the folder first |
| **Add paused** | into the queue, paused - start them when you want |
| **Download first** | ahead of everything waiting in the queue |

The x on a row takes a link off; **Clear** empties the shelf. **Keep on top** keeps it above the browser while you collect. What's on the shelf is kept when you close it.

## The downloads window

- **Overall progress** of everything you added, a **speed graph** that carries on from one download to the next, time left, taskbar progress
- **The queue:** running downloads first, then the waiting ones in their order (*Next in line*, *2nd in line*…), then finished ones. Each row has its name, a thin colored bar, size, speed, time left and connections, and two buttons:
  - pause / resume, and **x** to cancel (the part that's already downloaded is deleted - a finished file never is)
  - finished: show in folder, and x to take it off the list (the file stays)
  - failed: try again (it continues from what's there when the server allows it), and x
- **Right-click** a row: open, show in folder, pause, resume, try again, **move to the top / up / down / to the end of the queue**, copy link, cancel
- **Drop links on the window or press Ctrl+V** to download them straight away
- **Pause all / Resume all**, **Open folder**, **Settings**, **Clear finished**
- **Speed limit** right in the window (no limit, 256 KB/s … 50 MB/s), **Close when done**, **Keep on top**
- **The log** says what happened in plain words: added, downloaded (size and folder), failed and why (*The file wasn't found on the server*, *There isn't enough free disk space*…, with aria2's own message too)
- **Floating progress widget:** while something downloads and no dl window is in front, a small circle floats above other windows: the thick inner ring is everything together, the thin outer ring the fastest download, the speed is in the middle (yellow when paused). Hover for details, click to open the downloads, drag to move it - it remembers the spot
- **Closing the window while downloading** asks: keep downloading in the background (the circle shows it), or quit - the queue is saved and unfinished downloads continue the next time dl starts. Settings can make it always do one of them
- The PC doesn't go to sleep while something downloads (Settings)

There's one dl at a time: starting `dl` again, clicking a magnet link or opening a .torrent file hands it to the dl that's already running, and its window comes to the front.

## Command line

```
dl <links...>                     download them into your downloads folder
dl -dir <folder> <links...>       into that folder (? or -pick: choose it)
dl -out <name> <link>             save one download under that file name
dl -paused <links...>             add them to the queue paused
dl -first <links...>              put them at the front of the queue
dl -connections <1-16> <links...> connections per download
dl -opt <aria2 option>=<value>    any aria2 option for these downloads (can be repeated)
dl @<list.txt>                    the links in a text file
dl -shelf [links...]              open the shelf (with these links on it)
dl -show                          open the downloads window
dl -pause-all | -resume-all       pause or resume every download
dl -settings | -setup | -update | -uninstall | -help | -quit
```

Links are `http`, `https`, `ftp`, `sftp` and `magnet:` links; `.torrent`, `.metalink` and `.meta4` files by their path. `dl -help` shows examples you copy with a click (also linked on the shelf and in Settings).

Examples: `dl -opt max-download-limit=2M <link>`, `dl -opt header="Cookie: a=b" -opt referer=https://example.com/ <link>`, `dl -opt http-user=me -opt http-passwd=secret <link>`.

## Settings

`dl -settings`, or **Settings** in either window:

- **Downloads** - folder (default: your Windows Downloads folder), downloads at once (1-10, default 3; the rest wait in the queue), connections per download (1-16, default 8), speed limit, what to do when a file with the same name exists (keep both - the new one becomes `file.1.ext` - or replace it), continue unfinished downloads when dl starts, keep the PC awake while downloading
- **Torrents** - keep seeding after a torrent finishes (off: stop as soon as it's downloaded)
- **Window** - theme (same as Windows, light, dark), close when done, keep on top, floating progress widget, what closing the window while downloading does
- **aria2** - extra aria2 options for every download (for example `--user-agent=...` or `--all-proxy=...`), used the next time dl starts
- **Installation** - where dl is installed, and **Open Setup**

Settings, the log (`logs\yyyy-MM-dd.log`), aria2's log and the saved queue (`session.txt`) live in `%LOCALAPPDATA%\dl`.

## How it works

dl starts `aria2c.exe` hidden, with its JSON-RPC interface listening on 127.0.0.1 only, a random secret for each start, and `--stop-with-process` so aria2 never outlives dl. dl reads aria2's state twice a second and sends it what you click. aria2 saves its queue to `session.txt`, so unfinished downloads survive closing dl or restarting Windows.

## Build

`build.bat` builds `dl.exe` and the tests with `csc.exe` from .NET Framework. Put `aria2c.exe` (from [aria2's releases](https://github.com/aria2/aria2/releases), `aria2-1.37.0-win-64bit-build1.zip`) in an `aria2` folder first; `build.bat test` also runs the tests.

GitHub Actions downloads aria2's official Windows build (checksum checked), builds dl, runs the tests - including real aria2 downloads from a small web server (queue order, pause, cancel, a missing file, the saved queue), install and uninstall, and pictures of every window - and publishes `dl.zip` as a new release.

## Versions

Releases are numbered `vMAJOR.MINOR.PATCH`. `MAJOR.MINOR` comes from the `VERSION` file; every push to `main` builds, tests and publishes the next patch release (v1.0.0, v1.0.1, ...). Every release is kept.

## Disclaimer

**Made by Claude, Anthropic's AI model, directed by MikeLBN.** MikeLBN decided what it should do and steered the changes; Claude wrote the code.

It is provided "as is", without warranty of any kind, express or implied, including but not limited to the warranties of merchantability, fitness for a particular purpose and noninfringement. In no event shall MikeLBN, or anyone else involved in making it, be liable for any claim, damages, loss of data or other liability arising from the software or from using it. You use it at your own risk. You are responsible for what you download and for having the right to download it.

It is not an official product of Anthropic, of the aria2 project, or of any company whose products it works with. Names and trademarks belong to their owners.

## Dependencies

- .NET Framework 4.8 (part of Windows) - Windows Forms, and System.Web.Extensions for reading aria2's JSON
- [aria2](https://github.com/aria2/aria2) 1.37.0, by Tatsuhiro Tsujikawa and contributors - the official Windows build, `aria2c.exe`, included in `dl.zip`. aria2 is free software under the **GNU General Public License, version 2 or later** (`aria2-COPYING.txt`), with the OpenSSL exception (`aria2-LICENSE.OpenSSL.txt`); its authors are in `aria2-AUTHORS.txt`. Its source code is attached to every dl release (`aria2-1.37.0-source.tar.xz`) and is at <https://github.com/aria2/aria2/releases/tag/release-1.37.0>. dl runs aria2c.exe as a separate program and does not change it
- Windows' own icon font (Segoe Fluent Icons / Segoe MDL2 Assets) and Segoe UI, part of Windows

## License

dl itself: [MIT](LICENSE). aria2: GPL-2.0-or-later, see above.
