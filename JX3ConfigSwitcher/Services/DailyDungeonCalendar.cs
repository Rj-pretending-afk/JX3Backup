using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace JX3ConfigSwitcher.Services;

public sealed class DailyDungeonCalendar
{
    private readonly Dictionary<string, string> _days = new(StringComparer.Ordinal);
    public static DailyDungeonCalendar Default { get; } = Load();

    public DailyDungeonCalendar(string json)
    {
        using var document = JsonDocument.Parse(json);
        foreach (var day in document.RootElement.GetProperty("Days").EnumerateArray())
        {
            var date = day.GetProperty("date").GetString();
            var war = day.GetProperty("war").GetString();
            if (date is not null && war is not null) _days[date] = war;
        }
    }

    public string? ForTime(DateTimeOffset time)
    {
        // 角色日志使用本机时间，活动日按北京时间07:00切换。
        var day = time.ToOffset(TimeSpan.FromHours(8)).AddHours(-7).ToString("yyyy-MM-dd");
        return _days.GetValueOrDefault(day);
    }

    private static DailyDungeonCalendar Load()
    {
        var assembly = typeof(DailyDungeonCalendar).Assembly;
        var name = assembly.GetManifestResourceNames().Single(name => name.EndsWith("daily_calendar.json"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return new DailyDungeonCalendar(reader.ReadToEnd());
    }
}
