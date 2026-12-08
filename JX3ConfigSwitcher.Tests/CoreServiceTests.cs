using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.ViewModels;
using Microsoft.Data.Sqlite;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace JX3ConfigSwitcher.Tests;

public sealed class CoreServiceTests
{
    [Fact]
    public void GameMacroService_Extracts_And_Merges_Only_GMacro()
    {
        const string sourceValue = "{{szName=\"brace\",nIcon=1,szDesc=\"\",szMacro=\"/cast {skill}\\\"quoted\\\"\"}}";
        var source = $"return {{{{k=\"Other\",v={{x=1}}}},{{k=\"g_Macro\",v={sourceValue}}}}}";
        const string target = "return {{k=\"Other\",v={x=9}},{k=\"g_Macro\",v={{szName=\"old\",szMacro=\"/cast old\"}}},{k=\"Tail\",v=true}}";

        var extracted = GameMacroService.ExtractMacroValue(source);
        var merged = GameMacroService.MergeMacroValue(target, extracted);

        Assert.Equal(sourceValue, extracted);
        Assert.Contains("{k=\"Other\",v={x=9}}", merged);
        Assert.Contains("{k=\"Tail\",v=true}", merged);
        Assert.Contains($"{{k=\"g_Macro\",v={sourceValue}}}", merged);
        Assert.DoesNotContain("/cast old", merged);
    }

    [Fact]
    public void GameMacroService_Restores_CustomDat_Atomically_With_Valid_Cndk_Header()
    {
        using var temp = new TempWorkspace();
        var source = Path.Combine(temp.Root, "source");
        var target = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(target);
        var cndk = new CndkLuaFile();
        cndk.WritePayloadText(
            Path.Combine(source, "custom.dat"),
            "return {{k=\"g_Macro\",v={{szName=\"one\",nIcon=2,szDesc=\"\",szMacro=\"/cast test\"}}}}}");
        cndk.WritePayloadText(
            Path.Combine(target, "custom.dat"),
            "return {{k=\"TargetOnly\",v=42}}");
        var service = new GameMacroService(cndk);

        var snapshot = service.ExtractFromCharacter(source);
        service.RestoreToCharacter(target, snapshot);

        var targetPath = Path.Combine(target, "custom.dat");
        cndk.ValidateHeader(targetPath);
        var restored = cndk.ReadPayloadText(targetPath);
        Assert.Equal(1, snapshot.MacroCount);
        Assert.Contains("{k=\"TargetOnly\",v=42}", restored);
        Assert.Contains("{k=\"g_Macro\",v={{szName=\"one\"", restored);
        Assert.Empty(Directory.EnumerateFiles(target, "*.tmp"));
    }

    [Fact]
    public void GameMacroService_Parses_And_Rebuilds_Editable_Macros()
    {
        const string luaValue = "{{szName=\"one\",nIcon=2,szDesc=\"desc\",szMacro=\"/cast test\",extra=true},{szName=\"two\",szMacro=\"/cast second\"}}";

        var entries = GameMacroService.ParseMacroEntries(luaValue);
        var edited = entries.Select(entry => entry.Name == "one"
            ? entry with { Name = "changed", Command = "/cast changed" }
            : entry);
        var rebuilt = GameMacroService.BuildMacroValue(edited);

        Assert.Equal(2, entries.Count);
        Assert.Equal("one", entries[0].Name);
        Assert.Equal("desc", entries[0].Description);
        Assert.Equal("/cast test", entries[0].Command);
        Assert.Equal(2, entries[0].Icon);
        Assert.Contains("extra=true", rebuilt);
        Assert.Contains("szName=\"changed\"", rebuilt);
        Assert.Contains("szMacro=\"/cast changed\"", rebuilt);
        Assert.DoesNotContain("/cast test", rebuilt);
    }

    [Fact]
    public void GameMacroService_Preserves_Chinese_Text_In_Cndk_Macros()
    {
        using var temp = new TempWorkspace();
        var character = Path.Combine(temp.Root, "role");
        Directory.CreateDirectory(character);
        var cndk = new CndkLuaFile();
        cndk.WritePayloadText(
            Path.Combine(character, "custom.dat"),
            "return {{k=\"g_Macro\",v={{szName=\"中文宏\",nIcon=12,szDesc=\"保留说明\",szMacro=\"/cast 四象轮回\"}}}}}");
        var service = new GameMacroService(cndk);

        var snapshot = service.ExtractFromCharacter(character);
        var entry = Assert.Single(service.ParseEntries(snapshot));
        var edited = entry with { Name = "改名宏", Command = "/cast 两仪化形" };
        var rebuilt = GameMacroService.BuildMacroValue(new[] { edited });

        Assert.Equal("中文宏", entry.Name);
        Assert.Equal("保留说明", entry.Description);
        Assert.Equal("/cast 四象轮回", entry.Command);
        Assert.Contains("改名宏", rebuilt);
        Assert.Contains("/cast 两仪化形", rebuilt);
    }

    [Fact]
    public void GameMacroService_Detects_When_CustomDat_Is_Available()
    {
        using var temp = new TempWorkspace();
        var cndk = new CndkLuaFile();
        var service = new GameMacroService(cndk);
        var withMacroFile = Path.Combine(temp.Root, "with");
        var withoutMacroFile = Path.Combine(temp.Root, "without");
        Directory.CreateDirectory(withMacroFile);
        Directory.CreateDirectory(withoutMacroFile);
        cndk.WritePayloadText(Path.Combine(withMacroFile, "custom.dat"), "return {}");

        Assert.True(service.CanExtractFromCharacter(withMacroFile));
        Assert.False(service.CanExtractFromCharacter(withoutMacroFile));
    }

    [Fact]
    public void MacroPresetStore_Isolates_Profiles()
    {
        using var temp = new TempWorkspace();
        var store = new MacroPresetStore(new PortablePaths(temp.Root));
        var first = new MacroPresetRecord(
            1, Guid.NewGuid(), 1, "少林", "少林 / 易筋经", "#C8922E", "a/s/r",
            true, false, new GameMacroSnapshot(1, DateTime.Now, "e30=", 0), null, DateTime.Now);
        var second = first with { Id = Guid.NewGuid(), ProfileId = 2, Name = "万花" };

        store.Save(first);
        store.Save(second);

        Assert.Equal(first.Id, Assert.Single(store.Load(1)).Id);
        Assert.Equal(second.Id, Assert.Single(store.Load(2)).Id);
        store.Delete(first);
        Assert.Empty(store.Load(1));
        Assert.Single(store.Load(2));
    }

    [Theory]
    [InlineData("bin", "zhcn", "ScreenShot")]
    [InlineData("bin", "zh", "DCIM")]
    public void Screenshot_Manager_Auto_Detects_Jx3_Default_Folders(
        string first,
        string second,
        string third)
    {
        using var temp = new TempWorkspace();
        var gameRoot = Path.Combine(temp.Root, "JX3");
        var screenshotPath = Path.Combine(gameRoot, first, second, third);
        Directory.CreateDirectory(screenshotPath);
        var settings = new SettingsService(new PortablePaths(temp.Root));
        settings.Load();
        var viewModel = new ScreenshotManagerViewModel(settings);

        viewModel.Initialize(gameRoot);

        Assert.Equal(screenshotPath, viewModel.ScreenshotDirectory);
    }

    [Fact]
    public void SettingsService_Persists_Ledger_Automatic_Scan_Preferences()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var settings = new SettingsService(paths);
        settings.Load();
        settings.Settings.LedgerAutomaticScanEnabled = false;
        settings.Settings.LedgerAutomaticScanIntervalSeconds = 75;
        settings.Save();

        var restored = new SettingsService(paths);
        restored.Load();

