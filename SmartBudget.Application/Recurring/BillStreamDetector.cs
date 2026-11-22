using System.Globalization;

namespace SmartBudget.Application.Recurring;

/// <summary>A monthly payment stream found by <see cref="BillStreamDetector"/>.</summary>
/// <param name="Key">Stable identity: the payee, plus "#n" when one payee has several monthly payments.</param>
/// <param name="Names">Every description the stream was seen under, oldest first (more than one after a rename).</param>
public sealed record DetectedBillStream(
    string Key,
    string DisplayName,
    IReadOnlyList<string> Names,
    long AmountCents,
    int NominalDayOfMonth,
    double Confidence,
    DateOnly FirstSeen,
    DateOnly LastSeen,
    IReadOnlyList<long> TransactionIds);

/// <summary>
/// Finds monthly payments that <see cref="AutoPayDetector"/> misses because it treats every description as one series:
/// <list type="bullet">
/// <item>Several payments a month under one name (two loans with the same servicer, a fixed and a variable autopay
/// to the same card) are split into one stream per payment, by exact amount first and then by day of the month.</item>
/// <item>A payee that changes its description ("EXAMPLE WEB PYMNT" → "EXAMPLE SERVICI EXAMPLE S") is linked when the
/// new stream starts about a month after the old one stops, with the same amount and day and a shared name word.</item>
/// </list>
/// Card purchases and cash withdrawals are ignored: those are shopping, not bills.
/// </summary>
public static class BillStreamDetector
{
    public static IReadOnlyList<DetectedBillStream> Detect(IReadOnlyList<AutoPayTxn> txns, int minOccurrences = 4)
    {
        var streams = new List<Stream>();
        var fragments = new List<Stream>();

        var byPayee = txns
            .Where(t => t.AmountCents < 0 && !string.IsNullOrWhiteSpace(t.Title) && !IsCardPurchaseOrCash(t))
            .GroupBy(t => PayeeKey(t.Title), StringComparer.Ordinal);

        foreach (var payee in byPayee)
        {
            var rows = payee.OrderBy(t => t.Date).ThenBy(t => t.Id).ToList();
            var found = new List<AutoPayTxn[]>();

            // 1. Fixed payments: every posting of one exact amount (loan, transfer, subscription).
            foreach (var sameAmount in rows.GroupBy(t => t.AmountCents).Select(g => g.ToArray()).ToArray())
            {
                if (!IsMonthly(sameAmount, minOccurrences, sameDay: false)) continue;
                found.Add(sameAmount);
                rows.RemoveAll(t => t.AmountCents == sameAmount[0].AmountCents);
            }

            // 2. Variable payments: what's left, grouped by day of the month (card autopays, utilities).
            var bins = new List<List<AutoPayTxn>>();
            foreach (var t in rows)
            {
                var bin = bins
                    .Select(b => (b, d: DayDistance(DominantDay(b), t.Date.Day)))
                    .Where(x => x.d <= DayTolerance)
                    .OrderBy(x => x.d)
                    .Select(x => x.b)
                    .FirstOrDefault();
                if (bin is null) bins.Add([t]);
                else bin.Add(t);
            }
            foreach (var bin in bins)
            {
                // Varying amounts near one day of the month also happen by chance with frequent shopping, so these
                // need evidence of being a bill. Leftovers can still continue a stream across a rename.
                if (IsMonthly(bin, minOccurrences, sameDay: true) && LooksLikeBill(bin)) found.Add(bin.ToArray());
                else fragments.Add(new Stream(bin.ToArray(), payee.Key));
            }

            // Several streams for one payee get numbered by day of the month so each keeps its own include/exclude.
            var ordered = found.OrderBy(s => DominantDay(s)).ThenBy(s => s[0].AmountCents).ToArray();
            for (var i = 0; i < ordered.Length; i++)
                streams.Add(new Stream(ordered[i], ordered.Length == 1 ? payee.Key : $"{payee.Key} #{i + 1}", Split: ordered.Length > 1));
        }

        LinkRenamedPayees(streams, fragments, minOccurrences);

        return streams
            .Where(s => s.Items.Length >= minOccurrences)
            .Select(ToResult)
            .OrderBy(s => s.AmountCents)
            .ToArray();
    }

    // ---------------- linking renamed payees ----------------

    private static void LinkRenamedPayees(List<Stream> streams, List<Stream> fragments, int minOccurrences)
    {
        bool linked;
        do
        {
            linked = false;
            var all = streams.Concat(fragments).ToArray();
            foreach (var a in all)
            {
                foreach (var b in all)
                {
                    if (ReferenceEquals(a, b) || !CanLink(a, b, minOccurrences)) continue;

                    var merged = new Stream(a.Items.Concat(b.Items).ToArray(), a.Key, a.Split, a.Names.Concat(b.Names).Distinct().ToArray());
                    streams.Remove(a); streams.Remove(b);
                    fragments.Remove(a); fragments.Remove(b);
                    streams.Add(merged);
                    linked = true;
                    break;
                }
                if (linked) break;
            }
        } while (linked);
    }

