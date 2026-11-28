HALLOW FIND - instant search for Windows 11

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

SEARCH
- Press Alt+Space anywhere (or click the tray icon). If another app already uses Alt+Space - PowerToys Run does - Hallow Find
  uses Ctrl+Alt+Space instead and says so in Settings. Pick your own key in Settings (Windows' own Win+ keys are refused).
- Type: files and folders on every drive appear as you type, plus apps, Windows settings pages, Hallow commands, sums and a
  web search. Up / Down move, Tab jumps between groups, Enter opens, Ctrl+Enter opens the folder it's in, Esc closes.
- Filters: ext:pdf   size:>100mb   modified:week   folder:   in:projects   path:src\main   -word   "exact words"
- Sums and units: 2*(3+4)^2   200 + 15%   sqrt 2   10 km to mi   5 GB in MB   100 f to c   70 kg   (Enter copies the answer)
- The web: g weather (Google), ddg (DuckDuckGo), b (Bing), br (Brave), ? (your engine)
- Hallow commands: > night   - whatever the running Hallow apps offer in Hallow Hub's menu

THE INDEX
- The first time, Hallow Find lists every file and folder name on your fixed drives in the background, at Windows' lowest
  CPU and disk priority, and pauses while a game runs. Search works while it builds. After that it's kept up to date as
  files change, and saved so the next start is instant.
- It never needs admin rights. That's also why the first index takes a minute or so (programs like Everything read the
  drive's master file table directly, which needs admin), and why a change can take a moment to show up.
- Left out: the Recycle Bin, Windows' component store and update caches, other people's profiles, and any folder you add
  under "Don't index these folders".

PRIVACY
- The index stays on this PC (%LOCALAPPDATA%\HallowFind\index.bin). It's never synced, uploaded or sent.
- Other Hallow apps only see counts (how many files, whether it's indexing) - never a file name, path or search.

UNINSTALL
Windows Settings > Apps > Hallow Find > Uninstall. The file index is always removed.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
