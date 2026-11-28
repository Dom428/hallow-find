# Hallow Find

Instant search for Windows 11: every file and folder on your drives as you type, apps, quick sums and unit conversions, a web
search, Windows settings pages and Hallow commands, from one search bar on **Alt+Space**. Runs as you: no admin, no driver,
no service, and the index never leaves this PC. Part of the Hallow family (tray or Hallow Hub's one icon, the family pipe,
`status.json`, `theme.json` light / dark + accent, crash reports on this PC, updates from GitHub that ask first).

## The search bar

- **Alt+Space** by default (the launcher key PowerToys Run made familiar). `RegisterHotKey` decides: if another app already
  holds Alt+Space - PowerToys Run itself, for example - Hallow Find uses **Ctrl+Alt+Space** and Settings says so. Any other key
  can be picked in Settings; Windows' own **Win+** combinations are refused, as are bare keys and Ctrl+Alt keys that type a
  character on AltGr keyboards. The tray icon (or Hub's) opens it too.
- Opens **centred on the monitor the mouse is on**, a little above the middle. Keyboard first:

| Key | Does |
|---|---|
| typing | results update on every key (searching runs off the UI thread; the newest text wins) |
| Up / Down, Page Up / Down | move |
| Tab / Shift+Tab | next / previous group |
| Enter | open: run an app, open a file or folder, open a settings page, run a Hallow command, copy a sum's answer |
| Ctrl+Enter | open the containing folder (Explorer with the file selected) |
| Ctrl+Shift+C | copy the path |
| Esc / clicking elsewhere | close |

  There's no "run as administrator": Hallow Find never elevates anything.
- **Groups**, in this order: **Apps, Files & folders, Settings, Hallow, Calculator, Web** - except that a sum jumps to the top
  when what you typed is one. Each group shows its best few ("8 of 12,345" for files).
- The empty bar shows your recently launched apps and a few tips.
- **Prefixes**: `= 2+2` (calculator only), `> night` (Hallow commands only), `g weather` / `ddg` / `b` / `br` / `? cats`
  (the web only).

## Files: how the index works

Everything is fast because it reads the NTFS master file table and the USN change journal directly - that needs admin rights
(or Everything's service). Hallow Find runs as the normal user, so it does what a normal user can:

1. **Walk** every fixed drive with `FindFirstFileEx(FindExInfoBasic, FIND_FIRST_EX_LARGE_FETCH)` - no 8.3 names, big
   buffers - on up to 4 worker threads in Windows' **background mode** (`THREAD_MODE_BACKGROUND_BEGIN`: lowest CPU *and* I/O
   priority, so games, copies and downloads go first). Folders you can't read are skipped quietly; junctions and symbolic
   links are listed but never followed (no loops, no duplicates). **The walk pauses while a game or a full-screen app runs**
   (the same game detection as Hallow Mixer and Hallow Display: an exe in a game library, or Windows' "full-screen app in
   front").
2. **Keep it in compact memory**: parallel arrays instead of an object per file - parent index, name offset / length into one
   character pool, a second pool with every name folded to one byte per character for fast case-insensitive matching, flags,
   size, modified time (minutes), and first-child / next-sibling links for finding a path without a dictionary. Parents
   always come before their children. Roughly **85 bytes per entry** with real names (16 characters on average): about **130 MB for 1.6 million**.
3. **Save** it to `%LOCALAPPDATA%\HallowFind\index.bin` (local, never roams) after each walk, every 10 minutes when it changed,
   and on quit - **0.1 s** to save or load 1.6 million entries. The next start answers searches at once from the saved
   index; then (unless switched off) one background walk catches what changed while Hallow Find was closed - the old index
   keeps answering until the new one replaces it.
4. **Keep it current** with `FileSystemWatcher`: per drive, one watcher for the drive's own files plus one per top-level
   folder, so when Windows' change buffer overflows (a huge copy or unzip) only **that top-level folder is listed again**.
   Every event is handled by looking at the path again (there? folder? size? time?), so events can be merged, repeated or
   replayed safely; a new folder is listed with everything in it, a renamed folder keeps its contents. Events that arrive
   during a walk are replayed on the new index before it goes live.
5. **Rebuild index** (Settings, tray, Hub, `rebuild` on the pipe) walks everything again from scratch; search keeps working.

### Searching

- Every word must be in the **name**, in any order, any case (`tax 2025`); `"quoted words"` stay together; `-word` leaves names
  out; a word with a backslash matches the **whole path** (`src\app`).
- Filters: `ext:pdf;docx` / `*.psd`, `folder:` (folders only), `file:` (files only), `folder:<text>` or `in:<text>` (inside a
  folder whose path has it), `path:<text>`, `size:>100mb` / `size:<1kb` / `size:10mb..1gb` / `size:empty|tiny|small|medium|large|huge|gigantic`
  (1 KB = 1024 bytes, like Explorer), `modified:today|yesterday|week|month|year` / `modified:>2025-01-01` / `dm:2024` / `dm:2025-03`.
  A filter that doesn't make sense is shown under the box instead of being guessed.
- One pass over the folded names, split across the CPU cores (`Parallel.For` over blocks of 32k entries); matches go into one
  reused buffer, the best results into a small heap per block. **While you type**, a query that only adds letters re-checks
  just the previous query's matches. `path:` / `in:` use a folder-path cache that's rebuilt only when folders change.
- **Ranking**: exact name, then exact name without the extension, then names starting with the first word, words at word
  starts; folders slightly up; **recently modified** up (a day, a week, a month, a year); **deep paths** and noisy places
  (AppData, node_modules, .git, Windows, ProgramData ...) down; shorter names first.

### Measured

- **Real `C:\` walk** on the development PC (read-only, one time, `--time-walk`): **45.9 s** for **1,593,386 entries**
  (1,403,923 files, 189,463 folders; 120 unreadable folders skipped), index.bin 82 MB, save 0.10 s, load 0.09 s; searches on it:
  median 5.4 ms, p95 12.8 ms. A second start loads that in a tenth of a second.
- **Synthetic 1.5 million entries** (`tests\FindTests.exe`): fresh queries median **~4.5 ms**, p95 **~7.5 ms**; typing
  keystroke by keystroke median **~4 ms**, p95 **~8 ms** (12-core Ryzen desktop; search is split across cores, so a 4-core laptop is roughly 2-3x slower - still well inside 30 ms). The one slow case is the first `path:` / `in:`
  query after folders change (~100 ms at this size), which builds the folder-path cache.

## Apps, sums, the web, settings, Hallow commands

- **Apps**: Windows' own app list (`shell:AppsFolder` through `IShellItem` / `IEnumShellItems` - the same list as Start's "All
  apps": desktop programs and Store / packaged apps) plus the Start menu shortcuts (all users and yours) so Ctrl+Enter can open
  the program's folder. Matched by name or initials (`vsc` -> Visual Studio Code). Launched through the shell
  (`shell:AppsFolder\<id>`), exactly like Start. Apps you launch from here often or lately rank higher (counts in settings.json).
  Icons from the shell; file icons by extension only (files are never opened).
- **Calculator**: `+ - * / ^ ( )`, `%` (`200 + 15%` = 230, `15% of 80` = 12), `sqrt` / `√`, `sin cos tan` (degrees), `log ln exp
  abs round floor ceil`, `mod`, `!`, `pi`, `e`, implicit multiplication (`2(3+4)`), thousands commas; 10 significant digits.
  **Units**: `10 km to mi`, `5 GB in MB`, `100 f to c`, `70 kg`, `1 gal to l`, `100 km/h to mph` - KB..PB (1024-based), mm..km,
  in, ft, yd, mi, g, kg, lb, oz, st, °C, °F, K, L, ml, gal, fl oz, km/h, mph, m/s; without "to" you get the usual counterpart.
  **Enter copies the answer.** A plain number or a date (`2025-03-14`) stays a search.
- **Web**: `g` Google, `ddg` DuckDuckGo, `b` Bing, `br` Brave, `?` your engine; every search ends with "Search the web for ..."
  (switchable). The engine is a setting (Google by default). Nothing is sent until you press Enter; it opens in your default browser.
- **Windows settings**: 71 `ms-settings:` pages with friendly names and extra words (Bluetooth, Display, Sound, Default apps,
  Windows Update, Wi-Fi, Colors / dark mode, Installed apps ...). Opened in Windows' Settings; Hallow Find changes nothing itself.
- **Hallow commands**: when the search bar opens, every running Hallow app is asked for its `menu` over its pipe (the same
  reply Hub's one tray icon reads: `{"app":..,"items":[{"id","label","checked"?,"enabled"?}]}`, separators and disabled items
  left out), in parallel with a short time limit. Picking one sends `invoke <id>`. Plus **Open Hallow <App>**: `open` over the
  pipe when it runs, its exe (`%LOCALAPPDATA%\Programs\Hallow <App>\Hallow<App>.exe`) when it's installed but closed.

## Privacy

- The index is **local only**: `%LOCALAPPDATA%\HallowFind\index.bin` - never synced, uploaded or sent, and removed by the
  uninstaller. Searches aren't logged anywhere.
- **Not indexed** by default: the Recycle Bin, System Volume Information, `Windows\WinSxS`, `Installer`, `servicing`,
  `SoftwareDistribution`, `assembly`, `Prefetch`, `CSC`, `DriverStore\FileRepository`, `LiveKernelReports`, `$WinREAgent`,
  `$WINDOWS.~BT`, `$Windows.~WS`, `$SysReset`, `Config.Msi`, `Recovery`, `MSOCache`, page / hibernation / swap files,
  **other people's profiles** (everything in `C:\Users` except yours and Public), Hallow Find's own index folder, and anything
  Windows won't let you read. **"Don't index these folders"** in Settings removes a folder from the index at once.
- **Nothing private over the pipe**: there is deliberately no `search` command; `status` and `status.json` hold **counts and
  states only** (no file name, folder, path or search text). Crash reports stay on this PC and hold only what broke.

## Hallow family

- **Pipe** `HallowFamily.Find.<user>` (this Windows user only, never the network); `HallowFind.exe --cmd <line>` prints the reply
  (exit 0 ok, 1 error, 2 not running):

| Command | Reply |
|---|---|
| `ping` | `ok {"app":"Find","version":"1.0","look":"dark"}` |
| `status` | `ok <status.json>` |
| `open` / `open settings\|index\|tips` | `ok` - the search bar / the settings window |
| `rebuild` | `ok {"started":true,"indexState":"refreshing"}` |
| `search ...` | `error not available over the pipe - file names and searches stay inside Hallow Find` |
| `menu` / `invoke <id>` | Hub's tray menu: `search`, `rebuild`, `settings` |
| `quit` | `ok`, then it saves the index and exits |

- **status.json** (`%APPDATA%\HallowFind`): `app`, `version`, `updated`, `running`, `indexState` (loading / building / refreshing /
  ready / paused), `entries`, `files`, `folders`, `drives` (a count), `progress` (-1 = unknown), `scanned`, `pausedForGame`,
  `lastRebuild`, `lastRebuildSeconds`, `watchers`, `changesHandled`, `excludedFolders` (a count), `apps` (a count), `hotkey`,
  `hotkeyFallback`, `webEngine`, `trayHosted`, `look`, `lastCrash`.
- Hub's one tray icon (`tray-host`, `notify Find\t...`), `theme.json` mode + accent (own accent gold `#F2C14E`), crash reports in
  `%APPDATA%\HallowFind\crashes` (never sent), updates from `Dom428/hallow-find` releases (SHA-256 checked, asks first).

### What Hub, Setup and Remote need to add later (not done here)

- **Hallow Hub**
  - `src\Family.cs` - add `"Find"` to `FamilyTray.Newer` so it gets a submenu in a fixed place (the generic pipe discovery already
    works: Find answers `menu` / `invoke`). `Family.DataDir("Find")` is `%APPDATA%\HallowFind` (roaming, the default branch).
  - `src\FamilyPage.cs` - `FamilyBoard.Layout`: `"Find"` in the everyday group; `Icon`: `"magnifying-glass"`; `Blurb`:
    "Instant search: files on every drive, apps, sums and settings"; `WithSettings`: add `"Find"` (`open settings` works);
    privacy filter `Allowed`: `{ "Find", new[] { "running b", "indexState s", "entries n", "files n", "folders n", "progress n", "pausedForGame b", "lastRebuild s", "hotkey s", "hotkeyFallback b" } }`.
  - Card actions: "Search" (`open`), "Rebuild index" (`rebuild`, greyed while `indexState` is building / refreshing), a progress
    line from `progress` / `scanned`. Never ask for or show results - there's no command that returns them.
  - `FamilyRestart` restarts it after updates with `--tray` like the others (send `quit` first so the index is saved).
- **Hallow Setup**
  - `src\Setup.cs` - `Apps`: `new HallowApp { Name = "Find", Icon = "magnifying-glass", Desc = "Instant search: every file on your drives as you type, apps, sums and units, the web, Windows settings - no admin, nothing leaves the PC" }`;
    repo `Dom428/hallow-find`; start with Windows = `"<exe>" --tray`.
  - `src\icons\find.png` for the catalogue. `Uninstall.cs`: besides `%APPDATA%\HallowFind`, remove
    **`%LOCALAPPDATA%\HallowFind`** (the index - every file name on the PC) always, and say so: "Its file index is removed too."
    Call `HallowFind.exe --cmd quit` before stopping the process (the package's `Uninstall.ps1` does both).
  - Note on Alt+Space: if Setup also installs PowerToys-style launchers, mention that Find falls back to Ctrl+Alt+Space.
- **Hallow Remote** - a small "Find" panel: index state and counts from `status` (`entries`, `indexState`, `progress`),
  "Rebuild index" (`rebuild`), "Open search on the PC" (`open`). **No remote file search**: the pipe has no command that returns
  file names or paths, on purpose; if that's ever wanted it needs an explicit opt-in setting in Find first.

## Honest limits (compared with Everything)

- **No MFT / USN journal without admin**, so the **first index takes longer** (about 45 s for 1.6 million entries on an
  SSD here, longer on hard disks and at background priority while you're busy) where Everything takes seconds.
- **Changes are caught a little later**: `FileSystemWatcher` events are batched (~150-550 ms), and when Windows' buffer
  overflows the affected top-level folder is listed again, which can take seconds for a big one. Changes made **while Hallow
  Find isn't running** are caught by the background walk after the next start (Everything reads them from the journal).
- No folder sizes, no content search, no network shares or removable drives, no regex (yet - see ROADMAP).
- Memory: ~80-90 bytes per entry (about 130 MB for 1.6 million) - Everything is leaner.
- One-letter queries match most of the index: they're still fast, but the "N of M" count is mostly noise.
- The search bar is WPF at the system DPI (sharp, positioned per monitor, but not re-scaled when monitors have different scales).
- Packaged apps are launched through `explorer.exe shell:AppsFolder\<id>` (the documented shell route), not the app activation API.

## Build and test

```powershell
.\build.ps1          # HallowFind.exe (Windows' own .NET Framework 4.8 csc, C# 5 - nothing to install)
.\build.ps1 -Tests   # also tests\FindTests.exe
tests\FindTests.exe  # 172 checks, ~20 s (includes the 1.5 M entry timing)
HallowFind.exe --snap snaps                    # dark + light PNGs of every window from made-up data
HallowFind.exe --time-walk C: <temp folder>    # developer timing: walks one drive read-only, writes numbers only, deletes its index copy
```

Test mode (`HALLOW_FIND_TESTDIR` = data **and** index folder) indexes only folders inside the test folder, uses its own pipe and
mutex, registers no hotkey, shows no tray icon, never checks for updates, and **never launches anything** (`RecordingLauncher`
writes requests down); Hallow apps are made up (`FakeFamilyLink`). Tests delete every file and folder they make by name - never
a recursive delete. Icons: `tools\gen-icons.ps1` copies Font Awesome Free path data from the sibling apps' `Icons.g.cs` (nothing
downloaded); `tools\make-icon.ps1` draws `src\hallow.ico`.

Icons: Font Awesome Free 7.3.1 by Fonticons, Inc. - CC BY 4.0 (`FontAwesome-LICENSE.txt`).