    private static bool CanLink(Stream a, Stream b, int minOccurrences)
    {
        if (a.Items[0].AccountId != b.Items[0].AccountId) return false;
        if (PayeeKey(a.Items[^1].Title) == PayeeKey(b.Items[0].Title)) return false; // not a rename

        // b picks up where a stopped: about one period later, never overlapping.
        var gap = b.Items[0].Date.DayNumber - a.Items[^1].Date.DayNumber;
        if (gap < 20 || gap > 45) return false;

        var before = Median(a.Items.TakeLast(3).Select(t => t.AmountCents));
        var after = Median(b.Items.Take(3).Select(t => t.AmountCents));
        if (Math.Abs(before - after) > Math.Abs(before) * 0.02) return false;
        if (DayDistance(DominantDay(a.Items), DominantDay(b.Items)) > 5) return false;

        // Amount and timing do most of the work; a shared name word keeps two unrelated $50 bills apart.
        if (!NameWords(a.Items[^1].Title).Overlaps(NameWords(b.Items[0].Title))) return false;

        return IsMonthly(a.Items.Concat(b.Items).ToArray(), minOccurrences, sameDay: true);
    }

    // ---------------- monthly test ----------------

    private const int DayTolerance = 4;

    /// <summary>
    /// Fixed-amount streams may drift around the month (payments processed on varying days); variable-amount streams
    /// must stay near one day of the month, since the day is what tells them apart.
    /// </summary>
    private static bool IsMonthly(IReadOnlyList<AutoPayTxn> items, int minOccurrences, bool sameDay)
    {
        if (items.Count < Math.Max(minOccurrences, 2)) return false;
        var gaps = Gaps(items);
        var median = Median(gaps.Select(g => (long)g));
        if (median < 25 || median > 36) return false;

        // One payment per month: no two postings closer than a week.
        if (gaps.Any(g => g < 7)) return false;

        if (!sameDay) return gaps.Count(g => g >= 20 && g <= 50) >= 0.7 * gaps.Length;

        var dom = DominantDay(items);
        return items.Count(t => DayDistance(dom, t.Date.Day) <= DayTolerance) >= 0.85 * items.Count
               && gaps.Count(g => g >= 24 && g <= 38) >= 0.75 * gaps.Length;
    }

    private static double Confidence(AutoPayTxn[] items)
    {
        var gaps = Gaps(items);
        var dom = DominantDay(items);
        var gapScore = gaps.Count(g => g >= 24 && g <= 38) / (double)gaps.Length;
        var dayScore = items.Count(t => DayDistance(dom, t.Date.Day) <= DayTolerance) / (double)items.Length;
        var frequency = Math.Min(items.Length / 6.0, 1.0);
        return Math.Round(0.5 * gapScore + 0.3 * dayScore + 0.2 * frequency, 3);
    }

    // ---------------- result ----------------

