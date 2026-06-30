using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.ViewModels;
using Microsoft.Data.Sqlite;
using System.IO.Compression;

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
            1, Guid.NewGuid(), 1, "少林", "少林 / 易筋经", "#F59E0B", "a/s/r",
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
    public void Repository_Enforces_99_Slot_Limit()
    {
        using var temp = new TempWorkspace();
        var repository = CreateRepository(temp.Root);
        var profile = repository.GetProfiles().Single();

        var slot = repository.UpsertSlot(profile.Id, 99, "最后一个保存档", SaveKind.Universal, null, null);

        Assert.Equal(99, slot.SlotNumber);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            repository.UpsertSlot(profile.Id, 100, "超出范围", SaveKind.Universal, null, null));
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
        Assert.Equal("#84CC16", option.Color);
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
            new[] { ConfigModule.Macros }, "少林 / 易筋经", "#F59E0B", "macro only");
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
