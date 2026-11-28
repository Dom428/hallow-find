# Hallow Find roadmap

## Done

| Version | What it added |
|---|---|
| **1.0** | Search bar on Alt+Space (Ctrl+Alt+Space when Alt+Space is taken; Win+ refused), centred on the mouse's monitor, keyboard first, groups Apps / Files & folders / Settings / Hallow / Calculator / Web. File index without admin or driver: background-mode `FindFirstFileEx` walk of every fixed drive, compact parallel arrays, `index.bin` for instant starts, `FileSystemWatcher` per drive split per top-level folder (overflow -> list that folder again), Rebuild, pause while gaming, default + user excludes, other profiles left out. Search: all words, quotes, -word, path words, ext / size / modified / folder / file / in / path filters, ranking (exact, prefix, recent, depth, noisy places), refine-while-typing. Apps (AppsFolder + Start menu, recent boost), calculator + units, web engines, 71 Windows settings pages, Hallow commands from the running apps' menus. Family: pipe (no search over it), status.json counts only, Hub's one icon, theme.json, crash reports, updater, `--snap`, `--time-walk` |

## Ideas

| Idea | Notes |
|---|---|
| Admin "fast mode" (opt-in) | A tiny elevated helper that reads the MFT / USN journal for a seconds-long first index and exact catch-up after a restart - only if the user asks, and only that helper elevated |
| Catch-up without a full walk | Compare folder last-write times with index.bin and list only folders that changed (NTFS updates a folder's time when its entries change) |
| Regex and wildcards | `regex:` and `?` / `*` inside words, on the folded pool |
| Smaller index | Names in a byte pool when they're Latin-1, folded pool built on demand - roughly half the memory |
| Folder sizes | Sum file sizes up the parent links after a walk (Everything-style), shown on folder rows and for `size:` on folders |
| Recently opened files | Boost files opened from Find (kept in a local list, off by default) |
| Preview pane | Shift+Space: a quick look at the selected file (image, text, PDF first page) |
| More result actions | Right-click / Alt+Enter: copy path, open with, properties, open in terminal |
| Removable / network drives | Opt-in per drive, walked on demand, never watched while unplugged |
| Per-monitor DPI | WPF per-monitor DPI needs an app manifest next to the exe |
| Hub / Setup / Remote integration | See README "What Hub, Setup and Remote need to add later" |
