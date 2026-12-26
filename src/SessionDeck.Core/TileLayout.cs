namespace SessionDeck.Core;

public static class TileLayout
{
    /// <summary>Grid for n terminals whose cells are as close as possible to a comfortable, slightly wide terminal.</summary>
    public static (int Columns, int Rows) Fit(int count, double width, double height)
    {
        if (count <= 1 || width <= 0 || height <= 0) return (1, Math.Max(count, 1));
        const double comfortable = 1.35;
        return Enumerable.Range(1, count)
            .Select(columns => (Columns: columns, Rows: (count + columns - 1) / columns))
            .MinBy(g => Math.Abs(Math.Log(width / g.Columns / (height / g.Rows) / comfortable))
                        + (g.Columns * g.Rows - count) * 0.12);
    }
}
