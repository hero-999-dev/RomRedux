namespace RomRedux;

// Each history row describes the before and after of one target, including
// restores and partially completed operations. Never add the free space of a
// whole volume once per target. Removing history also removes those observations.
internal sealed class Savings
{
    internal static readonly int[] Ranges = [7, 30, 90, 0];
    internal static string[] RangeNames => [L.T("7 gün"), L.T("30 gün"), L.T("90 gün"), L.T("Tümü")];
    internal static string[] Modes => [L.T("Toplam kazanç"), L.T("İşlem başına değişim")];
    internal static string Instructions => L.T("Değerleri görmek için grafiğin üzerine gel veya ok tuşlarını kullan.");
    internal static string Day(DateTime date) => Fmt.When(date).Split(' ')[0];
    internal static string Amount(long bytes) =>
        (Native.PerFileSizes ? "" : "≈ ") + (bytes > 0 ? "+" : "") + Fmt.Bytes(bytes);

    internal readonly record struct Point(DateTime From, DateTime Through, long Delta, long Balance)
    {
        // One operation has its time, a day in the running total has none.
        internal string Date => From.Date != Through.Date ? Day(From) + " – " + Day(Through)
            : From == Through && From.TimeOfDay != default ? Fmt.When(From) : Day(From);
    }

    internal Point[] Points { get; private set; } = [];
    internal bool Bars { get; private set; }
    internal int Focus { get; private set; } = -1;
    internal long High { get; private set; }
    internal long Low { get; private set; }
    internal string Caption => Points.Length == 0 ? L.T("Bu dönemde kayıt yok.")
        : Focus >= 0 ? Points[Focus].Date + "   " + Amount(Value(Focus))
        : L.F("Net kazanç  {0}", Amount(Points[^1].Balance));
    internal long Value(int i) => Bars ? Points[i].Delta : Points[i].Balance;
    internal long[] Axis => High == Low ? [0] : [High, Low];
    internal double Fraction(long value) => High == Low ? .5 : (High - (double)value) / (High - (double)Low);

    internal static long Clamp(decimal amount) => (long)Math.Clamp(amount, long.MinValue, long.MaxValue);

    internal void Update(IEnumerable<HistoryEntry> history, DateTime today, int range, bool bars)
    {
        Focus = -1;
        Bars = bars;
        today = today.Date;
        int since = Ranges[range];
        HistoryEntry[] shown = history.Where(h => h.When.Date is var date && date != default && date <= today &&
            (since == 0 || (today - date).Days < since)).ToArray();
        Points = [];
        Low = High = 0;
        if (shown.Length == 0) return;
        if (bars) { PerRun(shown); return; }

        var daily = new SortedDictionary<DateTime, decimal>();
        foreach (var h in shown)
            daily[h.When.Date] = daily.GetValueOrDefault(h.When.Date) + ((decimal)h.Before - h.After);

        DateTime first = since == 0 ? daily.First().Key : today.AddDays(1 - since);
        int days = (today - first).Days + 1;
        int step = (days + 44) / 45;
        var buckets = new decimal[(days + step - 1) / step];
        foreach (var (date, delta) in daily) buckets[(date - first).Days / step] += delta;
        Points = new Point[buckets.Length];
        decimal running = 0;
        for (int i = 0; i < buckets.Length; ++i)
        {
            running += buckets[i];
            Points[i] = new(first.AddDays(i * step), first.AddDays(Math.Min(days, (i + 1) * step) - 1),
                Clamp(buckets[i]), Clamp(running));
            High = Math.Max(High, Value(i));
            Low = Math.Min(Low, Value(i));
        }
    }

    // One bar for each operation, side by side: days on which nothing was done take no room.
    void PerRun(HistoryEntry[] shown)
    {
        var runs = Memory.Runs(shown).Select(run => (When: run[0].When, Delta: run.Sum(h => (decimal)h.Before - h.After)))
            .OrderBy(run => run.When).ToArray();
        // One that changed nothing would be a gap as well.
        if (runs.Any(run => run.Delta != 0)) runs = runs.Where(run => run.Delta != 0).ToArray();
        decimal running = 0;
        Points = runs.Chunk((runs.Length + 44) / 45).Select(part =>
        {
            decimal delta = part.Sum(run => run.Delta);
            running += delta;
            return new Point(part[0].When, part[^1].When, Clamp(delta), Clamp(running));
        }).ToArray();
        High = Math.Max(0, Points.Max(p => p.Delta));
        Low = Math.Min(0, Points.Min(p => p.Delta));
    }

    internal bool Select(int i)
    {
        int next = i < 0 || Points.Length == 0 ? -1 : Math.Min(i, Points.Length - 1);
        if (next == Focus) return false;
        Focus = next;
        return true;
    }

    internal bool Move(int direction) => Points.Length > 0 && Select(Focus < 0
        ? (direction < 0 ? Points.Length - 1 : 0) : Math.Clamp(Focus + direction, 0, Points.Length - 1));

    // The two native renderers use exactly the same geometry and hit testing.
    internal const double Left = 14, Right = 14, Top = 24, Bottom = 27;
    // A line runs from edge to edge; bars, and a single point, stand in the middle of their share.
    bool Edge => !Bars && Points.Length > 1;
    internal double Spacing(double width) => Math.Max(1, width - Left - Right) / (Edge ? Points.Length - 1 : Math.Max(1, Points.Length));
    internal double X(int i, double width) => Left + (i + (Edge ? 0 : .5)) * Spacing(width);
    internal double BarWidth(double width) => Math.Min(240, Spacing(width) * .78);
    /// <summary>Whether every bar has room for its own date below it; otherwise only the first and the last date are shown.</summary>
    internal bool DateEach(double width, double text) => Bars && Spacing(width) >= text + 10;
    internal double Y(long v, double height) => Top + Fraction(v) * Math.Max(1, height - Top - Bottom);
    internal int Hit(double x, double width) =>
        x < Left || x > width - Right ? -1 : Math.Min(Points.Length - 1, (int)((x - Left) / Spacing(width) + (Edge ? .5 : 0)));
}
