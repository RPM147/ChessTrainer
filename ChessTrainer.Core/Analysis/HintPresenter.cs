using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Core.Analysis;

public sealed record PositionAnalysis(string Fen, char SideToMove, IReadOnlyList<EngineLine> Lines);

public interface IBoardOverlay
{
    void MarkUncertain(IReadOnlyList<string> squares);
    void DrawMoves(IReadOnlyList<string> moves);
    void DrawPieceHint(string square);
    void DrawAreaHint(string pieceSquare, string targetSquare);
    void Clear();
}

public sealed record HintView(
    long Version, int Level, bool Available, bool NoLegalMoves,
    string? ScoreText, string? Verdict, string? LineText, int Depth);

public sealed class HintPresenter(IBoardOverlay overlay, HintMode mode = HintMode.StepByStep) : IMoveOverlay
{
    private readonly object _sync = new();
    private HintMode _mode = mode;
    private PositionAnalysis? _analysis;
    private int _level;
    private bool _cleared;
    private long _version;
    private string[] _uncertain = [];

    public void MarkUncertain(IReadOnlyList<string> squares)
    {
        lock (_sync)
        {
            if (_uncertain.SequenceEqual(squares))
                return;
            _uncertain = squares.ToArray();
            overlay.MarkUncertain(_uncertain);
        }
    }

    public event Action<HintView>? Changed;

    public void ShowAnalysis(PositionAnalysis analysis)
    {
        HintView view;
        lock (_sync)
        {
            if (_analysis?.Fen != analysis.Fen)
                _level = _mode == HintMode.Arrows ? 3 : 0;
            _analysis = analysis;
            _cleared = false;
            view = DrawLocked();
        }
        Changed?.Invoke(view);
    }

    public void Clear()
    {
        HintView view;
        lock (_sync)
        {
            _cleared = true;
            view = DrawLocked();
        }
        Changed?.Invoke(view);
    }

    public void Reset(HintMode mode)
    {
        HintView view;
        lock (_sync)
        {
            _mode = mode;
            MarkUncertain([]);
            _analysis = null;
            _level = 0;
            _cleared = false;
            view = DrawLocked();
        }
        Changed?.Invoke(view);
    }

    public void NextHint() => ChangeLevel(hide: false);

    public void Hide() => ChangeLevel(hide: true);

    private void ChangeLevel(bool hide)
    {
        HintView view;
        lock (_sync)
        {
            if (_analysis is not { Lines.Count: > 0 } || (!hide && (_cleared || _level == 3)))
                return;

            _level = hide ? 0 : _level + 1;
            view = DrawLocked();
        }
        Changed?.Invoke(view);
    }

    private HintView DrawLocked()
    {
        long version = ++_version;
        if (_cleared || _analysis is null)
        {
            overlay.Clear();
            return new(version, _level, false, false, null, null, null, 0);
        }

        if (_analysis.Lines.Count == 0)
        {
            overlay.Clear();
            var (terminal, message) = AnalysisText.EmptyResult(GameLogic.GetPositionStatus(_analysis.Fen));
            return new(version, 0, Available: terminal, NoLegalMoves: terminal, null, message, null, 0);
        }

        var best = _analysis.Lines[0];
        switch (_level)
        {
            case 1: overlay.DrawPieceHint(best.Move[..2]); break;
            case 2: overlay.DrawAreaHint(best.Move[..2], best.Move[2..4]); break;
            case 3: overlay.DrawMoves(_analysis.Lines.Select(line => line.Move).ToArray()); break;
            default: overlay.Clear(); break;
        }

        bool revealScore = _level > 0 || _mode == HintMode.Arrows;
        var (score, verdict) = revealScore ? AnalysisText.Evaluation(best, _analysis.SideToMove) : default;
        string? text = _level == 3 ? AnalysisText.Variation(_analysis.Fen, best.Pv).Text : null;
        return new(version, _level, true, false, score, verdict, text, best.Depth);
    }
}
