// Project: SmartBudget.Application
// File: Recurring/AutoPayDetector.cs

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SmartBudget.Application.Recurring;

/// <param name="Memo">Statement memo, when the bank provides one (used to tell card purchases from bill payments).</param>
public sealed record AutoPayTxn(long Id, long AccountId, DateOnly Date, string Title, long AmountCents, string Memo = "");


public sealed record DetectedAutoPay(
    string MerchantKey,
    string SeriesKey,
    string DisplayName,
    int Count,
    long AvgAmountCents,
    long MedianAmountCents,
    string Cadence,          // "Monthly"
    double Confidence,       // 0..1
    DateOnly FirstSeen,
    DateOnly LastSeen,
    int DueDayOfMonth,       // inferred nominal due DOM (1-31)
    DateOnly NextDueDate,    // inferred next due date (shifted to business day if weekend)
    AutoPayExplanation? Explanation = null,
    IReadOnlyList<long>? TransactionIds = null // added in port: the matched transactions
);

public sealed record AutoPayScoreBreakdown(
    double MonthlyGapScore,
    double DayOfMonthScore,
    double FrequencyScore,
    double TextHintBonus,
    double FinalConfidence);

public sealed record AutoPayEvidence(
    int[] GapsDays,
    int MonthlyGapHits,
    int MonthlyGapTotal,
    int MinGapAllowed,
    int MaxGapAllowed,

    int[] DaysOfMonth,
    int DominantDayOfMonth,
    int DomToleranceDays,
    int DomAlignedHits,
    int MonthBoundaryHits,

    bool IsPaymentLike,
    bool HasAutoToken,
    int Occurrences,
    int MonthsCovered,
    DateOnly FirstSeen,
    DateOnly LastSeen
);

public sealed record AutoPayExplanation(
    AutoPayScoreBreakdown Scores,
    AutoPayEvidence Evidence,
    string HumanReadable);

public static class AutoPayDetector
{

    private sealed record Item(AutoPayTxn Txn, string MerchantKey, string SeriesKey, HashSet<string> Tokens);

    private sealed record ScoredSeries(
        string MerchantKey,
        string SeriesKey,
        string DisplayName,
        Item[] Items,
        double Confidence,
        AutoPayExplanation Explanation
    );


