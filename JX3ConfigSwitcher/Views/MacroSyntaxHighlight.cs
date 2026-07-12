using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace JX3ConfigSwitcher.Views;

public static class MacroSyntaxHighlight
{
    public static readonly DependencyProperty CodeProperty = DependencyProperty.RegisterAttached(
        "Code", typeof(string), typeof(MacroSyntaxHighlight), new PropertyMetadata(null, OnCodeChanged));

    public static void SetCode(TextBlock element, string value) => element.SetValue(CodeProperty, value);

    public static string GetCode(TextBlock element) => (string)element.GetValue(CodeProperty);

    private static void OnCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock)
        {
            return;
        }

        textBlock.Inlines.Clear();
        var lines = MacroSyntaxHighlighter.SplitLines(e.NewValue as string);
        var first = true;
        foreach (var line in lines)
        {
            if (!first)
            {
                textBlock.Inlines.Add(new LineBreak());
            }

            first = false;
            foreach (var inline in MacroSyntaxHighlighter.Highlight(line))
            {
                textBlock.Inlines.Add(inline);
            }
        }
    }
}
