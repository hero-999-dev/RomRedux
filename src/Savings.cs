namespace RomRedux;

// Each history row describes the before and after of one target, including
// restores and partially completed operations. Never add the free space of a
// whole volume once per target. Removing history also removes those observations.
internal sealed class Savings
{
    internal static readonly int[] Ranges = [7, 30, 90, 0];
    internal static string[] RangeNames => [L.T("7 gün"), L.T("30 gün"), L.T("90 gün"), L.T("Tümü")];
    internal static string[] Modes => [L.T("Toplam kazanç"), L.T("Dönemlik değişim")];
    internal static string Instructions => L.T("Değerleri görmek için grafiğin üzerine gel veya ok tuşlarını kullan.");
    internal static string Day(DateTime date) => Fmt.When(date).Split(' ')[0];
    internal static string Amount(long bytes) =>
        (Native.PerFileSizes ? "" : "≈ ") + (bytes > 0 ? "+" : "") + Fmt.Bytes(bytes);

    internal readonly record struct Point(DateTime From, DateTime Through, long Delta, long Balance)
    {
        internal string Date => From == Through ? Day(From) : Day(From) + " – " + Day(Through);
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
        var daily = new SortedDictionary<DateTime, decimal>();
        foreach (var h in history)
        {
            DateTime date = h.When.Date;
            if (date == default || date > today || (since != 0 && (today - date).Days >= since)) continue;
            daily[date] = daily.GetValueOrDefault(date) + ((decimal)h.Before - h.After);
        }
        Points = [];
        Low = High = 0;
        if (daily.Count == 0) return;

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
    internal const double Left = 92, Right = 15, Top = 12, Bottom = 27;
    internal double Spacing(double width) => Math.Max(1, width - Left - Right) / Math.Max(1, Points.Length);
    internal double X(int i, double width) => Left + (i + .5) * Spacing(width);
    internal double Y(long v, double height) => Top + Fraction(v) * Math.Max(1, height - Top - Bottom);
    internal int Hit(double x, double width) =>
        x < Left || x > width - Right ? -1 : Math.Min(Points.Length - 1, (int)((x - Left) / Spacing(width)));
}
