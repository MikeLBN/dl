<p align="center"><img src="docs/img/icon.png" width="72" alt=""></p>

<h1 align="center">dl</h1>

<p align="center"><b>A download manager for Windows, built on aria2.</b><br>
A queue you can see and steer, a shelf to drop links on, magnet links and torrents, and a clean Windows 11 look.</p>

<p align="center">
  <a href="https://github.com/MikeLBN/dl/releases/latest/download/dl.zip"><b>Download dl.zip</b></a> &nbsp;·&nbsp;
  <a href="https://mikelbn.github.io/dl/">Website</a> &nbsp;·&nbsp;
  <a href="https://github.com/MikeLBN/dl/releases">All releases</a>
</p>

<p align="center"><img src="docs/img/downloads.png" width="640" alt="The dl downloads window: overall progress, a speed graph, the queue and the log"></p>

dl downloads with [aria2](https://aria2.github.io/) and shows it in one calm window: overall progress with a speed graph, a queue where every download has its own pause and x, a **shelf** to collect links on, and a small floating circle while you do something else.

It takes web and FTP links (http, https, ftp, sftp), **magnet links**, and **.torrent** and **.metalink** files. aria2 does the downloading - several connections per file, resuming, torrents. aria2 isn't included: dl uses the aria2c.exe you have, or downloads the official build for you (see [aria2](#aria2)).

## Highlights

- **A real queue** - running downloads first, then the waiting ones in order; pause, resume, cancel, retry or reorder each one
- **Stats when it's done** - every finished download says *Downloaded 2.11 GB in 43 s at 50.2 MB/s average*, and so does the whole queue
- **Drop shelf** - drag links in, paste them, or catch every link you copy, then download them all at once
- **Schedule for the night** - big downloads start at the time you choose (and pause in the morning if you like), so they don't take the connection while people use it
- **Magnet links and torrents** in the same queue, seeding optional
- **Floating progress widget** while you work in another app
- **Portable mode** - run it from any folder with its settings next to `dl.exe`, or install it per user (no admin rights)
- **Native and light** - C# on .NET Framework 4.8, which is part of Windows 10 and 11; a small zip, light and dark mode, no console windows
- **Command line** - `dl <link>` hands links to the dl that's already running

<p align="center"><img src="docs/img/shelf.png" width="420" alt="The shelf with links on it"> &nbsp; <img src="docs/img/settings.png" width="420" alt="Settings"></p>

## Install

1. Download `dl.zip` from **Releases** and unzip it.
2. Double-click **`dl.exe`**. The **Setup** window opens. Either choose **Use dl portable, from this folder** (see [Portable](#portable)), or pick the folder (default `%LOCALAPPDATA%\Programs\dl`) and what dl adds to Windows, then click **Install**:
   - **Magnet links** - clicking a magnet link in the browser hands it to dl (the browser may ask once which app to use). If another app had magnet links, dl remembers it and gives them back when you switch this off or uninstall
   - **.torrent and .metalink files** - dl shows up in *Open with* and in Settings > Apps > Default apps
   - **Start menu** - a **dl** entry
   - **Add dl to PATH** - type `dl <link>` in any new Command Prompt or PowerShell window (your user's PATH only)
   - **Installed apps** - dl shows up in Windows Settings > Apps, so it can be uninstalled from there

No admin rights needed - everything is per user.

The first time dl starts without aria2 it asks how to get it (see [aria2](#aria2)).

## Portable

Portable dl adds nothing to Windows and keeps everything in its own folder:

- `dl.ini` next to `dl.exe` - the settings
- `dl-data` next to it - the log, the shelf, and aria2's saved queue (and aria2's log)
- `aria2` next to it - aria2c.exe, if you let dl download it

dl is portable whenever `dl.ini` is next to `dl.exe`. **Use dl portable, from this folder** in Setup creates it; **Settings > Portable mode** switches it on or off later and moves the settings and the queue (dl restarts; running downloads continue). The folder has to be one dl can write to - not Program Files. A portable dl and an installed one can run side by side; each has its own downloads.

## aria2

dl doesn't include aria2. It looks for `aria2c.exe`, in this order:

1. the one chosen in **Settings > aria2** (a file, or a folder with aria2c.exe in it)
2. next to `dl.exe`
3. in the `aria2` folder dl downloads it to (next to `dl.exe`, or in dl's data folder when dl's folder is read-only)
4. on **PATH** - for example after `winget install aria2.aria2` or `scoop install aria2`. dl reads the PATH that Windows has now, so it finds aria2 installed a moment ago

When there's none, dl says so and offers:

- **Download aria2 from GitHub** - the official aria2 1.37.0 build for 64-bit Windows (2.4 MB) from <https://github.com/aria2/aria2/releases>. dl checks it against its known SHA-256 checksum before using it, and saves aria2c.exe with aria2's license files and a note saying where it came from
- **Choose aria2c.exe…** - one you already have
- **Look again** - after installing it yourself

The same choices are in **Settings > aria2** (**Browse...**, **Get from GitHub**). Saving another aria2 or new extra options restarts aria2; running downloads continue after a moment.

**Change what's installed:** dl > **Settings** > **Open Setup** (or `dl -setup`).
**Update:** `dl -update`, or **Check for updates** in Settings.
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
| **Schedule…** | download at night: choose when they start (say 01:00) and, if you like, when they pause (say 07:00) - what isn't finished carries on the next night |

Scheduled downloads wait in the queue as *Scheduled* (*Starts at 01:00, pauses at 07:00*). Closing the window leaves dl waiting in the background with its icon by the clock (click it for the downloads; right-click to start them now or quit), and the PC is kept from going to sleep until then (Settings > Keep the PC awake). Leave the PC on. Resuming a scheduled download by hand starts it now and takes it off the schedule. All scheduled downloads share one start and pause time.

The x on a row takes a link off; **Clear** empties the shelf. **Keep on top** keeps it above the browser while you collect. What's on the shelf is kept when you close it.

## The downloads window

- **Overall progress of the whole queue**: what's downloading, what waits and what's paused, so adding something steps the bar back. dl asks the servers of waiting downloads how big their files are before they start (the time left waits for that), and finished downloads stay counted after *Clear finished*. A failed or canceled download leaves its part unfilled; a skipped one and scheduled ones waiting for their time don't count; a magnet link counts once it has the torrent's details. Plus a **speed graph** that carries on from one download to the next, time left, taskbar progress, and the same total in the floating circle
- **The queue:** running downloads first, then the waiting ones in their order (*Next in line*, *2nd in line*…), then finished ones. Each row has its name, a thin colored bar, size, speed, time left and connections, and two buttons:
  - pause / resume, and **x** to cancel (the part that's already downloaded is deleted - a finished file never is)
  - finished: its stats (*Downloaded 2.11 GB in 43 s at 50.2 MB/s average*), show in folder, and x to take it off the list (the file stays). The time starts when data first comes in (not while a torrent looks for peers) and doesn't count paused time
  - failed: try again (it continues from what's there when the server allows it), and x
- **When the queue finishes**, the status line gives the total (*3 files downloaded: 6.20 GB in 2 min 05 s at 50.8 MB/s average*) and the average speed shows where the speed was
- **Right-click** a row: open, show in folder, pause, resume, try again, **move to the top / up / down / to the end of the queue**, copy link, cancel
- **Drop links on the window or press Ctrl+V** to download them straight away
- **Pause all / Resume all**, **Open folder**, **Settings**, **Clear finished**
- **Speed limit** right in the window: no limit, 256 KB/s … 50 MB/s, or **Custom…** to type your own (KB/s or MB/s). **Close when done**, **Keep on top**
- **The log** says what happened in plain words: added, downloaded (folder, size, time and average speed), failed and why (*The file wasn't found on the server*, *There isn't enough free disk space*…, with aria2's own message too)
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

- **Downloads** - folder (default: your Windows Downloads folder), downloads at once (1-10, default 3; the rest wait in the queue), connections per download (1-16, default 8), speed limit (presets or your own), what to do when a file with the same name exists (keep both - the new one becomes `file.1.ext` -, replace it, skip it, or **ask each time**: replace, keep both or skip, optionally for every such file until dl closes; a skipped download shows as *Skipped*, not failed), **IPv6** (automatic, always, or never - IPv4 only), continue unfinished downloads when dl starts, keep the PC awake while downloading
- **Torrents** - keep seeding after a torrent finishes (off: stop as soon as it's downloaded). With seeding on: stop at a share ratio, stop after a time (whichever comes first), and an upload speed limit (presets or your own)
- **Window** - theme (same as Windows, light, dark), close when done, keep on top, floating progress widget, what closing the window while downloading does
- **aria2** - which aria2c.exe dl uses (empty: find it), **Get from GitHub**, and extra aria2 options for every download (for example `--user-agent=...` or `--all-proxy=...`)
- **Portable** - keep everything next to dl.exe instead of in your user profile
- **Installation** - where dl is installed, and **Open Setup**

Settings, the log (`logs\yyyy-MM-dd.log`), aria2's log and the saved queue (`session.txt`) live in `%LOCALAPPDATA%\dl` - or, portable, in `dl.ini` and `dl-data` next to dl.exe.

## Connections

aria2 tries a broken or slow connection again (up to 8 tries, 5 seconds apart) before a download counts as failed. **IPv6** is automatic: when this PC has no IPv6 route, aria2 connects over IPv4 only; and if a download still fails because the server's network can't be reached (Windows: *A socket operation was attempted to an unreachable network*), dl switches aria2 to IPv4 and tries that download again by itself. Settings can make it always or never use IPv6.

Big files get their disk space reserved at once instead of being filled with zeros first, so a large download starts right away. **Torrents** start faster too: DHT keeps the peers it knew between runs (`dht.dat` in dl's data folder), peers on your local network and peer exchange are on, and a tracker that doesn't answer is given up on after 20 seconds. While a torrent can't start yet, its row says so: *Getting the torrent's details from peers*, *looking for peers*, or how many peers and seeders it has.

## Website

The one-page website at <https://mikelbn.github.io/dl/> is the `docs` folder, published with GitHub Pages by `.github/workflows/pages.yml`. The pictures come from the windows the tests draw.

## How it works

dl starts `aria2c.exe` hidden, with its JSON-RPC interface listening on 127.0.0.1 only, a random secret for each start, and `--stop-with-process` so aria2 never outlives dl. dl reads aria2's state twice a second and sends it what you click. aria2 saves its queue to `session.txt`, so unfinished downloads survive closing dl or restarting Windows.

## Build

`build.bat` builds `dl.exe` and the tests with `csc.exe` from .NET Framework; `build.bat test` also runs the tests.

GitHub Actions builds dl and runs the tests - they get aria2 from GitHub the same way dl does, then run real aria2 downloads from a small web server (queue order, pause, cancel, a missing file, the saved queue), install and uninstall, portable mode, finding aria2, and pictures of every window - and publishes `dl.zip` (dl.exe, this README and the license) as a new release.

## Versions

Releases are numbered `vMAJOR.MINOR.PATCH`. `MAJOR.MINOR` comes from the `VERSION` file; every push to `main` builds, tests and publishes the next patch release (v1.0.0, v1.0.1, ...). Every release is kept.

## Disclaimer

**Made by Claude, Anthropic's AI model, directed by MikeLBN.** MikeLBN decided what it should do and steered the changes; Claude wrote the code.

It is provided "as is", without warranty of any kind, express or implied, including but not limited to the warranties of merchantability, fitness for a particular purpose and noninfringement. In no event shall MikeLBN, or anyone else involved in making it, be liable for any claim, damages, loss of data or other liability arising from the software or from using it. You use it at your own risk. You are responsible for what you download and for having the right to download it.

It is not an official product of Anthropic, of the aria2 project, or of any company whose products it works with. Names and trademarks belong to their owners.

## Dependencies

- .NET Framework 4.8 (part of Windows) - Windows Forms, and System.Web.Extensions for reading aria2's JSON
- [aria2](https://github.com/aria2/aria2), by Tatsuhiro Tsujikawa and contributors - **needed, not included** (since v1.0.1). dl runs `aria2c.exe` as a separate program and does not change it. When you ask it to, dl downloads the official aria2 1.37.0 Windows build from aria2's GitHub releases, together with its license files. aria2 is free software under the GNU General Public License, version 2 or later, with the OpenSSL exception; its source code is at <https://github.com/aria2/aria2>
- [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) by Microsoft - the icons in dl and on its website. Only the icons dl uses are built in, as vector outlines (`src/FluentIcons.cs`, made by `tools/fluent-icons.py`). MIT License, notice below
- Segoe UI, part of Windows

## License

dl itself: [MIT](LICENSE). Fluent UI System Icons: MIT, Microsoft (notice below). aria2 (not part of dl): GPL-2.0-or-later.

### Fluent UI System Icons license

```
MIT License

Copyright (c) 2020 Microsoft Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
