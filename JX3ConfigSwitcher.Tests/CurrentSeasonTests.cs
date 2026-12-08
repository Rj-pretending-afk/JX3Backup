using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Tests;

public sealed class CurrentSeasonTests
{
    private static DungeonCatalog EmbeddedCatalog()
    {
        var assembly = typeof(DungeonCatalog).Assembly;
        var name = assembly.GetManifestResourceNames().Single(name => name.EndsWith("fb_map.json"));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return DungeonCatalog.Parse(reader.ReadToEnd());
    }

    [Fact]
    public void LevelCompression_DoesNotSortNewSeasonBehindOldSeasons()
    {
        var catalog = EmbeddedCatalog();
        Assert.Equal("苍生铸世", catalog.Seasons[0].Name);
        Assert.Equal(50, catalog.Seasons[0].Level);
        Assert.Equal(130, catalog.Seasons.Single(season => season.Name == "丝路风语").Level);
    }

    [Theory]
    [InlineData(828, "10人普通")]
    [InlineData(835, "25人普通")]
    [InlineData(836, "25人英雄")]
    public void Luoyang_ResolvesRealMapIdsAndFiveEncounters(int mapId, string mode)
    {
        var catalog = EmbeddedCatalog();
        Assert.True(catalog.TryGet(mapId, out var map));
        Assert.Equal("苍生铸世", map.Expansion);
        Assert.Equal("洛阳之战", map.Raid);
        Assert.Equal(mode, map.Mode);
        Assert.Equal(new[] { "突利和顺", "田承嗣", "伊曼·寂夜、伊曼·逐焰", "阿史那承庆", "史朝义" }, map.Bosses);
        Assert.Equal("洛" + DungeonCatalog.ModeSuffix(mode), DungeonCatalog.ColumnLabel(map.Raid, mode));
    }

    [Theory]
    [InlineData(833, "南山马场")]
    [InlineData(842, "昊渊极")]
    [InlineData(843, "玄元观")]
    [InlineData(844, "大阳津")]
    public void NewFivePlayerMaps_AreRecognizedButNotListedAsTeamRaids(int mapId, string raid)
    {
        var catalog = EmbeddedCatalog();
        Assert.True(catalog.TryGet(mapId, out var map));
        Assert.Equal(raid, map.Raid);
        Assert.Equal("5人英雄", map.Mode);
        Assert.Equal(3, map.Bosses.Count);
        Assert.Null(catalog.FindTeamRaid(map.Label));
    }

    [Fact]
    public void OldCache_CannotHideNewEmbeddedMaps()
    {
        var embedded = EmbeddedCatalog();
        var oldCache = DungeonCatalog.Parse("""
            {"丝路风语":{"level":130,"dungeon":{"阆风悬城":{
                "maps":[{"map_id":793,"mode":"10人普通"}],"boss":["笑妆娘"]}}}}
            """);
        var merged = DungeonCatalog.Merge(embedded, oldCache);
        Assert.Equal("苍生铸世", merged.Seasons[0].Name);
        Assert.True(merged.TryGet(836, out _));
        Assert.NotNull(merged.FindTeamRaid("阆风悬城·25人英雄"));
        Assert.True(merged.TryGet(793, out var cachedMap));
        Assert.Single(cachedMap.Bosses);
        Assert.Equal(embedded.Count, merged.Count);
    }

    [Fact]
    public void NewCache_UsesExplicitVersionOrderInsteadOfLevel()
    {
        var future = DungeonCatalog.Parse("""
            {"未来版本":{"level":40,"release_order":20270101,"dungeon":{"测试地图":{
                "maps":[{"map_id":99999,"mode":"25人普通"}],"boss":["测试首领"]}}}}
            """);
        var merged = DungeonCatalog.Merge(EmbeddedCatalog(), future);
        Assert.Equal("未来版本", merged.Seasons[0].Name);
        Assert.Equal(40, merged.Seasons[0].Level);
        Assert.True(merged.TryGet(836, out _));
        Assert.True(merged.TryGet(99999, out _));
    }
}
