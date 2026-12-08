using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

public sealed class DungeonSearchIndex
{
    private readonly (string Label, string Search)[] _entries;
    public DungeonSearchIndex(IEnumerable<string> labels) => _entries = labels.Distinct()
        .OrderBy(label => label, StringComparer.CurrentCulture)
        .Select(label =>
        {
            var separator = label.LastIndexOf('·');
            var reversed = separator < 0 ? label : label[(separator + 1)..] + label[..separator];
            return (label, Normalize(label + "|" + reversed));
        }).ToArray();

    public IReadOnlyList<string> Find(string query)
    {
        var tokens = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Normalize).ToArray();
        return _entries.Where(entry => tokens.All(token => entry.Search.Contains(token, StringComparison.OrdinalIgnoreCase)))
            .Select(entry => entry.Label).ToArray();
    }

    private static string Normalize(string value) => value.Replace("·", "").Replace("！", "").Replace("!", "");
}
