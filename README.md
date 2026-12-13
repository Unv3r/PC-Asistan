# PC Asistan

**English** · [Türkçe](README.tr.md)

An all-in-one maintenance and analysis tool for Windows PCs, built with .NET 10 and WPF (dark theme).
It cleans up disk space, explains where the space and battery go, keeps an eye on the hardware and lets you undo what it changed.

The interface is available in **English** and **Turkish**. It follows the Windows display language by default; change it under *Automation & Settings > Language*.

<p align="center"><a href="https://github.com/Unv3r/PC-Asistan/releases/latest"><img src="https://img.shields.io/github/v/release/Unv3r/PC-Asistan?label=Download&style=for-the-badge&logo=windows&color=2f81f7" alt="Download"></a></p>

![PC Asistan](docs/screenshot.png)

## Download

From the [latest release](https://github.com/Unv3r/PC-Asistan/releases/latest), pick one:

| File | What it does |
|---|---|
| **PCAsistan-…-Setup.exe** (recommended) | Installs for your user account (no admin rights needed): Start menu shortcut, optional desktop shortcut, and an entry in *Settings > Apps* to uninstall it. Run a newer Setup to update. |
| **PCAsistan-…-win-x64.exe** | Portable: no installation, just double-click it. Keep it in a folder you like. |

Both are the same self-contained program; no .NET runtime is needed.

The files aren't code-signed, so Windows SmartScreen may say *“Windows protected your PC”* the first time. Click **More info > Run anyway**.

Settings and history are stored in `%LocalAppData%\PCAsistan`. Uninstalling asks whether to delete them too; for the portable version, delete the exe and that folder.

## Building from source

Requires Windows 10 / 11 (x64) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run -c Release
```

Build a self-contained single-file executable (as in the releases):

```powershell
dotnet publish -c Release -r win-x64 -o publish -p:PublishSingleFile=true --self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

## Using it

The app starts as a normal user. Use **Run as administrator** at the bottom left for the features that need it: cleaning system folders, disk temperature/wear, per-app network traffic, changing services and tasks, shrinking virtual disks, Lenovo fan mode and sensors, in-game FPS, restore points and detailed boot analysis.

Closing the window keeps the app running in the system tray (configurable). To quit, right-click the tray icon and choose **Exit**.

## Pages

Pages are grouped in the sidebar (Cleanup, Storage, Speed & Startup, Apps, Hardware & Battery, Security & Privacy, Network, System Repair, Personalization, Developer); click a group to open its pages below it. The search box above the menu (Ctrl+F) finds pages and individual settings.

| Page | What it does |
|---|---|
| Weekly Health | **Weekly health report**: speed, storage, hardware, security, stability and internet each scored out of 100, compared with last week, with the top things to do; a summary notification every Monday |
| Overview | **One-click maintenance** (junk files, broken shortcuts and entries, broken default apps and dead PATH folders in one list, shown before anything is done; riskier items only suggested); live CPU / RAM / network, drive usage and change, disk health, hardware info, suggestions |
| Hardware Health | Overall score; disks' remaining life, temperature, power-on hours and errors (SMART); battery capacity; devices with problems and one-click restart; blue screens, disk and hardware (WHEA) errors and unexpected shutdowns in the last 30 days; 7-day temperature summary; Windows Memory Diagnostic and its last result |
| Temperature and Hardware | CPU load and clock, per-thread load, ACPI and GPU temperatures, 2-minute charts, disk temperatures; real CPU temperature and fan speeds on Lenovo devices |
| Battery | Health, capacity loss, charge cycles, health history, 7-day charge chart; **charge limit** (Lenovo conservation mode), **power mode**, **trip charge** (100% once, the limit turns back on when unplugged) |
| Power and Sleep | Apps that drain the battery most, programs keeping the dedicated GPU awake, battery loss during sleep, wake history and wake-capable devices |
| Security and Drivers | Security score; antivirus, firewall, Windows Update, BitLocker, UAC, Secure Boot summary; restore points; installed drivers and driver updates |
| Why Is It Slow? | Live processor / memory / disk / temperature gauges; a few seconds of measuring find the cause of slowness (a program eating processor or memory, disk, heat and throttling, power mode, battery saver, startup programs, no restart for a long time, spinning disk) and fix it with one click; when it struggled in the last 24 hours; restart Windows Explorer |
| Performance History | Processor, memory, disk and temperature recorded in the background every 15 s: day × hour load heat map, processor/memory and temperature charts, when the PC struggled and which program caused it, programs that loaded it most (90 days, stays on this PC) |
| Boot Time | Recent boot durations and chart; in admin mode, what slows the boot down |
| Disk Space | How full each drive is, daily usage chart, weekly fill rate and **when it will be full**; where the space on the system drive goes (AppData, Windows, programs, hibernation file…); one-click safe cleanup; cleanup history |
| AppData | What fills the hidden AppData folder: each folder's owner program, its cache share (cleaned with one click), folders left behind by removed programs, links to the page that shrinks big ones (Docker, developer caches, AI models) |
| Storage Analysis | Scan a drive or folder: file type breakdown, folder list or **treemap**, largest files, extensions |
| Cleanup | Temporary files, caches, crash dumps, Windows Update leftovers, Recycle Bin |
| Unused Files | Large files not opened in a long time; recycle them or move them to another disk |
| Duplicate Files | Files with identical content (SHA-256); at least one copy of each group is always kept |
| Similar Photos | Near-duplicate photos (bursts, resized or recompressed copies); the highest resolution one is kept |
| Downloads | Installers of programs already installed, partial and duplicate downloads, old setups; sort into folders by type |
| Folder Growth | Which folders grew between scans (weekly automatic scan when idle); **most-written folders in the last 24 hours** (live) |
| Move to Another Drive | Moves large folders (Downloads, Android SDK, Gradle…) to another disk and leaves a link behind; moves WSL distributions; undoable |
| Backup | Daily incremental backup of chosen folders to another drive, keeping older versions of changed/deleted files |
| Virtual Disks (WSL) | Shrinks WSL and Docker .vhdx files (gives free space inside them back to Windows) |
| Developer Cleanup | node_modules, bin/obj, build, Library… in old projects; Gradle/npm/pip/NuGet caches, Android emulators |
| AI Models | Ollama, Hugging Face, LM Studio, GPT4All, Jan models and loose model files |
| Program Impact | What each program costs: space, processor load over the last 7 days, startup, use, crashes; advice with one click (remove from startup, uninstall, update) |
| Install Programs | **New PC setup**: tick popular programs (browsers, messaging, media, office, tools, games, runtimes) and they install one after another silently with winget; already installed ones are marked; install everything from an old PC's package |
| Programs | Installed programs by size and last use; uninstall |
| Games | Steam / Epic / GOG games, size, last played; play, uninstall, help moving to another drive |
| Updates | Programs with updates via winget; update selected or all in a visible console; **new PC package** (a script that installs your programs and VS Code extensions on a new computer) |
| Startup | Turn startup programs on and off |
| Services and Tasks | Startup type of non-Microsoft services, start/stop; enable/disable scheduled tasks |
| Install Tracker | Records what an installer writes to disk, which services/tasks/startup items and PATH entries it adds; finds and removes leftovers after uninstall |
| Ports | Listening TCP/UDP ports and the programs behind them; find and close the culprit of “port already in use” |
| Docker | Containers, images, disk usage; start/stop/remove and prune |
| Running Processes | Live CPU/memory usage, end task |
| Network Usage | Which program connects where; in admin mode per-app download/upload speed and totals |
| Internet and Wi-Fi | Signal, band and channel congestion, live latency/drop chart, connection details (local and public IP, gateway, DNS, provider), fastest DNS finder (one-click apply in admin mode), speed test with a live gauge, Wi-Fi band switch (2.4 / 5 GHz) |
| Wi-Fi Analyzer | Live signal meter, room-by-room signal measurements, channel map of nearby networks with the least crowded channel |
| Troubleshooter | Checks each link (PC → Wi-Fi → router → provider → internet → DNS) and shows where the problem is; latency under load (bufferbloat) grade; one-click repairs: clear DNS cache, renew IP, clear ARP, restart adapter, turn off proxy, reset Winsock/TCP-IP |
| Connection History | Background check every 10 s: uptime, every drop with its likely cause (home network or provider), day × hour quality heat map, latency chart, speed test history, report for your provider |
| Devices on My Network | Who is on your Wi-Fi: every device with maker, name and state; rename, wake-on-LAN, optional alert when a new device joins |
| Screen Time | Time spent per app; daily, hourly and 14-day charts (stored only on this PC); **focus mode** (blocks chosen apps/sites for a while) and **break reminders** (including the 20-20-20 eye rule) |
| Tweaks | The most common regedit changes as explained on/off switches (file extensions, classic right-click menu, Bing in Start search, ads and suggestions, Copilot, mouse acceleration, Game DVR, Fast Startup…); every change is backed up to a .reg file and undoable from Action History |
| Registry Leftovers | Finds keys left behind by uninstalled programs (settings keys with no trace of the program, broken Apps entries, broken program paths); conservative, every key is exported to a .reg file before deletion and can be restored from Action History |
| Broken Entries | Shortcuts, scheduled tasks, services, firewall rules and “Open with” entries that point to deleted programs, plus long-unused network profiles; everything is backed up and can be restored |
| Right-Click Menu | Lists items programs add to the right-click menu; turn them off and on (nothing is deleted) or remove broken ones |
| PATH & Environment Variables | Dead and duplicate PATH folders, variables pointing to deleted folders, and which copy of a command (python, node, git…) actually runs |
| Driver Store | Old driver packages left behind by updates and records of disconnected devices, removed with Windows' own pnputil |
| Windows Repair | Quick health check (component store, disk, update services, failed updates, clock) that suggests the right repair; one click with live output: DISM + SFC, check disk, reset Windows Update, icon cache, search index, print queue, clock sync, Store reset |
| Sound and Camera | Troubleshooter for **no sound, microphone not heard, camera won't open**: audio services, default speaker/microphone (one click to switch, e.g. away from an HDMI monitor), mute and volume, privacy switches, disabled devices, drivers; live microphone level test, test sound, which app is using the camera now |
| Display | Troubleshooter for **monitor stuck at 60 Hz, blurry text, second screen not detected, black or flickering screen**: refresh rate and resolution vs what the monitor supports (one click to fix, reverts by itself if the picture is gone), missing or old graphics driver, scaling, ClearType, HDR, duplicate/extend, graphics driver reset; dead pixel and motion tests |
| Printers | Spooler, offline printers, stuck queue, virtual printer set as default, Windows changing the default printer, unreachable network printers; set default, test page, clear queue |
| Bluetooth and USB | Adapter, service, Bluetooth switched off, power saving that drops headphones and mice, “USB device not recognized” (code 43) and other device errors; paired devices with unpair/re-pair |
| Locked Files | **“File is open in another program”**: finds which program holds a file or folder, closes it (or restarts Explorer), deletes it now or at the next restart; safely ejects a USB drive that “is in use” |
| Windows Update | Status, failed updates with plain-language error codes and the page that fixes them; pause 1–5 weeks, active hours, **no automatic restart while signed in**, no driver updates; update history, remove an update, hide an update so it doesn't install |
| File Recovery | Where a deleted file usually still is (Recycle Bin, Action History, previous versions, cloud bins), then Microsoft's free **Windows File Recovery** with a simple form instead of its command line (drive, file type or name, destination, regular or extensive) |
| Problem History | The last 30 days of crashes, freezes, unexpected shutdowns, blue screens, disk and hardware errors from the event logs, in plain language with what to do; 30-day timeline |
| Hidden Space Usage | Restore point storage (with a size limit), component store cleanup (DISM), orphaned files in C:\Windows\Installer (moved, not deleted), search index and large system files |
| App Permissions | Which apps used the camera, microphone, location and screen capture, and when; turn off Store apps' access, clear records of removed programs |
| Browser Extensions | Extensions of Chrome, Edge, Brave, Vivaldi and Firefox in one list, with their permissions and a risk level |
| Old User Profiles | Profiles left behind by deleted accounts and ownerless folders in C:\Users, with their size |
| Battery Drain in Sleep | How much battery each sleep used per hour, with a verdict; one click to hibernate after 3 hours of sleep on battery |
| Default Apps | What opens each common file type and link, broken defaults left by removed programs, and changes since the last scan |
| Notifications | Which apps send the most notifications; silence them with one click (undoable) |
| Fonts | Broken font registrations, duplicate copies and unregistered font files; removed fonts are backed up and can be restored |
| Automation & Settings | Language, tray behavior, start with Windows, **automatic warnings** (a drive about to fill, a failing disk, a program wearing the PC out, failing updates, blue screens and hardware errors, a new device problem, protection turned off; clicking opens the page that fixes it), low disk warning, **sudden disk fill alarm**, weekly automatic cleanup, game mode, **automatic power profiles**, mini monitor window, phone notifications and **phone commands** (with a PIN: status, clean, backup, lock, sleep, shut down) |
| Create Report | Collects the PC's state in a single HTML report |
| Action History | Every change made; undo the undoable ones in one click |

## Safety

- Personal files go to the Recycle Bin and can be restored from **Action History**.
- Startup, service and task changes can also be undone from the history.
- Sections that delete permanently (developer caches, models, cleanup) always ask first.
- Updates run in a visible console; you answer license and permission prompts yourself.
- Moving a folder copies and verifies it first and only then deletes the original; it can be moved back from Action History.
- Phone notifications are only sent when explicitly enabled, only to the server you choose; the topic name is random and the computer name is not sent.
- Phone commands only run with a PIN, commands older than 5 minutes are ignored, and every command is logged in Action History.
- Focus mode's site blocking adds a marked section to the hosts file and removes it when the time is up (admin required).
- The weekly automatic cleanup only cleans items marked “safe” (Windows Task Scheduler: *PC Asistan Haftalik Temizlik*).
- Data is kept in `%LocalAppData%\PCAsistan` (settings, action history, disk usage history, screen time, folder snapshots, photo hash cache, install tracker records). There is no telemetry; the app only goes online for the features you use (speed test, DNS test, winget, phone notifications).

## Translations

Source strings are Turkish and double as lookup keys:

- In C#, user-facing text goes through `Tr("…")`, or `Trf("… {0}", value)` for formatted text.
- Text written in XAML is translated automatically when windows and pages load.
- Translations live in [`Lang/en.json`](Lang/en.json) as `{ "Turkish source": "translation" }` and are embedded in the executable.

To add a language, create `Lang/<code>.json` with the same keys and add the language to `Loc.Languages` in [`Core/Loc.cs`](Core/Loc.cs).
Run with `--lang=<code>` (e.g. `--lang=en`) to try a language without changing the setting.

## License

[MIT](LICENSE)
