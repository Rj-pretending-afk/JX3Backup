using JX3ConfigSwitcher.Ledger;
using JX3ConfigSwitcher.Services;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Tests;

public sealed class CurrentSeasonLedgerTests
{
    [Theory]
    [InlineData("10人普通洛阳之战")]
    [InlineData("25人普通洛阳之战")]
    [InlineData("25人英雄洛阳之战")]
    public void QuickEntry_ProvidesFiveBossesForEachReleasedMode(string raid)
    {
        Assert.Contains(raid, RaidBossCatalog.QuickEntryRaids);
        Assert.Equal(5, RaidBossCatalog.Bosses[raid].Count);
        Assert.Equal("突利和顺", RaidBossCatalog.FirstBossFor(raid));
    }

    [Theory]
    [InlineData("10人普通洛阳之战", "洛阳之战·10人普通")]
    [InlineData("洛阳之战·25人英雄", "洛阳之战·25人英雄")]
    [InlineData("25人普通洛阳之战", "洛阳之战·25人普通")]
    [InlineData("洛阳之战", "洛阳之战")]
    public void ChatSettlement_RecognizesNewRaidWithoutGuessingUnknownDifficulty(string hint, string expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "jx3-season-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var chatRoot = Path.Combine(root, "bin", "zhcn_hd", "interface", "my#data",
                "accountA@zhcn_hd", "userdata", "chat_log");
            Directory.CreateDirectory(chatRoot);
            using (var connection = new SqliteConnection(
                       $"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                        talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                    INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784093990, '团长', $hint, '');
                    INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094000, '团长',
                        '拍团目前总收入为：70000金，补贴总费用：0金， 实际可用分配金额：70000金， 分配人数：25， 每人底薪：2800金。', '');
                    INSERT INTO ChatLog VALUES (3, 'MSG_MONEY', 1784094060, '', '你获得：280000。', '');
                    """;
                command.Parameters.AddWithValue("$hint", hint);
                command.ExecuteNonQuery();
            }

            var record = Assert.Single(new MingYiGkpLedgerReader().ReadAll(root,
                new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] }));
            Assert.Equal(expected, record.RaidName);
            Assert.Equal(2800m, record.IncomeGold);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
