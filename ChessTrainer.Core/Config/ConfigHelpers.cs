namespace ChessTrainer.Core.Config;

public static class ConfigHelpers
{
    public static bool OrientationIsWhiteBottom(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.BoardOrientation == BoardOrientation.WhiteBottom;
    }

    public static (int Column, int Row) BoardCell(string square, BoardOrientation orientation)
    {
        int column = square[0] - 'a';
        int row = '8' - square[1];
        return orientation == BoardOrientation.BlackBottom ? (7 - column, 7 - row) : (column, row);
    }

    public static PlayerColor BottomColor(this BoardOrientation orientation) =>
        orientation == BoardOrientation.WhiteBottom ? PlayerColor.White : PlayerColor.Black;

    public static BoardOrientation Opposite(this BoardOrientation orientation) =>
        orientation == BoardOrientation.WhiteBottom ? BoardOrientation.BlackBottom : BoardOrientation.WhiteBottom;

    public static AppConfig WithBottomSide(this AppConfig config, BoardOrientation orientation) =>
        config with
        {
            BoardOrientation = orientation,
            PlayerColor = orientation.BottomColor(),
            InitialSideToMove = orientation.BottomColor()
        };

    public static char ColorToSide(PlayerColor color) =>
        color switch
        {
            PlayerColor.White => 'w',
            PlayerColor.Black => 'b',
            _ => throw new ArgumentOutOfRangeException(nameof(color), color, "Unknown player color."),
        };
}
