using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace JX3ConfigSwitcher.Views;

public static class MacroSyntaxHighlighter
{
    private static readonly SolidColorBrush CommandBrush = Freeze(0x6E, 0x9E, 0xCC);
    private static readonly SolidColorBrush ConditionBrush = Freeze(0xE0, 0x91, 0x3C);
    private static readonly SolidColorBrush NegationBrush = Freeze(0xD4, 0x5B, 0x57);
    private static readonly SolidColorBrush SkillNameBrush = Freeze(0x7F, 0xB6, 0x85);
    private static readonly SolidColorBrush MutedBrush = Freeze(0x9A, 0xA6, 0xB5);

    private static readonly string[] NegationKeys = { "noskill", "nobuff", "tnobuff" };

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static FlowDocument BuildDocument(string text, Brush foreground)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(8),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            Foreground = foreground
        };

        foreach (var line in SplitLines(text))
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
            foreach (var inline in Highlight(line))
            {
                paragraph.Inlines.Add(inline);
            }

            document.Blocks.Add(paragraph);
        }

        return document;
    }

    public static IEnumerable<string> SplitLines(string? text) =>
        (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    public static IEnumerable<Inline> Highlight(string line)
    {
        var inlines = new List<Inline>();
        if (string.IsNullOrEmpty(line))
        {
            inlines.Add(new Run(" "));
            return inlines;
        }

        var index = 0;
        if (line[0] == '/')
        {
            var end = 0;
            while (end < line.Length && !char.IsWhiteSpace(line[end]) && line[end] != '[')
            {
                end++;
            }

            inlines.Add(MakeRun(line[..end], CommandBrush, FontWeights.Bold));
            index = end;
        }

        var depth = 0;
        while (index < line.Length)
        {
            var ch = line[index];
            if (char.IsWhiteSpace(ch))
            {
                inlines.Add(MakeRun(ch.ToString(), MutedBrush));
                index++;
                continue;
            }

            if (ch == '[')
            {
                depth++;
                inlines.Add(MakeRun("[", ConditionBrush, FontWeights.Bold));
                index++;
                continue;
            }

            if (ch == ']')
            {
                depth = Math.Max(0, depth - 1);
                inlines.Add(MakeRun("]", ConditionBrush, FontWeights.Bold));
                index++;
                continue;
            }

            if (depth > 0 && IsOperatorChar(ch))
            {
                var opBrush = ch is '~' or '!' ? NegationBrush : ConditionBrush;
                inlines.Add(MakeRun(ch.ToString(), opBrush, FontWeights.Bold));
                index++;
                continue;
            }

            var tokenStart = index;
            while (index < line.Length && !char.IsWhiteSpace(line[index]) && line[index] != '[' && line[index] != ']'
                   && !(depth > 0 && IsOperatorChar(line[index])))
            {
                index++;
            }

            var token = line[tokenStart..index];
            if (depth > 0)
            {
                var brush = IsNegationKey(token) ? NegationBrush : ConditionBrush;
                inlines.Add(MakeRun(token, brush));
            }
            else
            {
                inlines.Add(MakeRun(token, SkillNameBrush, FontWeights.SemiBold));
            }
        }

        return inlines;
    }

    private static bool IsOperatorChar(char ch) =>
        ch is '&' or '|' or '<' or '>' or '=' or '~' or '!' or ':' or ',';

    private static bool IsNegationKey(string token) =>
        NegationKeys.Any(key => string.Equals(key, token, StringComparison.OrdinalIgnoreCase)) || token.Contains('~');

    private static Run MakeRun(string text, Brush brush, FontWeight? weight = null)
    {
        var run = new Run(text) { Foreground = brush };
        if (weight is not null)
        {
            run.FontWeight = weight.Value;
        }

        return run;
    }
}
