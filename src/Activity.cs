namespace RomRedux;

// One clock and formatter for both window toolkits. Engine.Work excludes pauses.
// A smoothed rate responds to slower files without making the estimate jump every tick.
internal sealed class Activity
{
    internal readonly record struct View(int? PerMille, string Summary, string Detail);
    double lastSeconds, rate;
    long lastUnits;
    int stage = -1;

    internal double Speed(int phase, long units, double seconds)
    {
        if (stage != phase || units < lastUnits || seconds < lastSeconds)
        {
            stage = phase;
            rate = lastSeconds = lastUnits = 0;
        }
        double dt = seconds - lastSeconds;
        if (dt >= 0.6)
        {
            double sample = (units - lastUnits) / dt;
            double weight = 1 - Math.Exp(-dt / 5);
            rate = lastSeconds == 0 || rate == 0 ? sample : rate + weight * (sample - rate);
            lastUnits = units;
            lastSeconds = seconds;
        }
        return rate;
    }

    internal static TimeSpan? Remaining(long total, long done, double rate, double seconds, bool paused)
    {
        if (paused || seconds < 2 || total <= done || done <= 0 || rate <= 0 || !double.IsFinite(rate)) return null;
        double left = (total - done) / rate;
        return left is > 0 and <= 31536000 ? TimeSpan.FromSeconds(Math.Ceiling(left)) : null;
    }

    static int Fill(long done, long total) => total <= 0 ? 0 : (int)Math.Clamp(1000d * done / total, 0, 1000);

    static string Tail(TimeSpan spent, TimeSpan? left) => left is TimeSpan t
        ? L.F("geçen {0} · kalan ≈ {1}", Fmt.Duration(spent), Fmt.Duration(t))
        : L.F("geçen {0}", Fmt.Duration(spent));

    internal View Read(Engine e)
    {
        if (e.Working)
        {
            long total = Interlocked.Read(ref e.TotalBytes), done = Interlocked.Read(ref e.DoneBytes);
            int tasks = e.TotalFiles, finished = Volatile.Read(ref e.DoneFiles);
            bool paused = e.Paused;
            TimeSpan time = e.Work.Elapsed;
            double speed = Speed(2, done, time.TotalSeconds);
            var left = Remaining(total, done, speed, time.TotalSeconds, paused);
            string phase = paused ? L.T("Duraklatıldı") : L.T(e.Phase);
            // Keep the ETA visible in compact windows even for very large inventories.
            string title = L.F("{0} · {1} · {2} / {3} · {4:N0} / {5:N0} dosya", phase,
                Fmt.Percent(done, total) + " · " + Tail(time, left), Fmt.Bytes(done), Fmt.Bytes(total), finished, tasks);
            if (!paused && speed > 0) title += " · " + L.F("{0}/sn", Fmt.Bytes((long)Math.Min(speed, 1e18)));
            return new(total > 0 ? Fill(done, total) : Fill(finished, tasks), title,
                paused ? L.T("Kaldığı dosyadan devam etmek için Devam et'e bas.") : e.CurrentFile);
        }

        int files = Volatile.Read(ref e.ScannedFiles), targets = Volatile.Read(ref e.TotalTargets);
        int completed = Math.Clamp(Volatile.Read(ref e.FinishedTargets), 0, targets);
        long bytes = Interlocked.Read(ref e.ScannedBytes), prior = Interlocked.Read(ref e.PriorFiles);
        TimeSpan elapsed = e.ReadingTime.Elapsed;
        bool held = e.Paused;
        bool estimates = e.EstimatingBatch;
        long count = estimates ? completed : files;
        double pace = Speed(estimates ? 1 : 0, count, elapsed.TotalSeconds);
        var eta = Remaining(estimates ? targets : prior, count, pace, elapsed.TotalSeconds, held);
        string info = (held ? L.T("Duraklatıldı") : L.T(e.Phase)) + " · " + Tail(elapsed, eta);
        if (targets > 0) info += " · " + L.F("{0:N0} / {1:N0} hedef", Math.Min(targets, completed + 1), targets);
        info += " · " + L.F("{0:N0} dosya · {1}", files, Fmt.Bytes(bytes));
        if (!held && !estimates && pace >= 1) info += " · " + L.F("{0:N0} dosya/sn", pace);
        // Unknown inventories stay indeterminate. A past file count can guide the
        // time estimate, never a claim that the current scan is complete.
        int? fraction = targets > 1 ? Fill(completed, targets) : null;
        return new(fraction, info, held ? L.T("Kaldığı dosyadan devam etmek için Devam et'e bas.") : e.CurrentFile);
    }
}
