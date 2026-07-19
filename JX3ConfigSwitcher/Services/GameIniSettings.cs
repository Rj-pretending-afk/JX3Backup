using System;
using System.Collections.Generic;
using System.Linq;

namespace JX3ConfigSwitcher.Services;

/// <summary>Handles the client INI without ever copying the account-bearing Login section.</summary>
public static class GameIniSettings
{
    public static string RemoveLoginSection(string text)
        => string.Join(Environment.NewLine, SplitSections(text)
            .Where(section => !section.Name.Equals("Login", StringComparison.OrdinalIgnoreCase))
            .SelectMany(section => section.Lines));

    public static string MergePreservingLogin(string targetText, string sanitizedSourceText)
    {
        var source = SplitSections(sanitizedSourceText)
            .Where(section => !section.Name.Equals("Login", StringComparison.OrdinalIgnoreCase))
            .SelectMany(section => section.Lines)
            .ToList();
        var login = SplitSections(targetText)
            .Where(section => section.Name.Equals("Login", StringComparison.OrdinalIgnoreCase))
            .SelectMany(section => section.Lines)
            .ToList();

        while (source.Count > 0 && string.IsNullOrWhiteSpace(source[^1]))
        {
            source.RemoveAt(source.Count - 1);
        }

        if (login.Count > 0)
        {
            source.Add(string.Empty);
            source.AddRange(login);
        }

        return string.Join(Environment.NewLine, source) + Environment.NewLine;
    }

    private static IReadOnlyList<IniSection> SplitSections(string text)
    {
        var sections = new List<IniSection>();
        var current = new IniSection(string.Empty, new List<string>());
        sections.Add(current);
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length >= 3 && trimmed[0] == '[' && trimmed[^1] == ']')
            {
                current = new IniSection(trimmed[1..^1].Trim(), new List<string>());
                sections.Add(current);
            }

            current.Lines.Add(line);
        }

        return sections;
    }

    private sealed record IniSection(string Name, List<string> Lines);
}