    /// <summary>
    /// Detect monthly auto-pay series and return an average amount for each series.
    /// Designed to catch cases like:
    /// - "EXAMPLE STORE AUTO PYMT" vs "EXAMPLE STORE ONLINE PMT"
    /// - "EXAMPLE WATER PAYMENT" that doesn't say "AUTO" but happens around 28th-1st
    /// </summary>
    public static IReadOnlyList<DetectedAutoPay> DetectMonthlyAutoPays(
        IReadOnlyList<AutoPayTxn> txns,
        int minOccurrences = 4,
        double minConfidence = 0.75)
    {
        if (txns.Count == 0)
            return Array.Empty<DetectedAutoPay>();

        // Build features for grouping
        var items = txns
            .Where(t => !string.IsNullOrWhiteSpace(t.Title))
            .Select(t =>
            {
                var tokens = Tokenize(t.Title);
                var merchantKey = BuildMerchantKey(tokens);
                var seriesKey = BuildSeriesKey(merchantKey, tokens);
                return new Item(t, merchantKey, seriesKey, tokens);
            })
            .ToArray();

        // Group by series (merchant + qualifier tokens)
        var bySeries = items
            .GroupBy(i => i.SeriesKey, StringComparer.Ordinal)
            .Select(g => g.OrderBy(x => x.Txn.Date).ToArray())
            .ToArray();

        // Score each series as "monthly auto pay"
        var scored = new List<ScoredSeries>();

        foreach (var series in bySeries)
        {
            if (series.Length < minOccurrences)
                continue;

            var gaps = ComputeDayGaps(series.Select(s => s.Txn.Date).ToArray());
            if (gaps.Length == 0)
                continue;

            var isPaymentLike = IsPaymentLike(series);

            var minGap = isPaymentLike ? 25 : 28;
            var maxGap = isPaymentLike ? 40 : 35;

            var monthlyGapHits = gaps.Count(d => d >= minGap && d <= maxGap);
            var monthlyGapScore = monthlyGapHits / (double)gaps.Length;

            // Day-of-month window score:
            var doms = series.Select(s => s.Txn.Date.Day).ToArray();
            var domTol = isPaymentLike ? 5 : 2;

            var dominantDom = DominantDom(doms);
            var domAlignedHits = doms.Count(d => Math.Abs(dominantDom - d) <= domTol);

            var domScore = DominantDomScore(doms, tolerance: domTol);
            var monthBoundaryHits = doms.Count(d => d >= 26 || d <= 4);
            var monthBoundaryScore = MonthBoundaryWindowScore(doms);

            var effectiveDomScore = Math.Max(domScore, monthBoundaryScore);

            // Frequency score (cap at 6)
            var frequencyScore = Math.Min(series.Length / 6.0, 1.0);

            // Text hint (small bonus) - not required
            var hasAutoToken = series.Any(s => s.Tokens.Contains("auto"));
            var textHint = hasAutoToken ? 0.08 : 0.0;

            // Final confidence (tuned for monthly recurring)
            var confidence =
                0.50 * monthlyGapScore +
                0.30 * effectiveDomScore +
                0.20 * frequencyScore +
                textHint;

            confidence = Math.Min(confidence, 1.0);

            if (confidence < minConfidence)
                continue;

            // Build explanation payload
            var monthsCovered = series
                .Select(x => (x.Txn.Date.Year, x.Txn.Date.Month))
                .Distinct()
                .Count();

            var evidence = new AutoPayEvidence(
                GapsDays: gaps,
                MonthlyGapHits: monthlyGapHits,
                MonthlyGapTotal: gaps.Length,
                MinGapAllowed: minGap,
                MaxGapAllowed: maxGap,

                DaysOfMonth: doms,
                DominantDayOfMonth: dominantDom,
                DomToleranceDays: domTol,
                DomAlignedHits: domAlignedHits,
                MonthBoundaryHits: monthBoundaryHits,

                IsPaymentLike: isPaymentLike,
                HasAutoToken: hasAutoToken,
                Occurrences: series.Length,
                MonthsCovered: monthsCovered,
                FirstSeen: series.First().Txn.Date,
                LastSeen: series.Last().Txn.Date
            );

            var scores = new AutoPayScoreBreakdown(
                MonthlyGapScore: monthlyGapScore,
                DayOfMonthScore: effectiveDomScore,
                FrequencyScore: frequencyScore,
                TextHintBonus: textHint,
                FinalConfidence: confidence
            );

            var explanation = new AutoPayExplanation(
                Scores: scores,
                Evidence: evidence,
                HumanReadable: BuildHumanReadableExplanation(series, scores, evidence)
            );

            var merchantKey = series[0].MerchantKey;
            var seriesKey = series[0].SeriesKey;
            var displayName = BuildDisplayName(series);

            scored.Add(new ScoredSeries(
                MerchantKey: merchantKey,
                SeriesKey: seriesKey,
                DisplayName: displayName,
                Items: series,
                Confidence: confidence,
                Explanation: explanation
            ));
        }

        // Merge similar/drifted series AFTER scoring (otherwise it's a no-op)
        if (scored.Count > 1)
            scored = MergeDriftedSeries(scored);

        // If multiple series share the same merchant, keep the strongest as "autopay"
        // and allow others only if they ALSO pass threshold strongly.
        var bestByMerchant = scored
            .GroupBy(s => s.MerchantKey, StringComparer.Ordinal)
            .SelectMany(g =>
            {
                var ordered = g.OrderByDescending(x => x.Confidence).ToArray();

                if (ordered.Length == 1)
                    return (IEnumerable<ScoredSeries>)ordered;

                var best = ordered[0];
                var keep = new List<ScoredSeries> { best };

                foreach (var other in ordered.Skip(1))
                {
                    var countBest = best.Items.Length;
                    var countOther = other.Items.Length;

                    var dropAsExtra =
                        (best.Confidence - other.Confidence) >= 0.20 &&
                        countOther < countBest;

                    if (!dropAsExtra && other.Confidence >= (minConfidence + 0.10))
                        keep.Add(other);
                }

                return keep;
            })
            .ToArray();

        // Produce results
        var results = bestByMerchant
            .Select(s =>
            {
                var avg = ComputeTypicalMonthlyAmountCents(s.Items);
                var median = MedianAbsAmountCents(s.Items);
                var dueDom = InferNominalDueDayOfMonth(s.Items);
                var nextDue = ComputeNextDueDate(dueDom, s.Items.Last().Txn.Date);

                return new DetectedAutoPay(
                    MerchantKey: s.MerchantKey,
                    SeriesKey: s.SeriesKey,
                    DisplayName: s.DisplayName,
                    Count: s.Items.Length,
                    AvgAmountCents: avg,
                    MedianAmountCents: median,
                    Cadence: "Monthly",
                    Confidence: Math.Round(s.Confidence, 3),
                    FirstSeen: s.Items.First().Txn.Date,
                    LastSeen: s.Items.Last().Txn.Date,
                    DueDayOfMonth: dueDom,
                    NextDueDate: nextDue,
                    Explanation: s.Explanation,
                    TransactionIds: s.Items.Select(i => i.Txn.Id).ToArray()
                );
            })
            .OrderByDescending(r => r.Confidence)
            .ThenByDescending(r => r.Count)
            .ThenBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return results;
    }


