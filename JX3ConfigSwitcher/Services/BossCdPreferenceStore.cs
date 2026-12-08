using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace JX3ConfigSwitcher.Services;

public sealed class BossCdProfilePreferences
{
    public List<string> RoleOrder { get; set; } = [];
    public List<string> RaidOrder { get; set; } = [];
    public List<string> FavoriteRoleKeys { get; set; } = [];
    public List<string> PinnedRoleKeys { get; set; } = [];
    public List<string> FavoriteRaidLabels { get; set; } = [];
    public List<string> PinnedRaidLabels { get; set; } = [];
    public bool HasCustomizedDefaultRaids { get; set; }
    public string? DefaultSeason { get; set; }
    public List<string> DefaultRaidLabels { get; set; } = [];
    // Kept for compatibility with the first preference build; migrated when the user next changes visibility.
    public List<string> HiddenRaidLabels { get; set; } = [];
}

public sealed class BossCdPreferenceStore
{
    private sealed class Document
    {
        public Dictionary<string, BossCdProfilePreferences> Profiles { get; set; } = [];
    }

    private readonly string _path;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private Document _document;

    public BossCdPreferenceStore(string? baseDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dataDirectory = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, "boss-cd-preferences.json");
        _document = LoadDocument();
    }

    public BossCdProfilePreferences Get(long profileId)
    {
        var key = profileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!_document.Profiles.TryGetValue(key, out var preferences))
        {
            preferences = new BossCdProfilePreferences { DefaultSeason = DungeonCatalog.CurrentSeasonName };
            _document.Profiles[key] = preferences;
        }

        Normalize(preferences);
        if (preferences.DefaultSeason != DungeonCatalog.CurrentSeasonName)
        {
            if (preferences.HasCustomizedDefaultRaids)
            {
                preferences.DefaultRaidLabels = DungeonCatalog.DefaultViewLabels
                    .Concat(preferences.DefaultRaidLabels).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                preferences.RaidOrder = DungeonCatalog.DefaultViewLabels
                    .Concat(preferences.RaidOrder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            if (File.Exists(_path) && !File.Exists(_path + ".before-cangsheng"))
                File.Copy(_path, _path + ".before-cangsheng");
            Save(profileId, preferences);
        }
        return preferences;
    }

    public void Save(long profileId, BossCdProfilePreferences preferences)
    {
        preferences.DefaultSeason = DungeonCatalog.CurrentSeasonName;
        Normalize(preferences);
        _document.Profiles[profileId.ToString(System.Globalization.CultureInfo.InvariantCulture)] = preferences;
        var tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(_document, _jsonOptions));
        File.Move(tempPath, _path, true);
    }

    private Document LoadDocument()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<Document>(File.ReadAllText(_path), _jsonOptions) ?? new Document()
                : new Document();
        }
        catch
        {
            return new Document();
        }
    }

    private static void Normalize(BossCdProfilePreferences preferences)
    {
        preferences.RoleOrder = Distinct(preferences.RoleOrder);
        preferences.RaidOrder = Distinct(preferences.RaidOrder);
        preferences.FavoriteRoleKeys = Distinct(preferences.FavoriteRoleKeys);
        preferences.PinnedRoleKeys = Distinct(preferences.PinnedRoleKeys);
        preferences.FavoriteRaidLabels = Distinct(preferences.FavoriteRaidLabels);
        preferences.PinnedRaidLabels = Distinct(preferences.PinnedRaidLabels);
        preferences.DefaultRaidLabels = Distinct(preferences.DefaultRaidLabels);
        preferences.HiddenRaidLabels = Distinct(preferences.HiddenRaidLabels);
    }

    private static List<string> Distinct(IEnumerable<string>? values) => (values ?? [])
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Select(value => value.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
}

internal static class BossCdOrdering
{
    public static void MoveToTargetPosition(List<string> savedOrder, IEnumerable<string> visibleOrder,
        string dragged, string target)
    {
        var ordered = visibleOrder.Concat(savedOrder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var draggedIndex = ordered.FindIndex(item => string.Equals(item, dragged, StringComparison.OrdinalIgnoreCase));
        var targetIndex = ordered.FindIndex(item => string.Equals(item, target, StringComparison.OrdinalIgnoreCase));
        if (draggedIndex < 0 || targetIndex < 0) return;
        var movingForward = draggedIndex < targetIndex;
        ordered.RemoveAt(draggedIndex);
        targetIndex = ordered.FindIndex(item => string.Equals(item, target, StringComparison.OrdinalIgnoreCase));
        ordered.Insert(movingForward ? targetIndex + 1 : targetIndex, dragged);
        savedOrder.Clear();
        savedOrder.AddRange(ordered);
    }
}
