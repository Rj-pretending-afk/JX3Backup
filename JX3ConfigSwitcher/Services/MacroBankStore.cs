using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.Services;

/// <summary>
/// 宏库（宏 Bank）的落盘：每个 profile 一个 bank.json，整文件原子读写。
/// 首次加载时若 bank 不存在而旧的"宏预设"存在，自动把预设里的宏逐条炸开迁移进库
/// （按预设的门派标签归类），旧预设文件保留不动。
/// </summary>
public sealed class MacroBankStore
{
    private readonly PortablePaths _paths;
    private readonly MacroPresetStore _legacyPresets;
    private readonly GameMacroService _macroService;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public MacroBankStore(PortablePaths paths, MacroPresetStore legacyPresets, GameMacroService macroService)
    {
        _paths = paths;
        _legacyPresets = legacyPresets;
        _macroService = macroService;
    }

    public MacroBankDocument Load(long profileId)
    {
        var path = GetBankPath(profileId);
        if (File.Exists(path))
        {
            try
            {
                var raw = File.ReadAllText(path);
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;
                if (root.TryGetProperty("Tags", out _))
                {
                    // 当前 schema（Version 2，标签模型），直接反序列化。
                    var document = JsonSerializer.Deserialize<MacroBankDocument>(raw) ?? MacroBankDocument.Empty();
                    return NormalizeSortOrderIfNeeded(profileId, document);
                }

                // 旧 schema（Version 1，文件夹模型）：手动迁移成标签，保留用户已建的文件夹和归类，
                // 不能直接丢给 JsonSerializer——record 的必填构造参数对不上会整个反序列化失败/丢数据。
                var migratedFromFolders = MigrateFoldersToTags(root);
                Save(profileId, migratedFromFolders);
                return migratedFromFolders;
            }
            catch
            {
                return MacroBankDocument.Empty();
            }
        }

        var migrated = MigrateFromLegacyPresets(profileId);
        Save(profileId, migrated);
        return migrated;
    }

    /// <summary>
    /// 拖动排序（第 45 项之后新增）用 SortOrder 字段，老数据（这个字段加之前存的）反序列化时全部
    /// 落到默认值 0——如果不处理，所有条目"顺序相同"在 UI 排序里会退化成不稳定/看起来随机。
    /// 只在探测到"全部是 0 且条目数 > 1"时才按当前数组顺序回填一次（保留原来的展示顺序，不重新洗牌），
    /// 立即落盘，之后就是正常的用户可拖拽顺序，不会每次加载都重跑。
    /// </summary>
    private MacroBankDocument NormalizeSortOrderIfNeeded(long profileId, MacroBankDocument document)
    {
        if (document.Items.Count <= 1 || document.Items.Any(item => item.SortOrder != 0))
        {
            return document;
        }

        for (var i = 0; i < document.Items.Count; i++)
        {
            document.Items[i] = document.Items[i] with { SortOrder = i };
        }

        Save(profileId, document);
        return document;
    }

    /// <summary>把旧版（文件夹）schema 的原始 JSON 手动映射成标签 schema：每个文件夹变成同名同色的标签，
    /// 条目原来的 FolderId（如果有）变成它的唯一一个 TagId。</summary>
    private static MacroBankDocument MigrateFoldersToTags(JsonElement root)
    {
        var tags = new List<MacroBankTag>();
        if (root.TryGetProperty("Folders", out var foldersEl) && foldersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var folder in foldersEl.EnumerateArray())
            {
                if (!folder.TryGetProperty("Id", out var idEl) || !Guid.TryParse(idEl.GetString(), out var id))
                {
                    continue;
                }

                var name = folder.TryGetProperty("Name", out var nameEl) ? nameEl.GetString() ?? "未命名" : "未命名";
                var color = folder.TryGetProperty("Color", out var colorEl) ? colorEl.GetString() ?? "#9B9B96" : "#9B9B96";
                tags.Add(new MacroBankTag(id, name, color));
            }
        }

