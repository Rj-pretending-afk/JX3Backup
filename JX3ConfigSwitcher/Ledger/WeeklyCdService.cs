using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Ledger;

public sealed class WeeklyCdService
{
    public const int ResetHour = 7;

    public static DateTime GetWeekStart(DateTime value, int resetHour = ResetHour)
    {
        var shifted = value.AddHours(-resetHour);
        var daysSinceMonday = ((int)shifted.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return shifted.Date.AddDays(-daysSinceMonday).AddHours(resetHour);
    }

    public IReadOnlyList<WeeklyCdStatus> BuildStatuses(
        long profileId,
        IEnumerable<WeeklyCdTarget> targets,
        IEnumerable<BossLockoutRecord> lockouts,
        DateTime reference,
        int weekCount = 6)
    {
        var configured = targets.Where(item => item.ProfileId == profileId).ToList();
        var allLockouts = lockouts.ToList();
        var currentWeek = GetWeekStart(reference);
        var result = new List<WeeklyCdStatus>();
        for (var offset = 0; offset < Math.Clamp(weekCount, 1, 52); offset++)
        {
            var weekStart = currentWeek.AddDays(-7 * offset);
            var weekEnd = weekStart.AddDays(7);
            foreach (var target in configured)
            {
                var bossNames = RaidBossCatalog.Bosses.GetValueOrDefault(target.RaidName) ?? [];
                var periods = GetPeriods(target, weekStart, weekEnd);
                for (var periodIndex = 0; periodIndex < periods.Count; periodIndex++)
                {
                    var period = periods[periodIndex];
                    var cleared = allLockouts
                        .Where(item => item.CharacterKey == target.CharacterKey
                            && item.RaidName == target.RaidName
                            && item.ClearedAt >= period.Start
                            && item.ClearedAt < period.End)
                        .Select(item => item.BossName)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Count();
                    var total = bossNames.Count > 0 ? bossNames.Count : Math.Max(cleared, 1);
                    var completion = cleared == 0
                        ? WeeklyCdCompletion.NotStarted
                        : cleared >= total ? WeeklyCdCompletion.Complete : WeeklyCdCompletion.Partial;
                    result.Add(new WeeklyCdStatus(profileId, target.CharacterKey, target.RaidName, weekStart,
                        period.Start, period.End, periodIndex + 1, periods.Count, cleared, total, completion));
                }
            }
        }
        return result;
    }

    public static bool IsTwiceWeekly(WeeklyCdTarget target) => target.Cadence switch
    {
        RaidCdCadence.TwiceWeekly => true,
        RaidCdCadence.Weekly => false,
        _ => target.RaidName.Contains("10人", StringComparison.OrdinalIgnoreCase)
    };

    private static IReadOnlyList<(DateTime Start, DateTime End)> GetPeriods(
        WeeklyCdTarget target,
        DateTime weekStart,
        DateTime weekEnd)
    {
        if (!IsTwiceWeekly(target)) return [(weekStart, weekEnd)];
        var fridayReset = weekStart.AddDays(4);
        return [(weekStart, fridayReset), (fridayReset, weekEnd)];
    }
}
