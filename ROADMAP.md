# Hallow Find roadmap

## Done

| Version | What it added |
|---|---|
| **1.0** | Search bar on Alt+Space (Ctrl+Alt+Space when Alt+Space is taken; Win+ refused), centred on the mouse's monitor, keyboard first, groups Apps / Files & folders / Settings / Hallow / Calculator / Web. File index without admin or driver: background-mode `FindFirstFileEx` walk of every fixed drive, compact parallel arrays, `index.bin` for instant starts, `FileSystemWatcher` per drive split per top-level folder (overflow -> list that folder again), Rebuild, pause while gaming, default + user excludes, other profiles left out. Search: all words, quotes, -word, path words, ext / size / modified / folder / file / in / path filters, ranking (exact, prefix, recent, depth, noisy places), refine-while-typing. Apps (AppsFolder + Start menu, recent boost), calculator + units, web engines, 71 Windows settings pages, Hallow commands from the running apps' menus. Family: pipe (no search over it), status.json counts only, Hub's one icon, theme.json, crash reports, updater, `--snap`, `--time-walk` |
| **1.1** | Folder-scoped search: `--in "<folder>" [text]` and `open-in <folder>` on the pipe (for Hallow Files; still no path ever comes back). Removable drives opt-in per drive (by volume serial; indexed while plugged in, watched while present, dropped when pulled out) and network shares you add (refreshed every 30 min on the side and swapped in; watched only when the server supports it). `regex:` with a per-name timeout and a whole-search budget. Typo-tolerant app matching. Preview pane (Ctrl+P, off by default): shell thumbnails off the UI thread, first lines of text files, size / dates. Result actions: Ctrl+C copy file, Alt+Enter Properties, Delete -> Recycle Bin via `IFileOperation` (asks first), Open with..., Open in Hallow Files, right-click menu. Memory 79.8 -> 49.9 bytes per entry (one folded byte pool + case bits; wide names kept aside); `path:` / `in:` by a one-pass KMP over the folder tree instead of a folder-path cache (first query ~100 ms -> ~10-25 ms). `index.bin` format unchanged |
| **1.2** | Search inside files (opt-in): folders you pick, plain-text / code files only (never .env), size cap, a DPAPI-encrypted local inverted index built in background mode, paused for games, incremental refresh every 30 min; `content:` prefix with the matching line. Recent files (opened from the bar, topped up with the newest in Desktop / Documents / Downloads) and Frequent folders on the empty bar (local history.json, can be off / cleared). Pins to the top (Ctrl+Shift+P / right-click). Fix: the text preview wraps long lines and scrolls instead of clipping them |
| **1.4** | Inside files reads documents without new dependencies: .docx / .xlsx / .pptx through System.IO.Compression + XmlReader (no DTDs), .pdf through a small built-in reader (objects, object streams, FlateDecode, page tree, fonts' ToUnicode maps, Tj / TJ / ' / "; encrypted and scanned PDFs skipped); documents may be 8x the size cap. Saved searches (name a search with its filters and folder; Ctrl+S / the bookmark in the bar, or the new Saved searches page; pin, delete after asking; on the empty bar and found by name) and Recent searches (when you open a result; can be off / cleared). Update texts show a patch version (v1.4.1) |

## Ideas

| Idea | Notes |
|---|---|
| Admin "fast mode" (opt-in) | A tiny elevated helper that reads the MFT / USN journal for a seconds-long first index and exact catch-up after a restart - only if the user asks, and only that helper elevated |
| Catch-up without a full walk | Compare folder last-write times with index.bin and list only folders that changed (NTFS updates a folder's time when its entries change) - also the cheap way to refresh network shares |
| Wildcards inside words | `?` / `*` inside a word (`rep*rt`) matched on the folded pool without building strings (today `*` is dropped and `regex:` covers the rest) |
| Faster regex | Pull the literal parts out of the pattern and pre-filter on the folded pool before building name strings |
| Folder sizes | Sum file sizes up the parent links after a walk (Everything-style), shown on folder rows and for `size:` on folders |
| Recently opened files in ranking | 1.2 shows them on the empty bar; they could also rank a little higher in searches |
| Inside files: more kinds | (1.4 reads .docx / .xlsx / .pptx / .pdf itself.) OpenDocument (.odt / .ods), old binary .doc / .xls, text in PDF Form XObjects, phrases ("exact words"), a watcher instead of the 30-minute refresh |
| Saved searches: more | Show a saved search's match count on the empty bar; a Hub menu entry per pinned saved search |
| More result actions | Open in Terminal, Rename (F2) through `IFileOperation`, several selected results at once |
| Preview: more kinds | First page of documents through the shell's preview handlers; audio / video length |
| Per-monitor DPI | WPF per-monitor DPI needs an app manifest next to the exe |
| Hub / Setup / Remote / Files integration | See README "What Hub, Setup and Remote need to add later" (Files: switch "Open in Hallow Find" to `open-in`) |
