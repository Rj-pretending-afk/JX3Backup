using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace JX3ConfigSwitcher.Views;

/// <summary>剑网3 宏着色。跟游戏里常见写法一致：<c>/命令 [条件表达式] 技能名</c>，条件也允许不带方括号
/// 直接写（如 <c>/cast rage&gt;59|buff:麟光甲&lt;5&amp;rage&gt;29 盾飞</c>）。着色按 token 类型分：命令、技能名、
/// 条件里的键/值/技能名，以及运算符——其中"或"(<c>|</c>)和"和"(<c>&amp;</c>)各有自己的颜色，取反(<c>~ ! nobuff</c>)
/// 单独标红。这样每个条件、每个连接词都能一眼分清。</summary>
public static class MacroSyntaxHighlighter
{
    private static readonly SolidColorBrush CommandBrush = Freeze(0x6E, 0x9E, 0xCC);   // 命令 /cast
    private static readonly SolidColorBrush SkillNameBrush = Freeze(0x7F, 0xB6, 0x85); // 要施放的技能名（/cast 后那个）
    private static readonly SolidColorBrush BuffNameBrush = Freeze(0xE0, 0x8F, 0xB0);  // 条件里的 buff/状态名（buff:麟光甲 的麟光甲）
    private static readonly SolidColorBrush ConditionKeyBrush = Freeze(0xE0, 0x91, 0x3C); // 条件键 rage/buff/bufftime
    private static readonly SolidColorBrush ValueBrush = Freeze(0xD6, 0xB2, 0x6B);      // 数值 59/5/7
    private static readonly SolidColorBrush AndBrush = Freeze(0x4F, 0xB6, 0xC9);        // 和 &
    private static readonly SolidColorBrush OrBrush = Freeze(0xB5, 0x87, 0xE0);         // 或 |
    private static readonly SolidColorBrush CompareBrush = Freeze(0x8C, 0xA0, 0xB3);    // 比较 < > =
    private static readonly SolidColorBrush NegationBrush = Freeze(0xD4, 0x5B, 0x57);   // 取反 ~ ! nobuff
    private static readonly SolidColorBrush BracketBrush = Freeze(0xE0, 0x91, 0x3C);    // 方括号 [ ]
    private static readonly SolidColorBrush MutedBrush = Freeze(0x9A, 0xA6, 0xB5);      // 空白 / 分隔 : ,

    // 取反类条件键：本身就表示"没有/不是"，跟 ~ ! 一样标红。
    private static readonly string[] NegationKeys = { "noskill", "nobuff", "tnobuff", "nodebuff", "tnodebuff" };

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

        // 1) 行首命令 /cast、/cancelbuff …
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

        // 2) 其余按空白切成一个个 token；带条件运算符/方括号/冒号的 token 当条件表达式逐字符染色，
        //    不带的当技能名整体染绿。这样带不带方括号都能正确上色。
        while (index < line.Length)
        {
            var ch = line[index];
            if (char.IsWhiteSpace(ch))
            {
                var wsStart = index;
                while (index < line.Length && char.IsWhiteSpace(line[index]))
                {
                    index++;
                }

                inlines.Add(MakeRun(line[wsStart..index], MutedBrush));
                continue;
            }

            var tokenStart = index;
            while (index < line.Length && !char.IsWhiteSpace(line[index]))
            {
                index++;
            }

            var token = line[tokenStart..index];
            if (LooksLikeCondition(token))
            {
                HighlightConditionToken(token, inlines);
            }
            else
            {
                inlines.Add(MakeRun(token, SkillNameBrush, FontWeights.SemiBold));
            }
        }

        return inlines;
    }

    /// <summary>带方括号、条件运算符或冒号的 token 才算条件表达式；纯文字（技能名）不算。</summary>
    private static bool LooksLikeCondition(string token) =>
        token.IndexOfAny(new[] { '[', ']', '<', '>', '=', '&', '|', '~', '!', ':', ',' }) >= 0;

    /// <summary>逐字符给条件表达式染色，并用 expectValue 状态判断一个词是"条件键"（橙）还是"值/名字"
    /// （数字=金、其余=技能名绿）：冒号或比较运算符之后跟的是值/名字，否则是键。</summary>
    private static void HighlightConditionToken(string token, List<Inline> inlines)
    {
        var i = 0;
        var expectValue = false;
        while (i < token.Length)
        {
            var ch = token[i];
            switch (ch)
            {
                case '[':
                case ']':
                case '(':
                case ')':
                    inlines.Add(MakeRun(ch.ToString(), BracketBrush, FontWeights.Bold));
                    expectValue = false;
                    i++;
                    continue;
                case '&':
                    inlines.Add(MakeRun(ch.ToString(), AndBrush, FontWeights.Bold));
                    expectValue = false;
                    i++;
                    continue;
                case '|':
                    inlines.Add(MakeRun(ch.ToString(), OrBrush, FontWeights.Bold));
                    expectValue = false;
                    i++;
                    continue;
                case '~':
                case '!':
                    inlines.Add(MakeRun(ch.ToString(), NegationBrush, FontWeights.Bold));
                    expectValue = false;
                    i++;
                    continue;
                case '<':
                case '>':
                case '=':
                    inlines.Add(MakeRun(ch.ToString(), CompareBrush, FontWeights.Bold));
                    expectValue = true;
                    i++;
                    continue;
                case ':':
                case ',':
                    inlines.Add(MakeRun(ch.ToString(), MutedBrush));
                    expectValue = ch == ':';
                    i++;
                    continue;
            }

            // 一个"词"：读到下一个特殊字符为止。
            var wordStart = i;
            while (i < token.Length && !IsBreak(token[i]))
            {
                i++;
            }

            var word = token[wordStart..i];
            if (IsNegationKey(word))
            {
                inlines.Add(MakeRun(word, NegationBrush));
            }
            else if (expectValue)
            {
                // 条件里 : 或比较符之后的名字是 buff/状态名（不是要施放的技能），单独一色以便和技能区分。
                inlines.Add(IsNumeric(word)
                    ? MakeRun(word, ValueBrush)
                    : MakeRun(word, BuffNameBrush, FontWeights.SemiBold));
            }
            else
            {
                inlines.Add(MakeRun(word, ConditionKeyBrush));
            }

            expectValue = false;
        }
    }

    private static bool IsBreak(char ch) =>
        ch is '[' or ']' or '(' or ')' or '&' or '|' or '~' or '!' or '<' or '>' or '=' or ':' or ',';

    private static bool IsNumeric(string word) =>
        word.Length > 0 && word.All(c => char.IsDigit(c) || c == '.' || c == '%');

    private static bool IsNegationKey(string token) =>
        NegationKeys.Any(key => string.Equals(key, token, StringComparison.OrdinalIgnoreCase));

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