    // -----------------------------
    // Helpers
    // -----------------------------

    private static string BuildHumanReadableExplanation(Item[] series, AutoPayScoreBreakdown scores, AutoPayEvidence ev)
    {
        static string Pct(double x) => (x * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

        var titleExamples = series
            .Select(x => x.Txn.Title?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();

        var gapsPreview = ev.GapsDays.Length <= 8
            ? string.Join(", ", ev.GapsDays)
            : string.Join(", ", ev.GapsDays.Take(8)) + ", …";

        var domNotes =
            ev.MonthBoundaryHits >= (int)Math.Ceiling(ev.Occurrences * 0.7)
                ? $"Dates cluster around month-end/beginning (hits {ev.MonthBoundaryHits}/{ev.Occurrences} in 26–31 or 1–4)."
                : $"Most postings are near day {ev.DominantDayOfMonth} (±{ev.DomToleranceDays} days): {ev.DomAlignedHits}/{ev.Occurrences} matches.";

        var paymentLike = ev.IsPaymentLike
            ? "It looks payment-like (ACH/PMT/PAYMENT hints), so the detector allows a wider posting window."
            : "It does not look explicitly payment-like, so the detector uses a tighter monthly cadence window.";

        var autoHint = ev.HasAutoToken
            ? "Text contains “auto”, which adds a small bonus."
            : "No “auto” keyword was required or found.";

        return
    $"""
Why this is flagged as a monthly recurring auto-pay:

• Occurrences: {ev.Occurrences} transactions across {ev.MonthsCovered} months ({ev.FirstSeen:yyyy-MM-dd} → {ev.LastSeen:yyyy-MM-dd})
• Monthly cadence: {ev.MonthlyGapHits}/{ev.MonthlyGapTotal} gaps fall in the allowed range ({ev.MinGapAllowed}–{ev.MaxGapAllowed} days).
  Gaps (days): {gapsPreview}
• Posting day pattern: {domNotes}
• {paymentLike}
• {autoHint}

Confidence breakdown:
• Monthly cadence score: {scores.MonthlyGapScore:0.00} ({Pct(scores.MonthlyGapScore)})
• Day-of-month consistency score: {scores.DayOfMonthScore:0.00} ({Pct(scores.DayOfMonthScore)})
• Frequency score: {scores.FrequencyScore:0.00} ({Pct(scores.FrequencyScore)})
• Text hint bonus: +{scores.TextHintBonus:0.00}
→ Final confidence: {scores.FinalConfidence:0.000}

Example titles: {(titleExamples.Length == 0 ? "(none)" : string.Join(" | ", titleExamples))}
""";
    }


    private static int[] ComputeDayGaps(DateOnly[] datesAsc)
    {
        if (datesAsc.Length < 2) return Array.Empty<int>();
        var gaps = new int[datesAsc.Length - 1];
        for (int i = 1; i < datesAsc.Length; i++)
        {
            gaps[i - 1] = datesAsc[i].DayNumber - datesAsc[i - 1].DayNumber;
        }
        return gaps;
    }

    // Score based on dominant day-of-month ± tolerance
    private static double DominantDomScore(int[] doms, int tolerance)
    {
        if (doms.Length == 0) return 0;

        // Find dominant DOM by frequency
        var counts = new Dictionary<int, int>();
        foreach (var d in doms)
            counts[d] = counts.TryGetValue(d, out var c) ? c + 1 : 1;

        var dominant = counts.OrderByDescending(kv => kv.Value).First().Key;

        int aligned = 0;
        foreach (var d in doms)
        {
            if (Math.Abs(dominant - d) <= tolerance)
                aligned++;
        }

        return aligned / (double)doms.Length;
    }

    // Month-boundary window (captures 28–31 + 1–4 patterns)
    private static double MonthBoundaryWindowScore(int[] doms)
    {
        if (doms.Length == 0) return 0;
        int hits = 0;
        foreach (var d in doms)
        {
            if (d >= 26 || d <= 4) hits++;
        }
        return hits / (double)doms.Length;
    }

    private static HashSet<string> Tokenize(string title)
    {
        // Lowercase, keep letters, convert other to spaces.
        // No regex to keep it deterministic and fast.
        Span<char> buffer = stackalloc char[title.Length];
        int n = 0;

        foreach (var ch in title)
        {
            var c = char.ToLowerInvariant(ch);
            buffer[n++] = char.IsLetter(c) ? c : ' ';
        }

        var cleaned = new string(buffer[..n]);
        var parts = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Remove common noise tokens
        var stop = new HashSet<string>(StringComparer.Ordinal)
        {
            "pos","visa","debit","credit","ach","onlinebanking","purchase","payment","pmt","pymt","transaction", "ret"
        };

        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in parts)
        {
            if (p.Length <= 1) continue;
            if (stop.Contains(p)) continue;
            tokens.Add(p);
        }

        // NOTE: We intentionally do NOT remove "auto" or "online"
        // because they help split series.
        return tokens;
    }

    private static string BuildMerchantKey(HashSet<string> tokens)
    {
        // Use the first 2-3 “strongest” tokens as merchant.
        // Heuristic: pick the longest tokens (tends to favor meaningful words).
        var merchant = tokens
            .Where(t => t is not ("auto" or "online" or "recurring"))
            .OrderByDescending(t => t.Length)
            .ThenBy(t => t, StringComparer.Ordinal)
            .Take(3)
            .ToArray();

        // Fallback if title is tiny
        if (merchant.Length == 0)
            merchant = tokens.OrderBy(t => t, StringComparer.Ordinal).Take(2).ToArray();

        return string.Join(' ', merchant);
    }

    private static string BuildSeriesKey(string merchantKey, HashSet<string> tokens)
    {
        // Qualifier tokens that often separate “autopay” vs “manual/extra”
        // You can expand this list as you observe your data.
        var qualifiers = new[]
        {
            "auto", "online", "billpay", "web", "app", "card", "phone", "kiosk"
        };

        var picked = qualifiers.Where(tokens.Contains).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        return picked.Length == 0
            ? merchantKey
            : merchantKey + " | " + string.Join(" | ", picked);
    }

    private static string BuildDisplayName(Item[] series)
    {
        // Prefer a representative real title (most frequent title)
        var top = series
            .GroupBy(s => s.Txn.Title.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .First().Key;

        return top;
    }

    private static List<ScoredSeries> MergeDriftedSeries(List<ScoredSeries> input)
    {
        // Deterministic order
        var scored = input
            .OrderBy(s => s.SeriesKey, StringComparer.Ordinal)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool merged;
        do
        {
            merged = false;

            for (int i = 0; i < scored.Count && !merged; i++)
            {
                for (int j = i + 1; j < scored.Count && !merged; j++)
                {
                    var A = scored[i];
                    var B = scored[j];

                    // Require same direction (both mostly charges or deposits)
                    bool aNeg = A.Items.Count(x => x.Txn.AmountCents < 0) >= (A.Items.Length * 0.8);
                    bool bNeg = B.Items.Count(x => x.Txn.AmountCents < 0) >= (B.Items.Length * 0.8);
                    if (aNeg != bNeg) continue;

                    // Require both to look monthly-ish
                    if (MonthlyGapScore(A.Items) < 0.60) continue;
                    if (MonthlyGapScore(B.Items) < 0.60) continue;

                    // Amount similarity (loans should be tight)
                    var aMed = MedianAbsAmountCents(A.Items);
                    var bMed = MedianAbsAmountCents(B.Items);

                    var diff = Math.Abs(aMed - bMed);
                    var diffPct = aMed == 0 ? 1.0 : diff / (double)aMed;

                    // Accept either tight dollars OR tight percent
                    if (!(diff <= 500 || diffPct <= 0.02)) // $5 or 2%
                        continue;

                    // DOM window overlap
                    if (DomWindowOverlapScore(A.Items, B.Items) < 0.50)
                        continue;

                    // Text similarity (token overlap) - allow drift like "RET"
                    var tokensA = A.Items.SelectMany(x => x.Tokens).ToHashSet(StringComparer.Ordinal);
                    var tokensB = B.Items.SelectMany(x => x.Tokens).ToHashSet(StringComparer.Ordinal);

                    var textSim = Jaccard(tokensA, tokensB);
                    if (textSim < 0.35) // Acme vs ACME RET should pass
                        continue;

                    // Merge!
                    var mergedItems = A.Items.Concat(B.Items)
                        .OrderBy(x => x.Txn.Date)
                        .ToArray();

                    var mergedDisplay = A.DisplayName.Length >= B.DisplayName.Length ? A.DisplayName : B.DisplayName;
                    var mergedKey = A.MerchantKey.Length >= B.MerchantKey.Length ? A.MerchantKey : B.MerchantKey;

                    var mergedSeriesKey = mergedKey; // collapse to one
                    var mergedConfidence = Math.Max(A.Confidence, B.Confidence);

                    // Keep the explanation from the higher-confidence candidate
                    var mergedExplanation = A.Confidence >= B.Confidence ? A.Explanation : B.Explanation;

                    scored[i] = new ScoredSeries(
                        MerchantKey: mergedKey,
                        SeriesKey: mergedSeriesKey,
                        DisplayName: mergedDisplay,
                        Items: mergedItems,
                        Confidence: mergedConfidence,
                        Explanation: mergedExplanation
                    );

                    scored.RemoveAt(j);
                    merged = true;
                }
            }

        } while (merged);

        return scored;
    }

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 1.0;
        if (a.Count == 0 || b.Count == 0) return 0.0;

        int intersect = 0;
        foreach (var x in a)
            if (b.Contains(x)) intersect++;

        int union = a.Count + b.Count - intersect;
        return union == 0 ? 0.0 : intersect / (double)union;
    }

    private static long Median(long[] values)
    {
        if (values.Length == 0) return 0;
        var tmp = values.ToArray();
        Array.Sort(tmp);
        var mid = tmp.Length / 2;
        return tmp.Length % 2 == 1 ? tmp[mid] : (tmp[mid - 1] + tmp[mid]) / 2;
    }

    private static long MedianAbsAmountCents(Item[] items)
    {
        var vals = items.Select(i => Math.Abs(i.Txn.AmountCents)).ToArray();
        return Median(vals);
    }

    private static double MonthlyGapScore(Item[] items)
    {
        var dates = items.Select(i => i.Txn.Date).OrderBy(d => d).ToArray();
        var gaps = ComputeDayGaps(dates);
        if (gaps.Length == 0) return 0;
        return gaps.Count(d => d >= 28 && d <= 35) / (double)gaps.Length;
    }

    private static double DomWindowOverlapScore(Item[] a, Item[] b)
    {
        // Use simple windows: month-boundary + dominant DOM ±2.
        // We compute a set of "allowed DOMs" for each series and see overlap.
        static HashSet<int> AllowedDoms(Item[] items)
        {
            var doms = items.Select(x => x.Txn.Date.Day).ToArray();
            var set = new HashSet<int>();

            // month boundary window
            foreach (var d in doms)
                if (d >= 26 || d <= 4) set.Add(d);

            // dominant dom ±2
            var counts = new Dictionary<int, int>();
            foreach (var d in doms)
                counts[d] = counts.TryGetValue(d, out var c) ? c + 1 : 1;

            var dom = counts.OrderByDescending(kv => kv.Value).First().Key;
            for (int k = dom - 2; k <= dom + 2; k++)
                if (k >= 1 && k <= 31) set.Add(k);

            return set;
        }

        var A = AllowedDoms(a);
        var B = AllowedDoms(b);

        if (A.Count == 0 || B.Count == 0) return 0;

        int inter = 0;
        foreach (var d in A)
            if (B.Contains(d)) inter++;

        return inter / (double)Math.Min(A.Count, B.Count);
    }

    private static bool IsPaymentLike(Item[] series)
    {
        // token presence (depends on your tokenizer)
        // Also fall back to title contains to be safe.
        return series.Any(s =>
            s.Tokens.Contains("amex") ||
            s.Tokens.Contains("epayment") ||
            s.Tokens.Contains("ach") ||
            s.Tokens.Contains("pmt") ||
            s.Tokens.Contains("pymt") ||
            s.Tokens.Contains("payment") ||
            s.Txn.Title.Contains("EPAYMENT", StringComparison.OrdinalIgnoreCase) ||
            s.Txn.Title.Contains("ACH", StringComparison.OrdinalIgnoreCase) ||
            s.Txn.Title.Contains("PMT", StringComparison.OrdinalIgnoreCase) ||
            s.Txn.Title.Contains("PAYMENT", StringComparison.OrdinalIgnoreCase));
    }



    private static long ComputeTypicalMonthlyAmountCents(Item[] items)
    {
        if (items.Length == 0) return 0;

        // Use ABS for typical payment size, but preserve sign at the end.
        // For monthly bills/loan payments these are usually negative.
        var sign = items.Count(x => x.Txn.AmountCents < 0) >= (items.Length * 0.8) ? -1 : 1;

        // Robust target amount: median of absolute amounts
        var abs = items.Select(i => Math.Abs(i.Txn.AmountCents)).ToArray();
        var target = Median(abs);

        // Robust target day-of-month: dominant DOM (helps pick "the real autopay" vs "extra")
        var doms = items.Select(i => i.Txn.Date.Day).ToArray();
        var dominantDom = DominantDom(doms);

        // Pick ONE txn per calendar month (closest to target; tie-breaker: closest to DOM)
        var picks = items
            .GroupBy(i => (i.Txn.Date.Year, i.Txn.Date.Month))
            .Select(g =>
            {
                var monthItems = g.ToArray();

                // Score: smaller is better
                double Score(Item it)
                {
                    var amtDiff = Math.Abs(Math.Abs(it.Txn.AmountCents) - target);

                    // If amounts are within a small band, use DOM to choose the "scheduled" one
                    var domDiff = Math.Abs(it.Txn.Date.Day - dominantDom);

                    // Weight amount much higher than DOM; DOM is only a tie-break-ish signal.
                    return amtDiff * 10_000 + domDiff;
                }

                return monthItems.OrderBy(Score).First();
            })
            .OrderBy(x => x.Txn.Date)
            .ToArray();

        if (picks.Length == 0) return 0;

        // Now compute a robust center across months.
        // Trim extremes so occasional odd months don't skew.
        var monthlyAbs = picks.Select(p => Math.Abs(p.Txn.AmountCents)).OrderBy(v => v).ToArray();

        double typicalAbs;
        if (monthlyAbs.Length >= 6)
        {
            // 20% trimmed mean (drop lowest + highest 20%)
            var trim = (int)Math.Floor(monthlyAbs.Length * 0.20);
            var kept = monthlyAbs.Skip(trim).Take(monthlyAbs.Length - (2 * trim)).ToArray();
            typicalAbs = kept.Length > 0 ? kept.Average() : Median(monthlyAbs);
        }
        else
        {
            // With fewer months, median is safest
            typicalAbs = Median(monthlyAbs);
        }

        return (long)Math.Round(sign * typicalAbs, MidpointRounding.AwayFromZero);
    }

    private static int DominantDom(int[] doms)
    {
        if (doms.Length == 0) return 1;

        var counts = new Dictionary<int, int>();
        foreach (var d in doms)
            counts[d] = counts.TryGetValue(d, out var c) ? c + 1 : 1;

        return counts.OrderByDescending(kv => kv.Value).First().Key;
    }

    private static int InferNominalDueDayOfMonth(Item[] items)
    {
        if (items.Length == 0) return 1;

        // Group by month so we only consider one "main" posting per month
        // (this avoids extra/manual payments skewing the inference).
        var byMonth = items
            .GroupBy(i => (i.Txn.Date.Year, i.Txn.Date.Month))
            .Select(g => g.OrderBy(x => x.Txn.Date).Last()) // latest posting in that month is often the scheduled one
            .ToArray();

        // If you prefer to keep the "amount target" logic (like your ComputeTypicalMonthlyAmountCents),
        // you can swap the pick logic to "closest to median amount" instead.
        // For now, we keep it simple and deterministic.

        // Try every candidate DOM and score how well it predicts the observed posting dates.
        int bestDom = 1;
        int bestHits = -1;
        int bestTotalAbsError = int.MaxValue;

        for (int dom = 1; dom <= 31; dom++)
        {
            int hits = 0;
            int totalAbsError = 0;

            foreach (var it in byMonth)
            {
                var observedPost = it.Txn.Date;
                var expectedPost = ExpectedPostingDateForMonth(observedPost.Year, observedPost.Month, dom);

                var diff = Math.Abs(observedPost.DayNumber - expectedPost.DayNumber);

                // Allow small bank variability: expected posting is usually next day,
                // but sometimes it posts same day or 2 days later.
                if (diff <= 1) hits++;

                totalAbsError += diff;
            }

            // Primary: maximize number of months that match (within tolerance)
            // Secondary: minimize total absolute error
            if (hits > bestHits || (hits == bestHits && totalAbsError < bestTotalAbsError))
            {
                bestHits = hits;
                bestTotalAbsError = totalAbsError;
                bestDom = dom;
            }
        }

        return bestDom;
    }

    private static DateOnly ExpectedPostingDateForMonth(int year, int month, int nominalDom)
    {
        var days = DateTime.DaysInMonth(year, month);
        var dom = Math.Min(nominalDom, days);

        var nominalDue = new DateOnly(year, month, dom);

        // If due falls on weekend, many institutions process next business day.
        var processing = NextBusinessDay(nominalDue);

        // Usually shows up the next day (your rule).
        return processing.AddDays(1);
    }

    private static DateOnly NextBusinessDay(DateOnly d)
    {
        // Weekend-only business logic (no holidays).
        // Sat -> Mon (+2), Sun -> Mon (+1)
        return d.DayOfWeek switch
        {
            DayOfWeek.Saturday => d.AddDays(2),
            DayOfWeek.Sunday => d.AddDays(1),
            _ => d
        };
    }

    private static DateOnly ComputeNextDueDate(int dueDom, DateOnly lastObservedPostingDate)
    {
        // Compute next month from the last observed posting date.
        // If the last posting was (processing+1), the next due is likely next month’s due DOM.
        var y = lastObservedPostingDate.Year;
        var m = lastObservedPostingDate.Month;

        // advance one month
        if (m == 12) { y++; m = 1; }
        else { m++; }

        var days = DateTime.DaysInMonth(y, m);
        var dom = Math.Min(dueDom, days);

        var nominalDue = new DateOnly(y, m, dom);
        return NextBusinessDay(nominalDue);
    }
}
