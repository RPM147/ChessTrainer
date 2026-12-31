# ChessTrainer

A Windows study tool for chess puzzles and training positions. It reads the board
on your screen, analyzes the position with Stockfish and shows hints step by step
on a transparent overlay. English and Turkish, light and dark themes.

![Study board with a Stockfish analysis](docs/study.png)

- **Hints in steps**: first the piece, then the area it goes to, then the move.
- **Move review**: grades your last move and shows a better one if you ask.
- **Puzzles**: detects which side you play from the digits on the board.
- **Study board**: play moves or paste a FEN, without screen capture.
- **Game review and coach**: import a PGN, find your mistakes and practice them.

> [!WARNING]
> **Do not use ChessTrainer in games against other people.** Engine help during
> a live game is cheating and can get your account closed on Lichess, Chess.com
> and other sites. Use it for puzzles, training positions and finished games.

## Install

Requires 64-bit Windows 10 or 11.

1. Download the latest zip from [Releases](https://github.com/RPM147/ChessTrainer/releases/latest)
   and extract the entire archive into a folder.
2. Open `ChessTrainer.App.exe`. Windows may warn about an unknown publisher
   because the program is unsigned.
3. Follow the [setup guide](#first-run) to install Stockfish and teach
   ChessTrainer the pieces of your chess site. You can skip any step.

To build it yourself, see [Run From Source](#run-from-source).

![Live tracking with a move review](docs/live.png)

## Updating and moving data from 1.0

Choose **Settings → Check for ChessTrainer updates**. If a newer release is
available, **Open download page** opens that release on GitHub. Download
the zip yourself, close ChessTrainer and extract the zip into a new folder.
The app never downloads or installs its own updates. Both update checks
contact GitHub only when you click their buttons.

**Coming from 1.0?** Keep the old folder until you have checked your settings
and calibration. If the new data folder does not exist yet and the old data
is beside the executable, ChessTrainer copies the settings, templates, named
profiles, saved practice and calibration backup on startup. It leaves the
originals in place and skips engines and debug captures. If copying fails,
it uses the app folder for that session and retries on the next launch.

If you extracted 1.1 elsewhere, choose **I used ChessTrainer before** on the
first page of the guide and pick the folder containing the old `config.json`
or templates. You can reopen the guide in **Settings**. Import applies
the settings immediately. It refuses to overwrite existing templates or
saved practice and keeps replaced settings in a `before-import-…` folder.
Install Stockfish again if needed.

### Data folder

Open **Settings → Open data folder** to view `%LOCALAPPDATA%\ChessTrainer`.
It holds `config.json`, `templates/`, `profiles/`, `calibration-backup.zip`,
`practice.json`, `games/`, `stockfish/`, `debug/` and `error.log` as needed.
Close the app before backing up or restoring the folder. To use a separate
folder, set `CHESSTRAINER_DATA_DIR` to an absolute path before launch.
For example, in PowerShell, set `$env:CHESSTRAINER_DATA_DIR = 'D:\ChessStudy'`.

## Stockfish

Use the setup guide or **Settings → Check for Stockfish updates** to install
the engine. You can also download a Windows x64 build from
[Stockfish](https://stockfishchess.org/download/) and put the extracted
executable in `stockfish/` inside the data folder. For each filename below,
ChessTrainer checks `stockfish/` in the data folder first, then beside the app,
then in the current working directory. The app and tests copy engines from
`ChessTrainer.App/stockfish/` to their output folders when built.

The first available build supported by the CPU and operating system wins, in
this order.

1. `stockfish-windows-x86-64-universal.exe` (Stockfish 19 and later, all CPUs)
2. `stockfish-windows-x86-64-avx512icl.exe`
3. `stockfish-windows-x86-64-vnni512.exe`
4. `stockfish-windows-x86-64-avx2.exe`
5. `stockfish-windows-x86-64.exe`

**Settings → Check for Stockfish updates** compares the installed engine with
the latest stable release on GitHub. If there is a newer one, the same button
installs it in the data folder. ChessTrainer checks the published SHA-256
checksum and tests the new engine with a legal move before replacing the
installed copy. Development builds are left alone.

Keep the original filename so the CPU checks match the executable. An explicit
engine path passed to the driver takes priority and bypasses these checks.
Without a compatible engine the solution still builds and the engine integration
tests report a skip.

## Panel and study board

Use the top row to switch between English and Türkçe, choose a light or dark
theme, or select **Compact**. The app starts in light mode and uses Turkish
when the Windows UI culture is Turkish, English otherwise. These preferences
save immediately. Changing them leaves pending settings edits and temporary
board coordinates out of the saved configuration.

| Tab | What to do |
| --- | --- |
| **Live** · **Canlı** | Set your side, orientation, turn, hint mode and piece profile. Calibrate the screen, start tracking or open game history. |
| **Study board** · **Çalışma tahtası** | Play legal moves, load a FEN or analyze a position without a screen capture. |
| **Settings** · **Ayarlar** | Edit engine strength, search budget, threads, hash, recognition thresholds, board coordinates, capture logging and global shortcuts. |
| **Debug** · **Hata ayıklama** | Check confidence, uncertain squares, side to move, desynchronization, timings, resource use, FENs and the status log. |

**Compact** switches to the live controls. You can still start and stop
tracking, use hints, review your last move, analyze the screen and open game
history. Scroll for additional controls when space is tight. **Expand**
restores the tabs. Language and theme also apply to calibration, game review
and coaching. Existing log entries retain their original language. External
errors and technical diagnostics may appear in English. If tracking stops
on an error, Live and Compact keep the reason visible until the next operation.

The pin button keeps the panel above other windows, including a full-screen
browser, in both layouts. It is off by default and the choice is saved.

### Try a move

1. Open **Study board**. Select a piece and then one of its highlighted legal
   destinations. For a promotion, choose the new piece before the destination.
2. **Undo** and **Redo** restore the full position. Playing a different move
   after undo replaces the continuation. **Flip** rotates the view.
3. Paste a six-field FEN and choose **Load FEN**, or use **New board** to
   start over. Invalid input leaves the current line intact. Editing the FEN
   pauses square selection until the position is loaded or the edit is undone.
4. **Analyze FEN** stops live tracking, applies the settings and runs Stockfish
   for the position in the box. Moving or loading a position clears the old
   result. Moving pieces on this board never sends moves to another window.

FEN input accepts a halfmove clock of 0–500 and a fullmove number of
1–5,000. Each side can have up to eight pawns. Every extra piece, such as a
second queen, takes the place of one pawn.
Pawns on the first or eighth rank are invalid.

The study line is temporary. Copy the FEN to keep a position. Opening a
different position from history or a successful screen analysis replaces the
study line. A local board needs no calibration. Only analysis requires an engine.

## Training: hints, evaluation, hotkeys

Select **Turn** and press **Start** for live tracking or **Analyze screen** for
a single position. With **Hints** set to **Step by step** (the default), try
to find the move yourself while the panel says Ready. Press **Hint** to reveal
one more clue each time.

1. A green border marks the piece to move. The panel reveals the score and verdict.
2. A blue rectangle marks the 4 by 4 quadrant containing the destination.
3. Arrows show the recommended moves. The panel shows the best line in standard
   algebraic notation (SAN), up to eight plies. **Analyze screen** also fills in
   the ranked lines on the Study board at this step.

**Show arrows** starts each new position at step 3. **Hide** removes the hints
and line until you press Hint again or the position changes. In Show arrows
mode the evaluation stays visible. A temporary loss of recognition preserves
your progress when the same position returns.

Scores use White's perspective. For example, `+1.8` favors White, `-0.4` favors
Black, `#3` means White mates in three and `#-3` means Black mates in three.
Limited Elo can return a move without an evaluation. **Analyze FEN** always
lists the moves, scores and lines directly, even in Step by step mode.

The shortcuts work while the browser has focus. Edit **Settings → Global
shortcuts** and choose **Save settings** while tracking is stopped. Changes
take effect without restarting.

| Action | Default | Config field |
| --- | --- | --- |
| Next hint | Ctrl+F7 | `HotkeyHint` |
| Hide | Ctrl+F8 | `HotkeyHide` |
| Start or stop live tracking | Ctrl+F9 | `HotkeyStartStop` |
| Show better move | Ctrl+F6 | `HotkeyBetterMove` |
| Hints setting | `StepByStep` | `HintMode` accepts `StepByStep` or `Arrows` |

Combine Ctrl, Shift, Alt or Win with a letter, digit or F1 through F24.
Function keys can also be used alone. Leave a field blank to disable it.
The editor rejects malformed or duplicate shortcuts, including different
modifier orders for the same key. When loading older files, an invalid key
falls back to its default and the first binding wins a conflict. Check
**Debug** for keys that Windows could not register.
Avoid Ctrl+Alt on keyboards that use AltGr.

### Puzzle sides

Enable **Live → Detect my side** to read the rank digits on either edge of the
board. **Start** and **Analyze screen** assume the bottom color is yours and
has the move. In the standard starting position, live tracking gives White the
first move. Leave this option off (the default) to set the fields independently.

If the digits are hidden, your settings stay in effect. **Switch side** flips
Player, Board and Turn together, even in Compact mode. During tracking it starts
a new recording and stays in effect until the ranks change. Stop and use
**Save settings** to keep the change.

### Your last move

Set **Player** to the color you are practicing and **Turn** to the side about
to move. During live analysis, ChessTrainer grades only moves by **Player**.
An opponent's reply leaves your review visible. Stop keeps it available to read.

**Your last move** shows the move, grade, played score from White's perspective
and estimated win chance from your perspective before and after the move.
In **Step by step**, press **Show better move** or **Ctrl+F6** to see the
alternative, its score, the continuation and any missed or allowed mate.
If a puzzle takes your move back, the review is marked **(taken back)** and
keeps your reveal choice. Each new attempt starts hidden. **Show arrows**
reveals the alternative immediately.

Grades use the loss in win chance relative to the best move, in percentage
points before rounding. For example, a drop from 78% to 41% costs 37 points.

| Grade | Condition |
| --- | --- |
| Only move | The position had just one legal move. |
| Best | Stockfish's first choice or a move that gives checkmate. |
| Excellent | Less than 2 points. |
| Good | At least 2 and less than 5. |
| Inaccuracy | At least 5 and less than 10. |
| Mistake | At least 10 and less than 15. |
| Blunder | 15 or more. |

Reviews use full strength even with **Limit Elo** enabled. Short searches give
approximate grades. Additional review searches use the configured think time
up to one second each. If the necessary evaluation is missing, the review clears.

## Game history and PGN

During **Start**, the Live tab shows the last six confirmed moves.
Choose **Stop & review** to end tracking and open the game, or open
**History & PGN** while stopped. You can import and replay an existing game
without calibrating a board or installing Stockfish.

**Automatically save games** is on by default in **Settings**. A recording
from the standard starting position is saved after two half-moves (one move
by each side). Other positions need ten half-moves. Shorter puzzle segments
stay in memory. Each qualifying recording gets one dated PGN in `games/`,
named using its local start time. Takebacks update the same file even below
the threshold. Taking back all moves removes it. Stop and normal exit wait
for pending saves. If a write fails, tracking continues and the next change
tries again.

History loads the latest 200 PGN files in the background, newest last, and
reports how many it could not read. Current recordings appear only once.
**Delete** asks before moving a saved game to the Recycle Bin. Imported PGNs
stay at their original location. The app does not copy or delete them.
Analysis results are temporary. Use **Export PGN** to keep a short segment
or a recording made with automatic saving off.

Choose a recording or imported game from the list at the top. Each Start
creates a new recording once a valid position is available. Takebacks remove
the last move and corrected drags replace it. If tracking resynchronizes or
an intermediate move is ambiguous, a new segment starts. The save threshold
applies to each segment separately. A recording begun midgame uses the
tracked FEN and cannot recover earlier moves, castling history or clock values.

### Replay and review

1. Select a move to see the position **after** it. The two gold squares mark
   its origin and destination. Use the arrows to step back, advance or jump
   to either end. **Flip** changes only the diagram. **Open in Study** copies
   the exact selected FEN onto the Study board and closes the review window.
2. Choose **Analyze game** for a full-strength Stockfish review of both
   players. Each playable position uses the saved **Think time** budget.
   At 300 ms, 80 half-moves take roughly 24 seconds plus engine overhead.
   **Cancel** keeps the last completed report.
3. Click the graph to jump to a position. It shows estimated White win
   chance, from 0% to 100%. The score beside each move evaluates the resulting
   position from White's perspective. Gaps mean the score was unavailable.
4. **Errors** lists inaccuracies, mistakes and blunders. **Missed mates**
   shows moves that lost a forced mate found by the engine. Orange points
   mark errors and purple points mark missed mates. Select a row to read the
   better line, then step back one position to try it. The arrows and graph
   return to the full move list. Short searches can miss tactics.

### PGN format

**Import PGN** reads one standard chess game per file, up to 2 MB and 4,096
half-moves. Use UTF-8 and standard algebraic notation (SAN). The main line,
headers, game result and custom starting positions are supported. Comments,
annotations and side variations are skipped. **Export PGN** writes the main
line and headers, leaving out the graph and grades. Keep the original file
if it contains annotations. Live recordings use `*` for an unknown outcome.
Import accepts `Standard` and `From Position` as Variant tags. A `*`
in the Result tag or final marker defers to a definite result or to checkmate
or stalemate on the board. Conflicting definite results are rejected.

## Personal coach

1. Open **History & PGN**, select a recording or import a game, then choose
   **Analyze game**. Once analysis finishes, open **Coach**. Choose the side
   you played. The initial selection follows the saved **Player** setting.
2. The coach builds exercises from that side's inaccuracies, mistakes,
   blunders and missed mates. Each puzzle starts one move before the error.
   Pick a topic or leave **All topics** selected to practice weak areas first.
3. Click the origin and destination squares, then select a promotion piece
   if needed. You can also type SAN such as `Nf3` or UCI such as `g1f3`.
   Press **Check** or Enter. Illegal input costs no attempt. **Reveal**
   counts as a miss. **Skip** leaves the schedule unchanged.
4. The recommended move and any immediate checkmate always count. For
   another legal move, the coach starts Stockfish on demand at full strength.
   It accepts **Best** and **Excellent** moves (less than two percentage
   points of win chance lost). If the recommendation forces mate, your move
   must also force mate. Each search uses your think time up to one second.
   Changing topic or source or closing the coach cancels a pending check
   without recording an attempt. Without a working engine, the coach reports
   that it could not check the alternative and counts it as a miss.

In the game history, select an analyzed move to see played tactics and
the engine's alternative. The coach looks for immediate forks, pins and
skewers by the moved piece, including in the suggested reply. These are
board patterns. Defenders, exchanges and deeper combinations can change
whether material can actually be won.

### Reading the statistics

**Game performance** covers the selected side in this game. Each row counts
graded moves, errors and missed mates. An error can also miss a mate.
Average loss is the drop in estimated win chance in percentage points,
with gains counted as zero. An em dash means no graded moves.

The phase is estimated from the board before each move. Endgame takes
priority when both sides together have at most 26 points of non-pawn
material (queen 9, rook 5, bishop or knight 3). Otherwise moves 1–10 are
opening and later moves are middlegame. Midgame recordings without the
original move number can therefore be classified as opening.

### Reviewing weak topics

**Practice by topic** shows correct answers and attempts across sets. Due
puzzles from weaker topics come first, with larger losses breaking ties.
After a miss the puzzle is due in 10 minutes. Successive correct answers
when due advance the interval to 1, 3, 7, 14 and then 30 days. **Practice
early** lets you try again without advancing a future due date on success.
Each round offers every puzzle once, including skipped puzzles, in current
queue order. Changing source or topic starts a new round.

**Save puzzles** stores all exercises for the selected side, including their
positions, solutions, explanations and progress, in local `practice.json`
in the data folder. Future attempts on saved puzzles update this file.
No complete PGN or player headers are needed. Unsaved exercises and their
progress last until exit. To resume, open **History & PGN → Coach → Saved
puzzles**. Saved practice works without Stockfish. Remove `practice.json`
with the app closed to clear saved practice.

## Engine and timing settings

Stop tracking and open **Settings**. Choose full strength or an Elo limit
from 1320 to 3190. Set **Think time**, **Threads** and **Hash** there.
**Save settings** applies both Live and Settings edits. Start and analysis
also save the edited settings. The field names below describe the saved
configuration. No JSON editing is needed.

**Recognition** accepts a confidence threshold from 0 to 1 (default 0.55,
comma or point) and 0 to 64 uncertain squares (default 2). **Board region**
uses screen pixels. Left and top can be negative on secondary monitors.
Width and height must be positive for screen analysis.

| JSON field | Default | Allowed values |
| --- | ---: | --- |
| `EngineMoveTimeMs` | 300 | 50 to 60,000 ms. Analyze FEN and Analyze screen use at least 1,000 ms. |
| `EngineThreads` | 0 | 0 for automatic, or 1 to the available logical processor count. Automatic uses one quarter of that count, rounded down and limited to 1 through 4. |
| `EngineHashMb` | 128 | 16 to 4,096 MB for the Stockfish transposition table. |

Live capture waits 100 ms between frames and continues during engine searches
and move reviews. A move needs three identical readings
spanning at least 200 ms. After checking for a corrected move or a missed reply,
the tracker adopts an unreachable board only after three or more readings over
at least 1.5 seconds. It uses the selected **Turn** for that new baseline.
Unstable frames can hold the previous hint for up to 2 seconds.

When a new position is confirmed, the controller cancels the old search and
keeps only the latest waiting position. A late answer cannot overwrite hints
or populate the move cache. An interrupted UCI read requires a fresh Stockfish
process, so rapid moves can add startup time. A quick reply takes priority
over grading the player's previous move. Grading resumes after the new hints.

### Reading the Debug tab

| Reading | What it measures |
| --- | --- |
| tick | Milliseconds spent processing the frame, including capture, vision and state tracking. The poll delay and background search are excluded. |
| squares | Square classifications across all profiles tried on that frame. Identical pixels require zero. Highlights can change additional squares. |
| hint | Milliseconds from confirmation until the controller delivers the result to the hint presenter. Includes waiting for an interrupted engine. Excludes initial confirmation, screen repaint and subsequent grading. |
| engine and cache | Time spent calculating the last result in milliseconds. A cache hit takes zero engine time. The last timing stays visible on unchanged frames. |
| App and Stockfish | CPU as a percentage of available logical processor capacity and RAM as the process working set in MiB. Each process is sampled at most twice per second. A dash means the sample is unavailable or CPU still needs a second reading. |

To check responsiveness on a local study board, set **Think time** to 3000,
start tracking and move a piece while the engine is thinking. The tracked
FEN should advance during the search and only the latest confirmed position
should receive new hints. Restore the preferred time afterward.

## Run From Source

Install the [.NET 8 SDK or later](https://dotnet.microsoft.com/download) and
clone the repository. Double-click `ChessTrainer.bat`. It builds the latest source and opens the app.
The same from a terminal in this repository root:

```powershell
dotnet run -c Release --project .\ChessTrainer.App\ChessTrainer.App.csproj
```

Debug, Release and published copies share the same data folder by default.
Use the environment variable above to isolate a development build.

## First Run

The guide opens in the panel if no profile has piece templates and you
haven't dismissed it. Start shortcuts are inactive while the guide is open.
Use **Back**, **Next** or **Skip guide** at any time. Finishing or closing
the guide restores your layout. Reopen it with **Settings → Setup guide**. Opening the guide stops live tracking.

1. Choose a language and theme at the top. Import 1.0 data if needed.
2. Check the installed Stockfish version. To install, click **Check for
   Stockfish updates**, then the install button.
3. Open your chess site with the starting position and rank numbers and
   file letters visible. Select the color at the bottom. Use **Auto calibrate**
   and approve only a correct preview. If necessary, choose **Select manually**
   and drag a rectangle across the board from corner to corner.
4. Review your shortcuts and finish. In **Live**, check Player, Board and
   Turn, then press **Start**. Use **Hint** to reveal clues. Enable
   **Detect my side** for puzzles. Use the tool only for study.

### Piece profiles

Your existing `templates/` folder is the **Default** profile. To add a second
set, stop tracking, type a new name in **Piece profile**, open the normal
starting board and run **Auto calibrate** or **Calibrate**. Names accept 1–40
letters, digits, spaces, hyphens or underscores. Calibration always writes the
profile named in the box. Reusing a name replaces its templates.

**Auto-select set** is on by default. Start and Analyze screen compare saved
sets and prefer a confident match with fewer uncertain squares, then higher
confidence. Live tracking checks alternatives again on a weak reading.
**Matching with** identifies the set in use. To pin one set, select its name
and turn auto-selection off. An automatic match keeps the calibration target
unchanged. Set Board orientation and Turn separately.

Orange dashed borders flag occupied squares where no piece matched reliably.
The Debug tab lists their coordinates. These markers remain independent of
the Hint and Hide controls. A clean reading or Stop clears them.

### Moved or resized board

**Find board if lost** is off by default. Enable it to allow local desktop scans
when the saved region stops working. Live tracking waits two seconds after
losing recognition. A confident but unreachable position can trigger a scan
after half a second, before the tracker adopts the wrong position. Analyze screen
can scan immediately after a failed reading.

The full desktop image stays in memory. With **Save failed board captures** enabled,
the configured board crop may still be saved, including whatever now occupies
that region. Keep other windows clear. Recovery requires one matching board,
no uncertain squares and a fresh capture of the proposed region. The panel
and overlay move to the confirmed coordinates. Use **Save settings** after
Stop to keep them, or they will be saved by the next normal settings save.

If multiple boards match, a board is obscured or several moves were missed
during relocation, use **Locate board**. Changing the piece set does not require new
calibration if you already have a matching profile.

### Calibration and recovery

Both calibration modes check the settings before hiding the panel, ignoring
the region fields that the selection will replace. They save the current
settings, including **Turn**, **Think time** and **Hints**, after the starting
board passes validation. The preview can override Player and Board.

Before replacing an existing template set, ChessTrainer saves one local
`calibration-backup.zip` beside that set's `templates/` folder. Default uses
the data folder. Named sets use `profiles/<name>/`. It contains the previous
template files and the previous `config.json` when available. Copy this archive
elsewhere if you want to keep it across further recalibrations.

To restore, close ChessTrainer and unpack the archive into a temporary folder.
Move the affected profile's current `templates/` aside and copy the extracted
`templates/` into that profile. Settings are shared. Only restore the archived
`config.json` in the data folder if you also want the previous settings.
Check the board region and **Turn** before starting again. A failed save attempts to restore the old
templates automatically. If Windows blocks that step, keep any
`.templates-backup-*` folder until recovery is complete.

Settings are written to a temporary file and replaced in one rename. Malformed
JSON and a JSON `null` document are moved to `config.json.bak` when possible.
The app then starts with defaults.

## Static Puzzle Flow

1. Calibrate once from a normal starting-position board so piece templates are
   reliable.
2. Open the puzzle.
3. Use `Locate board` if the board position or size changed. This updates only
   the board location and preview selections, keeping the existing templates.
4. Enable **Detect my side** or select the correct **Turn** in Live.
5. Click `Start` for live overlay analysis, or `Analyze screen` for a one-shot
   static analysis.

Templates scale with the board. For an unfamiliar set, create its profile
on a starting board before analyzing a puzzle.

`Auto calibrate` is intentionally strict and still expects the starting
position. Do not use it to learn templates from an arbitrary puzzle position.

## Known Limitations

- The app hides its hints from screen capture, because it reads the board from
  the screen and would mistake them for pieces. They are therefore also missing
  from screenshots, recordings, and screen sharing (Windows 10 2004 or later).
- Keep other windows off the board during live analysis. The ChessTrainer panel
  moves aside on Start, or minimizes when there is no room next to the board.
- Mixed-DPI multi-monitor setups: the overlay converts physical screen pixels
  to WPF units using the DPI of the monitor that hosts the overlay window
  (usually the primary). If the chess board sits on a monitor with a different
  scaling factor, arrows can drift away from the squares. Keep the board on
  the primary monitor or use the same scaling on all monitors. The app warns
  in the status log when it detects this setup.
- Side to move: a static board image does not reveal whose turn it is. Before
  `Start` or `Analyze screen`, set Live → `Turn` correctly. If the selected
  turn leaves the other side in check, the app reports **Invalid position**.
  When both turns are plausible, choosing the wrong one gives wrong hints.
- Live tracking infers possible castling rights at startup and after a full
  resync. Within that history a rook or king returning home cannot regain
  lost rights. Use **Analyze FEN** for exact rights in a mid-game position.

**Checkmate** and **Stalemate** mean the side to move has no legal move.
**Analysis unavailable** means legal moves exist but no engine line was returned.

## Test

```powershell
dotnet test .\ChessTrainer.sln
```

Run the benchmark against labeled browser captures.

```powershell
dotnet run --project .\ChessTrainer.Tools -c Release -- benchmark --boards .\ChessTrainer.Tests\Boards\Chessground
```

The benchmark calibrates in a temporary directory, compares all 64 squares
per board and reports rejected boards separately from accepted mistakes.
See [fixture format and provenance](ChessTrainer.Tests/Boards/README.md)
to test another set. The included screenshots cover one browser theme.

## Publish

Folder publish is the supported distribution mode because Stockfish and
OpenCvSharp native files stay visible and predictable:

```powershell
dotnet publish .\ChessTrainer.App\ChessTrainer.App.csproj /p:PublishProfile=win-x64-folder
```

The executable is created at:

```powershell
.\artifacts\publish\ChessTrainer.App\win-x64\ChessTrainer.App.exe
```

Run it with:

```powershell
.\artifacts\publish\ChessTrainer.App\win-x64\ChessTrainer.App.exe
```

## Debug Samples And Vision Evaluator

Enable **Settings → Save failed board captures** before pressing `Start`. Low-confidence
and desync frames are saved in the data folder under `debug/` at most
once every 500 ms.

The live FEN readout follows the last confirmed position, including turn,
castling, en passant and move counters. During an unstable frame the saved
image and its raw placement can differ from that position. Cleanup targets
the oldest generated samples above 300 and leaves unrelated folders alone.

For named sets, use `profiles/<name>/templates` for `--templates`. Saved samples
record the selected set in `report.json` under `Extras.PieceProfile`.
Run the evaluator from source with the same data folder as the app.

```powershell
$data = if ($env:CHESSTRAINER_DATA_DIR) { $env:CHESSTRAINER_DATA_DIR } else { "$env:LOCALAPPDATA\ChessTrainer" }
dotnet run --project .\ChessTrainer.Tools\ChessTrainer.Tools.csproj -- evaluate-debug --debug "$data\debug" --templates "$data\templates" --confidence 0.50,0.55,0.60 --max-low 1,2,4
```

The evaluator replays saved `board.png` samples and reports which threshold
combinations would pass without rerunning capture. Every combination requires
exactly one king of each color, even at the most permissive thresholds.

## Final Manual Smoke

Before treating a build as release-ready:

1. `dotnet test .\ChessTrainer.sln`
2. Publish with the command above.
3. Launch the published exe.
4. Calibrate on a real board in the starting position.
5. Start live analysis and check all three hint levels and Hide with the browser
   focused. Confirm Show arrows reveals moves immediately for the selected `Turn`.
6. Make a legal move and confirm side tracking plus recovery after a brief unstable
   frame or recalibration.
7. Calibrate two sets under different names. Check automatic selection and
   pinning on both sets, then verify an uncertain piece gets an orange border.
8. Enable Find board if lost, move or resize the training board, and check that the
   region, hints and markers align after recovery. Repeat with Find board if lost off.
9. Change language and theme. Switch to Compact during tracking, expand and
   verify that the current hint level and last move remain available.
10. On the Study board, play e4, undo, redo and flip. Analyze the resulting
    FEN. Verify the lines start with a black reply and the Debug tab shows
    the same position. Restart to check the saved interface preferences.

## License

ChessTrainer is available under the [MIT License](LICENSE). Stockfish is a separate
program under GPLv3 and is downloaded from its own project. See
[third-party notices](THIRD-PARTY-NOTICES.txt) for the libraries it uses.
