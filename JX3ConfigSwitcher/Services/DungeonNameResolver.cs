using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace JX3ConfigSwitcher.Services;

public sealed class DungeonNameResolver
{
    // 已确认的旧导入简称。仅匹配整个名称，不把聊天里随口提到的“洛阳”当作副本。
    private static readonly IReadOnlyDictionary<string, string> LegacyNames = new Dictionary<string, string>
    {
        ["25人洛阳"] = "洛阳之战·25人普通",
        ["25人普通洛阳"] = "洛阳之战·25人普通",
        ["25人英雄洛阳"] = "洛阳之战·25人英雄",
        ["10人洛阳"] = "洛阳之战·10人普通",
        ["洛阳之"] = "洛阳之战",
        ["洛阳"] = "洛阳之战"
    };
    private readonly DungeonCatalog _catalog;
    public DungeonNameResolver(DungeonCatalog catalog) => _catalog = catalog;

    public string? Resolve(string? text, int? mapId = null)
    {
        if (mapId is int id && _catalog.TryGet(id, out var map)) return map.Label;
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (LegacyNames.TryGetValue(text.Trim(), out var legacyName)) return legacyName;
        var raids = _catalog.Maps.Select(item => item.Raid).Distinct().OrderByDescending(name => name.Length);
        var matches = new List<string>();
        foreach (var raid in raids)
        {
            if (!text.Contains(raid, StringComparison.Ordinal)) continue;
            // 元心殿之类含本体名称，不重复算作两座副本。
            if (matches.Any(name => name.StartsWith(raid, StringComparison.Ordinal))) continue;
            matches.Add(raid);
        }
        if (matches.Count != 1) return null;
        var name = matches[0];
        var modeMatch = Regex.Match(text,
            $@"(?<mode>(?:25|10|5|3|1)人(?:普通|英雄|挑战)?|普通|英雄|挑战)[·\s]*{Regex.Escape(name)}|{Regex.Escape(name)}[·\s]*(?<mode>(?:25|10|5|3|1)人(?:普通|英雄|挑战)?|普通|英雄|挑战)");
        if (!modeMatch.Success) return name;
        var mode = modeMatch.Groups["mode"].Value;
        var options = _catalog.Maps.Where(item => item.Raid == name
            && item.Mode.Contains(mode, StringComparison.Ordinal)).Select(item => item.Label).Distinct().ToList();
        return options.Count == 1 ? options[0] : name;
    }

    public string ResolveEvidence(string existingName, IEnumerable<string> evidence)
    {
        var existing = Resolve(existingName);
        if (existing is not null && DifficultyFor(existing).Length > 0) return existing;
        var names = evidence.Select(EvidenceName).Where(name => name is not null).Distinct().ToList();
        var specific = names.Where(name => DifficultyFor(name!).Length > 0)
            .Where(name => existing is null || name!.StartsWith(existing + "·", StringComparison.Ordinal)).ToList();
        if (specific.Count == 1 && names.All(name => name == specific[0]
            || specific[0]!.StartsWith(name + "·", StringComparison.Ordinal))) return specific[0]!;
        if (existing is not null) return existing;
        return names.Count == 1 ? names[0]! : existingName;
    }

    private string? EvidenceName(string text)
    {
        var jcl = Regex.Match(text, @"[^()\r\n]*\((?<map>\d+)\)-[^()\r\n]+\(\d+\)\.jcl");
        if (jcl.Success && int.TryParse(jcl.Groups["map"].Value, out var mapId)
            && _catalog.TryGet(mapId, out var map)) return map.Label;
        return Resolve(text);
    }

    public static string DifficultyFor(string label) =>
        Regex.Match(label, @"(?:25|10|5|3|1)人(?:普通|英雄|挑战)").Value;
}