    private sealed record Stream(AutoPayTxn[] Items, string Key, bool Split = false, string[]? AllNames = null)
    {
        public AutoPayTxn[] Items { get; } = Items.OrderBy(t => t.Date).ThenBy(t => t.Id).ToArray();
        public string[] Names { get; } = AllNames ?? Items.Select(t => t.Title.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static DetectedBillStream ToResult(Stream s)
    {
        var items = s.Items;
        var nominal = NominalDay(items);
        var latestName = items[^1].Title.Trim();
        var display = s.Split ? $"{latestName} (day {DominantDay(items)})" : latestName;

        return new DetectedBillStream(
            Key: s.Key.ToLowerInvariant(),
            DisplayName: display,
            Names: s.Names,
            AmountCents: Median(items.TakeLast(3).Select(t => t.AmountCents)),
            NominalDayOfMonth: nominal,
            Confidence: Confidence(items),
            FirstSeen: items[0].Date,
            LastSeen: items[^1].Date,
            TransactionIds: items.Select(t => t.Id).ToArray());
    }

    public static string Explain(DetectedBillStream s, IReadOnlyList<AutoPayTxn> items)
    {
        var c = CultureInfo.CurrentCulture;
        var gaps = Gaps(items);
        var gapsPreview = gaps.Length <= 8 ? string.Join(", ", gaps) : string.Join(", ", gaps.Take(8)) + ", …";
        var renamed = s.Names.Count > 1
            ? $"\n• Seen under {s.Names.Count} names (the payee changed its description): {string.Join(" → ", s.Names)}"
            : "";
        return $"""
            Why this is flagged as a monthly payment:

            • Occurrences: {items.Count} payments ({s.FirstSeen:yyyy-MM-dd} → {s.LastSeen:yyyy-MM-dd}), about one a month
            • Usually posts around day {DominantDay(items)}. Gaps (days): {gapsPreview}
            • Typical amount (median of the last 3): {(s.AmountCents / 100m).ToString("C", c)}{renamed}
            → Final confidence: {s.Confidence:0.000}
            """;
    }

    // ---------------- helpers ----------------

    private static readonly string[] CardPrefixes = ["PURCHASE", "POS ", "POS PURCHASE", "CHECKCARD", "DEBIT CARD PURCHASE", "CARD PURCHASE"];

    /// <summary>Card swipes (by memo or description prefix) and cash withdrawals.</summary>
    private static bool IsCardPurchaseOrCash(AutoPayTxn t)
    {
        var memo = t.Memo.TrimStart();
        var title = t.Title.TrimStart();
        return CardPrefixes.Any(p => memo.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                                     || title.StartsWith(p, StringComparison.OrdinalIgnoreCase))
               || title.Contains("ATM ", StringComparison.OrdinalIgnoreCase)
               || title.Contains("WITHDRAWAL", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] BillWords =
    [
        "PAY", "PMT", "PYMT", "PYMNT", "PAYMNT", "BILL", "LOAN", "MTG", "MORTGAGE", "INSUR", "XFER", "TRANSFER", "TRNSFR",
    ];

    /// <summary>
    /// A payment word in the description, or a bank memo on every posting (banks that send memos mark card swipes
    /// as purchases, and those were already filtered out).
    /// </summary>
    private static bool LooksLikeBill(IReadOnlyList<AutoPayTxn> items) =>
        items.Any(t => BillWords.Any(w => t.Title.Contains(w, StringComparison.OrdinalIgnoreCase)))
        || items.All(t => !string.IsNullOrWhiteSpace(t.Memo));

    /// <summary>Letters only, so reference numbers and dates in a description don't split a payee.</summary>
    public static string PayeeKey(string title) =>
        string.Join(' ', new string(title.ToUpperInvariant().Select(ch => char.IsLetter(ch) ? ch : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly HashSet<string> NameNoise = new(StringComparer.Ordinal)
    {
        "WEB", "PAY", "PAYMENT", "PAYMENTS", "PAYMNT", "PYMNT", "PYMT", "PMT", "ACH", "AUTO", "AUTOPAY", "ONLINE",
        "BILL", "BILLPAY", "TRANSFER", "CARD", "CREDIT", "BANK", "RECURRING", "FROM", "EPAYMENT", "EPAY", "LOAN",
        "FINANCE", "FINANC", "SERVICES", "SERVICE", "INC", "LLC", "CORP",
    };

    /// <summary>Distinctive words of four or more letters, for the rename check.</summary>
    private static HashSet<string> NameWords(string title) =>
        PayeeKey(title).Split(' ').Where(w => w.Length >= 4 && !NameNoise.Contains(w)).ToHashSet(StringComparer.Ordinal);

    private static int[] Gaps(IReadOnlyList<AutoPayTxn> items)
    {
        var dates = items.Select(t => t.Date).Order().ToArray();
        return dates.Zip(dates.Skip(1), (a, b) => b.DayNumber - a.DayNumber).ToArray();
    }

    /// <summary>Distance between two days of the month, wrapping around the month end (the 30th is close to the 1st).</summary>
    private static int DayDistance(int a, int b)
    {
        var d = Math.Abs(a - b);
        return Math.Min(d, 31 - d);
    }

    /// <summary>The day of the month closest to all postings, wrapping around the month end.</summary>
    private static int DominantDay(IReadOnlyList<AutoPayTxn> items) =>
        items.Select(t => t.Date.Day).Distinct().Order()
            .MinBy(c => items.Sum(t => DayDistance(c, t.Date.Day)));

    /// <summary>The due day that, with the bill posting model the forecaster uses, best reproduces the observed dates.</summary>
    private static int NominalDay(IReadOnlyList<AutoPayTxn> items) =>
        Enumerable.Range(1, 31).MinBy(dom => items.Sum(t =>
        {
            // A bill due on the 30th can post on the 1st of the next month, so also try the previous month.
            var previous = t.Date.AddMonths(-1);
            var thisMonth = RecurringForecaster.BillPostingDate(t.Date.Year, t.Date.Month, dom);
            var lastMonth = RecurringForecaster.BillPostingDate(previous.Year, previous.Month, dom);
            return Math.Min(Math.Abs(thisMonth.DayNumber - t.Date.DayNumber), Math.Abs(lastMonth.DayNumber - t.Date.DayNumber));
        }));

    private static long Median(IEnumerable<long> values)
    {
        var v = values.Order().ToArray();
        if (v.Length == 0) return 0;
        var mid = v.Length / 2;
        return v.Length % 2 == 1 ? v[mid] : (v[mid - 1] + v[mid]) / 2;
    }
}
