using PhotoBooth.Core.Abstractions;
using PhotoBooth.Core.Models;

namespace PhotoBooth.Core.Reports;

/// <summary>One day or one month of the admin report.</summary>
/// <param name="PeriodStart">First day of the period, in the booth's local time.</param>
/// <param name="Sessions">Every session that started in the period, paid or not.</param>
/// <param name="PaidSessions">Sessions where the payment was confirmed.</param>
/// <param name="Printed">Sessions that ended normally (strip printed).</param>
/// <param name="RevenueMinor">Sum of the paid amounts, in the currency's smallest unit.</param>
/// <param name="NeedsAttention">Paid sessions that did not end with a print, for the operator to handle by hand.</param>
public sealed record ReportRow(
    DateOnly PeriodStart,
    int Sessions,
    int PaidSessions,
    int Printed,
    long RevenueMinor,
    int NeedsAttention);

/// <summary>
/// Turns stored sessions into daily and monthly rows. Revenue counts every paid session, including the ones that
/// failed to print (the money was taken), which are also counted in <see cref="ReportRow.NeedsAttention"/>.
/// Days are local days of the booth. The booth uses one currency; amounts are not converted.
/// </summary>
public static class SalesReport
{
    public static bool NeedsAttention(SessionSummary s) => s.Paid && s.Outcome != SessionOutcome.Completed;

    /// <summary>One row per day from <paramref name="first"/> to <paramref name="last"/> (inclusive), days without sessions included.</summary>
    public static IReadOnlyList<ReportRow> Daily(
        IEnumerable<SessionRecord> records, TimeZoneInfo zone, DateOnly first, DateOnly last)
    {
        var groups = Group(records, zone, d => d);
        var rows = new List<ReportRow>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            rows.Add(Row(day, groups.GetValueOrDefault(day)));
        }

        return rows;
    }

    /// <summary>One row per month from the month of <paramref name="first"/> to the month of <paramref name="last"/>.</summary>
    public static IReadOnlyList<ReportRow> Monthly(
        IEnumerable<SessionRecord> records, TimeZoneInfo zone, DateOnly first, DateOnly last)
    {
        var groups = Group(records, zone, d => new DateOnly(d.Year, d.Month, 1));
        var rows = new List<ReportRow>();
        for (var month = new DateOnly(first.Year, first.Month, 1); month <= last; month = month.AddMonths(1))
        {
            rows.Add(Row(month, groups.GetValueOrDefault(month)));
        }

        return rows;
    }

    /// <summary>Totals over all the given sessions (for "today" and "this month" tiles).</summary>
    public static ReportRow Total(IEnumerable<SessionRecord> records, DateOnly periodStart) =>
        Row(periodStart, records.Select(r => r.Summary).ToList());

    public static DateOnly LocalDate(DateTimeOffset instant, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static Dictionary<DateOnly, List<SessionSummary>> Group(
        IEnumerable<SessionRecord> records, TimeZoneInfo zone, Func<DateOnly, DateOnly> period) =>
        records
            .Select(r => r.Summary)
            .GroupBy(s => period(LocalDate(s.StartedAt, zone)))
            .ToDictionary(g => g.Key, g => g.ToList());

    private static ReportRow Row(DateOnly start, IReadOnlyCollection<SessionSummary>? sessions)
    {
        sessions ??= [];
        return new ReportRow(
            start,
            sessions.Count,
            sessions.Count(s => s.Paid),
            sessions.Count(s => s.Outcome == SessionOutcome.Completed),
            sessions.Where(s => s.Paid).Sum(s => s.AmountMinor),
            sessions.Count(NeedsAttention));
    }
}
