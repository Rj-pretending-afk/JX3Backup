using System.Windows.Controls;
using System.Windows.Documents;
using System.Runtime.ExceptionServices;
using System.Threading;
using JX3ConfigSwitcher.Controls;

namespace JX3ConfigSwitcher.Tests;

public sealed class UiSafetyTests
{
    [Fact]
    public void ParentOf_RunHostedByTextBlock_DoesNotUseVisualTreeForContentElement()
    {
        RunSta(() =>
        {
            var textBlock = new TextBlock();
            var run = new Run("副本名称");
            textBlock.Inlines.Add(run);

            Assert.Same(textBlock, DependencyObjectTraversal.ParentOf(run));
        });
    }

    [Fact]
    public void ParentOf_NestedRun_ReturnsInlineParentChain()
    {
        RunSta(() =>
        {
            var textBlock = new TextBlock();
            var span = new Span();
            var run = new Run("收入");
            span.Inlines.Add(run);
            textBlock.Inlines.Add(span);

            Assert.Same(span, DependencyObjectTraversal.ParentOf(run));
            Assert.Same(textBlock, DependencyObjectTraversal.ParentOf(span));
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
