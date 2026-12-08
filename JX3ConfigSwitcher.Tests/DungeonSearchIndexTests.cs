using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Tests;

public sealed class DungeonSearchIndexTests
{
    private static readonly string[] Labels =
    [
        "洛阳之战·10人普通", "洛阳之战·25人普通", "洛阳之战·25人英雄",
        "南山马场·5人英雄", "玄元观·5人英雄"
    ];

    [Theory]
    [InlineData("洛阳", 3)]
    [InlineData("洛阳 英雄", 1)]
    [InlineData("25人普通洛阳", 1)]
    [InlineData("洛阳之战25人普通", 1)]
    [InlineData("南山", 1)]
    [InlineData("不存在", 0)]
    [InlineData("", 5)]
    public void Search_FiltersChineseAndModeWithoutModifyingInput(string query, int count)
    {
        var index = new DungeonSearchIndex(Labels);
        Assert.Equal(count, index.Find(query).Count);
        Assert.Equal(5, index.Find("").Count);
    }

    [Fact]
    public void Search_RemovesDuplicatesAndSupportsWhitespace()
    {
        var index = new DungeonSearchIndex(Labels.Concat(Labels));
        Assert.Single(index.Find("  洛阳   25人   英雄  "));
        Assert.Equal(5, index.Find("  ").Count);
    }
}
