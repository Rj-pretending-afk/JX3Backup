using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JX3ConfigSwitcher.Models;
using VbFileSystem = Microsoft.VisualBasic.FileIO.FileSystem;
using VbUIOption = Microsoft.VisualBasic.FileIO.UIOption;
using VbRecycleOption = Microsoft.VisualBasic.FileIO.RecycleOption;

namespace JX3ConfigSwitcher.Services;

public sealed class BackupService
{
    private const string SkillPlacementEntryPath = "special/skill-placement.json";
    private const string MacroEntryPath = "special/macros.json";
    private const int CharacterRollbackKeep = 10;
    private const int SectRollbackKeep = 10;

    private readonly PortablePaths _paths;
    private readonly ProfileRepository _repository;
    private readonly ConfigClassifier _classifier;
    private readonly GameProcessGuard _processGuard;
    private readonly SkillPlacementService _skillPlacementService;
    private readonly GameMacroService _gameMacroService;
    private readonly CndkLuaFile _cndkLuaFile = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public BackupService(
        PortablePaths paths,
        ProfileRepository repository,
        ConfigClassifier classifier,
        GameProcessGuard processGuard,
        SkillPlacementService skillPlacementService,
        GameMacroService gameMacroService)
    {
        _paths = paths;
        _repository = repository;
        _classifier = classifier;
        _processGuard = processGuard;
        _skillPlacementService = skillPlacementService;
        _gameMacroService = gameMacroService;
    }

    public BackupVersionRecord CreateBackup(
        ProfileRecord profile,
        int slotNumber,
        string slotName,
        SaveKind kind,
        CharacterConfig source,
        IEnumerable<ConfigModule> selectedModules,
        string? sectTag,
        string? sectColor,
        string note,
        IEnumerable<string>? screenshotFiles = null)
    {
        var modules = selectedModules.Distinct().ToArray();
        var screenshots = screenshotFiles?.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            ?? Array.Empty<string>();
        var slot = _repository.UpsertSlot(profile.Id, slotNumber, slotName, kind, source.Key, sectTag, sectColor);
        var packagePath = CreatePackage(profile, slot, kind, source.CharacterPath, source.Key, sectTag, sectColor, modules, note, _paths.BackupDirectory, screenshots);
        var manifest = ReadManifest(packagePath);
        var record = new BackupVersionRecord(
            0,
            profile.Id,
            slotNumber,
            kind,
            packagePath,
            source.CharacterPath,
            note ?? string.Empty,
            string.Join(", ", modules.Select(GetModuleName).Concat(screenshots.Length > 0 ? [$"截图 {screenshots.Length} 张"] : Array.Empty<string>())),
            manifest.ContainsDump,
            DateTime.Now);
        _repository.AddBackupVersion(record);
        if (SectCatalog.FindFamilyBySlotNumber(slotNumber) is not null)
        {
            _repository.PruneBackupVersions(profile.Id, slotNumber, SectRollbackKeep);
        }

        _repository.AddLog("Info", $"创建备份：{profile.Name} / {slotNumber:00} / {slotName}");
        return record;
    }

    public BackupVersionRecord CreateAutoSnapshot(ProfileRecord profile, CharacterConfig target, string reason)
    {
        var slot = new SaveSlotRecord(
            0,
            profile.Id,
            0,
            "自动快照",
            SaveKind.AutoSnapshot,
            target.Key,
            null,
            null,
            false,
            DateTime.Now);
        var modules = Enum.GetValues(typeof(ConfigModule)).Cast<ConfigModule>().ToArray();
        var packagePath = CreatePackage(profile, slot, SaveKind.AutoSnapshot, target.CharacterPath, target.Key, null, null, modules, reason, _paths.SnapshotDirectory);
        var manifest = ReadManifest(packagePath);
        var record = new BackupVersionRecord(
            0,
            profile.Id,
            0,
            SaveKind.AutoSnapshot,
            packagePath,
            target.CharacterPath,
            reason,
            "自动快照：完整当前目标配置",
            manifest.ContainsDump,
            DateTime.Now);
        _repository.AddBackupVersion(record);
        _repository.PruneBackupVersions(
            profile.Id,
            0,
            CharacterRollbackKeep,
            target.CharacterPath,
            SaveKind.AutoSnapshot);
        _repository.AddLog("Info", $"危险操作前自动快照：{target.DisplayName}");
        return record;
    }