        Assert.False(restored.Settings.LedgerAutomaticScanEnabled);
        Assert.Equal(75, restored.Settings.LedgerAutomaticScanIntervalSeconds);
    }

    [Fact]
    public void Repository_Allows_Sect_First_Slot_Numbers()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var sectSlot = SectCatalog.GetSectSlotNumber("纯阳", 6);

        var slot = repository.UpsertSlot(profile.Id, sectSlot, "纯阳预设 6", SaveKind.CharacterSpecific, null, "纯阳 / 紫霞功");

        Assert.Equal(sectSlot, slot.SlotNumber);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            repository.UpsertSlot(profile.Id, 1000, "超出范围", SaveKind.Universal, null, null));
    }

    [Fact]
    public void Database_Migrates_Legacy_99_Slot_Check()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        paths.EnsureCreated();
        var database = new DatabaseService(paths);
        database.Initialize();
        using (var connection = database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = @"
                DROP TABLE save_slots;
                CREATE TABLE save_slots (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    profile_id INTEGER NOT NULL,
                    slot_number INTEGER NOT NULL CHECK(slot_number BETWEEN 1 AND 99),
                    name TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    character_key TEXT NULL,
                    sect_tag TEXT NULL,
                    sect_color TEXT NULL,
                    is_favorite INTEGER NOT NULL DEFAULT 0,
                    updated_at TEXT NOT NULL,
                    UNIQUE(profile_id, slot_number),
                    FOREIGN KEY(profile_id) REFERENCES profiles(id) ON DELETE CASCADE
                );
                ";
            command.ExecuteNonQuery();
        }

        database.Initialize();
        var repository = new ProfileRepository(database);
        var profile = repository.GetProfiles().Single();
        var slot = repository.UpsertSlot(profile.Id, SectCatalog.GetSectSlotNumber("段氏", 6), "段氏预设", SaveKind.CharacterSpecific, null, "段氏 / 周天功");

        Assert.Equal(SectCatalog.GetSectSlotNumber("段氏", 6), slot.SlotNumber);
    }

    [Fact]
    public void Repository_Persists_Slot_Favorites()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();

        repository.UpsertSlot(profile.Id, 1, "favorite", SaveKind.CharacterSpecific, null, null);
        repository.SetSlotFavorite(profile.Id, 1, true);

        var slot = Assert.Single(repository.GetSlots(profile.Id));
        Assert.True(slot.IsFavorite);
    }

    [Fact]
    public void Manual_Save_Default_Modules_Include_High_Risk_Items()
    {
        var classifier = new ConfigClassifier();

        var choices = classifier.GetDefaultChoices(includeHighRisk: true);

        Assert.True(choices.Single(choice => choice.Module == ConfigModule.UiLayout).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.KeyBindings).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.Macros).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.ActionButtons).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.FullDump).IsSelected);
    }

    [Fact]
    public void Cross_Character_Default_Modules_Exclude_High_Risk_Items()
    {
        var classifier = new ConfigClassifier();

        var choices = classifier.GetDefaultChoices(includeHighRisk: false);

        Assert.True(choices.Single(choice => choice.Module == ConfigModule.UiLayout).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.KeyBindings).IsSelected);
        Assert.True(choices.Single(choice => choice.Module == ConfigModule.DisplayChatAddon).IsSelected);
        Assert.False(choices.Single(choice => choice.Module == ConfigModule.Macros).IsSelected);
        Assert.False(choices.Single(choice => choice.Module == ConfigModule.ActionButtons).IsSelected);
        Assert.False(choices.Single(choice => choice.Module == ConfigModule.FullDump).IsSelected);
    }

    [Fact]
    public void Slot_And_Manifest_Persist_Sect_Color()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var sourcePath = Path.Combine(temp.Root, "source");
        Directory.CreateDirectory(sourcePath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");
        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile,
            3,
            "colored",
            SaveKind.CharacterSpecific,
            source,
            new[] { ConfigModule.UiLayout },
            "ice",
            "#7BB7FF",
            "colored backup");

        var slot = Assert.Single(repository.GetSlots(profile.Id), slot => slot.SlotNumber == 3);
        var manifest = backupService.ReadManifest(backup.PackagePath);

        Assert.Equal("#7BB7FF", slot.SectColor);
        Assert.Equal("#7BB7FF", manifest.SectColor);
    }

    [Fact]
    public void SectCatalog_Maps_Kungfu_To_Sect_Color()
    {
        var option = SectCatalog.Find("山海心诀");

        Assert.NotNull(option);
        Assert.Equal("万灵", option.Sect);
        Assert.Equal("#F2C81F", option.Color);
    }

    [Fact]
    public void UserPreferences_Jx3Dat_Is_Classified_As_FullDump()
    {
        var classifier = new ConfigClassifier();

        Assert.Equal(ConfigModule.FullDump, classifier.Classify("userpreferences.jx3dat"));
        Assert.Equal(ConfigModule.FullDump, classifier.Classify("userpreferencesasync.jx3dat"));
        Assert.Equal(ConfigModule.Macros, classifier.Classify("custom.dat"));
    }

    [Fact]
    public void Scanner_Reads_Account_Server_Character_And_Dump_List()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(Path.Combine(characterPath, "userpreferences"));
        File.WriteAllText(Path.Combine(characterPath, "userpreferences", "settings.dump"), "dump");

        var scanner = new GameScanner();
        var characters = scanner.ScanCharacters(temp.Root);

        var character = Assert.Single(characters);
        Assert.Equal("accountA", character.Account);
        Assert.Equal("serverA", character.Server);
        Assert.Equal("roleA", character.CharacterName);
        Assert.Single(character.DumpFiles);
    }

    [Fact]
    public void Scanner_Prioritizes_Jx3_Root_And_Auto_Locates_UserData()
    {
        using var temp = new TempWorkspace();
        var jx3Root = Path.Combine(temp.Root, "JX3");
        var characterPath = Path.Combine(jx3Root, "bin", "zhcn_hd", "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "safe ui");

        var scanner = new GameScanner(new[] { jx3Root }, () => Array.Empty<string>());

        var roots = scanner.FindGameRoots(null);
        var characters = scanner.ScanCharacters(roots.Single());

        Assert.Equal(jx3Root, roots.Single());
        Assert.Equal("roleA", Assert.Single(characters).CharacterName);
    }

    [Fact]
    public void Scanner_Uses_Registry_Candidate_Roots()
    {
        using var temp = new TempWorkspace();
        var jx3Root = Path.Combine(temp.Root, "SeasunGame", "JX3");
        var characterPath = Path.Combine(jx3Root, "bin", "zhcn_hd", "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");

        var scanner = new GameScanner(
            Array.Empty<string>(),
            () => new[] { Path.Combine(jx3Root, "bin", "zhcn_hd", "JX3ClientX64.exe") });

        var roots = scanner.FindGameRoots(null);

        Assert.Contains(Path.GetFullPath(jx3Root), roots);
        Assert.Equal("roleA", Assert.Single(scanner.ScanCharacters(jx3Root)).CharacterName);
    }

    [Fact]
    public void Scanner_Reads_MingYi_Role_Metadata()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        Directory.CreateDirectory(Path.Combine(temp.Root, "userdata", "accountA", "MingYi"));
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");
        File.WriteAllText(
            Path.Combine(temp.Root, "userdata", "accountA", "MingYi", "roles.json"),
            """{"name":"roleA","sect":"万花","kungfu":"花间游","equipmentScore":123456}""");

        var scanner = new GameScanner(Array.Empty<string>(), () => Array.Empty<string>());
        var character = Assert.Single(scanner.ScanCharacters(temp.Root));

        Assert.Equal("万花", character.Sect);
        Assert.Equal("花间游", character.Kungfu);
        Assert.Equal(123456, character.EquipmentScore);
    }

    [Fact]
    public void Scanner_Reads_MingYi_Equip_Stat_Database()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");

        var statsRoot = Path.Combine(temp.Root, "interface", "MY#DATA", "!all-users@zhcn_hd", "userdata", "role_statistics");
        Directory.CreateDirectory(statsRoot);
        var dbPath = Path.Combine(statsRoot, "equip_stat.v4.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE OwnerInfo (
                    ownerkey TEXT NOT NULL,
                    ownername TEXT NOT NULL,
                    servername TEXT NOT NULL,
                    ownerforce INTEGER NOT NULL,
                    ownerrole INTEGER NOT NULL,
                    ownerlevel INTEGER NOT NULL,
                    ownerscore TEXT NOT NULL,
                    ownersuitindex INTEGER NOT NULL,
                    time INTEGER NOT NULL,
                    extra TEXT NOT NULL,
                    PRIMARY KEY(ownerkey)
                );
                INSERT INTO OwnerInfo VALUES ('guid-roleA', 'roleA', 'serverA', 2, 1, 120, '{[2]=98765}', 2, 1000, '');
                """;
            create.ExecuteNonQuery();
        }

        var scanner = new GameScanner(Array.Empty<string>(), () => Array.Empty<string>());
        var character = Assert.Single(scanner.ScanCharacters(temp.Root));

        Assert.Equal("万花", character.Sect);
        Assert.Null(character.Kungfu);
        Assert.Equal(98765, character.EquipmentScore);
    }

    [Fact]
    public void MingYiDungeonCdReader_ParseProgressInfo_Parses_Real_Format_And_Skips_Malformed()
    {
        // 真实茗伊数据格式（从实机 dungeon_stat.v3.db 抓的样本）：多个 [mapId]={bool,...} 条目连着写。
        var text = "{[586]={false,false,false,false,false,false},[793]={true,false,false,false,false}," +
                    "[794]={true,true,true,true,true},[999]={},[1000]=\"not-an-array\"}";

        var parsed = MingYiDungeonCdReader.ParseProgressInfo(text);

        Assert.Equal(4, parsed.Count); // 999 是空数组也算合法（0 boss / 一个都没打过）
        Assert.Equal(6, parsed[586].Count);
        Assert.All(parsed[586], value => Assert.False(value));
        Assert.Equal(new[] { true, false, false, false, false }, parsed[793]);
        Assert.Equal(new[] { true, true, true, true, true }, parsed[794]);
        Assert.Empty(parsed[999]);
        Assert.False(parsed.ContainsKey(1000)); // 不是纯布尔数组，跳过而不是硬凑
    }

    [Fact]
    public void MingYiDungeonCdReader_ParseProgressInfo_Empty_Or_Garbage_Returns_Empty()
    {
        Assert.Empty(MingYiDungeonCdReader.ParseProgressInfo(""));
        Assert.Empty(MingYiDungeonCdReader.ParseProgressInfo("not lua at all"));
    }

    [Fact]
    public void MingYiDungeonCdReader_ReadAll_Reads_DungeonInfo_From_Real_Schema()
    {
        using var temp = new TempWorkspace();
        var statsRoot = Path.Combine(temp.Root, "interface", "my#data", "!all-users@zhcn_hd", "userdata", "role_statistics");
        Directory.CreateDirectory(statsRoot);
        var dbPath = Path.Combine(statsRoot, "dungeon_stat.v3.db");
        var epoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE DungeonInfo (
                    guid NVARCHAR(20) NOT NULL,
                    account NVARCHAR(255) NOT NULL,
                    region NVARCHAR(20) NOT NULL,
                    server NVARCHAR(20) NOT NULL,
                    name NVARCHAR(20) NOT NULL,
                    force INTEGER NOT NULL,
                    level INTEGER NOT NULL,
                    equip_score INTEGER NOT NULL,
                    copy_info NVARCHAR(65535) NOT NULL,
                    progress_info NVARCHAR(65535) NOT NULL,
                    time INTEGER NOT NULL,
                    extra TEXT NOT NULL,
                    PRIMARY KEY(guid)
                );
                INSERT INTO DungeonInfo VALUES (
                    'guid-1', 'Violetta0729', '电信区', '斗转星移', '甜甜小草莓酱',
                    10, 130, 500000, '{}', '{[586]={false,true,false}}', $time, ''
                );
                """.Replace("$time", epoch.ToString());
            create.ExecuteNonQuery();
        }

        var reader = new MingYiDungeonCdReader();
        var rows = reader.ReadAll(temp.Root);

        var row = Assert.Single(rows);
        Assert.Equal("Violetta0729", row.Account);
        Assert.Equal("电信区", row.Region);
        Assert.Equal("斗转星移", row.Server);
        Assert.Equal("甜甜小草莓酱", row.CharacterName);
        Assert.Equal(586, row.MapId);
        Assert.Equal(new[] { false, true, false }, row.BossCleared);
        // 原文件必须保持不动（读取会先拷到临时文件），确认没有被打开写入锁死或截断。
        Assert.True(File.Exists(dbPath));
    }

    [Fact]
    public void MingYiDungeonCdReader_ReadAll_Finds_Db_Under_Locale_Subfolder()
    {
        // 复现真实目录：interface\my#data 不在游戏根正下方，而是隔着一层地区目录 zhcn_hd
        // （真实路径 …\bin\zhcn_hd\interface\my#data）。传入的是 bin 那一层，读取器要能钻进去。
        using var temp = new TempWorkspace();
        var statsRoot = Path.Combine(
            temp.Root, "zhcn_hd", "interface", "my#data", "!all-users@zhcn_hd", "userdata", "role_statistics");
        Directory.CreateDirectory(statsRoot);
        // 放一个会误导向下搜索的巨大兄弟目录，确认跳过 userdata 不影响结果。
        Directory.CreateDirectory(Path.Combine(temp.Root, "zhcn_hd", "userdata", "accountA", "role1"));
        var dbPath = Path.Combine(statsRoot, "dungeon_stat.v3.db");
        var epoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE DungeonInfo (
                    guid NVARCHAR(20) NOT NULL, account NVARCHAR(255) NOT NULL,
                    region NVARCHAR(20) NOT NULL, server NVARCHAR(20) NOT NULL,
                    name NVARCHAR(20) NOT NULL, force INTEGER NOT NULL, level INTEGER NOT NULL,
                    equip_score INTEGER NOT NULL, copy_info NVARCHAR(65535) NOT NULL,
                    progress_info NVARCHAR(65535) NOT NULL, time INTEGER NOT NULL, extra TEXT NOT NULL,
                    PRIMARY KEY(guid)
                );
                INSERT INTO DungeonInfo VALUES (
                    'guid-1', 'acc', '电信区', '斗转星移', '燃灯续昼',
                    10, 130, 500000, '{}', '{[586]={true,true,false}}', $time, ''
                );
                """.Replace("$time", epoch.ToString());
            create.ExecuteNonQuery();
        }

        Assert.NotNull(MingYiDungeonCdReader.FindDatabasePath(temp.Root));

        var reader = new MingYiDungeonCdReader();
        var row = Assert.Single(reader.ReadAll(temp.Root));
        Assert.Equal("燃灯续昼", row.CharacterName);
        Assert.Equal(586, row.MapId);
        Assert.Equal(new[] { true, true, false }, row.BossCleared);

        // 设置里允许直接选 userdata；读取器必须向上找到同级 interface，而不是只向 userdata 内搜索。
        var userDataPath = Path.Combine(temp.Root, "zhcn_hd", "userdata");
        Assert.NotNull(MingYiDungeonCdReader.FindDatabasePath(userDataPath));
        Assert.Single(reader.ReadAll(userDataPath));
    }

    [Fact]
    public void MingYiDungeonCdReader_ReadAll_Returns_Empty_When_No_Database_Found()
    {
        using var temp = new TempWorkspace();
        var reader = new MingYiDungeonCdReader();
        Assert.Empty(reader.ReadAll(temp.Root));
    }

    [Fact]
    public void DungeonCatalog_Parse_Resolves_MapId_To_Raid_Mode_And_Bosses()
    {
        // jx3box fb_map.json 结构：{ 资料片: { name, dungeon: { 副本: { name, maps:[{map_id,mode}], boss:[...] } } } }
        const string json = """
            {
              "丝路风语": {
                "name": "丝路风语",
                "dungeon": {
                  "阆风悬城": {
                    "name": "阆风悬城",
                    "maps": [
                      { "map_id": "793", "mode": "10人普通" },
                      { "map_id": "795", "mode": "25人英雄" }
                    ],
                    "boss": ["笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁"]
                  }
                }
              }
            }
            """;

        var catalog = DungeonCatalog.Parse(json);

        Assert.True(catalog.TryGet(793, out var normal));
        Assert.Equal("阆风悬城", normal.Raid);
        Assert.Equal("10人普通", normal.Mode);
        Assert.Equal("阆风悬城·10人普通", normal.Label);
        Assert.Equal(5, normal.Bosses.Count);
        Assert.Equal("笑妆娘", normal.Bosses[0]);

        Assert.True(catalog.TryGet(795, out var heroic));
        Assert.Equal("阆风悬城·25人英雄", heroic.Label);
        Assert.Equal(new[] { "笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁" }, heroic.Bosses);

        Assert.False(catalog.TryGet(999999, out _));
        Assert.Equal(heroic.Bosses, catalog.BossesForLabel("阆风悬城·25人英雄"));
    }

    [Fact]
    public void DungeonCatalog_Embedded_Snapshot_Loads_And_Resolves_Known_Maps()
    {
        // 内嵌的 jx3box 快照必须能加载，并把真实 mapId 解析成正确的副本+难度（不用联网也可用）。
        var catalog = DungeonCatalog.Load();
        Assert.True(catalog.Count > 0);

        Assert.True(catalog.TryGet(793, out var lfxc));
        Assert.Equal("阆风悬城·10人普通", lfxc.Label);
        Assert.True(catalog.TryGet(795, out var lfxcHeroic));
        Assert.Equal("阆风悬城·25人英雄", lfxcHeroic.Label);
        Assert.True(catalog.TryGet(559, out var lydz));
        Assert.Equal("雷域大泽", lydz.Raid);
        Assert.Equal(6, lydz.Bosses.Count);
    }

    [Fact]
    public void DungeonCatalog_Groups_TeamRaids_By_Season_Newest_First()
    {
        const string json = """
            {
              "丝路风语": {
                "name": "丝路风语", "level": "130",
                "dungeon": {
                  "阆风悬城": {
                    "name": "阆风悬城",
                    "maps": [
                      { "map_id": "793", "mode": "10人普通" },
                      { "map_id": "795", "mode": "25人英雄" }
                    ],
                    "boss": ["笑妆娘", "唐醉", "柳公子", "阿史", "唐怀仁"]
                  },
                  "天龙寺": {
                    "name": "天龙寺",
                    "maps": [ { "map_id": "801", "mode": "5人普通" } ],
                    "boss": ["a", "b", "c"]
                  }
                }
              },
              "横刀断浪": {
                "name": "横刀断浪", "level": "120",
                "dungeon": {
                  "西津渡": {
                    "name": "西津渡",
                    "maps": [ { "map_id": "586", "mode": "10人普通" } ],
                    "boss": ["张景超", "刘展", "苏凤楼", "韩敬青", "藤原佑野", "李重茂"]
                  }
                }
              }
            }
            """;

        var catalog = DungeonCatalog.Parse(json);

        // 越新的赛季（level 越大）排越前。
        Assert.Equal(new[] { "丝路风语", "横刀断浪" }, catalog.Seasons.Select(season => season.Name).ToArray());

        // 只收团队副本(10/25人)：5 人的天龙寺被排除。
        var current = catalog.Seasons[0];
        Assert.Equal(new[] { "阆风悬城·10人普通", "阆风悬城·25人英雄" }, current.TeamRaids.Select(raid => raid.Label).ToArray());
        Assert.All(current.TeamRaids, raid => Assert.Equal(5, raid.Bosses.Count));

        Assert.False(DungeonCatalog.IsTeamMode("5人英雄"));
        Assert.True(DungeonCatalog.IsTeamMode("25人挑战"));
    }

    [Fact]
    public void DungeonCatalog_DefaultView_Uses_Current_Released_Raids()
    {
        Assert.Equal(new[] { "洛阳之战·10人普通", "洛阳之战·25人普通", "洛阳之战·25人英雄" },
            DungeonCatalog.DefaultViewLabels);
        Assert.False(DungeonCatalog.IsDefaultViewMode("洛阳之战", "25人挑战"));
        Assert.False(DungeonCatalog.IsDefaultViewMode("阆风悬城", "25人英雄"));
        var catalog = DungeonCatalog.Load();
        foreach (var label in DungeonCatalog.DefaultViewLabels)
        {
            Assert.NotNull(catalog.FindTeamRaid(label));
        }
        Assert.NotNull(catalog.FindTeamRaid("阆风悬城·25人英雄"));
    }

    [Fact]
    public void DungeonCatalog_ColumnLabel_Abbreviates_Raid_And_Suffixes_Difficulty()
    {
        // 简称 + 难度后缀：10 人不写后缀，25 普通=n，英雄=h，挑战=m。
        Assert.Equal("阆", DungeonCatalog.ColumnLabel("阆风悬城", "10人普通"));
        Assert.Equal("阆n", DungeonCatalog.ColumnLabel("阆风悬城", "25人普通"));
        Assert.Equal("阆h", DungeonCatalog.ColumnLabel("阆风悬城", "25人英雄"));
        Assert.Equal("阆m", DungeonCatalog.ColumnLabel("阆风悬城·元心殿", "25人挑战"));
        Assert.Equal("弓h", DungeonCatalog.ColumnLabel("会战弓月城", "25人英雄"));
        Assert.Equal("缚", DungeonCatalog.AbbreviateRaid("缚罪之渊"));
        Assert.Equal("冷", DungeonCatalog.ColumnLabel("冷龙峰", "10人普通"));

        Assert.Equal("", DungeonCatalog.ModeSuffix("10人普通"));
        Assert.Equal("n", DungeonCatalog.ModeSuffix("25人普通"));
        Assert.Equal("h", DungeonCatalog.ModeSuffix("25人英雄"));
        Assert.Equal("m", DungeonCatalog.ModeSuffix("25人挑战"));
    }

    [Fact]
    public void DungeonMapNameStore_Persists_Mapping_Across_Instances()
    {
        using var temp = new TempWorkspace();
        var path = Path.Combine(temp.Root, "dungeon_map_names.json");

        var store = new DungeonMapNameStore(path);
        Assert.Empty(store.Load());

        store.SetName(586, "会战弓月城");
        store.SetName(794, "阆风悬城·元心殿");

        // 新实例重新从磁盘加载，验证真的落盘了而不是只停在内存。
        var reloaded = new DungeonMapNameStore(path);
        var loaded = reloaded.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal("会战弓月城", loaded[586]);
        Assert.Equal("阆风悬城·元心殿", loaded[794]);

        // 覆盖已有编号的名字（用户改口/纠正）应该直接更新，不是追加。
        reloaded.SetName(586, "缚罪之渊");
        Assert.Equal("缚罪之渊", new DungeonMapNameStore(path).Load()[586]);
    }

    [Fact]
    public void Scanner_Reads_MingYi_Role_Stat_Kungfu_Id()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");

        var statsRoot = Path.Combine(temp.Root, "interface", "MY#DATA", "!all-users@zhcn_hd", "userdata", "role_statistics");
        Directory.CreateDirectory(statsRoot);
        File.WriteAllText(
            Path.Combine(statsRoot, "role_stat.jx3dat"),
            """
            return {
              ["guid-roleA"] = { name = "roleA", force = 2, dwActualKungfuID = 10021, equip_score = 12345 }
            }
            """);

        var scanner = new GameScanner(Array.Empty<string>(), () => Array.Empty<string>());
        var character = Assert.Single(scanner.ScanCharacters(temp.Root));

        Assert.Equal("万花", character.Sect);
        Assert.Equal("花间游", character.Kungfu);
        Assert.Equal(12345, character.EquipmentScore);
    }

    [Fact]
    public void Scanner_Does_Not_Guess_Metadata_From_Unrelated_Text()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        Directory.CreateDirectory(Path.Combine(temp.Root, "userdata", "accountA", "MingYi"));
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");
        File.WriteAllText(
            Path.Combine(temp.Root, "userdata", "accountA", "MingYi", "notes.txt"),
            "万花 花间游 score 99999");

        var scanner = new GameScanner(Array.Empty<string>(), () => Array.Empty<string>());
        var character = Assert.Single(scanner.ScanCharacters(temp.Root));

        Assert.Null(character.Sect);
        Assert.Null(character.Kungfu);
        Assert.Null(character.EquipmentScore);
    }

    [Fact]
    public void Scanner_Reads_Real_Jx3_Four_Level_Character_Folders()
    {
        using var temp = new TempWorkspace();
        var characterPath = Path.Combine(temp.Root, "userdata", "accountA", "电信区", "斗转星移", "roleA");
        Directory.CreateDirectory(Path.Combine(characterPath, "userpreferences"));
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "ui");
        File.WriteAllText(Path.Combine(characterPath, "hotkey.data"), "keys");
        File.WriteAllText(Path.Combine(characterPath, "userpreferences", "settings.dump"), "dump");

        var scanner = new GameScanner();
        var characters = scanner.ScanCharacters(temp.Root);

        var character = Assert.Single(characters);
        Assert.Equal("accountA", character.Account);
        Assert.Equal("电信区 / 斗转星移", character.Server);
        Assert.Equal("roleA", character.CharacterName);
        Assert.Single(character.DumpFiles);
    }

    [Fact]
    public void Scanner_Allows_Direct_UserData_Path_When_User_Selects_It()
    {
        using var temp = new TempWorkspace();
        var userData = Path.Combine(temp.Root, "userdata");
        var characterPath = Path.Combine(userData, "accountA", "serverA", "roleA");
        Directory.CreateDirectory(characterPath);
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "safe ui");

        var scanner = new GameScanner();

        var characters = scanner.ScanCharacters(userData);

        Assert.Equal("roleA", Assert.Single(characters).CharacterName);
    }

    [Fact]
    public void CndkLuaFile_Writes_And_Validates_Header()
    {
        using var temp = new TempWorkspace();
        var path = Path.Combine(temp.Root, "userpreferences.jx3dat");
        var cndk = new CndkLuaFile();
        const string payload = "return {[\"ActionBar1_Page1/1\"]={5,9005}}";

        cndk.WritePayloadText(path, payload);

        cndk.ValidateHeader(path);
        Assert.Equal(payload, cndk.ReadPayloadText(path));
    }

    [Fact]
    public void SkillPlacementService_Extracts_And_Merges_ActionBar_Entries()
    {
        using var temp = new TempWorkspace();
        var cndk = new CndkLuaFile();
        var service = new SkillPlacementService(cndk);
        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        cndk.WritePayloadText(
            Path.Combine(sourcePath, "userpreferences.jx3dat"),
            "return {[\"ActionBar1_Page1/1\"]={5,9005},[\"ActionBar2_Page1/2\"]={},[\"Other\"]={1}}");
        cndk.WritePayloadText(
            Path.Combine(targetPath, "userpreferences.jx3dat"),
            "return {[\"ActionBar1_Page1/1\"]={},[\"Other\"]={9}}");

        var snapshot = service.ExtractFromCharacter(sourcePath);
        service.RestoreToCharacter(targetPath, snapshot);

        var restored = cndk.ReadPayloadText(Path.Combine(targetPath, "userpreferences.jx3dat"));
        Assert.Equal("{5,9005}", snapshot.Entries["ActionBar1_Page1/1"]);
        Assert.Contains("[\"ActionBar1_Page1/1\"]={5,9005}", restored);
        Assert.Contains("[\"ActionBar2_Page1/2\"]={}", restored);
        Assert.Contains("[\"Other\"]={9}", restored);
    }

    [Fact]
    public void SkillPlacementService_Detects_When_ActionBar_Is_Available()
    {
        using var temp = new TempWorkspace();
        var cndk = new CndkLuaFile();
        var service = new SkillPlacementService(cndk);
        var withActionBar = Path.Combine(temp.Root, "with");
        var withoutActionBar = Path.Combine(temp.Root, "without");
        Directory.CreateDirectory(withActionBar);
        Directory.CreateDirectory(withoutActionBar);
        cndk.WritePayloadText(
            Path.Combine(withActionBar, "userpreferences.jx3dat"),
            "return {[\"ActionBar1_Page1/1\"]={5,9005}}");
        cndk.WritePayloadText(
            Path.Combine(withoutActionBar, "userpreferences.jx3dat"),
            "return {}");

        Assert.True(service.CanExtractFromCharacter(withActionBar));
        Assert.False(service.CanExtractFromCharacter(withoutActionBar));
    }

    [Fact]
    public void Backup_And_Restore_With_Safe_Modules_Does_Not_Copy_Dump_Macro_Or_UserPreferences()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var cndk = new CndkLuaFile();

        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(Path.Combine(sourcePath, "userpreferences"));
        Directory.CreateDirectory(targetPath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");
        File.WriteAllText(Path.Combine(targetPath, "ui_layout.ini"), "old ui");
        File.WriteAllText(Path.Combine(sourcePath, "macro.txt"), "macro");
        File.WriteAllText(Path.Combine(sourcePath, "userpreferences", "role.dump"), "dump");
        cndk.WritePayloadText(Path.Combine(sourcePath, "userpreferences.jx3dat"), "return {[\"ActionBar1_Page1/1\"]={5,9005}}");
        cndk.WritePayloadText(Path.Combine(sourcePath, "custom.dat"), "return {{k=\"g_Macro\",v={{szName=\"source\",szMacro=\"/cast source\"}}}}}");

        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile,
            1,
            "通用档",
            SaveKind.Universal,
            source,
            new[] { ConfigModule.UiLayout, ConfigModule.KeyBindings, ConfigModule.DisplayChatAddon },
            null,
            null,
            "safe backup");

        var manifest = backupService.ReadManifest(backup.PackagePath);
        Assert.False(manifest.ContainsDump);
        Assert.DoesNotContain(manifest.Files, file => file.Module == ConfigModule.Macros);
        Assert.DoesNotContain(manifest.Files, file => file.Module == ConfigModule.FullDump);
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "userpreferences.jx3dat");
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "custom.dat");

        backupService.RestoreBackup(backup.PackagePath, target, new[] { ConfigModule.UiLayout, ConfigModule.KeyBindings, ConfigModule.DisplayChatAddon });

        Assert.True(File.Exists(Path.Combine(targetPath, "ui_layout.ini")));
        Assert.Equal("safe ui", File.ReadAllText(Path.Combine(targetPath, "ui_layout.ini")));
        Assert.Equal("old ui", File.ReadAllText(Assert.Single(Directory.GetFiles(targetPath, "ui_layout.ini.*.bak"))));
        Assert.False(File.Exists(Path.Combine(targetPath, "macro.txt")));
        Assert.False(File.Exists(Path.Combine(targetPath, "userpreferences.jx3dat")));
        Assert.False(File.Exists(Path.Combine(targetPath, "userpreferences", "role.dump")));
        Assert.False(File.Exists(Path.Combine(targetPath, "custom.dat")));
    }

    [Fact]
    public void Backup_And_Restore_Macros_Only_Merges_GMacro()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var cndk = new CndkLuaFile();
        var sourcePath = Path.Combine(temp.Root, "macro-source");
        var targetPath = Path.Combine(temp.Root, "macro-target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        cndk.WritePayloadText(Path.Combine(sourcePath, "custom.dat"),
            "return {{k=\"SourceOnly\",v=1},{k=\"g_Macro\",v={{szName=\"source\",szMacro=\"/cast source\"}}}}}");
        cndk.WritePayloadText(Path.Combine(targetPath, "custom.dat"),
            "return {{k=\"TargetOnly\",v=9},{k=\"g_Macro\",v={{szName=\"target\",szMacro=\"/cast target\"}}}}}");
        var source = new CharacterConfig("acc", "server", "source", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "target", targetPath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile, 1, "macro", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.Macros }, "少林 / 易筋经", "#C8922E", "macro only");
        var manifest = backupService.ReadManifest(backup.PackagePath);
        backupService.RestoreBackup(backup.PackagePath, target, new[] { ConfigModule.Macros });

        var restored = cndk.ReadPayloadText(Path.Combine(targetPath, "custom.dat"));
        Assert.Contains(manifest.Files, file => file.RelativePath == "special/macros.json");
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "custom.dat");
        Assert.Contains("{k=\"TargetOnly\",v=9}", restored);
        Assert.DoesNotContain("SourceOnly", restored);
        Assert.Contains("/cast source", restored);
        Assert.DoesNotContain("/cast target", restored);
    }

    [Fact]
    public void Backup_And_Restore_ActionButtons_Only_Merges_Skill_Placement()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var cndk = new CndkLuaFile();

        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        cndk.WritePayloadText(
            Path.Combine(sourcePath, "userpreferences.jx3dat"),
            "return {[\"ActionBar1_Page1/1\"]={5,9005},[\"ActionBar2_Page1/2\"]={},[\"Other\"]={1}}");
        cndk.WritePayloadText(
            Path.Combine(targetPath, "userpreferences.jx3dat"),
            "return {[\"ActionBar1_Page1/1\"]={},[\"Other\"]={9}}");

        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile,
            2,
            "技能档",
            SaveKind.CharacterSpecific,
            source,
            new[] { ConfigModule.ActionButtons },
            "同门派",
            null,
            "skill placement");

        var manifest = backupService.ReadManifest(backup.PackagePath);
        Assert.Contains(manifest.Files, file => file.RelativePath == "special/skill-placement.json" && file.Module == ConfigModule.ActionButtons);
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "userpreferences.jx3dat");

        backupService.RestoreBackup(backup.PackagePath, target, new[] { ConfigModule.ActionButtons });

        var restored = cndk.ReadPayloadText(Path.Combine(targetPath, "userpreferences.jx3dat"));
        Assert.Contains("[\"ActionBar1_Page1/1\"]={5,9005}", restored);
        Assert.Contains("[\"ActionBar2_Page1/2\"]={}", restored);
        Assert.Contains("[\"Other\"]={9}", restored);
    }

    [Fact]
    public void MacroEditor_Counts_Crlf_As_One_Game_Character()
    {
        Assert.Equal(3, MacroEditorEntryViewModel.CountGameCharacters("a\r\n\r\n"));
        Assert.Equal(3, MacroEditorEntryViewModel.CountGameCharacters("a\n\n"));
    }

    [Fact]
    public void MacroBankStore_Saves_And_Loads_Items_And_Tags()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var cndk = new CndkLuaFile();
        var macroService = new GameMacroService(cndk);
        var store = new MacroBankStore(paths, new MacroPresetStore(paths), macroService);

        var tag = new MacroBankTag(Guid.NewGuid(), "输出", "#7FB685");
        var item = new MacroBankItem(
            2, Guid.NewGuid(), 7, "一键连招", "", "/cast 技能A\n/cast 技能B", 0,
            "少林", "#C8922E", new[] { tag.Id }, "acc/server/role", DateTime.Now, DateTime.Now);
        var document = MacroBankDocument.Empty();
        document.Tags.Add(tag);
        document.Items.Add(item);
        store.Save(7, document);

        var loaded = store.Load(7);
        Assert.Single(loaded.Tags);
        Assert.Equal("输出", loaded.Tags[0].Name);
        var loadedItem = Assert.Single(loaded.Items);
        Assert.Equal("一键连招", loadedItem.Name);
        Assert.Equal("少林", loadedItem.SectTag);
        Assert.Equal(tag.Id, Assert.Single(loadedItem.TagIds));
        Assert.Contains("/cast 技能A", loadedItem.Command);
    }

    [Fact]
    public void MacroImport_Deduplicates_Within_Sect_But_Preserves_CrossSect_Copy()
    {
        var existing = new[]
        {
            new MacroBankItem(
                2, Guid.NewGuid(), 7, "循环", "", "/cast 三星临", 0,
                "少林", "#C8922E", Array.Empty<Guid>(), "account/server/role",
                DateTime.Now, DateTime.Now)
        };
        var incoming = new GameMacroEntry(1, "循环", "", "/cast 三星临", 0, "{}");

        Assert.True(MacroPresetManagerViewModel.IsDuplicateMacro(existing, incoming, "少林"));
        Assert.False(MacroPresetManagerViewModel.IsDuplicateMacro(existing, incoming, "衍天宗"));
    }

    [Fact]
    public void MacroBankStore_Migrates_Legacy_Folder_Schema_Into_Tags()
    {
        // 用户在文件夹模型(Version 1)阶段真的导入过宏、建过文件夹——升级到标签模型(Version 2)不能把
        // 这些数据丢了：每个文件夹变成同名同色的标签，条目原来的 FolderId 变成它唯一的 TagId。
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var cndk = new CndkLuaFile();
        var macroService = new GameMacroService(cndk);
        var store = new MacroBankStore(paths, new MacroPresetStore(paths), macroService);
        var bankPath = Path.Combine(paths.MacroPresetDirectory, "bank", "7.json");
        Directory.CreateDirectory(Path.GetDirectoryName(bankPath)!);

        var folderId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var legacyJson = $$"""
        {
          "Version": 1,
          "Folders": [ { "Id": "{{folderId}}", "Name": "输出宏", "Color": "#7FB685" } ],
          "Items": [
            {
              "Version": 1, "Id": "{{itemId}}", "ProfileId": 7, "Name": "一键连招",
              "Description": "", "Command": "/cast 技能A", "Icon": 0,
              "SectTag": "少林", "SectColor": "#C8922E", "FolderId": "{{folderId}}",
              "SourceCharacterKey": null, "CreatedAt": "2026-01-01T00:00:00", "UpdatedAt": "2026-01-01T00:00:00"
            }
          ]
        }
        """;
        File.WriteAllText(bankPath, legacyJson);

        var migrated = store.Load(7);

        var tag = Assert.Single(migrated.Tags);
        Assert.Equal("输出宏", tag.Name);
        Assert.Equal("#7FB685", tag.Color);
        var item = Assert.Single(migrated.Items);
        Assert.Equal("一键连招", item.Name);
        Assert.Equal(tag.Id, Assert.Single(item.TagIds));
        Assert.Equal(2, migrated.Version);

        // 迁移后已落盘为新 schema，第二次加载直接读，不再重复迁移（也不会再丢数据）。
        var reloaded = store.Load(7);
        Assert.Single(reloaded.Tags);
        Assert.Single(reloaded.Items);
    }

    [Fact]
    public void MacroBankStore_Roundtrips_SortOrder()
    {
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var cndk = new CndkLuaFile();
        var store = new MacroBankStore(paths, new MacroPresetStore(paths), new GameMacroService(cndk));

        var document = MacroBankDocument.Empty();
        document.Items.Add(new MacroBankItem(2, Guid.NewGuid(), 7, "B", "", "/cast b", 0, null, null, Array.Empty<Guid>(), null, DateTime.Now, DateTime.Now, SortOrder: 1));
        document.Items.Add(new MacroBankItem(2, Guid.NewGuid(), 7, "A", "", "/cast a", 0, null, null, Array.Empty<Guid>(), null, DateTime.Now, DateTime.Now, SortOrder: 0));
        store.Save(7, document);

        var loaded = store.Load(7);
        // "A" 的 SortOrder=0 排在前面，尽管字母序上跟名字没关系（拖拽排序不是按名字）。
        Assert.Equal("A", loaded.Items.OrderBy(i => i.SortOrder).First().Name);
        Assert.Equal("B", loaded.Items.OrderBy(i => i.SortOrder).Last().Name);
    }

    [Fact]
    public void MacroBankStore_Backfills_SortOrder_For_Data_Saved_Before_The_Field_Existed()
    {
        // 拖拽排序是后加的字段；已经存在磁盘上的旧 Version 2 数据里 SortOrder 全是默认值 0，
        // 加载时应该按当前数组顺序回填一次（不重新洗牌、不用每次加载都重跑）。
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var cndk = new CndkLuaFile();
        var store = new MacroBankStore(paths, new MacroPresetStore(paths), new GameMacroService(cndk));
        var bankPath = Path.Combine(paths.MacroPresetDirectory, "bank", "7.json");
        Directory.CreateDirectory(Path.GetDirectoryName(bankPath)!);

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var json = $$"""
        {
          "Version": 2, "Tags": [],
          "Items": [
            { "Version": 2, "Id": "{{firstId}}", "ProfileId": 7, "Name": "先建的", "Description": "",
              "Command": "/cast x", "Icon": 0, "SectTag": null, "SectColor": null, "TagIds": [],
              "SourceCharacterKey": null, "CreatedAt": "2026-01-01T00:00:00", "UpdatedAt": "2026-01-01T00:00:00" },
            { "Version": 2, "Id": "{{secondId}}", "ProfileId": 7, "Name": "后建的", "Description": "",
              "Command": "/cast y", "Icon": 0, "SectTag": null, "SectColor": null, "TagIds": [],
              "SourceCharacterKey": null, "CreatedAt": "2026-01-02T00:00:00", "UpdatedAt": "2026-01-02T00:00:00" }
          ]
        }
        """;
        File.WriteAllText(bankPath, json);

        var loaded = store.Load(7);
        var ordered = loaded.Items.OrderBy(i => i.SortOrder).ToList();
        Assert.Equal("先建的", ordered[0].Name);
        Assert.Equal("后建的", ordered[1].Name);
        Assert.NotEqual(ordered[0].SortOrder, ordered[1].SortOrder);
    }

    [Fact]
    public void MacroBankStore_Migrates_Legacy_Presets_Into_Bank_Once()
    {
        // 旧的"宏预设"要在首次加载时炸开成宏库条目（按预设门派归类），且只迁一次。
        using var temp = new TempWorkspace();
        var paths = new PortablePaths(temp.Root);
        var cndk = new CndkLuaFile();
        var macroService = new GameMacroService(cndk);
        var legacy = new MacroPresetStore(paths);

        var snapshot = macroService.CreateSnapshotFromEntries(new[]
        {
            new GameMacroEntry(1, "起手", "", "/cast 开山", 0, "{}"),
            new GameMacroEntry(2, "爆发", "", "/cast 怒海", 0, "{}")
        });
        legacy.Save(new MacroPresetRecord(
            1, Guid.NewGuid(), 7, "少林预设", "少林", "#C8922E", "acc/server/role",
            true, false, snapshot, null, DateTime.Now));

        var store = new MacroBankStore(paths, legacy, macroService);
        var bank = store.Load(7);

        Assert.Equal(2, bank.Items.Count);
        Assert.All(bank.Items, item => Assert.Equal("少林", item.SectTag));
        Assert.Contains(bank.Items, item => item.Name == "起手" && item.Command == "/cast 开山");

        // 二次加载读的是已落盘的 bank，不重复迁移
        bank.Items.RemoveAt(0);
        store.Save(7, bank);
        var reloaded = store.Load(7);
        Assert.Single(reloaded.Items);
    }

    [Fact]
    public void UserPrefs_SplitTopLevel_Handles_Nested_Tables_And_Strings()
    {
        var lua = @"return {[""Hotkey/1""]={11,""a,b\""}c""},[""UISetting_BoolValues/X""]=true,[""OnlineFrameAnchor/Chat""]={x=1,y={2,3}}}";
        var (prefix, entries, suffix) = UserPrefsSectionService.SplitTopLevel(lua);

        Assert.Equal(3, entries.Count);
        Assert.Equal("Hotkey/1", entries[0].Key);
        Assert.Contains(@"""a,b\""}c""", entries[0].Text);
        Assert.Equal("UISetting_BoolValues/X", entries[1].Key);
        Assert.Equal("OnlineFrameAnchor/Chat", entries[2].Key);
        Assert.StartsWith("return {", prefix);
        Assert.Equal("}", suffix);
    }

    [Fact]
    public void UserPrefs_MergeSections_Replaces_Selected_Group_Keeps_Rest()
    {
        var target = @"return {[""Hotkey/1""]={1},[""Hotkey/9""]={9},[""UISetting_BoolValues/X""]=false,[""ActionBar1_Page1/1""]={0}}";
        var source = @"return {[""Hotkey/1""]={100},[""UISetting_BoolValues/X""]=true,[""ActionBar1_Page1/1""]={5,9005}}";

        var merged = UserPrefsSectionService.MergeSections(target, source, new[] { ConfigModule.KeyBindings });

        // 快捷键组整体换新：Hotkey/1 换成 source 的，target 独有的 Hotkey/9 被清掉（同组整体替换）
        Assert.Contains(@"[""Hotkey/1""]={100}", merged);
        Assert.DoesNotContain(@"[""Hotkey/9""]", merged);
        // 没勾的组保持 target 原样
        Assert.Contains(@"[""UISetting_BoolValues/X""]=false", merged);
        // ActionBar 永远不归这里管
        Assert.Contains(@"[""ActionBar1_Page1/1""]={0}", merged);
    }

    [Fact]
    public void Restore_Without_FullDump_Merges_Selected_Sections_From_Package_Dump()
    {
        // 回归用户实测场景：从"完整预设"只勾 界面布局+快捷键 覆盖到另一个角色——
        // 以前 dump 是不可拆整体、什么都不会写；现在应按组合并进目标 dump。
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var cndk = new CndkLuaFile();

        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        cndk.WritePayloadText(Path.Combine(sourcePath, "userpreferences.jx3dat"),
            @"return {[""Hotkey/1""]={100},[""OnlineFrameAnchor/Chat""]={9,9},[""UISetting_BoolValues/X""]=true,[""ActionBar1_Page1/1""]={5,9005}}");
        cndk.WritePayloadText(Path.Combine(targetPath, "userpreferences.jx3dat"),
            @"return {[""Hotkey/1""]={1},[""OnlineFrameAnchor/Chat""]={0,0},[""UISetting_BoolValues/X""]=false,[""ActionBar1_Page1/1""]={0}}");
        cndk.WritePayloadText(Path.Combine(targetPath, "custom.dat"),
            "return {{k=\"g_Macro\",v={{szName=\"mine\",szMacro=\"/cast mine\"}}}}}");

        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile, 1, "完整预设", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.UiLayout, ConfigModule.KeyBindings, ConfigModule.DisplayChatAddon,
                    ConfigModule.Macros, ConfigModule.ActionButtons, ConfigModule.FullDump },
            null, null, "full preset");

        backupService.RestoreBackup(backup.PackagePath, target,
            new[] { ConfigModule.UiLayout, ConfigModule.KeyBindings });

        var restored = cndk.ReadPayloadText(Path.Combine(targetPath, "userpreferences.jx3dat"));
        Assert.Contains(@"[""Hotkey/1""]={100}", restored);            // 快捷键来了
        Assert.Contains(@"[""OnlineFrameAnchor/Chat""]={9,9}", restored); // 界面布局来了
        Assert.Contains(@"[""UISetting_BoolValues/X""]=false", restored); // 没勾显示聊天：保持自己的
        Assert.Contains(@"[""ActionBar1_Page1/1""]={0}", restored);       // 没勾技能按钮：动作栏不动
        // 宏没勾：custom.dat 原封不动
        var macro = cndk.ReadPayloadText(Path.Combine(targetPath, "custom.dat"));
        Assert.Contains("/cast mine", macro);
    }

    [Fact]
    public void Plugin_Config_Backup_And_Restore_Round_Trips_Between_Clients()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        // 来源客户端：edition/userdata/acc/server/role + edition/interface/{JX#DATA,my#data/xx/config}
        var srcEdition = Path.Combine(temp.Root, "clientA", "zhcn_hd");
        var srcChar = Path.Combine(srcEdition, "userdata", "acc", "server", "roleA");
        Directory.CreateDirectory(srcChar);
        File.WriteAllText(Path.Combine(srcChar, "ui_layout.ini"), "ui");
        Directory.CreateDirectory(Path.Combine(srcEdition, "interface", "JX#DATA"));
        File.WriteAllText(Path.Combine(srcEdition, "interface", "JX#DATA", "jx.ini"), "jianxin config");
        Directory.CreateDirectory(Path.Combine(srcEdition, "interface", "my#data", "acc@zhcn_hd", "config"));
        File.WriteAllText(Path.Combine(srcEdition, "interface", "my#data", "acc@zhcn_hd", "config", "my.jx3dat"), "mingyi config");
        Directory.CreateDirectory(Path.Combine(srcEdition, "interface", "lm#data", "acc@zhcn_hd", "config"));
        File.WriteAllText(Path.Combine(srcEdition, "interface", "lm#data", "acc@zhcn_hd", "config", "settings.db"), "luming config");
        Directory.CreateDirectory(Path.Combine(srcEdition, "interface", "SG#data"));
        File.WriteAllText(Path.Combine(srcEdition, "interface", "SG#data", "account.jx3dat"), "encrypted sg config");
        // 大垃圾目录不应被打包
        Directory.CreateDirectory(Path.Combine(srcEdition, "interface", "my#data", "acc@zhcn_hd", "userdata", "chat_log"));
        File.WriteAllText(Path.Combine(srcEdition, "interface", "my#data", "acc@zhcn_hd", "userdata", "chat_log", "big.log"), "junk");

        // 目标客户端（另一个 edition 树）
        var dstEdition = Path.Combine(temp.Root, "clientB", "zhcn_hd");
        var dstChar = Path.Combine(dstEdition, "userdata", "acc", "server", "roleB");
        Directory.CreateDirectory(dstChar);
        Directory.CreateDirectory(Path.Combine(dstEdition, "interface"));

        var source = new CharacterConfig("acc", "server", "roleA", srcChar, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "roleB", dstChar, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile, 1, "插件", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.UiLayout, ConfigModule.MingYiPlugin, ConfigModule.JianXinPlugin,
                    ConfigModule.LuMingPlugin, ConfigModule.SgPlugin },
            null, null, "plugin config");

        var manifest = backupService.ReadManifest(backup.PackagePath);
        Assert.Contains(manifest.Files, file => file.RelativePath == "plugin/JX#DATA/jx.ini" && file.Module == ConfigModule.JianXinPlugin);
        Assert.Contains(manifest.Files, file => file.RelativePath == "plugin/my#data/acc@zhcn_hd/config/my.jx3dat" && file.Module == ConfigModule.MingYiPlugin);
        Assert.Contains(manifest.Files, file => file.RelativePath == "plugin/lm#data/acc@zhcn_hd/config/settings.db" && file.Module == ConfigModule.LuMingPlugin);
        Assert.Contains(manifest.Files, file => file.RelativePath == "plugin/SG#data/account.jx3dat" && file.Module == ConfigModule.SgPlugin);
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath.Contains("chat_log"));

        backupService.RestoreBackup(backup.PackagePath, target,
            new[] { ConfigModule.MingYiPlugin, ConfigModule.JianXinPlugin,
                    ConfigModule.LuMingPlugin, ConfigModule.SgPlugin });

        Assert.Equal("jianxin config", File.ReadAllText(Path.Combine(dstEdition, "interface", "JX#DATA", "jx.ini")));
        Assert.Equal("mingyi config", File.ReadAllText(Path.Combine(dstEdition, "interface", "my#data", "acc@zhcn_hd", "config", "my.jx3dat")));
        Assert.Equal("luming config", File.ReadAllText(Path.Combine(dstEdition, "interface", "lm#data", "acc@zhcn_hd", "config", "settings.db")));
        Assert.Equal("encrypted sg config", File.ReadAllText(Path.Combine(dstEdition, "interface", "SG#data", "account.jx3dat")));
        // 插件文件绝不能落进角色目录
        Assert.False(File.Exists(Path.Combine(dstChar, "plugin", "JX#DATA", "jx.ini")));
    }

    [Fact]
    public void Global_Game_Settings_Backup_Excludes_And_Preserves_Login()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var srcEdition = Path.Combine(temp.Root, "clientA", "zhcn_hd");
        var srcChar = Path.Combine(srcEdition, "userdata", "acc", "server", "roleA");
        Directory.CreateDirectory(srcChar);
        File.WriteAllText(Path.Combine(srcEdition, "config.ini"),
            "[Video]\nWidth=2560\n[Login]\nAccount=source-secret\nRememberAccount=1\n[Sound]\nMusic=0.5\n");
        File.WriteAllText(Path.Combine(srcEdition, "engineoptionsnap.ini"), "RenderQuality=4");
        File.WriteAllText(Path.Combine(srcEdition, "userdata", "custom.dat"), "global sound data");

        var dstEdition = Path.Combine(temp.Root, "clientB", "zhcn_hd");
        var dstChar = Path.Combine(dstEdition, "userdata", "acc", "server", "roleB");
        Directory.CreateDirectory(dstChar);
        Directory.CreateDirectory(Path.Combine(dstEdition, "interface"));
        File.WriteAllText(Path.Combine(dstEdition, "config.ini"),
            "[Video]\nWidth=1280\n[Login]\nAccount=target-account\nRememberAccount=1\n");

        var source = new CharacterConfig("acc", "server", "roleA", srcChar, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "roleB", dstChar, Array.Empty<string>());
        var backup = backupService.CreateBackup(
            profile, 1, "客户端设置", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.LocalGameSettings }, null, null, "global settings");

        using (var archive = System.IO.Compression.ZipFile.OpenRead(backup.PackagePath))
        using (var reader = new StreamReader(archive.GetEntry("files/global/config.ini")!.Open()))
        {
            var packaged = reader.ReadToEnd();
            Assert.DoesNotContain("source-secret", packaged);
            Assert.DoesNotContain("[Login]", packaged);
        }

        backupService.RestoreBackup(backup.PackagePath, target, new[] { ConfigModule.LocalGameSettings });

        var restored = File.ReadAllText(Path.Combine(dstEdition, "config.ini"));
        Assert.Contains("Width=2560", restored);
        Assert.Contains("Music=0.5", restored);
        Assert.Contains("Account=target-account", restored);
        Assert.DoesNotContain("source-secret", restored);
        Assert.Equal("RenderQuality=4", File.ReadAllText(Path.Combine(dstEdition, "engineoptionsnap.ini")));
        Assert.Equal("global sound data", File.ReadAllText(Path.Combine(dstEdition, "userdata", "custom.dat")));
    }

    [Fact]
    public void GameIniSettings_Merge_Preserves_Only_Target_Login()
    {
        var source = GameIniSettings.RemoveLoginSection("[Video]\nQuality=5\n[Login]\nAccount=source\n[Sound]\nMusic=1\n");
        var merged = GameIniSettings.MergePreservingLogin("[Login]\nAccount=target\n", source);

        Assert.Contains("Quality=5", merged);
        Assert.Contains("Music=1", merged);
        Assert.Contains("Account=target", merged);
        Assert.DoesNotContain("Account=source", merged);
    }

    [Fact]
    public void Restore_Debris_Bak_Files_Are_Classified_By_Their_Base_Name_And_Flagged()
    {
        var classifier = new ConfigClassifier();
        // 残留副本按本体分类：宏的 bak 就是宏，不能落到低风险的显示/聊天/插件。
        Assert.Equal(ConfigModule.Macros, classifier.Classify("custom.dat.20260620123008683.bak"));
        Assert.Equal(ConfigModule.Macros, classifier.Classify("custom.dat.addon"));
        Assert.Equal(ConfigModule.Macros, classifier.Classify("custom.dat.addon.20260627201319649.bak"));
        Assert.Equal(ConfigModule.FullDump, classifier.Classify("userpreferences/2026-06-16_14-24-30.dump.20260706205747114.bak"));
        Assert.Equal(ConfigModule.KeyBindings, classifier.Classify("hotkey.data.20260620123008696.bak"));

        Assert.True(ConfigClassifier.IsRestoreDebris("custom.dat.20260620123008683.bak"));
        Assert.True(ConfigClassifier.IsRestoreDebris(".custom.dat.abc123.tmp"));
        Assert.False(ConfigClassifier.IsRestoreDebris("custom.dat"));
        Assert.False(ConfigClassifier.IsRestoreDebris("custom.dat.addon"));
        Assert.False(ConfigClassifier.IsRestoreDebris("hotkey_newback0.txt"));
    }

    [Fact]
    public void Backup_Excludes_Restore_Debris_Even_When_All_Modules_Selected()
    {
        // 恢复留下的 .bak/.tmp 是宏/dump 的完整副本，绝不能进备份包——
        // 否则会顶着别的模块分类在下次覆盖时偷偷写回目标。（回归：恢复残留泄漏）
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var sourcePath = Path.Combine(temp.Root, "source");
        Directory.CreateDirectory(Path.Combine(sourcePath, "userpreferences"));
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");
        File.WriteAllText(Path.Combine(sourcePath, "custom.dat.20260620123008683.bak"), "macro copy");
        File.WriteAllText(Path.Combine(sourcePath, "hotkey.data.20260620123008696.bak"), "key copy");
        File.WriteAllText(Path.Combine(sourcePath, "userpreferences", "a.dump.20260706205747114.bak"), "dump copy");
        File.WriteAllText(Path.Combine(sourcePath, ".custom.dat.deadbeef.tmp"), "tmp");

        var source = new CharacterConfig("acc", "server", "role", sourcePath, Array.Empty<string>());
        var backup = backupService.CreateBackup(
            profile, 1, "全量", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.UiLayout, ConfigModule.KeyBindings, ConfigModule.DisplayChatAddon,
                    ConfigModule.Macros, ConfigModule.ActionButtons, ConfigModule.FullDump },
            null, null, "all modules");

        var manifest = backupService.ReadManifest(backup.PackagePath);
        Assert.Contains(manifest.Files, file => file.RelativePath == "ui_layout.ini");
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CleanRestoreDebris_Recycles_Bak_And_Tmp_But_Keeps_Real_Files()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var backupService = CreateBackupService(temp.Root, repository);

        var characterPath = Path.Combine(temp.Root, "char");
        Directory.CreateDirectory(Path.Combine(characterPath, "userpreferences"));
        File.WriteAllText(Path.Combine(characterPath, "custom.dat"), "real macro");
        File.WriteAllText(Path.Combine(characterPath, "custom.dat.20260620.bak"), "old copy");
        File.WriteAllText(Path.Combine(characterPath, "hotkey.data.pre-restore.bak"), "old copy");
        File.WriteAllText(Path.Combine(characterPath, "userpreferences", "a.dump.123.bak"), "old copy");
        File.WriteAllText(Path.Combine(characterPath, "hotkey_newback0.txt"), "game file");

        var cleaned = backupService.CleanRestoreDebris(characterPath);

        Assert.Equal(3, cleaned);
        Assert.True(File.Exists(Path.Combine(characterPath, "custom.dat")));
        Assert.True(File.Exists(Path.Combine(characterPath, "hotkey_newback0.txt")));
        Assert.False(File.Exists(Path.Combine(characterPath, "custom.dat.20260620.bak")));
        Assert.False(File.Exists(Path.Combine(characterPath, "hotkey.data.pre-restore.bak")));
    }

    [Fact]
    public void Backup_With_ActionButtons_Or_Macros_Selected_But_Source_Missing_Skips_Without_Throwing()
    {
        // 服务器同步的角色：本地没有 userpreferences.jx3dat / custom.dat。即使勾了高风险的
        // 技能/动作按钮 + 宏，也不应抛异常把整个备份废掉，只是跳过这两个模块。（回归 #4）
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var sourcePath = Path.Combine(temp.Root, "sync-source");
        Directory.CreateDirectory(sourcePath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");

        var source = new CharacterConfig("acc", "server", "syncRole", sourcePath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile, 1, "混合档", SaveKind.CharacterSpecific, source,
            new[] { ConfigModule.UiLayout, ConfigModule.ActionButtons, ConfigModule.Macros },
            null, null, "server-synced source");

        var manifest = backupService.ReadManifest(backup.PackagePath);
        Assert.Contains(manifest.Files, file => file.RelativePath == "ui_layout.ini");
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "special/skill-placement.json");
        Assert.DoesNotContain(manifest.Files, file => file.RelativePath == "special/macros.json");
    }

    [Fact]
    public void MingYiGkpLedgerReader_Builds_Pending_Record_From_Chat_And_Ignores_Gkp_Name()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var gkpRoot = Path.Combine(accountRoot, "userdata", "gkp");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(gkpRoot);
        Directory.CreateDirectory(chatRoot);
        File.WriteAllBytes(Path.Combine(gkpRoot, "2026-07-15-15-30-00_25人普通阆风悬城.gkp.jx3dat"), [1, 2, 3]);

        var dbPath = Path.Combine(chatRoot, "chatlog_test.v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (
                    hash INTEGER NOT NULL,
                    type VARCHAR(64) NOT NULL,
                    time INTEGER NOT NULL,
                    talker NVARCHAR(20) NOT NULL,
                    text NVARCHAR(400) NOT NULL,
                    msg NVARCHAR(4000) NOT NULL,
                    PRIMARY KEY (time, hash)
                );
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784094000, '团长', '[房间][团长]：[角色A·服务器]花费[8100金]购买了[测试装备]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094060, '团长', '[房间][团长]：拍团目前总收入为：70000金，补贴总费用：500金， 实际可用分配金额：69500金， 分配人数：25， 每人底薪：2780金。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_MONEY', 1784094120, '', '你获得：280000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var reader = new MingYiGkpLedgerReader();
        var records = reader.ReadAll(
            temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["accountA"] = ["角色A"]
            });

        var record = Assert.Single(records);
        Assert.Equal("其他", record.RaidName);
        Assert.StartsWith("accountA:chat:", record.SourceId);
        Assert.Equal(2780, record.IncomeGold);
        Assert.Equal(8100, record.ExpenseGold);
        Assert.Equal(25, record.ParticipantCount);
        Assert.Equal(1, record.DropCount);
        Assert.Equal("角色A", record.CharacterName);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Hybrid_Mode_Uses_Gkp_As_Raid_Hint()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "interface", "my#data", "accountA@zhcn_hd");
        var gkpRoot = Path.Combine(accountRoot, "userdata", "gkp");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(gkpRoot);
        Directory.CreateDirectory(chatRoot);
        File.WriteAllBytes(Path.Combine(gkpRoot, "2026-07-15-15-30-00_25人普通阆风悬城.gkp.jx3dat"), [1]);

        var dbPath = Path.Combine(chatRoot, "chatlog_test.v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784094000, '团长', '拍团目前总收入为：70000金，补贴总费用：500金， 实际可用分配金额：69500金， 分配人数：25， 每人底薪：2780金。', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_MONEY', 1784094060, '', '你获得：278000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var record = Assert.Single(new MingYiGkpLedgerReader().ReadAll(
            temp.Root, maxRecords: 40, includeGkpHints: true));

        Assert.Equal("25人普通阆风悬城", record.RaidName);
        Assert.Contains("GKP 副本线索", record.Summary);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Does_Not_Double_Count_Auction_And_Distribution()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);
        var dbPath = Path.Combine(chatRoot, "chatlog_test.v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ITEM', 1784094000, '', '[测试装备]开始拍卖', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ITEM', 1784094010, '', '分配者将：[测试装备]分配给你', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784094020, '团长', '拍团目前总收入为：70000金，补贴总费用：0金， 实际可用分配金额：70000金， 分配人数：25， 每人底薪：2800金。', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_MONEY', 1784094060, '', '你获得：280000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var record = Assert.Single(new MingYiGkpLedgerReader().ReadAll(temp.Root));
        Assert.Equal(1, record.DropCount);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Does_Not_Create_Gkp_Only_Record()
    {
        using var temp = new TempWorkspace();
        var gkpRoot = Path.Combine(temp.Root, "interface", "my#data", "accountA@zhcn_hd", "userdata", "gkp");
        Directory.CreateDirectory(gkpRoot);
        File.WriteAllBytes(Path.Combine(gkpRoot, "2026-07-15-15-30-00_25人普通阆风悬城.gkp.jx3dat"), [1]);

        Assert.Empty(new MingYiGkpLedgerReader().ReadAll(temp.Root, includeGkpHints: true));
    }

    [Fact]
    public void MingYiGkpLedgerReader_Uses_Userdata_Metadata_For_Numeric_MyData_Accounts()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "270215977666704955@zhcn_hd");
        var gkpRoot = Path.Combine(accountRoot, "userdata", "gkp");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(gkpRoot);
        Directory.CreateDirectory(chatRoot);
        File.WriteAllBytes(Path.Combine(gkpRoot, "2026-07-15-15-30-00_raidA.gkp.jx3dat"), [1, 2, 3]);
        CreateUserDataDatabase(accountRoot, "270215977666704955", "loginA", "roleA", "serverA");

        var dbPath = Path.Combine(chatRoot, "chatlog_test.v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (
                    hash INTEGER NOT NULL,
                    type VARCHAR(64) NOT NULL,
                    time INTEGER NOT NULL,
                    talker NVARCHAR(20) NOT NULL,
                    text NVARCHAR(400) NOT NULL,
                    msg NVARCHAR(4000) NOT NULL,
                    PRIMARY KEY (time, hash)
                );
                """;
            create.ExecuteNonQuery();

            InsertChatLog(connection, 1, "MSG_ROOM", 1784094000, "leader", "[roleA·serverA]花费[8100金]购买了[测试装备]");
            InsertChatLog(connection, 2, "MSG_ROOM", 1784094001, "leader", "[roleA·serverA]花费[8100金]购买了[测试装备]");
            InsertChatLog(connection, 3, "MSG_ROOM", 1784094010, "leader", "[roleA·serverA]花费[2金砖1000金]购买了[金砖装备]");
            InsertChatLog(connection, 4, "MSG_ROOM", 1784094070, "leader", "拍团目前总收入为：20000金，补贴总费用：500金， 实际可用分配金额：19500金， 分配人数：25， 每人底薪：780金。");
            InsertChatLog(connection, 5, "MSG_MONEY", 1784094120, string.Empty, "你获得：280000。");
        }

        var reader = new MingYiGkpLedgerReader();
        var record = Assert.Single(reader.ReadAll(temp.Root));

        Assert.Equal("其他", record.RaidName);
        Assert.Equal(780, record.IncomeGold);
        Assert.Equal(29100, record.ExpenseGold);
        Assert.Equal("loginA", record.Account);
        Assert.Equal("roleA", record.CharacterName);
        Assert.Equal("serverA", record.Server);

        var assignedRecord = Assert.Single(reader.ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["loginA"] = ["roleA"]
            }));
        Assert.Equal("roleA", assignedRecord.CharacterName);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Rejects_Historical_Character_Not_Assigned_To_Profile()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "270215977666704955@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);
        CreateUserDataDatabase(accountRoot, "270215977666704955", "loginA", "已删除角色", "serverA");

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784094000, '团长', '拍团目前总收入为：70000金，补贴总费用：0金， 实际可用分配金额：70000金， 分配人数：25， 每人底薪：2800金。', '');
                """;
            command.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["loginA"] = ["当前角色"]
            });

        Assert.Empty(records);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Builds_Record_From_Chat_Without_Gkp_File()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        var dbPath = Path.Combine(chatRoot, "chatlog_test.v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (
                    hash INTEGER NOT NULL, type VARCHAR(64) NOT NULL, time INTEGER NOT NULL,
                    talker NVARCHAR(20) NOT NULL, text NVARCHAR(400) NOT NULL,
                    msg NVARCHAR(4000) NOT NULL, PRIMARY KEY (time, hash)
                );
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784094000, '团长', '[房间][团长]：[角色A·服务器]花费[8100金]购买了[测试装备]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094060, '团长', '[房间][团长]：拍团目前总收入为：70000金，补贴总费用：500金， 实际可用分配金额：69500金， 分配人数：25， 每人底薪：2780金。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_MONEY', 1784094120, '', '你获得：280000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(
            temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["accountA"] = ["角色A"]
            });

        var record = Assert.Single(records);
        Assert.StartsWith("accountA:chat:", record.SourceId);
        Assert.Equal("其他", record.RaidName);
        Assert.Equal(2780, record.IncomeGold);
        Assert.Equal(8100, record.ExpenseGold);
        Assert.Equal(1, record.DropCount);
        Assert.Contains("纯聊天结算识别", record.Summary);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Builds_Unsettled_Raid_From_Append_And_Own_Purchase()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784093900, '角色A·服务器', '[房间][角色A·服务器]：[角色A·服务器]花费[1金砖1000金]购买了[测试装备甲]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_MONEY', 1784093950, '', '你获得：500000。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784094000, '角色A·服务器', '[房间][角色A·服务器]：[角色A·服务器]于 25人普通阆风悬城 向团队里追加了[5000金]，请打开拍团记录界面查看。', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_WHISPER', 1784094010, '角色A·服务器', '[房间][角色A·服务器]：[角色A·服务器]花费[200金]购买了[测试装备乙]', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] });

        var record = Assert.Single(records);
        Assert.StartsWith("accountA:chat-open:", record.SourceId);
        Assert.Equal("25人普通阆风悬城", record.RaidName);
        Assert.Equal(0, record.IncomeGold);
        Assert.Equal(11200, record.ExpenseGold);
        Assert.Equal(2, record.DropCount);
        Assert.Contains("尚未检测到最终结算摘要", record.Summary);
        Assert.DoesNotContain(records, item => item.IncomeSource == "其他收入");
    }

    [Fact]
    public void MingYiGkpLedgerReader_Uses_Post_Auction_Money_As_Open_Raid_Leader_Income()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_MONEY', 1784093800, '', '你获得：1000。', '<text>text="10" name="Text_Gold"</text>');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784093900, '角色A·服务器', '[角色A·服务器]将[装备甲]以[5000金]记录给了[队员甲·服务器]', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784093910, '队员甲·服务器', '[队员甲·服务器]花费[5000金]购买了[装备甲]', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_ROOM', 1784093920, '角色A·服务器', '[角色A·服务器]将[装备乙]以[3000金]记录给了[队员乙·服务器]', '');
                INSERT INTO ChatLog VALUES (5, 'MSG_ROOM', 1784093930, '队员乙·服务器', '[队员乙·服务器]花费[3000金]购买了[装备乙]', '');
                INSERT INTO ChatLog VALUES (6, 'MSG_ROOM', 1784094000, '角色A·服务器', '[角色A·服务器]于 25人普通阆风悬城 向团队里追加了[5000金]，请打开拍团记录界面查看。', '');
                INSERT INTO ChatLog VALUES (7, 'MSG_MONEY', 1784094050, '', '你获得：234000。', '<text>text="2340" name="Text_Gold"</text><text>text="0" name="Text_Silver"</text><text>text="0" name="Text_Copper"</text>');
                """;
            create.ExecuteNonQuery();
        }

        var record = Assert.Single(new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] }));

        Assert.Contains(":chat-open:", record.SourceId, StringComparison.Ordinal);
        Assert.Equal(2340, record.IncomeGold);
        Assert.Equal(0, record.ExpenseGold);
        Assert.Contains("团长实际到账 2340 金", record.Summary);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Splits_Leader_Raids_From_Dungeon_Entry_Messages()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_PARTY', 1784093000, '队员', '[小队][队员]：队员进入了范阳夜变', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784093010, '角色A', '[角色A]将[甲]以[300金]记录给了[队员甲]', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784093020, '队员甲', '[队员甲]花费[300金]购买了[甲]', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_ROOM', 1784093030, '角色A', '[角色A]将[乙]以[2500金]记录给了[队员乙]', '');
                INSERT INTO ChatLog VALUES (5, 'MSG_ROOM', 1784093040, '队员乙', '[队员乙]花费[2500金]购买了[乙]', '');
                INSERT INTO ChatLog VALUES (6, 'MSG_MONEY', 1784093100, '', '你获得：28000。', '<text>text="280" name="Text_Gold"</text>');
                INSERT INTO ChatLog VALUES (7, 'MSG_PARTY', 1784093200, '队员', '[小队][队员]：队员进入了敖龙岛', '');
                INSERT INTO ChatLog VALUES (8, 'MSG_ROOM', 1784093210, '角色A', '[角色A]将[丙]以[2500金]记录给了[队员丙]', '');
                INSERT INTO ChatLog VALUES (9, 'MSG_ROOM', 1784093220, '队员丙', '[队员丙]花费[2500金]购买了[丙]', '');
                INSERT INTO ChatLog VALUES (10, 'MSG_ROOM', 1784093230, '角色A', '[角色A]将[丁]以[100金]记录给了[队员丁]', '');
                INSERT INTO ChatLog VALUES (11, 'MSG_ROOM', 1784093240, '队员丁', '[队员丁]花费[100金]购买了[丁]', '');
                INSERT INTO ChatLog VALUES (12, 'MSG_ROOM', 1784093250, '角色A', '[角色A]将[银环玉扣]以[600金]记录给了[角色A]', '');
                INSERT INTO ChatLog VALUES (13, 'MSG_ROOM', 1784093260, '角色A', '[角色A]花费[600金]购买了[银环玉扣]', '');
                INSERT INTO ChatLog VALUES (14, 'MSG_MONEY', 1784093300, '', '你获得：32000。', '<text>text="320" name="Text_Gold"</text>');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
                new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] })
            .OrderBy(record => record.RecordTime)
            .ToList();

        Assert.Equal(2, records.Count);
        Assert.Equal("范阳夜变", records[0].RaidName);
        Assert.Equal(280, records[0].IncomeGold);
        Assert.Equal(0, records[0].ExpenseGold);
        Assert.Equal("敖龙岛", records[1].RaidName);
        Assert.Equal(320, records[1].IncomeGold);
        Assert.Equal(600, records[1].ExpenseGold);
        Assert.Equal("银环玉扣", Assert.Single(records[1].OwnDrops).ItemName);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Replaces_Open_Raid_With_Final_Settlement_And_Excludes_Raid_Money()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784093900, '角色A·服务器', '[房间][角色A·服务器]：[角色A·服务器]花费[200金]购买了[测试装备]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094000, '角色A·服务器', '[房间][角色A·服务器]：[角色A·服务器]于 25人普通阆风悬城 向团队里追加了[5000金]，请打开拍团记录界面查看。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_MONEY', 1784094030, '', '你获得：500000。', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_ROOM', 1784094060, '团长', '拍团目前总收入为：70000金，补贴总费用：500金， 实际可用分配金额：69500金， 分配人数：25， 每人底薪：2780金。', '');
                INSERT INTO ChatLog VALUES (5, 'MSG_MONEY', 1784094120, '', '你获得：27800000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] });

        var record = Assert.Single(records);
        Assert.StartsWith("accountA:chat:", record.SourceId);
        Assert.Equal("阆风悬城·25人普通", record.RaidName);
        Assert.Equal(2780, record.IncomeGold);
        Assert.Equal(200, record.ExpenseGold);
        Assert.DoesNotContain(records, item => item.SourceId.Contains(":chat-open:", StringComparison.Ordinal));
        Assert.DoesNotContain(records, item => item.IncomeSource == "其他收入");
    }

    [Fact]
    public void MingYiGkpLedgerReader_Does_Not_Reopen_Raid_When_Append_Follows_Settlement()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784093900, '角色A·服务器', '[角色A·服务器]花费[200金]购买了[测试装备]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094000, '团长', '拍团目前总收入为：70000金，补贴总费用：500金， 实际可用分配金额：69500金， 分配人数：25， 每人底薪：2780金。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784094010, '角色A·服务器', '[角色A·服务器]于 25人普通阆风悬城 向团队里追加了[500金]，请打开拍团记录界面查看。', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_MONEY', 1784094060, '', '你获得：27800000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] });

        var record = Assert.Single(records);
        Assert.Equal(2780, record.IncomeGold);
        Assert.Equal(200, record.ExpenseGold);
        Assert.DoesNotContain(":chat-open:", record.SourceId, StringComparison.Ordinal);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Splits_Adjacent_Open_Raids_Without_Reusing_Purchases()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_ROOM', 1784093900, '角色A·服务器', '[角色A·服务器]花费[200金]购买了[甲副本装备]', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_ROOM', 1784094000, '角色A·服务器', '[角色A·服务器]于 25人普通阆风悬城 向团队里追加了[5000金]，请打开拍团记录界面查看。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784097500, '角色A·服务器', '[角色A·服务器]花费[900金]购买了[乙副本装备]', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_ROOM', 1784097600, '角色A·服务器', '[角色A·服务器]于 25人英雄会战弓月城 向团队里追加了[8000金]，请打开拍团记录界面查看。', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root,
            new Dictionary<string, IReadOnlyCollection<string>> { ["accountA"] = ["角色A"] })
            .OrderBy(record => record.RecordTime)
            .ToList();

        Assert.Equal(2, records.Count);
        Assert.Equal("25人普通阆风悬城", records[0].RaidName);
        Assert.Equal(200, records[0].ExpenseGold);
        Assert.Single(records[0].OwnDrops);
        Assert.Equal("25人英雄会战弓月城", records[1].RaidName);
        Assert.Equal(900, records[1].ExpenseGold);
        Assert.Single(records[1].OwnDrops);
    }

    [Fact]
    public void MingYiGkpLedgerReader_Groups_Other_Money_By_Day_And_Excludes_Settlement_Pay()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        var chatRoot = Path.Combine(accountRoot, "userdata", "chat_log");
        Directory.CreateDirectory(chatRoot);

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(chatRoot, "chatlog_test.v2.db")};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE ChatLog (hash INTEGER NOT NULL, type TEXT NOT NULL, time INTEGER NOT NULL,
                    talker TEXT NOT NULL, text TEXT NOT NULL, msg TEXT NOT NULL, PRIMARY KEY(time, hash));
                INSERT INTO ChatLog VALUES (1, 'MSG_MONEY', 1784080000, '', '你获得：1337283。', '');
                INSERT INTO ChatLog VALUES (2, 'MSG_MONEY', 1784080300, '', '你获得：349621。', '');
                INSERT INTO ChatLog VALUES (3, 'MSG_ROOM', 1784094000, '团长', '拍团目前总收入为：70000金，补贴总费用：0金， 实际可用分配金额：70000金， 分配人数：25， 每人底薪：2800金。', '');
                INSERT INTO ChatLog VALUES (4, 'MSG_MONEY', 1784094060, '', '你获得：280000。', '');
                """;
            create.ExecuteNonQuery();
        }

        var records = new MingYiGkpLedgerReader().ReadAll(temp.Root, new Dictionary<string, IReadOnlyCollection<string>>
        {
            ["accountA"] = ["角色A"]
        });

        var other = Assert.Single(records, record => record.IncomeSource == "其他收入");
        Assert.Equal(16869m, other.IncomeGold);
        Assert.Equal("聊天", other.ScanSource);
        Assert.Contains("2 笔", other.Summary);
        Assert.Equal(2800m, Assert.Single(records, record => record.IncomeSource == "副本收入").IncomeGold);
    }

    [Fact]
    public void Quick_Entry_Raids_Use_Requested_Order()
    {
        Assert.Equal(
            new[] { "10人普通洛阳之战", "25人普通洛阳之战", "25人英雄洛阳之战", "南山马场·5人英雄", "昊渊极·5人英雄", "玄元观·5人英雄", "大阳津·5人英雄", "25人普通阆风悬城", "25人英雄阆风悬城", "25人挑战阆风悬城·元心殿", "百战异闻录", "试炼之地", "其他" },
            JX3ConfigSwitcher.Ledger.RaidBossCatalog.QuickEntryRaids);
    }

    [Fact]
    public void LedgerRepository_UpdateEntry_Changes_Only_Editable_Fields()
    {
        using var temp = new TempWorkspace();
        var repository = new JX3ConfigSwitcher.Ledger.LedgerRepository(temp.Root);
        repository.AddEntry(new JX3ConfigSwitcher.Ledger.LedgerEntryRecord(
            0, DateTime.Today, "团队副本", "阆普通", "笑妆娘", "acc/server/role", "role", "server",
            null, JX3ConfigSwitcher.Ledger.LedgerEntryType.Income, 100, 2, "旧装备", "旧掉落", "旧备注"));
        var original = Assert.Single(repository.GetEntries());

        repository.UpdateEntry(original with { Gold = 2800, DropCount = 3, RareDrop = "玄晶", Note = "已校正", CharacterName = "不应写入" });

        var updated = Assert.Single(repository.GetEntries());
        Assert.Equal(2800, updated.Gold);
        Assert.Equal(3, updated.DropCount);
        Assert.Equal("玄晶", updated.RareDrop);
        Assert.Equal("已校正", updated.Note);
        Assert.Equal("role", updated.CharacterName);
        Assert.Equal("阆普通", updated.RaidName);
        Assert.False(repository.ContainsSourceMarker("source:test"));

        repository.UpdateEntry(updated with { Note = "聊天结算扫描：source:test；已校正" });
        Assert.True(repository.ContainsSourceMarker("source:test"));
    }

    [Fact]
    public void LedgerRepository_Repairs_Missing_Profile_From_Chat_Account()
    {
        using var temp = new TempWorkspace();
        var profiles = new JX3ConfigSwitcher.Profiles.ShellProfileStore(temp.Root);
        var profile = Assert.Single(profiles.GetProfiles());
        var character = new CharacterConfig("accountA", "server", "role", "path", Array.Empty<string>());
        profiles.UpsertRole(character);
        profiles.AssignRole(character.Key, profile.Id);

        var repository = new JX3ConfigSwitcher.Ledger.LedgerRepository(temp.Root);
        repository.AddEntry(new JX3ConfigSwitcher.Ledger.LedgerEntryRecord(
            0, DateTime.Today, "团队副本", "25人普通阆风悬城", "", "wrong", "wrong", "server",
            null, JX3ConfigSwitcher.Ledger.LedgerEntryType.Income, 2800, 1, "装备", "", "聊天结算扫描：accountA:chat:123"));

        Assert.Equal(1, repository.RepairMissingProfileAssignments());
        Assert.Equal(profile.Id, Assert.Single(repository.GetEntries()).ProfileId);
    }

    [Fact]
    public void LedgerRepository_Replaces_One_Profile_And_Persists_Ignored_Sources()
    {
        using var temp = new TempWorkspace();
        var repository = new JX3ConfigSwitcher.Ledger.LedgerRepository(temp.Root);
        repository.AddEntry(new JX3ConfigSwitcher.Ledger.LedgerEntryRecord(
            0, DateTime.Today, "团队副本", "旧副本", "", "one", "one", "server", 1,
            JX3ConfigSwitcher.Ledger.LedgerEntryType.Income, 100, 0, "", "", "old"));
        repository.AddEntry(new JX3ConfigSwitcher.Ledger.LedgerEntryRecord(
            0, DateTime.Today, "团队副本", "保留副本", "", "two", "two", "server", 2,
            JX3ConfigSwitcher.Ledger.LedgerEntryType.Income, 200, 0, "", "", "keep"));

        repository.ReplaceProfileEntries(1, [new JX3ConfigSwitcher.Ledger.LedgerEntryRecord(
            0, DateTime.Today, "团队副本", "新副本", "", "one", "one", "server", 1,
            JX3ConfigSwitcher.Ledger.LedgerEntryType.Income, 300, 0, "", "", "new")]);

        Assert.Equal("新副本", Assert.Single(repository.GetEntries(1)).RaidName);
        Assert.Equal("保留副本", Assert.Single(repository.GetEntries(2)).RaidName);

        repository.IgnoreSources(1, ["source:a", "source:b"]);
        Assert.Equal(2, repository.GetIgnoredSources(1).Count);
        repository.ReplaceIgnoredSources(1, ["source:c"]);
        Assert.Equal("source:c", Assert.Single(repository.GetIgnoredSources(1)));
    }

    [Fact]
    public void MingYiLuaValueReader_Decodes_Settings_Wrapper_And_Nested_Table()
    {
        var bytes = new byte[]
        {
            (byte)'t', 2, 0,
            (byte)'s', 1, 0, (byte)'v',
            (byte)'s', 0, 0,
            (byte)'s', 1, 0, (byte)'d',
            (byte)'t', 2, 0,
            (byte)'s', 7, 0, (byte)'e', (byte)'n', (byte)'a', (byte)'b', (byte)'l', (byte)'e', (byte)'d',
            (byte)'b', 1, 0, 0, 0,
            (byte)'s', 5, 0, (byte)'s', (byte)'c', (byte)'a', (byte)'l', (byte)'e',
            (byte)'n', 0, 0, 0, 0, 0, 0, 4, 64
        };

        var root = Assert.IsType<MingYiLuaTable>(new MingYiLuaValueReader().Read(bytes));
        Assert.Equal(string.Empty, Assert.IsType<MingYiLuaString>(root.FindStringKey("v")).Value);
        var data = Assert.IsType<MingYiLuaTable>(root.FindStringKey("d"));
        Assert.True(Assert.IsType<MingYiLuaBoolean>(data.FindStringKey("enabled")).Value);
        Assert.Equal(2.5, Assert.IsType<MingYiLuaNumber>(data.FindStringKey("scale")).Value);
    }

    [Fact]
    public void MingYiSettingsReader_Reads_Decoded_Data_Value()
    {
        using var temp = new TempWorkspace();
        var databasePath = Path.Combine(temp.Root, "settings.db");
        using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE data (key NVARCHAR(256), value BLOB); INSERT INTO data VALUES ($key, $value);";
            command.Parameters.AddWithValue("$key", "MY_GKP.bMoneySystem");
            command.Parameters.Add("$value", SqliteType.Blob).Value = new byte[]
            {
                (byte)'t', 2, 0,
                (byte)'s', 1, 0, (byte)'v', (byte)'s', 0, 0,
                (byte)'s', 1, 0, (byte)'d', (byte)'b', 1, 0, 0, 0
            };
            command.ExecuteNonQuery();
        }

        var setting = Assert.Single(new MingYiSettingsReader().ReadDatabase(databasePath));
        Assert.Equal("MY_GKP.bMoneySystem", setting.Key);
        Assert.True(Assert.IsType<MingYiLuaBoolean>(setting.Value).Value);
        Assert.Equal(string.Empty, setting.Version);
    }

    [Fact]
    public void Jx3EncryptedSaveData_Decrypts_Client_Compatible_Aes_Wrapper()
    {
        const string pluginKey = "MY_GKP_test_key";
        var plain = Encoding.UTF8.GetBytes("CFDKclient-compatible-payload");
        var encrypted = EncryptJx3SaveDataForTest(plain, pluginKey);

        var decrypted = new Jx3EncryptedSaveData().Decrypt(encrypted, pluginKey);

        Assert.Equal(plain, decrypted);
        Assert.True(Jx3EncryptedSaveData.TryReadSaveDataFlags(decrypted, out var flags));
        Assert.True(flags!.HasCrc);
        Assert.True(flags.IsCompressed);
    }

    [Fact]
    public void Restore_With_Missing_ActionButtons_And_Macros_Skips_Them_Without_Throwing()
    {
        // 备份包里只有界面布局，恢复时却勾了技能/动作按钮 + 宏——不应抛异常，界面照常写入、
        // 缺的两个模块跳过。（回归 #4：以前 RestoreBackup 会因缺技能快照 / 宏数据直接抛异常）
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");
        File.WriteAllText(Path.Combine(targetPath, "ui_layout.ini"), "old ui");

        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile, 1, "只界面", SaveKind.Universal, source,
            new[] { ConfigModule.UiLayout }, null, null, "ui only");

        backupService.RestoreBackup(backup.PackagePath, target,
            new[] { ConfigModule.UiLayout, ConfigModule.ActionButtons, ConfigModule.Macros });

        Assert.Equal("safe ui", File.ReadAllText(Path.Combine(targetPath, "ui_layout.ini")));
    }

    [Fact]
    public void AutoSnapshot_Adds_Character_History_Without_Creating_SaveSlot()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(targetPath);
        File.WriteAllText(Path.Combine(targetPath, "ui_layout.ini"), "safe ui");

        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        var snapshot = backupService.CreateAutoSnapshot(profile, target, "before restore");
        var versions = repository.GetRecentBackups(profile.Id);

        Assert.Equal(0, snapshot.SlotNumber);
        Assert.Equal(SaveKind.AutoSnapshot, snapshot.Kind);
        Assert.Empty(repository.GetSlots(profile.Id));
        Assert.Contains(versions, version =>
            version.Kind == SaveKind.AutoSnapshot
            && version.SlotNumber == 0
            && version.SourcePath == targetPath);
    }

    [Fact]
    public void AutoSnapshot_Prunes_To_Ten_Per_Character()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(targetPath);
        File.WriteAllText(Path.Combine(targetPath, "ui_layout.ini"), "safe ui");
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        for (var index = 0; index < 12; index++)
        {
            backupService.CreateAutoSnapshot(profile, target, "before restore " + index);
        }

        var versions = repository.GetRecentBackups(profile.Id, 20)
            .Where(version => version.Kind == SaveKind.AutoSnapshot
                && version.SlotNumber == 0
                && version.SourcePath == targetPath)
            .ToList();

        Assert.Equal(10, versions.Count);
    }

    [Fact]
    public void SectPreset_Backups_Prune_To_Ten_Per_Slot()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var sourcePath = Path.Combine(temp.Root, "source");
        Directory.CreateDirectory(sourcePath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "safe ui");
        var source = new CharacterConfig("acc", "server", "role", sourcePath, Array.Empty<string>(), "少林", "易筋经");
        var slotNumber = SectCatalog.GetSectSlotNumber("少林", 1);

        for (var index = 0; index < 12; index++)
        {
            backupService.CreateBackup(
                profile,
                slotNumber,
                "少林预设",
                SaveKind.CharacterSpecific,
                source,
                [ConfigModule.UiLayout],
                "少林 / 易筋经",
                "#C8922E",
                "sect preset " + index);
        }

        var versions = repository.GetRecentBackups(profile.Id, 20)
            .Where(version => version.SlotNumber == slotNumber)
            .ToList();

        Assert.Equal(10, versions.Count);
    }

    [Fact]
    public void Manual_Backup_Can_Include_Screenshot_Attachments()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);
        var sourcePath = Path.Combine(temp.Root, "source");
        var screenshotPath = Path.Combine(temp.Root, "screens", "jx3-shot.png");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(Path.GetDirectoryName(screenshotPath)!);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "ui");
        File.WriteAllBytes(screenshotPath, [1, 2, 3, 4]);
        var source = new CharacterConfig("acc", "server", "role", sourcePath, Array.Empty<string>());

        var backup = backupService.CreateBackup(
            profile,
            4,
            "含截图",
            SaveKind.CharacterSpecific,
            source,
            [ConfigModule.UiLayout],
            null,
            null,
            "screenshot attachment",
            [screenshotPath]);

        var manifest = backupService.ReadManifest(backup.PackagePath);
        var screenshotEntry = Assert.Single(manifest.ScreenshotFiles!);
        using var archive = ZipFile.OpenRead(backup.PackagePath);

        Assert.StartsWith("screenshots/", screenshotEntry);
        Assert.NotNull(archive.GetEntry(screenshotEntry));
        Assert.Contains("截图 1 张", backup.ModuleSummary);
    }

    [Fact]
    public void CrossCharacter_Copy_Creates_Target_Snapshot_And_Uses_Selected_Modules()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();
        var backupService = CreateBackupService(temp.Root, repository);

        var sourcePath = Path.Combine(temp.Root, "source");
        var targetPath = Path.Combine(temp.Root, "target");
        Directory.CreateDirectory(sourcePath);
        Directory.CreateDirectory(targetPath);
        File.WriteAllText(Path.Combine(sourcePath, "ui_layout.ini"), "source ui");
        File.WriteAllText(Path.Combine(sourcePath, "macro.txt"), "source macro");
        File.WriteAllText(Path.Combine(targetPath, "ui_layout.ini"), "target ui");

        var source = new CharacterConfig("acc", "server", "sourceRole", sourcePath, Array.Empty<string>());
        var target = new CharacterConfig("acc", "server", "targetRole", targetPath, Array.Empty<string>());

        backupService.CopyCharacterConfig(
            profile,
            source,
            target,
            new[] { ConfigModule.UiLayout },
            "copy safe modules");

        var versions = repository.GetRecentBackups(profile.Id);

        Assert.Equal("source ui", File.ReadAllText(Path.Combine(targetPath, "ui_layout.ini")));
        Assert.False(File.Exists(Path.Combine(targetPath, "macro.txt")));
        Assert.Empty(repository.GetSlots(profile.Id));
        Assert.Contains(versions, version =>
            version.Kind == SaveKind.AutoSnapshot
            && version.SlotNumber == 0
            && version.SourcePath == targetPath);
    }

    [Fact]
    public void MingYiCombatLogReader_Parses_Reliable_Kill_And_Wipe_Signals()
    {
        using var temp = new TempWorkspace();
        var combatRoot = Path.Combine(temp.Root, "accountA@zhcn_hd", "userdata", "combat_logs");
        Directory.CreateDirectory(combatRoot);
        var killPath = Path.Combine(combatRoot, "2026-07-22-20-10-00-25人英雄阆风悬城(795)-唐醉(137117).jcl");
        File.WriteAllLines(killPath,
        [
            "0\t0\t1784722200\t0\t1\t{true,\"fight\",0}",
            "0\t0\t1784722201\t0\t8\t{9001,\"唐醉\",137117,0,0,0,0,0}",
            "0\t0\t1784722202\t0\t9\t{9001,true,100,100}",
            "0\t0\t1784722500\t0\t9\t{9001,false,0,100}",
            "0\t0\t1784722501\t0\t1\t{false,\"fight\",300}"
        ]);
        var wipePath = Path.Combine(combatRoot, "2026-07-22-21-10-00-25人英雄阆风悬城(795)-唐醉(137117).jcl");
        File.WriteAllLines(wipePath,
        [
            "0\t0\t1784725800\t0\t1\t{true,\"fight\",0}",
            "0\t0\t1784725801\t0\t8\t{9002,\"唐醉\",137117,0,0,0,0,0}",
            "0\t0\t1784725802\t0\t9\t{9002,true,100,100}",
            "0\t0\t1784725900\t0\t9\t{9002,false,80,100}",
            "0\t0\t1784725901\t0\t7\t{9002}",
            "0\t0\t1784725902\t0\t1\t{false,\"fight\",100}"
        ]);

        var reader = new MingYiCombatLogReader(temp.Root);
        var kill = reader.Read(killPath, ["唐醉"]);
        var wipe = reader.Read(wipePath, ["唐醉"]);
        reader.FlushPersistentCache();

        Assert.NotNull(kill);
        Assert.Equal("accountA", kill!.Account);
        Assert.Equal(795, kill.MapId);
        Assert.Equal(CombatLogVerdict.Kill, kill.Verdict);
        Assert.Equal(CombatLogVerdict.Wipe, wipe!.Verdict);
        Assert.True(File.Exists(Path.Combine(temp.Root, "data", "cache", "jcl-evidence-v1.json")));
    }

    [Fact]
    public void MingYiRaidScanService_Filters_Records_Without_Financial_Activity()
    {
        var empty = new MingYiGkpLedgerRecord(
            "empty", "account", "副本", DateTime.Now, 0, 0, 0, 0, [], [], "角色", "服务器", "JCL only");
        var income = empty with { IncomeGold = 1 };
        var expense = empty with { ExpenseGold = 1 };

        Assert.False(MingYiRaidScanService.HasFinancialActivity(empty));
        Assert.True(MingYiRaidScanService.HasFinancialActivity(income));
        Assert.True(MingYiRaidScanService.HasFinancialActivity(expense));
    }

    [Fact]
    public void MingYiRaidScanService_Infers_Missing_Sequential_Boss_After_Disconnect()
    {
        var time = new DateTime(2026, 8, 5, 17, 30, 0);
        var bosses = new[] { "一号", "二号", "三号", "四号", "五号" };
        var logs = new[]
        {
            CombatEvidence("1", "一号", CombatLogVerdict.Kill, time),
            CombatEvidence("2", "二号", CombatLogVerdict.Kill, time.AddMinutes(3)),
            CombatEvidence("3", "三号", CombatLogVerdict.Kill, time.AddMinutes(6)),
            CombatEvidence("4", "四号", CombatLogVerdict.Wipe, time.AddMinutes(9)),
            CombatEvidence("5", "五号", CombatLogVerdict.Kill, time.AddMinutes(12))
        };

        var inferred = MingYiRaidScanService.InferSequentialKills(logs, bosses);

        Assert.Equal(bosses, inferred.Select(item => item.BossName));
        Assert.All(inferred, item => Assert.Equal(CombatLogVerdict.Kill, item.Verdict));
        Assert.Contains("掉线", inferred[3].VerdictReason);
    }

    [Fact]
    public void MingYiRaidScanService_Does_Not_Infer_Bosses_After_Furthest_Kill()
    {
        var time = new DateTime(2026, 8, 5, 17, 30, 0);
        var bosses = new[] { "一号", "二号", "三号", "四号", "五号" };
        var logs = new[]
        {
            CombatEvidence("1", "一号", CombatLogVerdict.Kill, time),
            CombatEvidence("2", "二号", CombatLogVerdict.Wipe, time.AddMinutes(3))
        };

        var inferred = MingYiRaidScanService.InferSequentialKills(logs, bosses);

        Assert.Equal(new[] { "一号" }, inferred.Select(item => item.BossName));
    }

    [Fact]
    public void MingYiRaidScanService_Accepts_Empty_Combat_Log_Sequence()
    {
        Assert.Empty(MingYiRaidScanService.InferSequentialKills([], ["一号"]));
    }

    private static MingYiCombatLogEvidence CombatEvidence(
        string id, string bossName, CombatLogVerdict verdict, DateTime time) => new(
        id, "account", $"{id}.jcl", time, "副本", 1, bossName, 1, bossName,
        time, time.AddMinutes(1), verdict, verdict == CombatLogVerdict.Kill ? "击杀" : "未确认");

    [Fact]
    public void MingYiDataSourceDiagnosticService_Only_Returns_Selected_Accounts()
    {
        using var temp = new TempWorkspace();
        foreach (var account in new[] { "accountA", "accountB" })
        {
            var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", $"{account}@zhcn_hd", "userdata");
            var chatRoot = Path.Combine(accountRoot, "chat_log");
            Directory.CreateDirectory(chatRoot);
            File.WriteAllText(Path.Combine(chatRoot, "chatlog_1.v2.db"), string.Empty);
        }
        var combatRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd", "userdata", "combat_logs");
        Directory.CreateDirectory(combatRoot);
        File.WriteAllText(Path.Combine(combatRoot, "2026-07-22-20-10-00-25人英雄阆风悬城(795)-唐醉(137117).jcl"), string.Empty);

        var status = Assert.Single(new MingYiDataSourceDiagnosticService().Inspect(temp.Root, ["accountA"]));

        Assert.Equal("accountA", status.Account);
        Assert.True(status.HasChat);
        Assert.True(status.HasCombatLog);
    }

    [Fact]
    public void MingYiDataSourceDiagnosticService_Reads_Current_CombatLog_Enable_Key()
    {
        using var temp = new TempWorkspace();
        var accountRoot = Path.Combine(temp.Root, "bin", "zhcn_hd", "interface", "my#data", "accountA@zhcn_hd");
        Directory.CreateDirectory(Path.Combine(accountRoot, "userdata", "chat_log"));
        var configRoot = Path.Combine(accountRoot, "config");
        Directory.CreateDirectory(configRoot);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(configRoot, "settings.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE data (key NVARCHAR(256), value BLOB); INSERT INTO data VALUES ($key, $value);";
            command.Parameters.AddWithValue("$key", "MY_CombatLogs.bEnable");
            command.Parameters.Add("$value", SqliteType.Blob).Value = new byte[]
            {
                (byte)'t', 2, 0,
                (byte)'s', 1, 0, (byte)'v', (byte)'s', 0, 0,
                (byte)'s', 1, 0, (byte)'d', (byte)'b', 1, 0, 0, 0
            };
            command.ExecuteNonQuery();
        }

        var status = Assert.Single(new MingYiDataSourceDiagnosticService().Inspect(temp.Root, ["accountA"]));

        Assert.True(status.CombatLogEnabled);
        Assert.False(status.HasCombatLog);
        Assert.Contains("已开启", status.Summary);
    }

    private static BackupService CreateBackupService(string root, ProfileRepository repository)
    {
        var cndk = new CndkLuaFile();
        return new BackupService(
            new PortablePaths(root),
            repository,
            new ConfigClassifier(),
            new GameProcessGuard(() => false),
            new SkillPlacementService(cndk),
            new GameMacroService(cndk));
    }

    private static void InsertChatLog(
        SqliteConnection connection,
        int hash,
        string type,
        long time,
        string talker,
        string text)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ChatLog (hash, type, time, talker, text, msg)
            VALUES ($hash, $type, $time, $talker, $text, '');
            """;
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$type", type);
        command.Parameters.AddWithValue("$time", time);
        command.Parameters.AddWithValue("$talker", talker);
        command.Parameters.AddWithValue("$text", text);
        command.ExecuteNonQuery();
    }

    private static void CreateUserDataDatabase(
        string accountRoot,
        string guid,
        string loginAccount,
        string characterName,
        string server)
    {
        var dbPath = Path.Combine(accountRoot, "userdata", "userdata.db");
        using var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE data (
                key TEXT NOT NULL PRIMARY KEY,
                value BLOB NOT NULL
            );
            INSERT INTO data (key, value)
            VALUES ('MY_RoleStatistics_RoleStat.tAlertTodayVal', $value);
            """;
        command.Parameters.AddWithValue("$value", CreateRoleStatPayload(guid, loginAccount, characterName, server));
        command.ExecuteNonQuery();
    }

    private static byte[] CreateRoleStatPayload(
        string guid,
        string loginAccount,
        string characterName,
        string server)
    {
        var bytes = new List<byte>();
        AppendString("names");
        AppendString("achievement_score");
        AppendString("servers");
        AppendString("monster");
        AppendString("guid");
        AppendString(guid);
        AppendString("account_stamina");
        AppendString("current");
        AppendString("account");
        AppendString(loginAccount);
        AppendString("name");
        AppendString(characterName);
        AppendString("server");
        AppendString(server);
        return bytes.ToArray();

        void AppendString(string value)
        {
            var payload = Encoding.ASCII.GetBytes(value);
            bytes.Add((byte)'s');
            bytes.Add((byte)(payload.Length & 0xff));
            bytes.Add((byte)((payload.Length >> 8) & 0xff));
            bytes.AddRange(payload);
        }
    }

    private static byte[] EncryptJx3SaveDataForTest(byte[] plain, string pluginKey)
    {
        var paddingLength = (16 - plain.Length % 16) % 16;
        var padded = new byte[plain.Length + paddingLength];
        plain.CopyTo(padded, 0);
        var keyMaterial = Encoding.UTF8.GetBytes(pluginKey + "2RSDGFGDSGH34SFS");
        var key = MD5.HashData(keyMaterial);
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        aes.Key = key;
        aes.IV = key;
        using var encryptor = aes.CreateEncryptor();
        var cipher = encryptor.TransformFinalBlock(padded, 0, padded.Length);
        return cipher.Append((byte)paddingLength).ToArray();
    }

    private static ProfileRepository CreateRepository(string root)
    {
        var paths = new PortablePaths(root);
        paths.EnsureCreated();
        var database = new DatabaseService(paths);
        database.Initialize();
        return new ProfileRepository(database);
    }

    private sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "JX3ConfigSwitcherTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
