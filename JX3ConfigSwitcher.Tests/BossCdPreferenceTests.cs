using JX3ConfigSwitcher.Services;

namespace JX3ConfigSwitcher.Tests;

public sealed class BossCdPreferenceTests
{
    [Theory]
    [InlineData("b", "d", "a,c,d,b")]
    [InlineData("d", "b", "a,d,b,c")]
    [InlineData("c", "a", "c,a,b,d")]
    public void Ordering_MovesAfterTargetToTheRight_AndBeforeTargetToTheLeft(
        string dragged, string target, string expected)
    {
        var order = new List<string>();
        BossCdOrdering.MoveToTargetPosition(order, ["a", "b", "c", "d"], dragged, target);
        Assert.Equal(expected.Split(','), order);
    }

    [Fact]
    public void Preferences_RoundTrip_PerProfileAndNormalizeDuplicates()
    {
        var root = Path.Combine(Path.GetTempPath(), "jx3-boss-cd-prefs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BossCdPreferenceStore(root);
            var first = store.Get(11);
            first.RoleOrder.AddRange(["role-2", "role-1"]);
            first.RaidOrder.AddRange(["副本乙", "副本甲"]);
            first.FavoriteRoleKeys.Add("role-1");
            first.PinnedRoleKeys.Add("role-2");
            first.FavoriteRaidLabels.Add("副本甲");
            first.PinnedRaidLabels.Add("副本乙");
            first.HasCustomizedDefaultRaids = true;
            first.DefaultRaidLabels.AddRange(["副本乙", "副本甲"]);
            first.HiddenRaidLabels.Add("旧副本");
            store.Save(11, first);

            var reloaded = new BossCdPreferenceStore(root);
            var actual = reloaded.Get(11);
            Assert.Equal(["role-2", "role-1"], actual.RoleOrder);
            Assert.Equal(["副本乙", "副本甲"], actual.RaidOrder);
            Assert.Equal(["role-1"], actual.FavoriteRoleKeys);
            Assert.Equal(["role-2"], actual.PinnedRoleKeys);
            Assert.Equal(["副本甲"], actual.FavoriteRaidLabels);
            Assert.Equal(["副本乙"], actual.PinnedRaidLabels);
            Assert.True(actual.HasCustomizedDefaultRaids);
            Assert.Equal(["副本乙", "副本甲"], actual.DefaultRaidLabels);
            Assert.Equal(["旧副本"], actual.HiddenRaidLabels);
            Assert.Empty(reloaded.Get(12).RoleOrder);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
