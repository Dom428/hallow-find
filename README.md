# Hallow Find

Instant search for Windows 11: every file and folder on your drives as you type, apps, quick sums and unit conversions, a web
search, Windows settings pages and Hallow commands, from one search bar on **Alt+Space**. Runs as you: no admin, no driver,
no service, and the index never leaves this PC. Part of the Hallow family (tray or Hallow Hub's one icon, the family pipe,
`status.json`, `theme.json` light / dark + accent, crash reports on this PC, updates from GitHub that ask first).

## What's new in 1.8

- **A new look**: neutral black or clean white instead of the purple tint, rounder corners, and the pages of the window as icons in a
  slim bar on the left (hover for the name) with Settings at the bottom. The search bar works as before.

## What's new in 1.7

- **Exact words inside files**: `content: "total due"` finds only files with those words **next to each other, in that order** (any
  case; spaces, punctuation and line breaks between them don't matter; before the closing quote is typed the last word may be half
  typed). **`-draft`** leaves out files with that whole word, `-"old copy"` those with these words together. The **filters** for
  names now work after `content:` too: `ext:pdf`, `in:projects`, `path:`, `size:`, `dm:month`, `file:<name>`, `*.xls`.
- How that works: the index knows which words a file has, not where, so it gives the files that have them all and those are read,
  names with the words first, then newest first, until 8 are found. Each search checks for about 0.15 s, shows what it has and goes
  on in the background; typing another letter stops it. What wasn't checked is said under the box: how many more files have the
  words, a file that couldn't be opened (listed last, marked as not checked), or the stop after 20,000 files.
- **The found words are marked** in the line under each file, and the line shown is the one with the exact words, or with the most
  of your words (before: the first line with the first word).
