# Board recognition fixtures

Chessground contains board-only screenshots from a local Chromium session
using @lichess-org/chessground 10.5.0 in view-only mode. The theme uses
Segoe UI Symbol chess glyphs, a CSS checkerboard and a last-move tint in
opening.png. No account, live game, player data or engine suggestions
appear in the captures. The labels come from the positions supplied to the
renderer, checked against its getFen() output before capture.

Each directory represents one piece set. Supply a cropped white-bottom
starting position as start.png for calibration and a UTF-8 positions.tsv
with one tab-separated row per independent board. Columns are PNG filename,
WhiteBottom or BlackBottom, and expected placement (first FEN field).
Use a different filename per sample. The five test boards cover 576, 640,
704 and 720 px, both orientations and positions from opening to endgame.

Run `dotnet run --project ChessTrainer.Tools -c Release -- benchmark --boards ChessTrainer.Tests/Boards/Chessground`.
Exit 0 requires every board to pass the default confidence gate and match
all 64 squares. Exit 2 indicates recognition differences, exit 1 input errors.
Treat the results as specific to this set. Use separate directories for
additional local themes and keep private captures outside Git.