    public void RestoreBackup(string packagePath, CharacterConfig target, IEnumerable<ConfigModule> selectedModules)
    {
        if (_processGuard.IsGameRunning())
        {
            throw new InvalidOperationException("检测到剑网3正在运行。为了避免游戏写回覆盖配置，请关闭游戏后再恢复。");
        }

        var modules = selectedModules.Distinct().ToHashSet();
        using var archive = ZipFile.OpenRead(packagePath);
        var manifest = ReadManifest(archive);
        foreach (var file in manifest.Files.Where(file => modules.Contains(file.Module)
                     && !file.RelativePath.StartsWith("special/", StringComparison.OrdinalIgnoreCase)
                     && !file.RelativePath.Equals("global/config.ini", StringComparison.OrdinalIgnoreCase)
                     && !ConfigClassifier.IsRestoreDebris(file.RelativePath)))
        {
            var entry = archive.GetEntry("files/" + file.RelativePath.Replace('\\', '/'));
            if (entry is null)
            {
                continue;
            }

            string destinationRoot;
            string relativeUnderRoot;
            var normalizedPath = file.RelativePath.Replace('\\', '/');
            if (normalizedPath.StartsWith("plugin/", StringComparison.OrdinalIgnoreCase))
            {
                // 插件配置不在角色目录里，落到本客户端的 interface 根。
                var interfaceRoot = TryGetInterfaceRoot(target.CharacterPath);
                if (interfaceRoot is null)
                {
                    _repository.AddLog("Warn", "找不到目标客户端的 interface 目录，已跳过插件配置。");
                    continue;
                }

                destinationRoot = interfaceRoot;
                relativeUnderRoot = normalizedPath["plugin/".Length..];
            }
            else if (normalizedPath.StartsWith("global/", StringComparison.OrdinalIgnoreCase))
            {
                var clientRoot = TryGetClientRoot(target.CharacterPath);
                if (clientRoot is null)
                {
                    _repository.AddLog("Warn", "找不到目标客户端根目录，已跳过客户端画面/声音设置。");
                    continue;
                }

                destinationRoot = clientRoot;
                relativeUnderRoot = normalizedPath["global/".Length..];
            }
            else
            {
                destinationRoot = target.CharacterPath;
                relativeUnderRoot = file.RelativePath;
            }

            var destination = Path.GetFullPath(Path.Combine(destinationRoot, relativeUnderRoot));
            if (!destination.StartsWith(Path.GetFullPath(destinationRoot), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"备份包包含非法路径：{file.RelativePath}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            ExtractEntryAtomically(entry, destination);
        }

        if (modules.Contains(ConfigModule.LocalGameSettings))
        {
            RestoreGlobalConfigIni(archive, target);
        }

        // 界面布局 / 快捷键 / 显示聊天 的真身大多在 userpreferences.jx3dat（完整 dump）里：
        // 没勾"完整 dump"时，从备份包的 dump 抽出所勾模块对应的键组合并进目标 dump，
        // 否则这几个勾选对 dump 内的内容毫无作用（"选了界面布局却什么都没复制"就是这么来的）。
        if (!modules.Contains(ConfigModule.FullDump)
            && modules.Any(UserPrefsSectionService.MergeableModules.Contains))
        {
            MergeDumpSections(archive, target, modules);
        }

        if (modules.Contains(ConfigModule.ActionButtons))
        {
            // 备份包里没有独立技能摆放（来源当时就没有，比如服务器同步），或目标角色还没登录生成
            // userpreferences.jx3dat 无法写入——都跳过这个模块、记日志即可，不要抛异常阻断其它模块的覆盖。
            var entry = archive.GetEntry(SkillPlacementEntryPath);
            if (entry is null)
            {
                _repository.AddLog("Warn", "备份包不含独立技能摆放快照，已跳过技能/动作按钮。");
            }
            else
            {
                try
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    var snapshot = _skillPlacementService.Deserialize(reader.ReadToEnd());
                    _skillPlacementService.RestoreToCharacter(target.CharacterPath, snapshot);
                }
                catch (FileNotFoundException ex)
                {
                    _repository.AddLog("Warn", $"目标角色无法写入技能/动作按钮（{ex.Message}），已跳过该模块。");
                }
            }
        }

        if (modules.Contains(ConfigModule.Macros))
        {
            var entry = archive.GetEntry(MacroEntryPath);
            if (entry is null)
            {
                _repository.AddLog("Warn", "备份包不含宏数据，已跳过宏。");
            }
            else
            {
                try
                {
                    using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                    var snapshot = _gameMacroService.Deserialize(reader.ReadToEnd());
                    _gameMacroService.RestoreToCharacter(target.CharacterPath, snapshot);
                }
                catch (FileNotFoundException ex)
                {
                    _repository.AddLog("Warn", $"目标角色无法写入宏（{ex.Message}），已跳过该模块。");
                }
            }
        }

        _repository.AddLog("Info", $"恢复备份到：{target.DisplayName}");
    }

    /// <summary>
    /// 把角色的配置目录移到系统回收站（可从 Windows 回收站还原）。
    /// 用于"删除角色"：以前只从名册移除、目录还在下次扫描又回来；现在真正移走但可恢复。
    /// </summary>
    public void RecycleCharacterConfig(CharacterConfig character)
    {
        if (_processGuard.IsGameRunning())
        {
            throw new InvalidOperationException("检测到剑网3正在运行。为避免游戏把配置写回，请关闭游戏后再删除角色。");
        }

        var path = character.CharacterPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("这个角色没有本地配置目录，无法删除到回收站。");
        }

        var fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"角色目录不存在：{fullPath}");
        }

        // 安全护栏：只允许删 userdata 下的角色目录（扫描出来的 CharacterPath 一定在 userdata 里），
        // 且路径要足够深，避免有人把游戏根 / 磁盘根之类误当角色目录整个扔进回收站。
        var segments = fullPath
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .ToArray();
        if (!segments.Any(segment => segment.Equals("userdata", StringComparison.OrdinalIgnoreCase))
            || segments.Length < 3)
        {
            throw new InvalidOperationException($"路径看起来不是角色配置目录，拒绝删除：{fullPath}");
        }

        VbFileSystem.DeleteDirectory(fullPath, VbUIOption.OnlyErrorDialogs, VbRecycleOption.SendToRecycleBin);
        _repository.AddLog("Info", $"删除角色配置到回收站：{character.DisplayName}（{fullPath}）");
    }

    /// <summary>从备份包的 dump 抽出所选模块的键组，合并写入目标角色的 dump（原子替换，同组整体换新）。</summary>
    private void MergeDumpSections(ZipArchive archive, CharacterConfig target, IReadOnlyCollection<ConfigModule> modules)
    {
        var entry = archive.GetEntry("files/userpreferences.jx3dat");
        if (entry is null)
        {
            _repository.AddLog("Warn", "备份包不含 userpreferences.jx3dat，界面布局/快捷键/显示聊天 的 dump 内容无法合并（其余独立文件已照常写入）。");
            return;
        }

        var targetPath = Path.Combine(target.CharacterPath, "userpreferences.jx3dat");
        if (!File.Exists(targetPath))
        {
            _repository.AddLog("Warn", "目标角色缺少 userpreferences.jx3dat（未登录生成），已跳过 dump 分组合并。");
            return;
        }

        // 备份包里的 dump 也是 CNDK 文件，先解出 Lua 文本
        string sourceLua;
        using (var stream = entry.Open())
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            if (bytes.Length < 16)
            {
                _repository.AddLog("Warn", "备份包里的 dump 无法解析，已跳过分组合并。");
                return;
            }

            sourceLua = ChineseTextEncoding.Decode(bytes.Skip(16).ToArray());
        }

        if (!UserPrefsSectionService.HasSections(sourceLua, modules))
        {
            _repository.AddLog("Warn", "备份包的 dump 里没有所选模块对应的内容，已跳过分组合并。");
            return;
        }

        var targetLua = _cndkLuaFile.ReadPayloadText(targetPath);
        var merged = UserPrefsSectionService.MergeSections(targetLua, sourceLua, modules);
        var tempPath = targetPath + $".sections-{Guid.NewGuid():N}.tmp";
        try
        {
            _cndkLuaFile.WritePayloadText(tempPath, merged);
            _cndkLuaFile.ValidateHeader(tempPath);
            File.Replace(tempPath, targetPath, targetPath + ".pre-restore.bak", ignoreMetadataErrors: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        var mergedNames = modules.Where(UserPrefsSectionService.MergeableModules.Contains).Select(GetModuleName);
        _repository.AddLog("Info", $"已按组合并 dump 内容：{string.Join("、", mergedNames)}");
    }

    /// <summary>从角色目录向上找到 userdata 的上级（客户端版本根），返回其 interface 目录。</summary>
    internal static string? TryGetInterfaceRoot(string characterPath)
    {
        var dir = new DirectoryInfo(characterPath);
        while (dir is not null)
        {
            if (dir.Name.Equals("userdata", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
            {
                var candidate = Path.Combine(dir.Parent.FullName, "interface");
                return Directory.Exists(candidate) ? candidate : null;
            }

            dir = dir.Parent;
        }

        return null;
    }

    /// <summary>从角色目录向上找到 userdata 的上级（zhcn_hd 等客户端版本根）。</summary>
    internal static string? TryGetClientRoot(string characterPath)
    {
        var dir = new DirectoryInfo(characterPath);
        while (dir is not null)
        {
            if (dir.Name.Equals("userdata", StringComparison.OrdinalIgnoreCase) && dir.Parent is not null)
            {
                return dir.Parent.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private void RestoreGlobalConfigIni(ZipArchive archive, CharacterConfig target)
    {
        var entry = archive.GetEntry("files/global/config.ini");
        var clientRoot = TryGetClientRoot(target.CharacterPath);
        if (entry is null || clientRoot is null)
        {
            return;
        }

        var targetPath = Path.Combine(clientRoot, "config.ini");
        if (!File.Exists(targetPath))
        {
            _repository.AddLog("Warn", "目标客户端缺少 config.ini，已跳过全局 INI 合并。");
            return;
        }

        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var sourceText = ChineseTextEncoding.Decode(memory.ToArray());
        var targetText = ChineseTextEncoding.Decode(File.ReadAllBytes(targetPath));
        var merged = GameIniSettings.MergePreservingLogin(targetText, sourceText);
        var tempPath = targetPath + $".global-{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, merged, new UTF8Encoding(false));
        try
        {
            File.Replace(tempPath, targetPath, targetPath + ".pre-restore.bak", ignoreMetadataErrors: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    /// <summary>清理一个角色目录里恢复过程留下的 .bak/.tmp 残留（移到回收站），返回清掉的文件数。</summary>
    public int CleanRestoreDebris(string characterPath)
    {
        if (string.IsNullOrWhiteSpace(characterPath) || !Directory.Exists(characterPath))
        {
            return 0;
        }

        var cleaned = 0;
        foreach (var file in Directory.EnumerateFiles(characterPath, "*.*", SearchOption.AllDirectories))
        {
            if (!ConfigClassifier.IsRestoreDebris(Path.GetFileName(file)))
            {
                continue;
            }

            try
            {
                VbFileSystem.DeleteFile(file, VbUIOption.OnlyErrorDialogs, VbRecycleOption.SendToRecycleBin);
                cleaned++;
            }
            catch
            {
                // 单个文件清不掉（被占用等）不影响其它，继续。
            }
        }

        return cleaned;
    }

    public void CopyCharacterConfig(
        ProfileRecord profile,
        CharacterConfig source,
        CharacterConfig target,
        IEnumerable<ConfigModule> selectedModules,
        string reason)
    {
        if (_processGuard.IsGameRunning())
        {
            throw new InvalidOperationException("检测到剑网3正在运行。为了避免游戏写回覆盖配置，请关闭游戏后再跨角色覆盖。");
        }

        if (string.Equals(source.CharacterPath, target.CharacterPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("来源角色和目标角色相同，不需要跨角色覆盖。");
        }

        var modules = selectedModules.Distinct().ToArray();
        if (modules.Length == 0)
        {
            throw new InvalidOperationException("至少选择一个要覆盖的模块。");
        }

        CreateAutoSnapshot(profile, target, reason);
        var slot = new SaveSlotRecord(
            0,
            profile.Id,
            0,
            "跨角色覆盖",
            SaveKind.AutoSnapshot,
            source.Key,
            null,
            null,
            false,
            DateTime.Now);
        var packagePath = CreatePackage(
            profile,
            slot,
            SaveKind.AutoSnapshot,
            source.CharacterPath,
            source.Key,
            null,
            null,
            modules,
            reason,
            _paths.SnapshotDirectory);
        RestoreBackup(packagePath, target, modules);
        _repository.AddLog("Info", $"跨角色覆盖：{source.DisplayName} -> {target.DisplayName}");
    }

    public BackupManifest ReadManifest(string packagePath)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        return ReadManifest(archive);
    }

    public string GetRiskSummary(string packagePath, IEnumerable<ConfigModule> selectedModules)
    {
        var manifest = ReadManifest(packagePath);
        var modules = selectedModules.ToHashSet();
        var selectedFiles = manifest.Files.Where(file => modules.Contains(file.Module)).ToList();
        var highRisk = selectedFiles.Where(file => file.IsHighRisk).Select(file => file.Module).Distinct().Select(GetModuleName);
        var dumpCount = selectedFiles.Count(file => file.Module == ConfigModule.FullDump);
        return $"将写入 {selectedFiles.Count} 个项目；高风险模块：{string.Join(", ", highRisk.DefaultIfEmpty("无"))}；dump 文件：{dumpCount}";
    }

    public static string GetModuleName(ConfigModule module)
    {
        return module switch
        {
            ConfigModule.UiLayout => "界面布局",
            ConfigModule.KeyBindings => "快捷键/键位",
            ConfigModule.DisplayChatAddon => "显示/聊天/插件",
            ConfigModule.Macros => "宏",
            ConfigModule.ActionButtons => "技能/动作按钮",
            ConfigModule.FullDump => "完整 dump",
            ConfigModule.MingYiPlugin => "茗伊插件配置",
            ConfigModule.JianXinPlugin => "剑心插件配置",
            ConfigModule.LuMingPlugin => "鹿鸣插件配置",
            ConfigModule.SgPlugin => "SG 插件数据",
            ConfigModule.LocalGameSettings => "客户端画面/声音",
            _ => module.ToString()
        };
    }

    private string CreatePackage(
        ProfileRecord profile,
        SaveSlotRecord slot,
        SaveKind kind,
        string sourcePath,
        string? sourceCharacterKey,
        string? sectTag,
        string? sectColor,
        IReadOnlyCollection<ConfigModule> modules,
        string? note,
        string outputRoot,
        IReadOnlyCollection<string>? screenshotFiles = null)
    {
        if (!Directory.Exists(sourcePath))
        {
            throw new DirectoryNotFoundException($"来源目录不存在：{sourcePath}");
        }

        Directory.CreateDirectory(outputRoot);
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        var safeProfile = MakeSafeName(profile.Name);
        var fileName = $"{safeProfile}-slot{slot.SlotNumber:00}-{kind}-{timestamp}-{Guid.NewGuid():N}.zip";
        var packagePath = Path.Combine(outputRoot, fileName);
        var files = EnumerateIncludedFiles(sourcePath, modules, kind).ToList();
        var entries = new List<BackupFileEntry>();
        var screenshotEntries = new List<string>();

        using (var archive = ZipFile.Open(packagePath, ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                var relativePath = Path.GetRelativePath(sourcePath, file);
                var module = _classifier.Classify(relativePath);
                var normalized = relativePath.Replace('\\', '/');
                archive.CreateEntryFromFile(file, "files/" + normalized, CompressionLevel.Optimal);
                entries.Add(new BackupFileEntry(
                    normalized,
                    new FileInfo(file).Length,
                    ComputeSha256(file),
                    module,
                    _classifier.IsHighRisk(module)));
            }

            if (modules.Contains(ConfigModule.ActionButtons))
            {
                // 来源角色可能没有可抽取的技能摆放（服务器同步 / 该角色还没登录生成本地配置）。
                // 这种情况下跳过这个模块、记一条日志即可，不要抛异常把整个备份 / 覆盖也一起废掉。
                if (_skillPlacementService.CanExtractFromCharacter(sourcePath))
                {
                    try
                    {
                        var snapshot = _skillPlacementService.ExtractFromCharacter(sourcePath);
                        var json = _skillPlacementService.Serialize(snapshot);
                        var bytes = Encoding.UTF8.GetBytes(json);
                        var skillEntry = archive.CreateEntry(SkillPlacementEntryPath, CompressionLevel.Optimal);
                        using (var stream = skillEntry.Open())
                        {
                            stream.Write(bytes, 0, bytes.Length);
                        }

                        entries.Add(new BackupFileEntry(
                            SkillPlacementEntryPath,
                            bytes.Length,
                            ComputeSha256(bytes),
                            ConfigModule.ActionButtons,
                            true));
                    }
                    catch (Exception) when (kind is SaveKind.AutoSnapshot)
                    {
                        _repository.AddLog("Warn", "自动快照未能抽取独立技能摆放；已继续保存其它配置。");
                    }
                }
                else
                {
                    _repository.AddLog("Warn", "来源角色没有可抽取的技能/动作按钮数据（可能是服务器同步或未登录生成），已跳过该模块。");
                }
            }

            if (modules.Contains(ConfigModule.Macros))
            {
                if (_gameMacroService.CanExtractFromCharacter(sourcePath))
                {
                    try
                    {
                        var snapshot = _gameMacroService.ExtractFromCharacter(sourcePath);
                        var json = _gameMacroService.Serialize(snapshot);
                        var bytes = Encoding.UTF8.GetBytes(json);
                        var macroEntry = archive.CreateEntry(MacroEntryPath, CompressionLevel.Optimal);
                        using (var stream = macroEntry.Open())
                        {
                            stream.Write(bytes, 0, bytes.Length);
                        }

                        entries.Add(new BackupFileEntry(
                            MacroEntryPath,
                            bytes.Length,
                            ComputeSha256(bytes),
                            ConfigModule.Macros,
                            true));
                    }
                    catch (Exception) when (kind is SaveKind.AutoSnapshot)
                    {
                        _repository.AddLog("Warn", "自动快照未能抽取独立宏；已继续保存其它配置。");
                    }
                }
                else
                {
                    _repository.AddLog("Warn", "来源角色没有可抽取的宏数据（可能是服务器同步或未登录生成），已跳过该模块。");
                }
            }

            // 插件配置不在角色目录里，从客户端 interface 根收集。MY/LM 只收 config，
            // 不碰 cache、chat_log、mail_log 等体积大或含隐私的历史数据。
            if (modules.Contains(ConfigModule.JianXinPlugin)
                || modules.Contains(ConfigModule.MingYiPlugin)
                || modules.Contains(ConfigModule.LuMingPlugin)
                || modules.Contains(ConfigModule.SgPlugin))
            {
                var interfaceRoot = TryGetInterfaceRoot(sourcePath);
                if (interfaceRoot is null)
                {
                    _repository.AddLog("Warn", "找不到客户端 interface 目录，已跳过插件配置备份。");
                }
                else
                {
                    void AddPluginTree(string rootDir, string zipPrefix, ConfigModule module)
                    {
                        if (!Directory.Exists(rootDir))
                        {
                            _repository.AddLog("Warn", $"{GetModuleName(module)}：目录不存在（{rootDir}），已跳过。");
                            return;
                        }

                        foreach (var file in Directory.EnumerateFiles(rootDir, "*.*", SearchOption.AllDirectories))
                        {
                            var relative = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
                            if (ConfigClassifier.IsRestoreDebris(relative))
                            {
                                continue;
                            }

                            var entryPath = zipPrefix + relative;
                            archive.CreateEntryFromFile(file, "files/" + entryPath, CompressionLevel.Optimal);
                            entries.Add(new BackupFileEntry(
                                entryPath,
                                new FileInfo(file).Length,
                                ComputeSha256(file),
                                module,
                                false));
                        }
                    }

                    if (modules.Contains(ConfigModule.JianXinPlugin))
                    {
                        AddPluginTree(Path.Combine(interfaceRoot, "JX#DATA"), "plugin/JX#DATA/", ConfigModule.JianXinPlugin);
                    }

                    if (modules.Contains(ConfigModule.MingYiPlugin))
                    {
                        var myData = Path.Combine(interfaceRoot, "my#data");
                        if (Directory.Exists(myData))
                        {
                            foreach (var accountDir in Directory.EnumerateDirectories(myData))
                            {
                                var config = Path.Combine(accountDir, "config");
                                if (Directory.Exists(config))
                                {
                                    var name = Path.GetFileName(accountDir);
                                    AddPluginTree(config, $"plugin/my#data/{name}/config/", ConfigModule.MingYiPlugin);
                                }
                            }
                        }
                        else
                        {
                            _repository.AddLog("Warn", "茗伊插件配置：interface/my#data 不存在，已跳过。");
                        }
                    }

                    if (modules.Contains(ConfigModule.LuMingPlugin))
                    {
                        var lmData = Path.Combine(interfaceRoot, "lm#data");
                        if (Directory.Exists(lmData))
                        {
                            foreach (var accountDir in Directory.EnumerateDirectories(lmData))
                            {
                                var config = Path.Combine(accountDir, "config");
                                if (Directory.Exists(config))
                                {
                                    var name = Path.GetFileName(accountDir);
                                    AddPluginTree(config, $"plugin/lm#data/{name}/config/", ConfigModule.LuMingPlugin);
                                }
                            }
                        }
                        else
                        {
                            _repository.AddLog("Warn", "鹿鸣插件配置：interface/lm#data 不存在，已跳过。");
                        }
                    }

                    if (modules.Contains(ConfigModule.SgPlugin))
                    {
                        AddPluginTree(Path.Combine(interfaceRoot, "SG#data"), "plugin/SG#data/", ConfigModule.SgPlugin);
                    }
                }
            }

            if (modules.Contains(ConfigModule.LocalGameSettings))
            {
                var clientRoot = TryGetClientRoot(sourcePath);
                if (clientRoot is null)
                {
                    _repository.AddLog("Warn", "找不到客户端根目录，已跳过客户端画面/声音设置。");
                }
                else
                {
                    void AddGlobalFile(string filePath, string entryPath)
                    {
                        if (!File.Exists(filePath))
                        {
                            return;
                        }

                        archive.CreateEntryFromFile(filePath, "files/" + entryPath, CompressionLevel.Optimal);
                        entries.Add(new BackupFileEntry(
                            entryPath,
                            new FileInfo(filePath).Length,
                            ComputeSha256(filePath),
                            ConfigModule.LocalGameSettings,
                            false));
                    }

                    var configPath = Path.Combine(clientRoot, "config.ini");
                    if (File.Exists(configPath))
                    {
                        var sourceText = ChineseTextEncoding.Decode(File.ReadAllBytes(configPath));
                        var bytes = new UTF8Encoding(false).GetBytes(GameIniSettings.RemoveLoginSection(sourceText));
                        var configEntry = archive.CreateEntry("files/global/config.ini", CompressionLevel.Optimal);
                        using (var stream = configEntry.Open())
                        {
                            stream.Write(bytes, 0, bytes.Length);
                        }

                        entries.Add(new BackupFileEntry(
                            "global/config.ini",
                            bytes.Length,
                            ComputeSha256(bytes),
                            ConfigModule.LocalGameSettings,
                            false));
                    }

                    AddGlobalFile(Path.Combine(clientRoot, "engineoptionsnap.ini"), "global/engineoptionsnap.ini");
                    AddGlobalFile(Path.Combine(clientRoot, "userdata", "custom.dat"), "global/userdata/custom.dat");
                }
            }

            var screenshotIndex = 0;
            foreach (var screenshot in screenshotFiles ?? Array.Empty<string>())
            {
                if (!File.Exists(screenshot))
                {
                    continue;
                }

                var entryPath = $"screenshots/{++screenshotIndex:000}-{MakeSafeName(Path.GetFileName(screenshot))}";
                archive.CreateEntryFromFile(screenshot, entryPath, CompressionLevel.Optimal);
                screenshotEntries.Add(entryPath);
            }

            var manifest = new BackupManifest(
                "剑3备份器",
                typeof(BackupService).Assembly.GetName().Version?.ToString() ?? "0.1.0",
                kind,
                profile.Id,
                profile.Name,
                slot.SlotNumber,
                slot.Name,
                sourcePath,
                sourceCharacterKey,
                sectTag,
                sectColor,
                Environment.MachineName,
                DateTime.Now,
                modules.ToArray(),
                Enum.GetValues(typeof(ConfigModule)).Cast<ConfigModule>().Except(modules).ToArray(),
                entries.Any(entry => entry.Module == ConfigModule.FullDump),
                entries,
                note ?? string.Empty,
                screenshotEntries);

            var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using var writer = new StreamWriter(manifestEntry.Open());
            writer.Write(JsonSerializer.Serialize(manifest, _jsonOptions));
        }

        return packagePath;
    }

    private IEnumerable<string> EnumerateIncludedFiles(string sourcePath, IReadOnlyCollection<ConfigModule> modules, SaveKind kind)
    {
        foreach (var file in Directory.EnumerateFiles(sourcePath, "*.*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourcePath, file);
            if (ConfigClassifier.IsRestoreDebris(relativePath))
            {
                // 恢复残留（.bak/.tmp 副本）不进备份包——它们是宏/dump 的完整副本，
                // 混进低风险分类会让"不勾宏也覆盖宏"这类事故复发。
                continue;
            }

            var module = _classifier.Classify(relativePath);
            if (module == ConfigModule.Macros
                && Path.GetFileName(relativePath).Equals("custom.dat", StringComparison.OrdinalIgnoreCase)
                && kind != SaveKind.AutoSnapshot)
            {
                continue;
            }

            if (modules.Contains(module))
            {
                yield return file;
            }
        }
    }

    private BackupManifest ReadManifest(ZipArchive archive)
    {
        var entry = archive.GetEntry("manifest.json") ?? throw new InvalidDataException("备份包缺少 manifest.json。");
        using var stream = entry.Open();
        var manifest = JsonSerializer.Deserialize<BackupManifest>(stream);
        return manifest ?? throw new InvalidDataException("manifest.json 读取失败。");
    }

    private static void ExtractEntryAtomically(ZipArchiveEntry entry, string destination)
    {
        var directory = Path.GetDirectoryName(destination) ?? throw new InvalidOperationException($"目标路径无效：{destination}");
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        // 单个滚动 bak（覆盖旧的），不再按时间戳无限堆积——真正的历史保障靠覆盖前的自动快照 zip。
        var backupPath = Path.Combine(directory, $"{Path.GetFileName(destination)}.pre-restore.bak");

        try
        {
            entry.ExtractToFile(tempPath, overwrite: false);
            if (File.Exists(destination))
            {
                File.Replace(tempPath, destination, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, destination);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static string ComputeSha256(string file)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(sha.ComputeHash(stream));
    }

    private static string ComputeSha256(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(bytes));
    }

    private static string MakeSafeName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(value.Select(character => invalid.Contains(character) ? '_' : character));
    }
}
