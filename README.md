# 🧹 CS2 Cache Cleaner

![C#](https://img.shields.io/badge/C%23-.NET%2010-512BD4?style=flat-square&logo=dotnet&logoColor=white) ![WPF](https://img.shields.io/badge/UI-WPF-5FD68A?style=flat-square) ![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=flat-square&logo=windows&logoColor=white) ![License](https://img.shields.io/badge/license-GPL--3.0-blue?style=flat-square) ![Counter-Strike 2](https://img.shields.io/badge/Counter--Strike%202-shader%20cache-F5A623?style=flat-square&logo=counterstrike&logoColor=white) ![Google Drive](https://img.shields.io/badge/Google%20Drive-userdata%20backup-4285F4?style=flat-square&logo=googledrive&logoColor=white) ![NVIDIA](https://img.shields.io/badge/NVIDIA-Profile%20Inspector-76B900?style=flat-square&logo=nvidia&logoColor=white)

**RNX Cache Cleaner Pro** frees disk space and gets rid of the stutter that builds up on a gaming PC. It wipes Windows temp files, caches and logs, clears the **CS2 shader cache** and the GPU driver cache, trims the SSD, applies a CS2-optimized **NVIDIA profile** and your mouse settings, and backs up your **Steam game configs to Google Drive** — one click, no digging through Windows settings.

Since **v5** it is a real Windows app: a single `.exe` with a graphical interface, an MSI installer and automatic updates. 🚀

---

## ⚡ Quick start

1. ⬇️ Go to [**Releases**](https://github.com/Ren0X1/CS2-Cache-Cleaner/releases/latest) and download **`RNX_Cache_Cleaner_<version>.msi`** (recommended) or the portable **`RNX_Cache_Cleaner.exe`**.
2. 🖱️ Install it (per-user, no admin needed to install). It opens by itself at the end and asks for administrator rights, which the cleanup needs.
3. 🧽 Pick **Quick**, **Full** or **Everything** and watch the progress live.
4. 🔁 When it finishes it tells you how much space was freed and recommends a restart.

No .NET install required: everything is bundled in the `.exe`.

> ⚠️ The installer is not code-signed yet, so Windows SmartScreen may warn the first time: **More info → Run anyway**.

---

## 🖥️ The app

| Section | What it does |
|---------|--------------|
| **Cleanup** | Three one-click modes: **Quick** (7 areas), **Full** (17 areas + SSD TRIM + NVIDIA profile) and **Everything** (Full + shader cache + mouse config + NVIDIA). Also the Google Drive backup switch and desktop shortcut buttons |
| **Custom** | Tick exactly what you want from the 18 areas and the 3 CS2 modules. Your selection is remembered |
| **CS2 modules** | Shader cache, mouse config (`raton.reg`) and NVIDIA CS2 profile one by one, plus a button to open NVIDIA Profile Inspector |
| **Backup** | Google Drive sign-in, folder, size limit and excluded folders. *Back up now* button |
| **History** | Chart of the space freed by each run, totals and a table of every run |
| **Log** | Detailed log of the last run |

While a cleanup runs you see every step with its status (`[ OK ]`, `[WARN]`, `[FAIL]`), a live log and the space freed so far. You can cancel at any time.

---

## 🛡️ Valve server blocker (CS2)

Don't want to play on Madrid, Paris or any other location? The **Servers** tab lists every Valve server location CS2 matchmaking uses, with its region, number of IPs, live ping and status, and a switch to block or allow each one.

- 📡 **Live list**: locations and IPs come straight from Steam's official API (`ISteamApps/GetSDRConfig`, app 730), the same source used by [CS2 Server Picker](https://github.com/FN-FAL113/cs2-server-picker) and [Server Picker X](https://github.com/FN-FAL113/server-picker-x). A copy is saved so it also works offline. Perfect World (China) locations are left out.
- 🧱 **Windows Firewall rules**: blocking a location creates one outbound block rule named `RNX_SDR_<code>` (for example `RNX_SDR_mad`) in the group *RNX Cache Cleaner*, with all of that location's IPs. Unblocking deletes it. CS2 then can't reach those relays and matchmaking skips them.
- ✅ **Status read from the firewall**: Blocked / Allowed is always taken from the rules that actually exist, not from a file, so it stays correct even if you edit the firewall by hand.
- 🔄 **Self-updating rules**: if Valve changes the IPs of a location you blocked, its rule is rebuilt the next time you open the tab.
- 🧹 **Unblock all** removes only the rules created by RNX Cache Cleaner; your other firewall rules are never touched.
- ⚡ **Quick setup**: keep only the 3, 5 or 10 best locations by ping (the app opens them all for a moment to measure, then asks before applying), or play only in one region.

Changes apply to your next matchmaking search.

---

## 🌍 Languages, colors and appearance

Besides the built-in palettes you can pick a **custom color** (color picker or hex code, with live preview); RNX adjusts its shade automatically for light and dark mode.

On first launch you choose your **language** (English by default, Spanish, Russian, German, French or Chinese), your **color** (Amber by default, Cobalt, Signal orange, Raspberry, Ocean or Graphite) and the **appearance**: Light, Dark or **System**, which follows Windows' light/dark mode live. All three can be changed later from the buttons at the bottom of the sidebar. Everything is translated, including the log.

---

## 🤖 Command-line modes / shortcuts

The same modes as the old `.bat` still work as arguments. With an argument the app runs straight away, shows the progress and closes by itself when done:

```bat
RNX_Cache_Cleaner.exe              :: graphical interface
RNX_Cache_Cleaner.exe /rapida      :: quick cleanup
RNX_Cache_Cleaner.exe /completa    :: full cleanup + TRIM + NVIDIA profile
RNX_Cache_Cleaner.exe /todo        :: full + shader cache + mouse + NVIDIA + power plan + network + OEM, no questions
RNX_Cache_Cleaner.exe /nobackup    :: same as /todo but without the Drive backup
RNX_Cache_Cleaner.exe /shader      :: shader cache only
RNX_Cache_Cleaner.exe /raton       :: mouse config only
RNX_Cache_Cleaner.exe /nvidia      :: NVIDIA CS2 profile only
RNX_Cache_Cleaner.exe /energia     :: RNX Performance power plan only
RNX_Cache_Cleaner.exe /red         :: network only (DNS 1.1.1.1 + 8.8.8.8, TCP auto-tuning)
RNX_Cache_Cleaner.exe /oem         :: RNX OEM information only
RNX_Cache_Cleaner.exe /backup      :: Steam backup to Google Drive only
```

The app can create a **/nobackup** shortcut on your desktop (CS2 modules tab). For other modes, add the argument to a shortcut's target yourself.

---

## ☁️ Steam config backup → Google Drive

With the backup switch **ON**, every cleanup (except `/nobackup`) first saves the whole Steam `userdata` folder — the configs of **all your games**, CS2 included — into one ZIP per Steam account, and uploads it to a **"RNX Cache Cleaner Backups"** folder in your Google Drive.

- 🔐 The first time, your browser opens to sign in with Google. The app only gets the **`drive.file`** permission: it can only see the files it created itself, never the rest of your Drive. The sign-in is remembered and renews itself.
- 🗂️ **One subfolder per day** (`RNX Cache Cleaner Backups\2026-11-17\<SteamID>.zip`), each one a full snapshot. Only the **current and the previous day** are kept: when a third day is created, the oldest folder goes to the Drive trash (recoverable for 30 days). Backing up again the same day updates that day's folder.
- ⚡ Nothing is re-uploaded if your configs did not change, and unchanged accounts are copied inside Drive instead of uploaded again.
- 🚫 Screenshots (`760`), clips (`gamerecordings`), rebuildable caches and files bigger than the size limit (500 MB by default) are skipped. All of that can be changed in the **Backup** tab.
- 💾 A local copy of the ZIPs is kept in `%LOCALAPPDATA%\RNX Cache Cleaner\backups`.

---

## 🔄 Automatic updates

On startup the app checks the latest GitHub release. When there is a newer version you get a notice with **Update**: it downloads the new MSI (checking size and SHA-256), installs it silently and reopens itself. The portable `.exe` replaces itself instead.

Your settings, Google sign-in, history and backups live in `%LOCALAPPDATA%\RNX Cache Cleaner`, outside the program folder, so updates and reinstalls never touch them.

---

## 🧽 What gets cleaned

| # | Area | What it clears | Quick | Full |
|---|------|----------------|:-----:|:----:|
| 1 | **Windows Temp** | `C:\Windows\Temp` | ✅ | ✅ |
| 2 | **User Temp** | `%TEMP%` | ✅ | ✅ |
| 3 | **Prefetch** | `C:\Windows\Prefetch` | ✅ | ✅ |
| 4 | **Recent files** | Loose shortcuts in `Recent` (Explorer pinned items are kept) | ✅ | ✅ |
| 5 | **Print queue** | `spool\PRINTERS` (restarts the spooler) | | ✅ |
| 6 | **DNS cache** | `ipconfig /flushdns` | ✅ | ✅ |
| 7 | **Windows Update** | `SoftwareDistribution\Download` (restarts the services) | | ✅ |
| 8 | **Thumbnails** | `thumbcache_*.db` (restarts Explorer) | | ✅ |
| 9 | **Icon cache** | `IconCache.db`, `iconcache_*.db` | | ✅ |
| 10 | **Microsoft Store** | `wsreset` (the Store window it opens is closed automatically) | | ✅ |
| 11 | **Delivery Optimization** | Windows Update P2P cache | | ✅ |
| 12 | **Memory dumps** | `Minidump`, `MEMORY.DMP`, CBS logs, WER reports | | ✅ |
| 13 | **Font cache** | `FontCache*.dat`, `FNTCACHE.DAT` | | ✅ |
| 14 | **Recycle Bin** | All drives | | ✅ |
| 15 | **Event logs** | Every event log + Windows/Panther/DISM logs | ✅ | ✅ |
| 16 | **GPU driver cache** | NVIDIA / AMD / Intel shader caches | ✅ | ✅ |
| 17 | **Discord cache** | Closes Discord and clears its cache | | |
| 18 | **SSD optimization** | `defrag X: /L` on every fixed drive (TRIM) | | ✅ |

### 🎮 CS2 modules

- **Shader cache** — found automatically in **every Steam library** (`libraryfolders.vdf`), on any drive. You can also set the folder by hand.
- **Mouse config** — imports the bundled `raton.reg`, which is **Windows' default mouse configuration** (stock speed, Enhance pointer precision and default curves), or your own `.reg`.
- **NVIDIA CS2 profile** — silently imports the bundled **RNX Performance** profile, optimized for CS2, with NVIDIA Profile Inspector (only with an NVIDIA GPU). The profile is fixed and can't be swapped.
- **RNX Performance power plan** — imports and activates a power plan tuned for maximum performance and minimum latency in games. It always uses the same ID, so it never duplicates: if it already exists it's just activated. If Windows rejects the full `.pow` import (it's all-or-nothing and fails when a single setting isn't supported on that PC), the plan is built setting by setting and unsupported settings are skipped and logged.

- **Network** — sets DNS **1.1.1.1** (Cloudflare) and **8.8.8.8** (Google) on the connected physical network adapters and TCP auto-tuning to `normal`. IPv6 is not touched.
- **RNX OEM information** — Manufacturer *RNX*, Model **RNX + 5 digits** (generated from the PC's own ID, always the same on that PC, e.g. `RNX 84805`), support hours, Discord, GitHub link and the RNX logo (`C:\ProgramData\RNX\logo.bmp`). Shown in Settings → System → About.

**Everything** (`/todo` and `/nobackup`) runs all of them: shader cache, mouse config, NVIDIA profile, power plan, network and OEM information. **Custom** has a card for each one too.

### 🔧 Repairs (Windows → Maintenance, by hand only)

In **Windows → Maintenance → Repairs**. These are never run by Everything:

- **Old and faulty devices** — like Driver Booster: removes devices Windows remembers but that are no longer connected (with `pnputil /remove-device`) and restarts connected devices that report an error. **Shows the full list before doing anything.** Drivers are kept, so anything you plug back in reinstalls by itself (it only loses settings saved for that device). System, CPU, firmware and TPM entries are never touched. A restore point is created first if enabled.
- **Fix Microsoft Store (AtlasOS)** — runs AtlasOS's `fixStoreIssues.cmd` (bundled unchanged) for when the Store or apps won't install or update: it rebuilds the app deployment database and removes Gaming Services. Only enabled on AtlasOS.

### 🖥️ CS2 video settings

The **CS2 video** tab edits `Steam\userdata\<account>\730\local\cfg\cs2_video.txt` **before you launch the game**, in plain words instead of CS2's internal names:

- **RNX's full CS2 config**: one button copies Ren0X1's binds, sensitivity, crosshair, game options and video settings into the chosen account (your in-game name is kept; nothing tied to his Steam account or inventory is copied). Your own config is saved first and **Restore mine** puts it back. CS2 is closed first if it's open.
- **Quick choice**: *Maximum FPS*, *Balanced* and *Best looking*.
- **Screen**: resolution and Hz (read from your monitor), 4:3 / 16:9 / 16:10, full screen / borderless / window, V-Sync.
- **Image quality**: shadows, moving shadows, textures, texture sharpness, lighting detail, effects, corner shading, HDR, anti-aliasing, FSR and NVIDIA Reflex — each with a one-line explanation.
- **Lock switch**: marks the file **read-only** so CS2 never overwrites it. While locked the form is disabled; unlock it to edit. **Every change is saved straight away**, keeping the rest of the file exactly as it was. The first change makes a backup (`cs2_video.txt.rnxbak`).
- Several Steam accounts on the PC? Pick which one at the top.

### 📈 Performance history and disk health

- **Performance history** (HUD tab) — with the HUD enabled (even hidden), every game session of 1 minute or more is saved with average FPS, 1 % / 0.1 % lows and maximum temperatures. A chart per game (average FPS bars and a 1 % low line) and a table of the latest sessions show whether a new driver or setting made a difference.
- **Disk health** (Windows → Maintenance → Support) — what Windows knows about each disk: health, SSD wear, temperature, power-on hours, uncorrected errors and free space. It's checked automatically once a day; problems are shown inside the app with a badge in the menu, never as Windows notifications.

### 🧱 Firewall cleanup and PC report

In **Windows → Maintenance**:

- **Firewall rule cleanup** — programs and games leave Windows Firewall rules behind when they're uninstalled or moved. **Scan** lists orphaned rules (the program no longer exists) and exact duplicates; you choose which to remove. A full copy of the firewall is exported first and **Restore copy** brings it back exactly. Windows and RNX rules are never touched.
- **PC report** — builds an anonymous summary (hardware, Windows, drivers, disks, network, RNX settings and recent errors), saves it to the desktop and copies it to the clipboard to paste into Discord. User name, PC name, IP and MAC addresses are removed.

### 🕒 Custom taskbar clock

**Style → Taskbar clock** replaces the Windows clock with RNX's: two lines with any time/date format and variables for CPU, GPU, temperatures, VRAM, RAM and network speed, templates, font, size, color and bold, with a live preview. Nothing is injected into Windows: the native clock is hidden with its official *Show time and date in the system tray* setting and RNX draws its clock just left of the tray icons. Clicking it opens the Windows calendar; it hides in fullscreen games; and the Windows clock always comes back when the option is turned off or RNX is closed. Inspired by *Taskbar Clock Customization* for Windhawk by m417z (GPL-3.0), implemented independently.

### 🎮 Open NAT for older Call of Duty games

**Windows → Maintenance → Online compatibility → Open port** opens port **3074 TCP + UDP** in the Windows Firewall and on the router through UPnP, so older Call of Duty titles such as **Black Ops II (T6)** don't get Strict or Moderate NAT (long searches, empty lobbies, no hosting). It never duplicates firewall rules, re-points the router mapping if your PC's IP changed and shows whether the port is open in the firewall and on the router. If the router has UPnP disabled, only the firewall is configured and the card tells you. **Close port** removes only RNX's rules and mappings.

### 🔧 PC drivers

**Windows → Drivers → PC drivers** works like Driver Booster: it reads every device and its driver and shows **Outdated drivers**, **Game components** and **Up to date**. Drivers come only from official, signed sources — **Windows Update** and the **Microsoft Update Catalog** (searched by hardware ID, installed with Windows' own `pnputil`, which only applies a driver that matches the device) — and game components (Java, Visual C++, .NET, DirectX, GameInput…) are updated with **winget**. A restore point is created first if enabled. **NVIDIA drivers are excluded**: they're handled in **Windows → NVIDIA driver**.

### 🔑 Activation

The first time RNX opens on a PC it asks for a **6-digit activation code** (contact: Discord **ren0x1**). Each code is valid for one minute only. Once activated, the PC stays activated; nothing runs (window, command-line modes, scheduled cleanup or tray) until it is.

### 📊 Performance HUD

The **HUD** tab shows an overlay with **FPS, average, 1 % and 0.1 % lows, frametime graph, CPU, GPU and RAM** (load, clocks, temperatures, VRAM). It's a separate window — **nothing is injected into the game**, so it's anti-cheat safe. Six designs (Classic, RNX panel, Mixed, Line, Esports, Dials), six positions or a free position (unlock and drag), size, background opacity, rows to show and a **show/hide key** that works in game. It's visible in borderless and in Windows 11 fullscreen. CPU temperature and clock need the free, signed **PawnIO** driver, which RNX can download (signature checked) and open for you.

### 🟩 NVIDIA driver

The **NVIDIA driver** tab (Windows → Drivers) (NVIDIA cards only) updates the graphics driver **without the NVIDIA App**, like NVCleanstall:

- Shows your installed version and the latest **Game Ready** or **Studio** drivers from NVIDIA's official service, in a drop-down with date and size. A **New** badge in the menu and a notice in the tab tell you when you're behind (checked at start and every 12 h, only inside the app).
- **Download and prepare** gets the official installer from nvidia.com and unpacks it; then choose the components (**Recommended**: driver, PhysX, HD Audio, Control Panel, runtimes; **Minimal**: driver only). **Telemetry, the NVIDIA App and installer ads are always removed.**
- **Install** runs it straight away with only NVIDIA's progress bar (optional **clean installation**); the HUD and Digital Vibrance pause while the driver is replaced. **Save clean package** keeps it for later or for another PC. You can also use an installer you already have.
- Downloads are deleted after installing and when RNX opens or closes.

### 🪟 Windows optimization

The **Windows** drop-down has four tabs:

- **Optimization** — 40 performance, GPU (NVIDIA / AMD / Intel), privacy and telemetry, AI (Recall, Copilot), user-experience and service settings, each with its risk level: **Safe**, **Moderate** or **Risky**. The state is read from the system (applied / not applied), the ones you apply are saved in your RNX settings, and **every setting applied from RNX can be undone exactly** (the previous value of every change is saved). **Apply all safe settings** does them in one go (with a restore point if enabled).
- **Apps** — Microsoft Store apps classified as safe to remove, use caution or other; select and uninstall.
- **Startup** — enable or disable programs that start with Windows, reversibly, like Task Manager.
- **Tasks** — enable or disable third-party scheduled tasks. Windows and RNX tasks are never listed.

### 🖥️ Custom Resolution

The **Custom Resolution** tab adds scaled resolutions to your graphics card (e.g. **1352×1080** stretched) for NVIDIA and AMD, removes them or goes back to the driver's list. A restart is recommended afterwards (button included). Same approach as ToastyX's [Scaled Resolution Editor](https://monitortests.com/scaled-resolution-editor) (written from scratch, compatible with what SRE saves).

### 🎨 Digital Vibrance

Like **vibranceGUI**, built in: when a game from your list is in front, its colors get more saturated, and optionally its resolution changes. When you leave it, Windows goes back to its normal color and resolution.

- **NVIDIA** (NVAPI, 50–100 %) and **AMD** (ADL saturation, 0–300 %, like vibranceGUI).
- **Windows color** level, **main monitor only** option, and a list of games with icon, color % and optional resolution. Add a game from the programs that are open, or pick its `.exe`.
- **Import from vibranceGUI** brings your games and levels in one click. If vibranceGUI is also open, the app warns you, since both would fight, and can close it.
- It's **always active while RNX is open**. Like vibranceGUI, **closing the window (X) keeps RNX in the tray** next to the clock (right-click → Exit); minimizing works as usual. Exiting RNX restores the normal color.
- **Settings → Start with Windows in the background** starts RNX hidden in the tray when you sign in, with admin rights and no UAC prompt.

### ☁️ Your RNX settings travel with you

Every Drive backup also saves your RNX settings (`rnx_settings.json` in the backup folder): language, colors, Custom selection, backup options, CS2 font size and **Digital Vibrance with your games**. On a new PC, connect Google and press **Backup → Restore my RNX settings**. Things tied to a PC (paths, power plan, scheduled tasks) are not included.

### ⬇️ Downloads (Prism)

**Tools → Downloads** replaces Internet Download Manager with [Prism](https://github.com/FortoGraphy/prism-download-manager), a free, open-source download manager: up to 32 connections per file, resume after a dropped connection, YouTube and 1,800 more sites (MP4 or MP3), torrents and queues.

- **Install from RNX:** the official installer from GitHub, with its SHA256 fingerprint checked against the release's `SHA256SUMS.txt`, installed for your user without administrator rights. Prism updates itself; RNX also shows when a new version is out and can update it.
- **Browser extension:** RNX shows, browser by browser (Chrome, Edge, Brave, Vivaldi, Opera, Firefox), whether the Prism extension is added, and opens its store page in that browser with one click.
- **Downloads inside RNX:** paste a link (file, video, magnet or `.torrent`), choose the video quality and folder, watch speed and progress, pause, resume, open and set a speed limit. For this, Prism needs one permission that only you can give: **Prism → Settings → MCP & CLI → Let AI agents and scripts use Prism**. RNX shows the steps and never turns it on by itself.
- **Internet Download Manager:** if it is still installed, or a browser still has its extension, RNX tells you to disable it so they don't fight over downloads, and can open IDM's own uninstaller.
- **Start, stop and start with Windows:** RNX never opens Prism by itself. Buttons to start and stop it (stopping pauses the downloads first), and a switch to choose whether it starts with Windows, which works the same way as Task Manager does.
- Prism always runs as your normal user, never as administrator. Your settings here (quality, folder, speed limit) are saved in the RNX settings backup.

### 🔤 CS2 font manager

The **CS2 fonts** tab changes the font of the whole CS2 interface, **the way that actually works in CS2**: the font goes in `game\csgo\panorama\fonts` together with a `fonts.conf` that redirects every Stratum2 variant (plus Arial, Times, Courier and notosans) to it. The original game has no `fonts.conf` there, so nothing from Valve is modified.

- **RNX font** (Bebas Neue) with one click, or **any font installed on your PC** (search and live preview, 80 per page), or a `.ttf`/`.otf` file.
- **Size** 85–110 % (95 % by default).
- **Back to the original** removes the `fonts.conf` and the added font. Valve's fonts are never touched. CS2 is closed first if it's open.

### ⚙️ Settings: your own files

In **Settings** each user can use their own mouse **`.reg`** instead of Windows' default one:

- **Export my mouse** saves your current Windows mouse settings (`HKCU\Control Panel\Mouse`) to a `.reg` and uses it from then on — one click to make your own setup the one the app applies.
- **Choose file…** loads any `.reg` you already have.
- **Use default** goes back to Windows' default mouse configuration.

The CS2 mouse module, Full and Everything all use the chosen file. If it disappears, the bundled one is used and the log says so.

### 🧯 Safety: restore point and undo

- **Restore point** — before **Full** and **Everything** the app creates a Windows restore point (Settings → Safety, on by default). Windows only allows one every 24 hours; if there's a recent one, that one is kept. If System Protection is off on `C:`, the log says so.
- **Undo** — the first time RNX applies the mouse settings, the NVIDIA profile, the power plan, the network settings or the OEM information, what you had before is saved (for NVIDIA, the driver's profile database). **CS2 modules → Undo** puts it back.
- **CS2 open** — if CS2 is running when you clean the shader cache or apply the NVIDIA profile, the app asks to close it first.
- **Current state** — the CS2 modules tab shows the active power plan, whether your mouse settings match the `.reg` the app uses, the shader cache size and when the NVIDIA profile was last applied.

### ⏰ Scheduled cleanup

**Settings → Scheduled cleanup** creates a Windows Task Scheduler task (`RNX Cache Cleaner - Scheduled cleanup`) that runs Quick, Full or Everything **at sign-in** (3 minutes later), **daily** or **weekly** (Sundays) at 12:00. If the PC was off, it runs as soon as it's on. It starts minimized, asks nothing, skips the run if CS2 is open and shows a Windows notification when it's done. **Off** deletes the task.

Profile Inspector, the RNX Performance `.nip` and `.pow`, and `raton.reg` ship **inside the `.exe`** — nothing to download separately.

---

## 📦 Requirements

- 🪟 **Windows 10 or 11**, 64-bit
- 🔑 Administrator rights (asked when the app opens)
- 🎮 Steam (only for the shader cache and backup)
- 🟩 NVIDIA GPU (only for the NVIDIA module)
- ☁️ A Google account (only for the Drive backup)

## 🗂️ Where things are stored

| Path | Content |
|------|---------|
| `%LOCALAPPDATA%\Programs\RNX Cache Cleaner` | The program (MSI install) |
| `%LOCALAPPDATA%\RNX Cache Cleaner\settings.json` | Your settings |
| `%LOCALAPPDATA%\RNX Cache Cleaner\RNX_Cleaner.log` | Log of the last run |
| `%LOCALAPPDATA%\RNX Cache Cleaner\history.json` | Cleanup history |
| `%LOCALAPPDATA%\RNX Cache Cleaner\google\` | Google Drive sign-in token |
| `%LOCALAPPDATA%\RNX Cache Cleaner\backups\` | Local copy of the backup ZIPs |
| `%LOCALAPPDATA%\RNX Cache Cleaner\tools\` | Profile Inspector, `.nip`, `.reg` and the Store fix, extracted when used |
| `%LOCALAPPDATA%\RNX Cache Cleaner\undo\` | What Undo puts back (mouse, power plan, NVIDIA, DNS, OEM) |
| `C:\ProgramData\RNX\logo.bmp` | OEM logo |

---

## 🛠️ Building from source

```bash
dotnet publish src/RnxCleaner/RnxCleaner.csproj -c Release -o dist
dotnet build installer/RnxCleaner.Installer.wixproj -c Release -p:Version=5.0.0
```

Needs the **.NET 10 SDK**; the MSI uses WiX Toolset 5 (restored automatically from NuGet). For Google Drive, put your OAuth client (*Desktop app* type) at `src/RnxCleaner/Assets/google_client.json` — it is git-ignored. Releases are built by GitHub Actions, which reads it from the `GOOGLE_CLIENT_JSON` secret.

---

## ⚠️ Safety notes

- Deleted files **cannot** be recovered.
- Clearing event logs makes later troubleshooting harder.
- The Discord area closes Discord; the thumbnails area restarts Explorer.
- The mouse and NVIDIA modules write to the registry / driver profiles. The NVIDIA profile only affects CS2; the mouse one is global.
- Close CS2 and Steam before clearing the shader cache.

---

## 🙏 Credits

- [NVIDIA Profile Inspector](https://github.com/Orbmu2k/nvidiaProfileInspector) by Orbmu2k (bundled).
- Custom resolutions use the same registry approach as [Scaled Resolution Editor](https://monitortests.com/scaled-resolution-editor) by ToastyX.
- Apps for Spotify: [spicetify-apps](https://github.com/Pithaya/spicetify-apps) by Pithaya, downloaded from its [distribution repository](https://github.com/Pithaya/spicetify-apps-dist).
- Steam achievements: based on how [Steam Achievement Manager](https://github.com/gibbed/SteamAchievementManager) by gibbed works (zlib). Steam trading cards: based on how [Idle Master Extended](https://github.com/SebastianLy/idle_master_extended_fix) works. Both are rewritten in RNX; no code or executable from them is included.
- Download manager: [Prism](https://github.com/FortoGraphy/prism-download-manager) by Jan Sechovec and contributors (MIT), installed from its official release (SHA256 checked) and controlled through its own command-line helper. No code from it is included in RNX.
- P2P network: [EasyTier](https://github.com/EasyTier/EasyTier) (LGPL-3.0), downloaded from its official release the first time it is used.
- **Bebas Neue** font by Dharma Type, under the SIL Open Font License 1.1 (bundled).
- Digital Vibrance works like [vibranceGUI](https://github.com/juv/vibranceGUI) by juv (rewritten from scratch).
- Microsoft Store fix: `fixStoreIssues.cmd` from [AtlasOS](https://github.com/Atlas-OS/Atlas) (bundled unchanged).
- Windows optimization: selection and risk classification based on [optimizerDuck](https://github.com/itsfatduck/optimizerDuck) by itsfatduck (GPL-3.0), implemented independently in RNX.
- NVIDIA driver: idea from NVCleanstall by TechPowerUp; driver lookup like [TinyNvidiaUpdateChecker](https://github.com/HawaiiBeach/TinyNvidiaUpdateChecker); GPU ids from [nvidia-data](https://github.com/ZenitH-AT/nvidia-data); unpacked with [7-Zip](https://www.7-zip.org) `7zr.exe` by Igor Pavlov (public domain, bundled).
- Taskbar clock: inspired by [Taskbar Clock Customization](https://github.com/ramensoftware/windhawk-mods) for Windhawk by m417z (GPL-3.0), implemented independently without code injection.
- PC drivers: Microsoft Update Catalog approach from [OpenDriverUpdater](https://github.com/OpenDriverUpdater/OpenDriverUpdater) (MIT), implemented independently in RNX.
- HUD sensors: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) and the [PawnIO](https://github.com/namazso/PawnIO.Setup) driver; FPS via ETW with Microsoft TraceEvent.

---

## ⚖️ License

RNX Cache Cleaner is free software under the [GNU General Public License v3.0](LICENSE): you can use, study, share and modify it, and any distributed modified version must also be released under GPL-3.0 with its source code. **Any copy, modified version or work based on it must credit the original project**, as set out in [NOTICE](NOTICE) (GPL section 7(b)). The server SQL is in [supabase](supabase). Bundled third-party tools and fonts keep their own licenses (see Credits).

---

## 📜 Changelog

### v5.9.0 (current)
- **CS2 › Crosshair (new):** see your crosshair over a real CS2 scene, copy its share code, paste a code from a friend or a pro (new `CS…` codes and old `CSGO-…` ones) and adjust it by hand (style, length, thickness, gap, colour, dot, outline, T style). Save it on one account or on all of them.
- **CS2 › Key bindings (new):** every key and what it does, grouped and searchable. Change a key by pressing the new one (keyboard or mouse), remove it, or add typical binds with one click (switch hands, clear decals, FPS, buy kevlar, defuse kit, mute voice, console). Only your changes are written; the rest stays as CS2 ships it. Save on one account or all, and restore the previous ones at any time.
- **CS2 › Autoexec (new):** edit `autoexec.cfg` with quick buttons for common commands, see which accounts load it with `+exec autoexec`, and remove CS:GO commands that do nothing in CS2 with one click.
- **Maintenance › DNS (new):** measures how fast Cloudflare, Google, Quad9 and your provider answer from your connection, tells you whether changing is worth it, and lets you use the fastest one or go back to the previous one.
- **Maintenance › Battery (new, laptops only):** battery health compared with when it was new, charge cycles, current charge and the full Windows battery report.
- **More reliable:**
  - The undo copy of the CS2 settings now also keeps files changed later (before, only the first ones were kept), and CS2 config files are written safely so a power cut can no longer leave them empty.
  - `+exec autoexec` no longer replaces your other `+exec` options.
  - Cancelling a cleanup no longer leaves the print spooler or Windows Update stopped, nor Explorer closed.
  - Restoring the DNS checks every address and keeps the copy if something fails.
  - Updates are always verified against the published SHA256 and also work in folders with accents.
  - Notices now say when something failed on some account, driver or setting, instead of reporting success: sync to other accounts, PC drivers, safe Windows settings, and a restore point that Windows did not create (RNX asks before continuing).
  - RNX no longer closes when Windows refuses a restart, and warns when CS2 is open and would overwrite video changes.
  - Fixes in firewall duplicates, colour vibrance after editing profiles, Windows settings undo, power plan names with accents, Spicetify uninstall and closing with Phone Drop active.

### v5.8.9
- **CS2 Video:** new **Minimize on focus loss** option in Screen. RNX recommends it off: with Alt+Tab, CS2 stays open behind and you are back instantly. The three profiles and the RNX CS2 configuration now turn it off.

### v5.8.8
- **CS2 launch options:**
  - New **Use the recommended ones** button: `-console +mat_queue_mode 2 -high +fps_max 0 -nojoy -novid`.
  - Quick buttons up to date: new `-vulkan`, and `+fps_max 0` now changes the value you had (for example `inf`) instead of adding a second one.
  - Options that are not needed in CS2 (`-refresh` and `-freq`, which ask for a round refresh rate that is not the exact one of your monitor, and CS:GO options like `-tickrate` or `-d3d9ex`) are shown so you can remove them with one click. RNX never removes them by itself.
- **RNX CS2 configuration updated** with the current settings of Ren0X1. When you apply it, RNX asks **which hand you play with** (right or left) and saves it in all the accounts it applies to. It comes with the left one.
- **Refresh rate selector:** it always shows the exact rate (240.084 Hz, 143.991 Hz, 480.168 Hz). Before, only some showed decimals.

### v5.8.7
- **CS2 font:**
  - RNX no longer freezes when CS2 loses the custom font (for example after a CS2 update or a Steam file check). Before, the preview kept the font file of CS2 open and failed thousands of times when it disappeared; putting the font back also failed because the file was in use.
  - If CS2 loses your font, RNX shows a notice with **Put it back**. You can also turn on **Put it back automatically if CS2 loses it**.
- **CS2 refresh rate:** RNX now uses the exact rates of your monitor, the same ones CS2 uses (for example 240.084 Hz, not 240). Before, it wrote a round number that did not match any real mode of the monitor. If the file has a rate that is not real, a button fixes it. Changing the resolution keeps the exact rate of the new resolution.
- **Display mode:** Full screen, Fullscreen windowed and Window are saved as CS2 does (with `coop_fullscreen`). Before, "Borderless window" was the CS:GO way.
- **Apply to all accounts:** in CS2 Video, a switch and a **Sync now** button copy the settings of the chosen account to the other Steam accounts of the PC. While it is on, every change is saved in all of them. Optionally, also binds, sensitivity, crosshair and game options (each account keeps its in-game name).
- **Launch options** of CS2 from RNX, with quick buttons for the usual ones. Steam has to be closed to save them: RNX asks before closing it.
- **Back to the backup:** puts the CS2 settings of an account back as they were in the last RNX backup (video, binds, sensitivity, crosshair and launch options).
- **Windows 26H2:** new section in Windows → Maintenance, with a dot while the PC has an older version (23H2, 24H2, 25H2 or Windows 10). It shows what stops the update (Windows Update pinned to an old version, processor or TPM not compatible, space) and prepares it through Windows Update, without an ISO. When the PC has 26H2, RNX removes the pin by itself.
- **Start with Windows** comes on by default. With this version it turns on once, also for those who had it off; if you turn it off again, it stays off.

### v5.8.6
- **Lighter and smoother:**
  - The Downloads list updates every 1.5 s while something is downloading or waiting, and every 5 s when nothing is. When you come back to the page, restore or maximize the window, it updates at once.
  - When the HUD is hidden it is not drawn, and it checks less often (unless the HUD page is open).
  - The HUD pictures use less memory (loaded at the size of your screen).
  - The log is written in small groups instead of line by line.
  - After a minute in the tray, RNX frees the memory it does not need.
- **What's new for every version you skipped:** if you update from, for example, 5.8.0 to 5.8.6, you see the changes of all of them, version by version.
- **Admin:**
  - The minimum version is a drop-down list with the versions from 5.8.0.
  - **Discard** button for logs you no longer need.
  - Days without connection: besides 3, 7, 14 and 30, choose **Other** and type from 1 to 365.
  - Invitations can be for several people (1, 5, 10, 25 or the number you type, up to 100). You see how many used it and who.
  - Notices **until a version:** only users with an older version see them; when they update to that version, the notice no longer shows.
  - Under the users, **Not migrated yet** shows the accounts from before 5.8.0 that have not opened a new version yet.
  - The "Send log to admin" window: the text box no longer goes out of the box, and it shows how many characters you have left.

### v5.8.5
- **Drivers moved to Windows:** NVIDIA driver and PC drivers are now in **Windows → Drivers** (before, Tools → Drivers). The dot for a new NVIDIA driver now shows on the Windows icon.

### v5.8.4
- **Downloads:** the list updates again every 1.5 s while the page is on screen. Before, it stopped after hiding or minimizing the window, or after going to another page, and did not start again.
- **Prism stays closed when you close it:** if you closed Prism right when RNX was reading the list, Prism's helper opened it again. Now RNX closes it again right away.
- **Speed limit by hand:** besides 10, 5 and 2 MB/s, choose **Other** and type any speed, for example 0.5 or 25 MB/s.

### v5.8.3
- **Downloads:** RNX no longer opens Prism by itself. If Prism is closed, the page says so and has a **Start Prism** button; pasting a link also starts it.
- **Stop Prism** button: it pauses the downloads first, so they continue where they left off next time, and then closes Prism.
- **Start with Windows** switch for Prism, which works the same way as turning it off in Task Manager. Prism respects it and does not turn it back on.

### v5.8.2
- **New: Tools → Downloads** with [Prism](https://github.com/FortoGraphy/prism-download-manager), a free download manager instead of the paid Internet Download Manager:
  - Install and update Prism from RNX (official release, SHA256 checked, no administrator rights).
  - Browser extension: see in which browsers it is missing and add it with one click.
  - Paste links, choose video quality (best, 1080p, 720p or MP3 only) and folder, see speed, progress and time left, pause, resume, open and limit the speed.
  - Notice when Internet Download Manager or its browser extension is still there, with a button to uninstall it.

### v5.8.1
- **Fixed: error in What's new.** An "index must be a non-negative value" message could appear several times when opening What's new while the page was scrolling.
- **Gentler unexpected errors.** If something fails with the window open, a short notice appears inside the app instead of an error box, only once even if it repeats, and the details are saved in the log.
- More protection against rare failures: renaming a device in LAN with a double click, a CS2 `fonts.conf` that is locked or can't be read, and incomplete answers from the server in the admin panel.

### v5.8.0
- **Administration.** The activation code is now checked on the server. Entering the admin code (a separate Google Authenticator entry) gives that computer an **Admin** section with seven tabs:
  - **Users:** every activated computer with its version, PC and last connection. Deactivate a user and their RNX returns to the code screen (the general code no longer works for them); reactivate them whenever you want. From the ⋯ menu: make admin, beta channel, ban from P2P and view their logs.
  - **Invitations:** codes valid for 1, 7 or 30 days, for one person or several (up to 100), so you can give access without sharing the general code.
  - **Notices:** a message for everyone as a bar at the top of the window (never a Windows notification), informative or important, for 24 hours, 7 days or until removed.
  - **P2P:** open rooms, close a room, and users banned from P2P.
  - **Logs:** the logs users send with **Send log to the admin** (Settings → Support and administration).
  - **History:** everything admins have done.
  - **Settings:** minimum version (older versions must update), change the general code if it has leaked (shows a new QR), and days allowed without connection.
- **Computers that go 30 days without connecting are deactivated automatically** and can come back with the code. RNX checks when it starts and every 30 minutes.
- Computers activated before 5.8.0 keep working: they register on their own the first time they open 5.8.0.

### v5.7.10
- **CS2 fullscreen optimizations kept disabled.** With two or more monitors, CS2 in fullscreen can glitch (black screen, minimizing or flickering when clicking the other monitor). RNX disables Windows' fullscreen optimizations for `cs2.exe` on every library where it finds CS2 and checks it every 2 minutes, because game updates can undo it. On by default; it has its own switch in Games → Gaming and is saved in the settings backup.
- **New cleanup zone: old NVIDIA installers.** `C:\NVIDIA`, the NVIDIA app / GeForce Experience downloads and the old driver versions Windows keeps in its driver store (1-3 GB each). The current driver is always kept.
- **Windows on ARM64 (Snapdragon).** RNX runs through Windows' x64 emulation with everything working, Steam achievements and cards included. CPU and RAM usage in the HUD and clock come from Windows when the sensor library can't read them, and NVIDIA-only features stay hidden.

### v5.7.9
- **Restore points: one before every cleanup, always.** RNX removes Windows' limit of one restore point every 24 hours, so a point is created before every cleanup (Quick included). Only the points of the **last 5 cleanups** are kept: older ones, and other restore points (installers, Windows), are deleted automatically.
- **Fixed: false "restore point not created" warning.** Windows can take a few seconds to show a new point in its list and RNX checked too early. It now waits for it, and the real warning (when Windows returns an error) is clearer.

### v5.7.8
- Each release now includes **`SHA256SUMS.txt`** with the SHA256 fingerprint of the installer and the portable `.exe`, so you can check the download has not been altered.
- Faster and safer releases (NuGet cache, one release at a time, no leftover tags if publishing fails) and a build with no warnings.

### v5.7.7
- **Steam achievements: "Only games with achievements left".** Each game shows how many achievements you have (for example 104 / 116), read from what Steam keeps on your PC, without opening the games. With the switch on, the list only shows the games you haven't completed and the unlock button only acts on those, skipping the ones where only protected achievements are left. The choice is saved with RNX's settings.

### v5.7.6
- **Process Lasso** (the free version, from winget) in the suggested programs, under "Hardware and performance".
- Clearer names: **Windows → Programs → Install** (the page is "Install programs") and **Games → Gaming**.

### v5.7.5
- **Fixed: custom resolutions (for example 1352x1080) were lost after installing the graphics driver.** RNX now remembers the resolutions you added and creates them again as soon as the driver is installed, before the restart notice, so they are there after restarting. If the driver was installed another way (Windows Update, NVIDIA app), RNX creates them again when it starts. The list also travels in the backup.

### v5.7.4
- **Update window when you turn on the PC.** If RNX starts with Windows and there is a new version, the update window opens on its own, without the program behind it, so you can update, leave it for later or open RNX. Opening the app still shows the notice at the top right as always.
- **Block drivers from Windows Update is now on by default** and is applied as soon as RNX is installed. You can turn it off in Tools → Driver NVIDIA whenever you want, and RNX remembers your choice.
- **More settings travel in the backup** (RNX settings in Google Drive): start with Windows, scheduled cleanup, HUD preview background and lock, your New PC list, network device names, Gaming PC choices, benchmark results and the driver block. When you restore them they are applied at once.
- Benchmark: if RNX is open without administrator rights, it explains it and offers to reopen as administrator.

### v5.7.3
- **Program updates in Drivers PC.** Besides drivers and game components (Java, Visual C++, .NET, DirectX), it now lists your outdated programs from winget and updates them together. Each one can be discarded like a driver so it no longer appears, and restored from the discarded list.
- **New Disks page** in Windows → Maintenance, now a drop-down with Repairs and Disks. It brings together disk health, a map of what each folder takes up (click a block to open it), duplicate files (you choose what goes to the Recycle Bin; an optional button marks every copy except the oldest) and empty folders.
- **New PC** in Windows → Programs: keep a list of your usual programs and install them all at once with winget. Suggestions by category (browsers, game stores, voice and chat, hardware tools, archives…), a search for any other program, and a button to take them from what this PC has. The list travels with your settings in Google Drive.
- **Network devices** in Tools → Connection: what is connected to your network (router, PCs, phones, consoles, printers), with ping, new devices marked and names you can give them. It only asks who is there; nothing is touched.
- **Gaming PC** in Games: checks monitor refresh rate, Game Mode, background recording, mouse acceleration, power plan, GPU scheduling, memory integrity and startup programs, explains each one and lets you decide. Security settings only open the Windows page.
- **CS2 benchmark**: measure average FPS and 1 % / 0.1 % lows on a Workshop benchmark map and compare runs. RNX counts the frames itself, without touching the game; it only counts while CS2 is in front and stops by itself.
- **Block drivers from Windows Update** in Tools → Driver NVIDIA: a switch so Windows keeps updating but stops replacing your drivers. Turn it off whenever you want.
- **Spicetify re-apply after a Spotify update is now reliable**: it checks every minute, waits for the update to finish and retries if it fails.

### v5.7.2
- **Cleaning opens the progress screen again.** The Cleanup page is now only the analysis; when you press Clean you see each step, what it frees and the live log. When you go back, the page measures everything again.
- **Google Drive upload progress.** While the backup uploads you see a bar with how much has been sent and which file it is on. When it finishes it tells you how much was uploaded, or that nothing had changed since the last copy.

### v5.7.1
- **New update window.** When there is a new version, a small notice lets you open everything that changes before you update: the full list, with new features and fixes apart. The Update button shows the download, and if it fails you can try again.
- **HUD designs restyled**: square corners, no outlines and the same tall figures as the app. Classic puts the FPS on top, RNX panel and Dials use block meters, Mixed and Line show the FPS on your color, and Esports is easier to read over bright maps. Numbers line up and no longer jump.
- **HUD preview** over official Steam store pictures of several shooters (CS2, Rust, Call of Duty, Rainbow Six…), or a plain light or dark background. The pictures are downloaded from Steam the first time you see them. The numbers move, and a click on the preview places the HUD there.
- **Windows → Mods and fixes** is now called **Maintenance**.
- The list of changes is now also shown when GitHub limits the requests from your connection.

### v5.7.0
- **New design.** Sections on the left with their icon, and the pages of each one as tabs on top. Pages that belong together are grouped in drop-downs: CS2 and Steam in Games, Programs in Windows, Drivers and Connection in Tools, and Activity in Settings. New neutral light and dark themes; your color, including a custom one, is kept.
- **New Tools section**: Drivers (NVIDIA and PC), Remote desktop, Phone to PC, Terminal and Spicetify.
- **New Cleanup page**: it measures how much each item takes up and shows the total you can free before you clean. Untick what you want to keep (your choice is remembered for this button; scheduled and command-line cleanups still run their whole mode). While cleaning you see each item being emptied on the same page, with the full details one click away.
- **Search (Ctrl+K)**: find any page or setting and go straight to it.
- **Animations** in buttons, switches, selectors, tabs, menus and pages. They don't depend on the Windows animation setting; choose Full, Soft or None in Style → Appearance.
- Buttons show their progress, copy buttons confirm in place, and buttons that delete or uninstall can be confirmed by holding them for 1 second (a short click still asks first).
- **New HUD design, Dials**: a big FPS number, frametime bars that mark stutters and a dial for CPU, GPU, VRAM and RAM. Six designs in total.
- **New activation and username windows.** The code is checked as soon as you type the sixth digit, and the contact details have a copy button.
- Section icons draw themselves when you select them.
- Fixed: the Valve servers page showed the title and description of the local server.

### v5.6.8
- **Local CS2 server** (Games → CS2 → Local server): download, start, stop, update, move and delete your own warm-up server. It lives in its own folder, so its mods never touch the CS2 you play online with. Mode, map (Workshop too), bots, difficulty, aim, grenades, weapon, health and ammo per kill, sounds, password, port and extra commands are all set from RNX, and most changes apply without restarting.
- **Improved bots** for that server, with [CS2-Bot-Improver](https://github.com/ed0ard/CS2-Bot-Improver) (ed0ard, AGPL-3.0). You can switch back to Valve's bots. Also uses Metamod:Source, CounterStrikeSharp, MultiAddonManager and CS2 QuakeSounds, downloaded from their official releases and checked with SHA-256.
- **Empty folders and 0-byte files** (Windows → Mods and fixes): searches every internal drive, shows the list and deletes only what you confirm. Windows folders are never touched, programs and projects start unselected, and the last deletion can be created again.
- **Windows optimisation updated** with the changes from [optimizerDuck](https://github.com/itsfatduck/optimizerDuck) 2.30: new tweaks (AI in Edge, Paint and Notepad, network adapter power saving, fast startup, web search, BitLocker and more), services split by function, and corrected values for the Windows Update pause and for News on Windows 10.
- Tweaks applied with an earlier version can always be undone, and services that are already disabled are never re-enabled.

### v5.6.7
- 🌡️ **Performance HUD**: GPU usage, temperature, clock and memory no longer stay stuck at the highest value. On PCs with two graphics cards (integrated and dedicated) the HUD shows the dedicated one. If a sensor stops responding the HUD shows “—” instead of an old value and writes it to the log

### v5.6.6
- 🔧 **Remote desktop**: the RustDesk service now starts again after it was stopped, also when it was stopped from the RustDesk tray icon. RNX starts and stops it the same way RustDesk does

### v5.6.5
- ⏹️ **Remote desktop**: button to stop the RustDesk service when you do not need it. While stopped it does not start with Windows and nobody can connect; start it again with one click

### v5.6.4
- 💻 **Terminal** (Windows → Terminal): installs Cmder inside Windows Terminal with three profiles (Cmder, Cmder Bash and Cmder PowerShell), the RNX theme, the Fira Code font and fastfetch when it opens. It always starts in your user folder and your other profiles are not changed
- 🖥️ **Remote desktop** (Windows → Remote desktop): installs RustDesk from its official release and shows your ID, sets a fixed password and connects to a friend's PC by ID
- 🎯 **CS2 launch options**: the recommended launch options with a copy button
- 🧾 **Reset Office license** (Windows → Mods and fixes): removes the Office licenses and saved accounts with Microsoft's official script, downloaded from Microsoft when you use it

### v5.6.3
- 🏆 **Steam achievements** (Games → Steam → Achievements): unlock or lock the achievements of any game you own, unlock all of them in every game with one button, and edit statistics. Protected achievements (in red) are only granted by the game's own servers, so they are skipped and cannot be changed. Written in C# inside RNX; it uses the Steam installed on your PC and nothing else
- 🃏 **Steam trading cards** (Games → Steam → Trading cards): gets the card drops you have left by leaving those games running in Steam, one at a time or up to 30 at once, like Idle Master. Sign in with the Steam app QR code; RNX never sees your password and the session is saved encrypted with your Windows account
- 🖥️ **Window size**: RNX now opens at a size that fits your screen. It no longer opens too big on small laptops, and it is larger on big screens
- 🔎 **Search boxes**: the hint text is now aligned with what you type

### v5.6.2
- 💬 **Discord Phoenix and Sunbird removed**: Discord's new client is now official, so the Windows → Discord page is gone. Install Discord from discord.com. RNX does not remove copies installed with earlier versions

### v5.6.1
- ⌨️ **HUD key**: the key that shows or hides the HUD can now be used normally as well. Before, RNX kept it and you could not type with it in other programs

### v5.6.0
- 🎵 **Apps inside Spotify** (Windows → Spicetify): install, update or remove **Eternal Jukebox** (plays a song endlessly), **Better Local Files** (your music files by songs, albums and artists) and **Playlist Maker** (visual playlist editor) with one click
- 💬 **Discord Phoenix and Sunbird** (new page Windows → Discord): install, update, open or uninstall Discord's new native client and Sunbird, which opens it and adds plugins. Your usual Discord is not changed
- 🔒 Phoenix is downloaded from Discord's own server and Sunbird from its official GitHub release, both checked with SHA-256
- ⚠️ Phoenix is an unreleased alpha, and Sunbird is a third-party mod that Discord's terms do not allow: your account could be penalised. RNX tells you before installing it

### v5.5.1
- 🌐 **P2P rooms**: new **Games → P2P** page to play over a local network with friends from different homes. Create a room with a password and each member gets an address like `10.77.2.3` (room 2, member 3). A map shows who is connected, their ping and whether the connection is direct or goes through another member
- 🔒 Traffic is encrypted and goes between the members' PCs, not through the RNX server. The password never leaves your PC, and shared folders and remote desktop are blocked for the room
- ⏱️ Rooms are deleted after 24 hours. At least one member needs a router that accepts connections (RNX opens the port by itself with UPnP and closes it when you leave; if it fails, the **Fix** button tries again and tells you the reason)
- 🎮 In the game, connect to the IP address of the member hosting the match: LAN games are not always listed automatically
- 🔄 Update check: when GitHub limits the queries, RNX uses a second source instead of saying it is up to date

### v5.5.0
- 🧪 **Update channels**: in **Settings → Updates** choose **Normal** (finished versions only) or **Beta** (also test versions, numbered like `5.5.1-preview.2612062110`). On Beta you also move to each finished version as soon as it is released
- 👤 **Username**: RNX now asks for a username, both when activating and on PCs that were already activated. It can be changed in **Settings**. If there is no connection, it is saved and registered later
- 🌐 **Online service**: usernames are stored on an RNX server (Supabase), and the app makes a minimal request every 3 hours to keep it running. Details in the privacy policy; the server SQL is in the `supabase` folder
- 🐛 In the activation window, pressing **Enter** now activates

### v5.4.8
- 🎵 **Spicetify Marketplace themes**: installing Spicetify or the Marketplace from RNX now always sets the `marketplace` theme, so themes can be installed from the Marketplace right away (before, if another theme was set, the Marketplace asked to set `current_theme` to `marketplace` by hand)

### v5.4.7
- 📲 **RNX Drop** (Windows → Phone to PC): send photos, videos and files from an iPhone or Android to the PC over Wi-Fi by scanning a QR code with the phone camera, with no app, cables or cloud. It integrates [WinDrop](https://github.com/Ren0X1/WinDrop) with a built-in server (no Python needed) and a new phone page in the app colour and the phone's language: a progress ring with speed and time left, **Photos & videos** and **Files** buttons, a list with thumbnails and **Retry** for files that failed. Files keep their original date, are never overwritten or left half-written, and each session uses a new key; the firewall port is opened for the local network only while receiving is on
- 🎨 **App icon on the taskbar**: it now follows the app colour when RNX is opened from a shortcut (the installed version), not only from the exe

### v5.4.6
- 🔒 **Wallpapers on the lock screen**: the new lock button on every wallpaper (Wallhaven, collections, favourites and downloaded) sets it as the lock screen image, using Windows' official lock screen API
- 🔧 **Lock screen that goes back to the Windows image** (Windows → Mods and fixes): detects when Windows Spotlight is still on for the sign-in screen but turned off for your user, which makes Windows show its default image at startup instead of yours; **Fix** sets both to Picture mode and keeps your current image, and **Undo** restores the previous values

### v5.4.5
- 📊 **Two new HUD designs**: **Line** (a single thin row with FPS, 1 % low, CPU, GPU, VRAM, RAM and frametime, ideal for competitive) and **Esports** (no box: a big FPS number with shadow, lows, frametime and temperature dots straight over the game, aligned to the chosen corner). Five designs in total
- 🎨 **HUD colors** (HUD tab): change every color of the HUD in all designs (CPU/RAM and GPU/VRAM labels, values, FPS numbers, units, secondary text and the normal, high and critical temperature colors) or pick a ready-made set (RNX, RivaTuner, Monochrome, High contrast, Pastel). The temperatures at which values turn orange and red are adjustable. The main color is still the app color. Saved in your settings and in the backup
- ⏱️ **HUD refresh rate**: a slider from 1000 ms to 50 ms; 250 ms remains the recommended value and a warning explains that faster updates use more CPU and are harder to read
- 🖼️ **App icon in your color**: the window, taskbar and tray icons now use the app color, including a custom color, and change instantly
- 🧹 **Performance history**: **Remove program.exe** deletes the sessions of a program that is not a game and stops recording it (saved in your settings and in the backup)

### v5.4.4
- 🧭 **New menu**: **Games** (CS2 with Video, Fonts and Servers in its own drop-down), **Display** (Custom Resolution, Digital Vibrance and HUD), **Windows** (NVIDIA driver, PC drivers and Mods and fixes first; the "New" and "!" badges show on Windows when it is collapsed), **Personalization** and **Settings** (General, Backup, History, Log and What's new). **Custom** is now opened from the Cleanup page
- 🎨 **App color in Windows** (Personalization → Appearance): optionally applies the RNX color to the Windows accent color and to the selection and highlight colors (files, text, menus, links); turning it off restores exactly what you had. Saved in your settings and in the backup
- 🖼️ **Wallpapers** (Personalization → Wallpapers): browse **Wallhaven** (safe-for-work only) with search, sort, category, resolution and color filters, and open GitHub **collections that update by themselves** — **Bing daily 4K photos** since 2021, CozyPixels, makccr, ML4W, Wallpaper Bank, Gruvbox, Pop!_OS and elementary — with categories and search. More load as you scroll. Apply to **all screens or one**, choose the fit (fill, fit, stretch, center, span across screens, tile), save **favourites**, see what you downloaded and optionally **change automatically** every X minutes from your favourites while RNX is open
- 🕒 The **taskbar clock** moves to Personalization → Taskbar clock
- 🎵 **Spotify · Spicetify** (Windows → Spicetify): install, update, apply, restore or uninstall Spicetify and Marketplace from the app, shows if Spotify updated itself and removed the customization, and can **apply it again automatically** when Spotify updates while RNX is open (nothing is scheduled in Windows). Commands always run as your normal user, never as administrator. Block or allow Spotify updates
- 📜 **What's new** (Settings → What's new): the changelog of every version inside the app, including versions you have not installed yet

### v5.4.3
- 🖥️ **HUD monitor**: choose which screen the HUD is shown on (HUD tab → Position); dragging it to another screen also selects that screen
- 🐛 **HUD position is kept**: changing the size, locking/unlocking or restarting RNX no longer resets the position or moves the HUD to the main screen; position and monitor are saved in your settings (and in the Drive backup)
- 🎨 The HUD now uses the app color, including a **custom color**: in the RNX panel and Mixed designs (they fell back to amber) and, new, in the **Classic** design for the FPS rows and the frametime graph (CPU, GPU and RAM keep their own colors)

### v5.4.2
- 📈 **Performance history** (HUD tab): every game session of 1 minute or more is saved with average FPS, 1 % and 0.1 % lows and maximum CPU/GPU temperatures; a chart per game and a table of the latest sessions show whether a driver or a setting improved performance (requires the HUD to be enabled, it can stay hidden)
- 💽 **Disk health** (Windows → Mods and fixes → Support): health, SSD wear, temperature, power-on hours, errors and free space for every disk, checked automatically once a day when RNX opens; if something is wrong, RNX warns inside the app (message and a badge in the menu)

### v5.4.1
- 🧱 **Firewall rule cleanup** (Windows → Mods and fixes): finds rules left behind by programs and games that no longer exist and exact duplicates, lets you choose which to remove, and saves a **full copy of the firewall** first (`netsh advfirewall export`) so **Restore copy** puts it back exactly. Windows and RNX rules are never touched
- 📋 **PC report** (Windows → Mods and fixes → Support): one click builds an anonymous summary of hardware, Windows, drivers, disks, network, RNX settings and the latest errors in the Log, saves it to the desktop and copies it to the clipboard, ready to paste into Discord when asking for help. No user name, PC name, IP or MAC addresses

### v5.4.0
- 🕒 **Custom taskbar clock**, like Windhawk's *Taskbar Clock Customization* but without injecting anything: RNX hides the Windows clock with its official setting and shows its own next to the tray, with any time and date format, two lines, variables (`%time%`, `%date%`, `%weekday%`, `%weeknum%`, `%cpu%`, `%cpu_temp%`, `%gpu%`, `%gpu_temp%`, `%vram%`, `%ram%`, `%download%`, `%upload%`…), templates (time and date, seconds, performance, temperatures, network), font, size, color and bold, with live preview. Clicking it opens the Windows calendar, it hides in fullscreen games, and the Windows clock always comes back when you turn it off or close RNX
- 🧰 New **Windows → Mods and fixes** tab with the taskbar clock and, moved from Custom, the **Microsoft Store fix**, **disconnected and faulty devices** and **Open NAT for older Call of Duty games**

### v5.3.5
- 🎮 **Open NAT for older Call of Duty games** (Custom → Online compatibility): opens port **3074 TCP + UDP** in the Windows Firewall **and** on the router (UPnP) in one click, for Black Ops II (T6) and other CoD titles that need it to avoid Strict/Moderate NAT. Never duplicates firewall rules, refreshes the router mapping if the PC's IP changed, shows the current state and **Close port** removes only RNX's rules and mappings. Replaces the separate T6-Open-Nat-Script

### v5.3.4
- 🪟 **Single instance fixed**: opening the shortcut while RNX is already running (including when it started with Windows in the tray) now brings the open window to the front instead of starting a second copy
- 🔧 **PC drivers**: the scan only runs when you press **Scan**; the progress bar advances as each driver or component finishes and shows which one is being installed (“2 of 9”); and **Dismiss** hides a device or component from future scans (saved in your settings), with a **Dismissed** list to show them again

### v5.3.3
- 🧩 New **Drivers** drop-down with **NVIDIA driver** (NVIDIA cards only) and the new **PC drivers** tab
- 🔧 **PC drivers**, like Driver Booster: lists every device with its driver, finds newer drivers from official, signed sources (**Windows Update** and the **Microsoft Update Catalog** by hardware ID, like OpenDriverUpdater) and **game components** (Java, Visual C++, .NET, DirectX, GameInput) through winget, and updates the selected ones with a restore point first. **NVIDIA drivers are never touched here**

### v5.3.2
- ☁️ **Drive**: only one `rnx_settings.json` is kept in the backup folder; it's updated on every backup and any duplicates are moved to the Drive trash
- 🐛 **Restore my RNX settings** now finds the settings saved in Drive

### v5.3.1
- 🎨 **Custom color**: besides the built-in palettes, choose any color with a color picker (saturation/brightness square, hue bar and hex code) with live preview, from the color menu, Settings or the first launch. The shade is adjusted automatically so text stays readable in light and dark mode, and it's saved with your settings
- 🐛 Settings: the mouse `.reg` card no longer squeezes its description next to the buttons (buttons now go below, in every language)

### v5.3.0
- 🔑 **Activation**: the first time RNX opens on a PC it asks for a 6-digit code (valid for one minute) from the administrator; contact on Discord **ren0x1**
- 📊 **Performance HUD** in its own tab: FPS, 1 % / 0.1 % lows, frametime graph, CPU, GPU and RAM, three designs, six positions or free position with a lock, size, opacity and a show/hide key. Separate window, nothing injected into games
- 🟩 **NVIDIA driver** tab: latest Game Ready / Studio driver from NVIDIA without the NVIDIA App, components to choose, telemetry and installer ads always removed, direct install with optional clean installation, clean package to save, and a **New** badge when you're behind
- 🪟 **Windows** drop-down: **Optimization** (40 settings with Safe / Moderate / Risky level, current state, saved in your settings and exact undo), **Apps** (remove preinstalled apps), **Startup** and **Tasks**
- 🧹 NVIDIA downloads are cleaned up automatically; the HUD and Digital Vibrance pause while a driver is installed
- ✍️ All texts reviewed in the six languages for a professional tone

### v5.2.2
- 💜 New **Lavender** color palette (#B174F7), in Settings → Color and on first launch

### v5.2.1
- 📂 **New menu**: the CS2 tabs (**Modules, Video, Fonts**) are grouped in a **CS2** drop-down, plus new **Custom Resolution** and **Digital Vibrance** tabs
- 🖥️ **CS2 video**: change CS2's graphics before launching it, in plain words, with quick presets and a **lock switch** that makes `cs2_video.txt` read-only so CS2 never touches it
- 🎯 **RNX's full CS2 config** with one click (binds, sensitivity, crosshair, options and video), keeping your in-game name; **Restore my config** puts yours back
- 🔤 **CS2 fonts**: font manager that installs fonts where CS2 really reads them (`game\csgo\panorama\fonts`), with the RNX font (Bebas Neue), all your installed fonts with preview (80 per page) and a size option; **Back to the original** never touches Valve's files
- 🖥️ **Custom Resolution**: custom scaled resolutions (like 1352×1080) for NVIDIA and AMD, compatible with Scaled Resolution Editor, with **Restore defaults** and a restart prompt
- 🎨 **Digital Vibrance**: color saturation per game like vibranceGUI (NVIDIA and AMD), optional resolution per game, Windows level and main-monitor option, games added from open programs (shown as `cs2.exe`, `chrome.exe`... with their icon) or by `.exe`, and **import from vibranceGUI**. Always active while RNX is open
- 🗂️ **Tray**: closing the window (X) always keeps RNX in the tray next to the clock (right-click → Exit); minimizing works as usual. **Settings → Start with Windows in the background** starts it hidden at sign-in
- 🌐 **Network** in Everything and Custom: DNS 1.1.1.1 + 8.8.8.8 and TCP auto-tuning `normal`
- 🏷️ **RNX OEM information** in Everything and Custom: Manufacturer RNX, Model **RNX + 5 digits** unique to each PC, support hours, Discord and logo
- ⚡ Power plan, network and OEM cards added to Custom
- 🔧 **Repairs** in Custom (by hand only): remove old and faulty devices with a preview list, and AtlasOS's Microsoft Store fix
- ↩️ Undo also restores DNS, TCP auto-tuning and the OEM information
- ☁️ **Your RNX settings are saved with each Drive backup** and can be restored on another PC with **Restore my RNX settings**
- 🔑 Google sign-in for the Drive backup works for everyone (the Google app is published) and no longer expires every 7 days
- ✍️ Clearer, more professional wording across the app

### v5.1.2
- 💽 **TRIM on every drive**: SSD optimization now runs on every fixed drive, not just `C:` (drives without TRIM, like HDDs, are skipped and logged)
- ⚡ **Servers → Quick setup**: keep only the 3, 5 or 10 best locations by ping, or play only in one region (Europe, North America...), with one click
- ↩️ **Undo now includes the NVIDIA profile**: your previous driver profiles are saved before importing RNX Performance and Undo puts them back
- 🎮 **CS2 open warning**: if the game is running when you clean the shader cache or apply the NVIDIA profile, the app offers to close it first
- 📝 The log header shows the full version (e.g. v5.1.2)

### v5.1.1
- 🛡️ **New Servers tab**: block Valve server locations (Madrid, Paris...) with Windows Firewall rules, with live ping and status read from the firewall
- ⚡ **RNX Performance power plan** applied by Everything (`/todo`, `/nobackup`) and from the CS2 modules tab, without ever duplicating it
- 🎮 New default NVIDIA profile: **RNX Performance** (replaces the previous one)
- ⚙️ **Settings tab**: export your current Windows mouse settings or load your own `.reg`
- 🖱️ Fixed the mouse module description: the bundled `.reg` is Windows' default mouse configuration
- 🧯 **Restore point** before Full and Everything (on by default, can be turned off in Settings)
- ↩️ **Undo** in CS2 modules: puts back the mouse settings and power plan you had before RNX applied them
- 📊 **Current state** in CS2 modules: active power plan, whether the mouse settings are applied, shader cache size and when the NVIDIA profile was applied
- ⏰ **Scheduled cleanup** with Windows Task Scheduler (at sign-in, daily or weekly), minimized and with a notification when it's done
- 📝 The update notice now shows **what's new** in the new version
- 🐛 Fixed: the bundled mouse `.reg` was damaged by git's line endings and Windows imported nothing; the mouse settings are now applied right away, without signing out
- 🗑️ Removed the "RNX - TODO" Start menu shortcut and its button

### v5.1
- 🎨 **New interface**: framed-sheet layout, light and dark themes and six color palettes (Amber by default), following Windows' theme automatically
- 🌍 **Six languages**: English (default), Spanish, Russian, German, French and Chinese, for the whole app and the log
- 🚀 **First-launch setup**: pick language, color and appearance before you start
- 🏠 New home screen: mode selector, disk usage, backup status, what the chosen mode does and the space freed lately
- 🐛 Fixed: cleaning the user Temp folder deleted the app's own runtime files in `%TEMP%\.net`, so it crashed on exit
- 🎯 New amber icon

### v5.0
- 🆕 **Rewritten as a Windows app** (C# / .NET 10 / WPF): graphical interface, single self-contained `.exe`
- 🆕 **MSI installer** (per-user) with Start menu and desktop shortcuts
- 🆕 **Automatic updates** from GitHub Releases, keeping your settings
- 🆕 **Steam backup to Google Drive** (replaces the old GitHub/LFS sync), one subfolder per day, keeping the current and previous day
- 🆕 **History** tab with a chart of the space freed by every run
- 🆕 Shader cache found automatically in every Steam library
- 🆕 Restart recommendation at the end of a cleanup
- 🆕 The Microsoft Store window opened by `wsreset` closes by itself
- 🆕 Profile Inspector, the NVIDIA profile and `raton.reg` bundled inside the `.exe`
- 🗑️ Removed: the `.bat`, the PowerShell modules and the `backups\` folder in the repository

### v4.5
- 🆕 **Automatic GitHub sync after every backup**: `commit` + `fetch` + `push` of `backups\`, no manual git
- 🆕 New `RNX_Git_Sync.ps1` module: commits only the watched paths, disables credential prompts, times every git command out and refuses to rebase over a dirty working tree
- 🆕 New settings in the `.bat`: `GIT_SYNC`, `GIT_REMOTO`, `GIT_RAMA`, `GIT_TIMEOUT`
- 🆕 New `/nobackup` argument: everything `/todo` does, minus the backup and the GitHub push
- 🛡️ A failed push (no network, no credentials, LFS quota) no longer loses anything: the commit stays local and goes up on the next run

### v4.4
- 🆕 **Automatic Steam configuration backup**: with any argument (`/todo`, `/completa`, …) the whole `userdata` folder is saved to `backups\<STEAMID>.zip` before cleaning, with Steam's structure preserved inside the ZIP
- 🆕 New `/backup` argument (backup only, no cleaning)
- 🆕 New `RNX_Backup_Userdata.ps1` module: finds Steam through the registry, skips files larger than `BACKUP_MAX_MB` and **only rewrites the ZIP when the contents changed** (hash in `_indice.txt`)
- 🆕 Configurable exclusion list in `BACKUP_EXCLUIR`: screenshots (`760`), clips (`gamerecordings`) and rebuildable caches (`inventorymsgcache`, `ugc`, `ugcmsgcache`) by default
- 🆕 `.gitattributes` with Git LFS for `backups/*.zip`
- 🐛 **Fixed: the `.bat` had Unix line endings (LF)**. `cmd` mis-parsed it and ate the first character of some lines (`call` → `all`), aborting halfway through. The file is CRLF now and `.gitattributes` enforces it
- 🐛 Fixed: the `[>]` inside `echo` lines weren't escaped, so `cmd` treated them as redirection — section titles came out blank and a junk file named `]` was created

### v4.3
- 🐛 Fixed: the "Recent files" cleanup no longer deletes Jump Lists (`AutomaticDestinations`/`CustomDestinations`), which is where Windows keeps the pinned items of the Explorer panel. Only loose recent shortcuts are removed now, so your pinned folders stay put

### v4.2
- The NVIDIA CS2 profile no longer backs up the previous config (the profile only affects CS2)
- The full cleanup (option [2] and `/completa`) now applies the NVIDIA CS2 profile too

### v4.1
- 🆕 `/todo` mode: full cleanup + shadercache + mouse + NVIDIA profile, completely unattended
- 🆕 The log is overwritten on every run (only the last one is kept, with date and time)
- Shadercache and mouse steps are now logged in automatic mode as well

### v4.0
- 🆕 Full cyberpunk/neon UI redesign (ANSI colours, banner, highlighted items)
- 🆕 Arrow-key menu navigation (↑↓ + Enter) plus number shortcuts
- 🆕 Fast loading animations (~0.5s) replacing static progress screens
- 🆕 Automatic GPU brand detection
- 🆕 NVIDIA CS2 profile module (silent `.nip` import via Profile Inspector)
- 🆕 `/nvidia` silent-mode argument

### v3.1
- GPU driver cache, Discord cache, SSD TRIM and silent-mode arguments

### v3.0
- Interactive menu, three cleanup modes, 8 new categories, freed-space measurement and logging

### v2.0
- Initial public release

---

> 👤 **RNX Cache Cleaner Pro** by [Ren0X1](https://github.com/Ren0X1) · free to use.
