using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace JX3ConfigSwitcher.Services;

public static class SectIconStore
{
    private static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string GetPathData(string sectName)
    {
        if (string.IsNullOrWhiteSpace(sectName))
        {
            return string.Empty;
        }

        if (Cache.TryGetValue(sectName, out var cached))
        {
            return cached;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "SectIcons", $"{sectName}.svg");
        if (!File.Exists(path))
        {
            Cache[sectName] = string.Empty;
            return string.Empty;
        }

        var document = XDocument.Load(path);
        var data = document
            .Descendants()
            .Where(element => string.Equals(element.Name.LocalName, "path", StringComparison.OrdinalIgnoreCase))
            .Select(element => element.Attribute("d")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        Cache[sectName] = string.Join(" ", data);
        return Cache[sectName];
    }
}
