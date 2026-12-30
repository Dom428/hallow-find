HALLOW FIND 1.8 - instant search for Windows 11

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

NEW IN 1.8
- A new look: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name).

NEW IN 1.7
- Search inside files for exact words:  content: "total due"  finds those words next to each other, in that order. -draft
  leaves out files with that word, and filters work too:  content: "total due" -draft ext:pdf dm:month
- The found words are marked in the line under each file.
- Also reads old PowerPoint files (.ppt, 97-2003), numbers and dates in old Excel files (.xls), rich text (.rtf) and e-books
  (.epub). Not read: encrypted or copy-protected files.
- Your inside-files index is kept; the next update only reads old Excel files again and adds the new kinds.
- Inside-files searches are more than twice as fast, and damaged or made-to-harm documents can't hang or close the app.
- Switches, tabs and option buttons work for screen readers and other accessibility tools.

NEW IN 1.6
- Starts catch up much faster: only the folders that changed while Hallow Find was closed are looked at again (a full walk
  still runs once a week; Settings > Index > "Quick catch-up").
- regex: searches with plain text in them (regex:report_\d+\.pdf) are about 30x faster.
- Search inside files also reads OpenDocument (.odt .ods .odp) and old Word / Excel files (.doc .xls, 97-2003). Not read:
  encrypted files, Word 6/95, Excel 5/95, .ppt.
- F2 renames a result (File Explorer's Undo puts the old name back), Ctrl+T opens a terminal in its folder, and Ctrl+click /
  Shift+click picks several results to open, copy or move to the Recycle Bin together (asks first). Ctrl+click no longer
  opens the folder - Ctrl+Enter still does.
- Saved searches show how many matches they have.

NEW IN 1.5
- Folder sizes: folder rows (and the preview) show everything in the folder added up, and  folder: size:>1gb  finds the
  big folders. Kept up to date as files change.
- Files you opened recently from the search bar now rank a little higher in searches too (off with "Remember what I open").
- Wildcards inside a word:  rep*rt  or  img_20??  (* = any letters, ? = exactly one) - as quick as plain words.

NEW IN 1.4
- Search inside files now reads Word, Excel, PowerPoint (.docx .xlsx .pptx) and PDF text too - nothing new to install,
  no macros run. Not read: encrypted or scanned PDFs, old .doc / .xls.
- Saved searches: type a search, press Ctrl+S, name it. They show on the empty search bar and on the new Saved searches
  page in Settings (run, pin, delete - delete asks first).
- Recent searches on the empty bar (Settings: "Remember my searches", "Clear recent searches").

NEW IN 1.3
- A cleaner, calmer look matching Hallow Hub, in light and dark: quiet result rows whose actions (open the folder, copy the
  path, pin, more) show under the mouse, the filters as quiet pills under the search box (Folders, Documents, Pictures, Today,
  This week ...), text tabs and a slim status bar in the settings window. Same keys and settings as before.

NEW IN 1.2
- Search inside files: Settings > Inside files - turn it on, pick folders, then type  content: invoice 2025  in the search
  bar. Only text and code files (never .env), up to 1 MB each by default; the word index is encrypted for your Windows account,
  built at background priority and paused while you play.
- The empty search bar shows your pins, recent apps, recent files and frequent folders (kept only on this PC; can be
  switched off and cleared in Settings).
- Pin any result to the top: Ctrl+Shift+P (or right-click > Pin to the top).
- Fixed: long lines in the text preview are wrapped instead of cut off.

NEW IN 1.1
- Search one folder: HallowFind.exe --in "C:\some\folder" (Hallow Files' "Open in Hallow Find" uses this). Backspace in the
  empty box searches everywhere again.
- USB drives and memory cards: switch one on in Settings > Index and it's indexed whenever it's plugged in. Network folders
  (\\server\share): add them there too; they're refreshed every 30 minutes.
- regex:^img_\d{4}  - a regular expression on the name (stopped after 2 seconds if it runs away).
- Apps are found even with a typo (notpad, fierfox).
- Ctrl+P shows a preview of the selected file (off by default).
- On a file: Ctrl+C copies the file, Alt+Enter shows Properties, Delete moves it to the Recycle Bin (asks first), right-click
  for Open with... and Open in Hallow Files.
- The index takes about 40% less memory.

SEARCH
- Press Alt+Space anywhere (or click the tray icon). If another app already uses Alt+Space - PowerToys Run does - Hallow Find
  uses Ctrl+Alt+Space instead and says so in Settings. Pick your own key in Settings (Windows' own Win+ keys are refused).
- Type: files and folders on every drive appear as you type, plus apps, Windows settings pages, Hallow commands, sums and a
  web search. Up / Down move, Tab jumps between groups, Enter opens, Ctrl+Enter opens the folder it's in, Esc closes.
- Filters: ext:pdf   size:>100mb   modified:week   folder:   in:projects   path:src\main   regex:\d{4}   -word   "exact words"
- Inside files: content: invoice "total due" -draft ext:pdf   (switch it on in Settings > Inside files)
- Sums and units: 2*(3+4)^2   200 + 15%   sqrt 2   10 km to mi   5 GB in MB   100 f to c   70 kg   (Enter copies the answer)
- The web: g weather (Google), ddg (DuckDuckGo), b (Bing), br (Brave), ? (your engine)
- Hallow commands: > night   - whatever the running Hallow apps offer in Hallow Hub's menu

THE INDEX
- The first time, Hallow Find lists every file and folder name on your fixed drives in the background, at Windows' lowest
  CPU and disk priority, and pauses while a game runs. Search works while it builds. After that it's kept up to date as
  files change, and saved so the next start is instant.
- It never needs admin rights. That's also why the first index takes a minute or so (programs like Everything read the
  drive's master file table directly, which needs admin), and why a change can take a moment to show up.
- Left out: the Recycle Bin, Windows' component store and update caches, other people's profiles, any folder you add
  under "Don't index these folders", and USB drives and network folders unless you switch them on.

PRIVACY
- The index stays on this PC (%LOCALAPPDATA%\HallowFind\index.bin). It's never synced, uploaded or sent.
- Other Hallow apps only see counts (how many files, whether it's indexing) - never a file name, path or search.
- The preview reads only the file you select, and only while it's switched on.

UNINSTALL
Windows Settings > Apps > Hallow Find > Uninstall. The file index is always removed.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