        var items = new List<MacroBankItem>();
        if (root.TryGetProperty("Items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in itemsEl.EnumerateArray())
            {
                if (!it.TryGetProperty("Id", out var idEl) || !Guid.TryParse(idEl.GetString(), out var id))
                {
                    continue;
                }

                var tagIds = new List<Guid>();
                if (it.TryGetProperty("FolderId", out var folderIdEl)
                    && folderIdEl.ValueKind == JsonValueKind.String
                    && Guid.TryParse(folderIdEl.GetString(), out var folderId))
                {
                    tagIds.Add(folderId);
                }

                items.Add(new MacroBankItem(
                    2,
                    id,
                    it.TryGetProperty("ProfileId", out var pid) ? pid.GetInt64() : 0,
                    it.TryGetProperty("Name", out var n) ? n.GetString() ?? string.Empty : string.Empty,
                    it.TryGetProperty("Description", out var d) ? d.GetString() ?? string.Empty : string.Empty,
                    it.TryGetProperty("Command", out var c) ? c.GetString() ?? string.Empty : string.Empty,
                    it.TryGetProperty("Icon", out var icon) ? icon.GetInt32() : 0,
                    it.TryGetProperty("SectTag", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null,
                    it.TryGetProperty("SectColor", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() : null,
                    tagIds,
                    it.TryGetProperty("SourceCharacterKey", out var sk) && sk.ValueKind == JsonValueKind.String ? sk.GetString() : null,
                    it.TryGetProperty("CreatedAt", out var ca) ? ca.GetDateTime() : DateTime.Now,
                    it.TryGetProperty("UpdatedAt", out var ua) ? ua.GetDateTime() : DateTime.Now,
                    items.Count));
            }
        }

        return new MacroBankDocument(2, tags, items);
    }

    public void Save(long profileId, MacroBankDocument document)
    {
        var path = GetBankPath(profileId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(document, _jsonOptions));
        File.Move(tempPath, path, true);
    }

    private string GetBankPath(long profileId)
        => Path.Combine(_paths.MacroPresetDirectory, "bank", $"{profileId}.json");

    private MacroBankDocument MigrateFromLegacyPresets(long profileId)
    {
        var document = MacroBankDocument.Empty();
        foreach (var preset in _legacyPresets.Load(profileId))
        {
            if (!preset.IncludesMacros || preset.Macros is null)
            {
                continue;
            }

            IReadOnlyList<GameMacroEntry> entries;
            try
            {
                entries = _macroService.ParseEntries(preset.Macros);
            }
            catch
            {
                continue;
            }

            foreach (var entry in entries)
            {
                document.Items.Add(new MacroBankItem(
                    2,
                    Guid.NewGuid(),
                    profileId,
                    string.IsNullOrWhiteSpace(entry.Name) ? $"{preset.Name} #{entry.Index}" : entry.Name,
                    entry.Description,
                    entry.Command,
                    entry.Icon,
                    preset.SectTag,
                    preset.SectColor,
                    Array.Empty<Guid>(),
                    preset.SourceCharacterKey,
                    preset.CreatedAt,
                    preset.CreatedAt,
                    document.Items.Count));
            }
        }

        // 同名同命令去重（多个预设常含同一套宏），去重后重新按幸存顺序编号，SortOrder 连续无空洞。
        var deduped = document.Items
            .GroupBy(item => (item.Name, item.Command, item.SectTag), StringTupleComparer.Instance)
            .Select(group => group.First())
            .Select((item, index) => item with { SortOrder = index })
            .ToList();
        return document with { Items = deduped };
    }

    private sealed class StringTupleComparer : IEqualityComparer<(string Name, string Command, string? Sect)>
    {
        public static readonly StringTupleComparer Instance = new();

        public bool Equals((string Name, string Command, string? Sect) x, (string Name, string Command, string? Sect) y) =>
            string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Command, y.Command, StringComparison.Ordinal)
            && string.Equals(x.Sect, y.Sect, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Name, string Command, string? Sect) obj) =>
            HashCode.Combine(
                obj.Name.ToLowerInvariant(),
                obj.Command,
                obj.Sect?.ToLowerInvariant());
    }
}