- **More kinds of documents**: old **PowerPoint .ppt** (97-2003: outline, text boxes, notes; no text left over from older saves),
  **numbers in .xls cells** as the sheet shows them (rounded to the format's decimals, percent, dates as `2026-03-14`, formula
  results; without thousands separators, so search `1234.50`), a row's cells on one line, **.rtf** and **.epub** (chapters in
  reading order). Not read: encrypted or copy-protected files, dates in .xlsx cells (still Excel's day numbers).
- **Your index stays**: `content.bin` from 1.6 works at once; the next update reads only the .xls files again (for their numbers)
  and the new kinds. The file keeps the old format with 8 bytes added at the end, so going back to 1.6 works too.
- **Faster**: on a made-up index of 100,000 files (the most it holds) a keystroke takes **73 -> 27-32 ms** (median).
- **Damaged or hostile files**: every document has a time limit, zip documents a limit on what really comes out of them (not what
  their headers claim), and nesting a depth limit. Fixes a crash: a PDF with thousands of brackets inside each other closed the app.
- Switches, tabs and option buttons work for screen readers and other accessibility tools.

## What's new in 1.6

- **Catching up at start without a full walk**: NTFS updates a folder's last-write time whenever something in it is added,
  removed or renamed, so after loading `index.bin` the next start reads **each folder's time once** (up to 4 threads in
  background mode, paused while you play) and lists again **only the folders whose time changed** - new folders are walked,
  gone ones dropped. On a made-up tree of 200,000 files in 10,521 folders: **0.12 s** with nothing changed and **0.16 s** with
  50 changed folders, against **0.39-0.45 s** for a full walk of the same (warm) tree; on a real drive, where a full walk takes
  tens of seconds, the gap is far bigger. A **full walk still runs** every 7 days (Settings > Index; 1-90), when the index doesn't
  hang together (a quick check of parents, flags and counts), when more than 30% of the folders (and over 5,000) changed, for
  drives that don't keep folder times reliably (FAT / exFAT USB sticks and network shares are walked on the side as before), and
  always with the new switch **"Quick catch-up"** off. Settings > Index says how the last start caught up ("37 folders had
  changed (of 18,422)") or why it walked everything.
- **Faster `regex:`**: the plain text every match must contain (`report_` and `.pdf` in `report_\d+\.pdf`) is pulled out of the
  pattern and checked on the folded name bytes first; only names that have it get a string built and the regex run. On 1.5
  million names: **~95-200 ms -> ~2-5 ms** for patterns with plain text in them (28x over 13 patterns); patterns without any
  (`\.(mp3|flac)$`, `^x`, anything with a top-level `|`) are as before. Same matches, same order (checked against the old path).
- **Inside files reads more kinds**: OpenDocument **.odt / .ods / .odp** (content.xml, no DTDs; tracked-changes deletions left
  out) and old binary **Word .doc** (Word 97-2003: the piece table, 8-bit and UTF-16 text, the shown text of fields) and **Excel
  .xls** (Excel 97-2003: sheet names, shared strings - also split over CONTINUE records - and labels), through a small compound
  file reader with every offset, chain and size checked. Not read, and said so: encrypted or password-protected files, Word 6/95
  and Excel 5/95 files, numbers in .xls cells, PowerPoint .ppt.
- **More result actions**: **Open in Terminal** (Ctrl+T or right-click: Windows Terminal in the file's folder, PowerShell
  where it isn't installed), **Rename (F2)**: a strip under the box with the name selected (without its extension), checked as
  you type (no `\ / : * ? " < > |`, no CON / NUL ..., no name that's there already) and done through `IFileOperation`, so File
  Explorer's **Undo (Ctrl+Z)** puts the old name back. **Several results at once**: Ctrl+click picks rows, Shift+click a run,
  Shift+Up / Down extends; then Enter opens them all (asks above 12), Ctrl+Enter opens the folders they're in (each once),
  Ctrl+C copies them as files, Ctrl+Shift+C copies their paths (one per line), Delete moves them to the Recycle Bin in one
  operation (asks first, undoable), and the right-click menu works on all of them. Esc or a plain click lets them go.
  (Ctrl+click on a file row used to open its folder - Ctrl+Enter and the folder button under the mouse still do.)
- **Saved searches show their match count** ("5 matches · ext:pdf invoice dm:month") on the empty bar and the Saved searches
  page - counted with one quick search each, kept 30 s. `content:` ones count files with those words; `regex:`, sums and web
  searches show no count.

## What's new in 1.5

- **Folder sizes**, Everything-style: every file's size is added to each folder above it as the index is built (and summed
  again in one pass when `index.bin` loads), so folder rows show **everything in them** (`Backups · 7.7 GB`), the preview pane
  shows it too ("everything in it"), and **`size:` works on folders** with `folder:` - `folder: size:>1gb` lists the big folders.
  It stays right as things change: a file that grows, shrinks, appears or goes moves every folder above it by the difference; a
  removed or refreshed folder takes its whole total along. `size:` on its own is still files only, as before. `index.bin` still
  writes 0 for folders, so its format (which Hallow Files reads) is unchanged. Sizes over 1 TB show as TB.
- **Recently opened files rank a little higher** in searches (1.2 showed them only on the empty bar): a file you opened from the
  bar gets 40 + 60 points per open, fading by half each week, at most 150 - enough to lift it above an equally good match, not
  enough to beat a much better name. In folder-scoped searches too; off with "Remember what I open".
- **Wildcards inside words**: `rep*rt`, `img_20??`, `q*final` - `*` is any run of characters (none too), `?` exactly one. They're
  matched piece by piece straight on the folded name bytes - no name strings are built - so they're about as quick as plain words
  (1.5 million entries: median ~3 ms, plain words ~2.5 ms) and they refine while you type like other words. They work in
  `-word` and `file:word` too; `*` at either end still means nothing, `*.pdf` is still a file type, and the bold letters in a row
  are the ones you typed. (A box that *starts* with `?` is still a web search.)
- Fixed: with many results of the same score, the top 8 could differ between a fresh search and the same search typed letter by
  letter (the per-core heaps broke ties differently from the final sort).

## What's new in 1.4

- **Search inside documents**: the inside-files index (Settings > **Inside files**) now also reads **Word (.docx), Excel (.xlsx)
  and PowerPoint (.pptx)** - paragraphs, headers and footers, cells (shared and inline strings, numbers), slides and their notes -
  and **PDF** text. Office files are zip files of XML, read with .NET's own System.IO.Compression and an XmlReader that refuses DTDs
  and external entities; PDFs through a small reader built into Hallow Find (Flate streams, object streams, the pages' fonts and
  their ToUnicode maps). Nothing new to install, no macros run, Office is never opened. Not read: encrypted PDFs, scanned PDFs
  (pictures of text) and the old binary .doc / .xls. Documents are compressed, so they may be up to 8x the size cap. `content:
  quarterly revenue` finds them with the line it's on.
- **Saved searches**: type a search - words, filters (`ext:pdf invoice dm:month`) and the folder chip too - and press **Ctrl+S**
  (or the bookmark at the end of the box), give it a name, Enter. Saved searches show on the empty bar (pinned ones first) and
  when you type their name; Enter runs one. The settings window has a new **Saved searches** page to add, run, **pin** and
  **delete** them (delete asks first and says it can't be undone). Up to 50.
- **Recent searches**: a search counts when you open one of its results; the last ones show on the empty bar (Enter runs it
  again; right-click to save or forget it). "Remember my searches" in Settings (on by default) and "Clear recent searches" (asks
  first). Kept in `history.json` on this PC only; `status.json` gets `savedSearches` and `rememberSearches` - counts, never text.
- The update notice and install question show a patch release's full number (v1.4.1).

## What's new in 1.3

- **A cleaner, calmer look matching Hallow Hub 2.28 / 2.29**, in light and dark. The search bar: one quiet card without lines
  inside, results as calm rows (the words you typed in bold, the selected row on a lighter surface) whose actions - **open the
  folder, copy the path, pin, More** - show under the mouse and on the selected row, and the filters as **quiet pills** under the
  box (Folders, Files, Documents, Pictures, Videos, Today, This week, Over 100 MB - each one adds or takes out the same filter you
  can type, one per kind). The preview sits on a lighter panel. The settings window: **text tabs** (Index, Inside files, Settings,
  Search tips) with the accent underline, **Open search** as the one accent button, cards without borders, quiet buttons, list
  rows whose Remove shows under the mouse, slim scroll bars and a **slim status bar** with the index's progress. Notices are calm
  too (the 1.2.1 fix stays). Nothing else changed: same keys, settings, pipe, `status.json` and tray.

## What's new in 1.2

- **Search inside files** (opt-in, Settings > **Inside files**): pick folders and type **`content:` and the words** in the search bar
  (`content: invoice 2025`) - files that have every word (the last one may be the start of a word), newest first, each with the
  line where the word is. Only plain-text and code files (the preview pane's text types - **never `.env`**), up to a size cap
  (256 KB / **1 MB** / 4 MB), never inside `node_modules`, `.git`, `bin`, `obj` and the like, never binaries. A **local inverted
  index** (every word -> the files that have it) in `%LOCALAPPDATA%\HallowFind\content.bin`, **encrypted for your Windows account
  (DPAPI)**; built on one thread in Windows' **background mode** (lowest CPU and I/O priority), **paused while a game or a
  full-screen app runs**, refreshed every 30 minutes (and "Update now") reading only files whose size or time changed. Turning it
  off deletes content.bin.
- **Recent files and Frequent folders** when the box is empty (after Pinned and Recent apps): files you opened from the bar (newest
  first), topped up with the newest files in Desktop, Documents and Downloads from the index (nothing is read), and the folders you
  open most (opening a file counts for its folder; a week halves a count). Kept next to the index in
  `%LOCALAPPDATA%\HallowFind\history.json` (local, never over the pipe); "Remember the files and folders I open" can be switched
  off, and "Clear the history" forgets them.
- **Pin results to the top**: **Ctrl+Shift+P** (or right-click > Pin to the top) on a file, folder, app, settings page or Hallow
  command. Pins come first when the box is empty, and a pin that matches what you type goes on top of the results (never twice).
  Up to 40; Ctrl+Shift+P again (or Unpin) removes it; "Unpin all" in Settings.
- **Fix: the text preview no longer cuts long lines off** at the pane's edge (1.1 clipped them and stopped reading a line at 160
  characters): lines now **wrap** to the pane's width (up to 2000 characters a line), and text taller than the pane scrolls.

## What's new in 1.1

- **Search one folder**: `HallowFind.exe --in "<folder>" [text]` (and `open-in <folder>` on the pipe, for Hallow Files' "Open in
  Hallow Find") opens the bar scoped to that folder - a chip in the box, only files and folders under it, newest first while
  nothing is typed. Backspace on an empty box (or the chip's x) searches everywhere again. The pipe still never returns a path.
- **USB drives, memory cards and network folders**, opt-in: switch a removable drive on in Settings and it's indexed whenever
  it's plugged in (remembered by its volume serial number, whatever letter it gets), watched while present and dropped from the
  index when it's pulled out. Network folders (`\\server\share` or a mapped letter) only when you add them: walked again every
  30 minutes on the side (the old list answers until the new one is swapped in), watched only when the server supports change
  notifications, left out while they don't answer.
- **`regex:`** - a .NET regular expression on the name (any case), with other filters or words; a per-name timeout (250 ms) and
  a 2 s budget for the whole search stop a runaway pattern, and the bar says the results are partial.
- **Typo-tolerant apps**: `notpad`, `fierfox`, `calcualtor`, `visul studio` still find the app (exact matches always rank first).
- **Preview pane** (Ctrl+P or Settings, off by default): Windows' own thumbnail for pictures, videos and PDFs (taken off the UI
  thread), the first lines of text files, size and dates; item counts for folders.
- **Result actions**: Ctrl+C copies the file (paste it in Explorer), Alt+Enter shows Properties, Delete moves it to the Recycle
  Bin through the shell's own `IFileOperation` (asks first; undo works in Explorer), right-click / the menu key for Open with...
  (Windows' dialog - it never changes your defaults) and **Open in Hallow Files** when it's installed.
- **Leaner and quicker**: the index keeps each name once, folded to one byte per character plus one "upper case" bit (names with
  characters beyond Latin-1 keep their text as well) - **49.9 bytes per entry instead of 79.8** on the 1.5 million entry test
  index (71 MB instead of 114 MB). `path:` / `in:` no longer build a folder-path cache: one pass over the folder tree with a KMP
  matcher - the first such query takes **~8-25 ms instead of ~100 ms**. `index.bin` is unchanged (format "HFIX" v1).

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
| Ctrl+C | copy the file itself (on a file or folder; with text selected in the box it copies the text) |
| Ctrl+Shift+C | copy the path |
| Alt+Enter | Properties (Windows' own window) |
| Delete | move it to the Recycle Bin - asks first (only with the caret at the end of the box, so Delete still edits text) |
| right-click / menu key / Shift+F10 | Open, Open the folder it's in, Open with..., Open in Hallow Files, Open in Terminal, Rename..., Copy, Copy path, Recycle Bin, Properties |
| Ctrl+P | show / hide the preview pane |
| Ctrl+Shift+P | pin the result to the top / unpin it (1.2) |
| F2 | rename the file or folder (1.6) - a strip under the box; Enter renames through `IFileOperation` (File Explorer's Ctrl+Z undoes it), Esc cancels |
| Ctrl+T | open a terminal in its folder (1.6): Windows Terminal, else PowerShell |
| Ctrl+click / Shift+click, Shift+Up / Down | pick several files and folders (1.6); Enter, Ctrl+Enter, Ctrl+C, Ctrl+Shift+C, Delete and the right-click menu then work on all of them |
| Ctrl+S | save the search under a name (1.4) - Enter on a saved or recent search runs it again; Delete on a saved one deletes it (asks first) |
| Backspace on an empty box | leave the folder scope (`--in`) |
| Esc / clicking elsewhere | close |

  There's no "run as administrator": Hallow Find never elevates anything.
- **Groups**, in this order: **Apps, Files & folders, Settings, Hallow, Calculator, Web** - except that a sum jumps to the top
  when what you typed is one. Each group shows its best few ("8 of 12,345" for files).
- The empty bar shows your recently launched apps and a few tips.
- **Prefixes**: `= 2+2` (calculator only), `> night` (Hallow commands only), `g weather` / `ddg` / `b` / `br` / `? cats`
  (the web only), `content: words` (inside files, 1.2; 1.7: `"exact words"`, `-word` and filters).
- The empty bar (1.2): **Pinned**, **Recent apps**, **Recent files**, **Frequent folders** - and the tips while there's little else.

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
   pool where every name is folded to one byte per character (lower case; Latin-1 characters as themselves, anything else
   hashed and checked again exactly) for fast case-insensitive matching, one "upper case" bit per character that gives the
   original name back, flags, size, modified time (minutes), and first-child / next-sibling links for finding a path without a
   dictionary. Names with characters beyond Latin-1 (CJK, Greek, emoji ...) also keep their own text. Parents always come
   before their children. About **32 bytes per entry plus 1.125 per name character**: **~50 bytes per entry** with 16-character
   names, about **80 MB for 1.6 million** (1.0 kept a UTF-16 copy of every name as well: ~80-85 bytes per entry).
3. **Save** it to `%LOCALAPPDATA%\HallowFind\index.bin` (local, never roams) after each walk, every 10 minutes when it changed,
   and on quit - **0.1 s** to save or load 1.6 million entries. The next start answers searches at once from the saved
   index; then (unless switched off) it **catches up** with what changed while Hallow Find was closed - 1.6: by reading each
   folder's last-write time and listing again only the folders that changed (a full background walk every 7 days, or when the
   index looks wrong, most folders changed or a drive doesn't keep folder times; the old index keeps answering meanwhile).
4. **Keep it current** with `FileSystemWatcher`: per drive, one watcher for the drive's own files plus one per top-level
   folder, so when Windows' change buffer overflows (a huge copy or unzip) only **that top-level folder is listed again**.
   Every event is handled by looking at the path again (there? folder? size? time?), so events can be merged, repeated or
   replayed safely; a new folder is listed with everything in it, a renamed folder keeps its contents. Events that arrive
   during a walk are replayed on the new index before it goes live.
5. **Rebuild index** (Settings, tray, Hub, `rebuild` on the pipe) walks everything again from scratch; search keeps working.
6. **Drives that come and go** (checked every 4 s, off the UI thread): a removable drive you switched on is walked when it
   appears and dropped when it goes; switching a fixed drive on or off walks or drops just that drive. Network folders you added
   are asked every minute whether they answer (5 s limit, never on the UI thread) and walked again every 30 minutes into a
   separate index that's swapped in when it's done; a share whose server supports change notifications also gets one watcher.

### Searching

- Every word must be in the **name**, in any order, any case (`tax 2025`); `"quoted words"` stay together; `-word` leaves names
  out; a word with a backslash matches the **whole path** (`src\app`); `?` / `*` inside a word are wildcards (`rep*rt`, 1.5).
- Filters: `ext:pdf;docx` / `*.psd`, `folder:` (folders only), `file:` (files only), `folder:<text>` or `in:<text>` (inside a
  folder whose path has it), `path:<text>`, `size:>100mb` / `size:<1kb` / `size:10mb..1gb` / `size:empty|tiny|small|medium|large|huge|gigantic`
  (1 KB = 1024 bytes, like Explorer; files only, or folders by everything in them with `folder:` - 1.5), `modified:today|yesterday|week|month|year` / `modified:>2025-01-01` / `dm:2024` / `dm:2025-03`,
  `regex:<pattern>` (case-insensitive .NET regex on the name; `regex:"a b"` when it has spaces).
  A filter that doesn't make sense is shown under the box instead of being guessed.
- **One folder**: `HallowFind.exe --in "<folder>" [text]` or `open-in <folder>` on the pipe - only what's under that folder (one
  pass from the folder's slot on: parents come before children).
- One pass over the folded names, split across the CPU cores (`Parallel.For` over blocks of 32k entries); matches go into one
  reused buffer, the best results into a small heap per block. **While you type**, a query that only adds letters re-checks
  just the previous query's matches. `path:` / `in:` run a KMP matcher down the folder tree once (each folder carries its
  parent's match state, so a match can span folder names) - no folder-path strings are built; the last few results are kept
  until folders change.
- `regex:` builds the name string for each candidate, so it's the slow filter (tens of ms on 300,000 names) - 1.6: unless the
  pattern has plain text in it, which is checked on the folded bytes first (~2-5 ms on 1.5 M names); each name gets 250 ms
  and the whole search 2 s before it stops and says the results are partial.
- **Ranking**: exact name, then exact name without the extension, then names starting with the first word, words at word
  starts; folders slightly up; **recently modified** up (a day, a week, a month, a year); **deep paths** and noisy places
  (AppData, node_modules, .git, Windows, ProgramData ...) down; shorter names first; 1.5: files you opened recently a little up
  (40-150 points, fading by half each week).

### Measured

- **1.7 inside files** (`tests\FindTests.exe --bench-content`): a made-up index of 100,000 files with about 250 different words each
  (60,000 words), 10 searches typed letter by letter (115 keystrokes): 1.6 median 73 ms, p95 121 ms, max 143 ms; **1.7 median 27-32 ms,
  p95 43-59 ms, max 48-66 ms** (three runs). Exact words on 20,000 made-up files on the disk (warm cache): first answer 25-32 ms when
  matches are common; when 19,904 files have the words but hardly any has them together: 0.15 s to the first answer, about 0.12 ms
  a file after that.
- **Real `C:\` walk** on the development PC (read-only, one time, `--time-walk`): **45.9 s** for **1,593,386 entries**
  (1,403,923 files, 189,463 folders; 120 unreadable folders skipped), index.bin 82 MB, save 0.10 s, load 0.09 s; searches on it:
  median 5.4 ms, p95 12.8 ms. A second start loads that in a tenth of a second.
- **Synthetic 1.5 million entries** (`tests\FindTests.exe`): fresh queries median **~2-5 ms**, p95 **~4-8 ms**; typing
  keystroke by keystroke median **~1-4 ms**, p95 **~4-8 ms** (12-core Ryzen desktop, depending on what else runs; search is split
  across cores, so a 4-core laptop is roughly 2-3x slower - still well inside 30 ms). index.bin 72 MB, save / load 0.07-0.1 s.
- **1.6 catch-up at start** (`tests\FindTests.exe --bench-catchup`, a made-up tree of 200,000 files in 10,521 folders in the
  temp folder, deleted after): full walk 0.45 s (warm cache: 0.39 s); catch-up with nothing changed **0.12 s**, with 50 folders
  changed **0.16 s** (49 listed again), index = disk afterwards. **1.6 `regex:`** on the 1.5 M synthetic index, best of 3:
  `report_\w+\.pdf` 94 -> 3 ms, `^img_2019\d{4}_\d+\.jpg$` 109 -> 3 ms, `(?:alpha|beta)-gamma` 197 -> 3 ms, `^[a-z]+_[a-z]+\.cs$`
  173 -> 16 ms; `\.(mp3|flac)$` (no plain text) 256 -> 228 ms.
- **1.0 -> 1.1 on the same synthetic index**: memory **79.8 -> 49.9 bytes per entry** (114 -> 71 MB on the heap, 15.9-character
  names); the first `path:` query **~92-104 ms -> ~14-26 ms**, the first `in:` query after a folder change **~92-114 ms -> ~7-16 ms**
  (same match counts). Ordinary searches didn't get slower: they scan the same folded bytes as before.

## Apps, sums, the web, settings, Hallow commands

- **Apps**: Windows' own app list (`shell:AppsFolder` through `IShellItem` / `IEnumShellItems` - the same list as Start's "All
  apps": desktop programs and Store / packaged apps) plus the Start menu shortcuts (all users and yours) so Ctrl+Enter can open
  the program's folder. Matched by name or initials (`vsc` -> Visual Studio Code), and with a typo or two (`notpad`, `fierfox`:
  1 edit for words of 3-5 letters, 2 for longer ones; a swapped pair counts as one; exact matches rank first). Launched through the shell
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
- **USB drives, memory cards and network folders** are never indexed unless you switch them on / add them in Settings.
- The **preview pane** is off by default; when on, it reads only the selected file (a thumbnail from Windows' own thumbnail
  cache, or the first 16 KB of a text file) and nothing is kept. File-type icons in the list are still by extension only.
- **Delete** always asks, and goes to the Recycle Bin (Explorer can undo it). Open with... hides "Always use this app", so it
  never changes your default apps.
- **Inside files** (1.2) is off until you turn it on and only reads the folders you pick; its word index is encrypted with DPAPI
  and deleted when you turn it off. **history.json** (1.2: files / folders opened from the bar, pins) stays next to the index.
- **Nothing private over the pipe**: there is deliberately no `search` command; `status` and `status.json` hold **counts and
  states only** (no file name, folder, path or search text). Crash reports stay on this PC and hold only what broke.

## Hallow family

- **Pipe** `HallowFamily.Find.<user>` (this Windows user only, never the network); `HallowFind.exe --cmd <line>` prints the reply
  (exit 0 ok, 1 error, 2 not running):

| Command | Reply |
|---|---|
| `ping` | `ok {"app":"Find","version":"1.2","look":"dark"}` |
| `status` | `ok <status.json>` |
| `open` / `open settings\|index\|tips` | `ok` - the search bar / the settings window |
| `open-in <folder>` | `ok` - the search bar scoped to that folder (a full path to an existing folder), or `error not a folder`. The reply never holds a path or a result. `HallowFind.exe --in "<folder>" [text]` sends `open-in <folder><TAB><text>` when Find already runs |
| `rebuild` | `ok {"started":true,"indexState":"refreshing"}` |
| `search ...` | `error not available over the pipe - file names and searches stay inside Hallow Find` |
| `menu` / `invoke <id>` | Hub's tray menu: `search`, `rebuild`, `settings`; 1.2: `content-refresh` (only while search inside files is on) |
| `quit` | `ok`, then it saves the index and exits |

- **status.json** (`%APPDATA%\HallowFind`): `app`, `version`, `updated`, `running`, `indexState` (loading / building / refreshing /
  ready / paused), `entries`, `files`, `folders`, `drives` (a count), `removableDrives`, `networkShares`, `networkUnwatched`
  (counts), `progress` (-1 = unknown), `scanned`, `pausedForGame`,
  `lastRebuild`, `lastRebuildSeconds`, `watchers`, `changesHandled`, `excludedFolders` (a count), `apps` (a count), `hotkey`,
  `hotkeyFallback`, `webEngine`, `trayHosted`, `look`, `lastCrash`. 1.2 adds `contentOn`, `contentState` (off / building / ready /
  paused), `contentFolders` and `contentFiles` (counts), `pins` (a count), `rememberOpened` - never a word, file name or folder.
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
- **Hallow Files** (1.1 - nothing it *must* change: `index.bin` is still "HFIX" v1, byte for byte the same layout)
  - `src\App.cs` `OpenInFind(dir)`: send **`open-in <dir>`** instead of `open` (the bar opens scoped to that folder - drop the
    "add in:<name>" hint), and when Find isn't running start `HallowFind.exe --in "<dir>"` instead of the bare exe.
  - The index can now have roots that aren't drive letters or test folders: a removable drive's letter (only while it's plugged
    in and switched on) and **network shares as `\\server\share`** (Files' `FindIndex.Find` already matches any root by prefix).
    Network roots can be up to 30 minutes behind - Files already checks results against the disk.
  - Optional: Files' own result actions could call Find's `open-in` for "Search in this folder" from its context menu.
- **Hallow Remote** - a small "Find" panel: index state and counts from `status` (`entries`, `indexState`, `progress`),
  "Rebuild index" (`rebuild`), "Open search on the PC" (`open`). **No remote file search**: the pipe has no command that returns
  file names or paths, on purpose; if that's ever wanted it needs an explicit opt-in setting in Find first.

## Honest limits (compared with Everything)

- **No MFT / USN journal without admin**, so the **first index takes longer** (about 45 s for 1.6 million entries on an
  SSD here, longer on hard disks and at background priority while you're busy) where Everything takes seconds.
- **Changes are caught a little later**: `FileSystemWatcher` events are batched (~150-550 ms), and when Windows' buffer
  overflows the affected top-level folder is listed again, which can take seconds for a big one. Changes made **while Hallow
  Find isn't running** are caught at the next start from folder times (1.6): a file whose contents changed without anything in
  its folder being added, removed or renamed keeps its old size and date until the weekly full walk (Everything reads it all from
  the journal).
- **Inside files (1.2)** is a word index, not Everything's content search: only the folders you pick, plain-text / code files
  under the cap and documents (.docx / .xlsx / .pptx / .pdf since 1.4, .odt / .ods / .odp / .doc / .xls since 1.6, .ppt / .rtf / .epub since 1.7; no zip contents), words of 2-48 letters / digits / _ (no punctuation; `camelCase` and
  `snake_case` stay one word - type their start), up to 100,000 files. Exact words (1.7) are checked by reading the
  files that have them all, so with very common words not every file is checked (the search bar says how many weren't). It's refreshed every 30 minutes, not watched, so a file
  you just saved may need "Update now". The first build of a big folder takes a while at background priority.
- Folder sizes (1.5) add up what is indexed: excluded folders, unreadable folders and hard links counted twice are not the
  disk usage Explorer or Everything may show. Network shares are walked, not journaled: without change
  notifications from the server they're up to 30 minutes behind; a removable drive is walked again each time it's plugged in.
- `regex:` without plain text in the pattern (`\.(mp3|flac)$`, `^x`, a top-level `|`) is much slower than words (it builds each
  name as a string) and stops after 2 s on a huge index.
- Memory: ~50 bytes per entry (about 80 MB for 1.6 million) - closer to Everything, which is still leaner.
- One-letter queries match most of the index: they're still fast, but the "N of M" count is mostly noise.
- The search bar is WPF at the system DPI (sharp, positioned per monitor, but not re-scaled when monitors have different scales).
- Packaged apps are launched through `explorer.exe shell:AppsFolder\<id>` (the documented shell route), not the app activation API.

## Build and test

```powershell
.\build.ps1          # HallowFind.exe (Windows' own .NET Framework 4.8 csc, C# 5 - nothing to install)
.\build.ps1 -Tests   # also tests\FindTests.exe
tests\FindTests.exe  # 605 checks, ~40 s (includes the 1.5 M entry timings - plain, 1.5 wildcard words and 1.6 regex - and the 1.0 -> 1.1 memory / path: measurements)
tests\FindTests.exe --bench-catchup [files]  # 1.6: times a catch-up on a made-up 200,000 file tree in the temp folder (deleted after)
tests\FindTests.exe --bench-content [files]  # 1.7: times inside-files searches on a made-up 100,000 file index, and exact words on 20,000 made-up files (deleted after)
HallowFind.exe --snap snaps                    # dark + light PNGs of every window from made-up data (41 per look)
HallowFind.exe --in "<folder>" [text]          # the search bar scoped to one folder
HallowFind.exe --time-walk C: <temp folder>    # developer timing: walks one drive read-only, writes numbers only, deletes its index copy
```

Test mode (`HALLOW_FIND_TESTDIR` = data **and** index folder) indexes only folders inside the test folder, uses its own pipe and
mutex, registers no hotkey, shows no tray icon, never checks for updates, and **never launches anything** (`RecordingLauncher`
writes requests down - Delete / Properties / Open with / Copy file / Open in Hallow Files too); Hallow apps are made up
(`FakeFamilyLink`), drives are made up (`FakeDrives`: "USB sticks" and "network shares" are folders inside the test folder).
The real `IFileOperation` delete is only exercised on temp files in the test folder (without the Recycle Bin), and refuses any
path outside the test folder in test mode. 1.2's tests (`tests\FindTests12.cs`) build the inside-files index from files in the
test folder only (content.bin and history.json are written there and deleted); 1.5's (`tests\FindTests15.cs`) use made-up indexes in memory (one index.bin written in the test folder and deleted). Tests delete every file and folder they make by name - never a recursive delete. Icons: `tools\gen-icons.ps1` copies Font Awesome Free path data from the sibling apps' `Icons.g.cs` (nothing
downloaded); `tools\make-icon.ps1` draws `src\hallow.ico`.

Icons: Font Awesome Free 7.3.1 by Fonticons, Inc. - CC BY 4.0 (`FontAwesome-LICENSE.txt`).
