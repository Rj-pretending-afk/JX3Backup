using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using JX3ConfigSwitcher.Models;

namespace JX3ConfigSwitcher.Services;

public sealed class GameMacroService
{
    private const string CustomFileName = "custom.dat";
    private const string MacroMarker = "{k=\"g_Macro\",v=";
    private static readonly Regex MacroCountPattern = new(@"\bszMacro\s*=", RegexOptions.Compiled);
    private static readonly Regex IconPattern = new(@"\bnIcon\s*=\s*(?<icon>\d+)", RegexOptions.Compiled);
    private readonly CndkLuaFile _cndkLuaFile;

    public GameMacroService(CndkLuaFile cndkLuaFile)
    {
        _cndkLuaFile = cndkLuaFile;
    }

    public GameMacroSnapshot ExtractFromCharacter(string characterPath)
    {
        var path = Path.Combine(characterPath, CustomFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("角色目录缺少 custom.dat，无法抽取宏。", path);
        }

        var payload = _cndkLuaFile.ReadPayloadText(path);
        string luaValue;
        try
        {
            luaValue = ExtractMacroValue(payload);
        }
        catch (InvalidDataException)
        {
            luaValue = "{}";
        }
        return new GameMacroSnapshot(
            1,
            DateTime.Now,
            Convert.ToBase64String(ChineseTextEncoding.Encode(luaValue)),
            MacroCountPattern.Matches(luaValue).Count);
    }

    public bool CanExtractFromCharacter(string characterPath)
    {
        var path = Path.Combine(characterPath, CustomFileName);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            _cndkLuaFile.ReadPayloadText(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void RestoreToCharacter(string characterPath, GameMacroSnapshot snapshot)
    {
        var path = Path.Combine(characterPath, CustomFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("目标角色缺少 custom.dat，请先登录该角色生成配置。", path);
        }

        var macroValue = DecodeSnapshot(snapshot);
        ValidateMacroValue(macroValue);
        var payload = _cndkLuaFile.ReadPayloadText(path);
        var merged = MergeMacroValue(payload, macroValue);
        var tempPath = path + $".macro-{Guid.NewGuid():N}.tmp";
        try
        {
            _cndkLuaFile.WritePayloadText(tempPath, merged);
            _cndkLuaFile.ValidateHeader(tempPath);
            File.Move(tempPath, path, true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    public string Serialize(GameMacroSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });

    public GameMacroSnapshot Deserialize(string json) =>
        JsonSerializer.Deserialize<GameMacroSnapshot>(json)
        ?? throw new InvalidDataException("宏快照读取失败。");

    public string DecodeSnapshot(GameMacroSnapshot snapshot) =>
        ChineseTextEncoding.Decode(Convert.FromBase64String(snapshot.LuaValueBase64));

    public GameMacroSnapshot CreateSnapshotFromLuaValue(string luaValue)
    {
        ValidateMacroValue(luaValue);
        return new GameMacroSnapshot(
            1,
            DateTime.Now,
            Convert.ToBase64String(ChineseTextEncoding.Encode(luaValue)),
            MacroCountPattern.Matches(luaValue).Count);
    }

    public IReadOnlyList<GameMacroEntry> ParseEntries(GameMacroSnapshot snapshot) =>
        ParseMacroEntries(DecodeSnapshot(snapshot));

    public GameMacroSnapshot CreateSnapshotFromEntries(IEnumerable<GameMacroEntry> entries) =>
        CreateSnapshotFromLuaValue(BuildMacroValue(entries));

    internal static string ExtractMacroValue(string payload)
    {
        var markerIndex = payload.IndexOf(MacroMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            throw new InvalidDataException("custom.dat 中没有找到 g_Macro 宏数据。");
        }

        var valueStart = markerIndex + MacroMarker.Length;
        var valueEnd = FindValueEnd(payload, valueStart);
        return payload[valueStart..valueEnd];
    }

    internal static string MergeMacroValue(string payload, string macroValue)
    {
        ValidateMacroValue(macroValue);
        var markerIndex = payload.IndexOf(MacroMarker, StringComparison.Ordinal);
        if (markerIndex >= 0)
        {
            var valueStart = markerIndex + MacroMarker.Length;
            var valueEnd = FindValueEnd(payload, valueStart);
            return payload[..valueStart] + macroValue + payload[valueEnd..];
        }

        var tableEnd = payload.LastIndexOf('}');
        if (tableEnd < 0 || !payload.TrimStart().StartsWith("return", StringComparison.Ordinal))
        {
            throw new InvalidDataException("目标 custom.dat 不是可合并的 Lua 表。");
        }

        var separator = payload[..tableEnd].TrimEnd().EndsWith('{') ? string.Empty : ",";
        return payload.Insert(tableEnd, $"{separator}{MacroMarker}{macroValue}}}");
    }

    internal static IReadOnlyList<GameMacroEntry> ParseMacroEntries(string luaValue)
    {
        ValidateMacroValue(luaValue);
        if (luaValue.Trim() == "{}")
        {
            return Array.Empty<GameMacroEntry>();
        }

        var result = new List<GameMacroEntry>();
        var outerEnd = FindValueEnd(luaValue, 0);
        var index = 1;
        while (index < outerEnd - 1)
        {
            if (char.IsWhiteSpace(luaValue[index]) || luaValue[index] == ',')
            {
                index++;
                continue;
            }

            if (luaValue[index] != '{')
            {
                index++;
                continue;
            }

            var entryEnd = FindValueEnd(luaValue, index);
            var rawEntry = luaValue[index..entryEnd];
            var command = ExtractStringField(rawEntry, "szMacro");
            var name = ExtractStringField(rawEntry, "szName");
            if (!string.IsNullOrWhiteSpace(command) || !string.IsNullOrWhiteSpace(name))
            {
                result.Add(new GameMacroEntry(
                    result.Count + 1,
                    name,
                    ExtractStringField(rawEntry, "szDesc"),
                    command,
                    ExtractIcon(rawEntry),
                    rawEntry));
            }

            index = entryEnd;
        }

        return result;
    }

    internal static string BuildMacroValue(IEnumerable<GameMacroEntry> entries)
    {
        var blocks = entries
            .Select((entry, index) => UpsertMacroFields(entry.RawEntry, entry with { Index = index + 1 }))
            .ToArray();
        return "{" + string.Join(",", blocks) + "}";
    }

    private static void ValidateMacroValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] != '{' || FindValueEnd(value, 0) != value.Length)
        {
            throw new InvalidDataException("宏快照不是完整的 Lua 表。");
        }
    }

    private static int ExtractIcon(string rawEntry)
    {
        var match = IconPattern.Match(rawEntry);
        return match.Success && int.TryParse(match.Groups["icon"].Value, out var icon) ? icon : 0;
    }

    private static string ExtractStringField(string rawEntry, string fieldName)
    {
        var marker = fieldName + "=";
        var markerIndex = rawEntry.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return string.Empty;
        }

        var index = markerIndex + marker.Length;
        while (index < rawEntry.Length && char.IsWhiteSpace(rawEntry[index]))
        {
            index++;
        }

        if (index >= rawEntry.Length || rawEntry[index] != '"')
        {
            return string.Empty;
        }

        index++;
        var builder = new StringBuilder();
        var escaped = false;
        for (; index < rawEntry.Length; index++)
        {
            var character = rawEntry[index];
            if (escaped)
            {
                builder.Append(character switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => character
                });
                escaped = false;
                continue;
            }

            if (character == '\\')
            {
                escaped = true;
                continue;
            }

            if (character == '"')
            {
                return builder.ToString();
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    private static string UpsertMacroFields(string rawEntry, GameMacroEntry entry)
    {
        var text = string.IsNullOrWhiteSpace(rawEntry) || rawEntry.Trim()[0] != '{'
            ? "{}"
            : rawEntry.Trim();
        text = UpsertStringField(text, "szName", entry.Name);
        text = UpsertNumericField(text, "nIcon", entry.Icon);
        text = UpsertStringField(text, "szDesc", entry.Description);
        text = UpsertStringField(text, "szMacro", entry.Command);
        ValidateMacroValue(text);
        return text;
    }

    private static string UpsertStringField(string rawEntry, string fieldName, string value) =>
        UpsertField(rawEntry, fieldName, $"\"{EscapeLuaString(value)}\"");

    private static string UpsertNumericField(string rawEntry, string fieldName, int value) =>
        UpsertField(rawEntry, fieldName, Math.Max(value, 0).ToString());

    private static string UpsertField(string rawEntry, string fieldName, string value)
    {
        var fieldStart = FindFieldStart(rawEntry, fieldName);
        if (fieldStart >= 0)
        {
            var valueStart = rawEntry.IndexOf('=', fieldStart) + 1;
            var valueEnd = FindFieldValueEnd(rawEntry, valueStart);
            return rawEntry[..valueStart] + value + rawEntry[valueEnd..];
        }

        var insertAt = rawEntry.LastIndexOf('}');
        if (insertAt < 0)
        {
            throw new InvalidDataException("宏条目不是完整的 Lua 表。");
        }

        var separator = rawEntry[..insertAt].TrimEnd().EndsWith('{') ? string.Empty : ",";
        return rawEntry.Insert(insertAt, $"{separator}{fieldName}={value}");
    }

    private static int FindFieldStart(string rawEntry, string fieldName)
    {
        var index = 0;
        while (index < rawEntry.Length)
        {
            var found = rawEntry.IndexOf(fieldName, index, StringComparison.Ordinal);
            if (found < 0)
            {
                return -1;
            }

            var before = found == 0 ? '\0' : rawEntry[found - 1];
            var after = found + fieldName.Length >= rawEntry.Length ? '\0' : rawEntry[found + fieldName.Length];
            if ((found == 0 || !IsIdentifierCharacter(before))
                && !IsIdentifierCharacter(after)
                && rawEntry.IndexOf('=', found) >= 0)
            {
                return found;
            }

            index = found + fieldName.Length;
        }

        return -1;
    }

    private static int FindFieldValueEnd(string rawEntry, int valueStart)
    {
        var index = valueStart;
        while (index < rawEntry.Length && char.IsWhiteSpace(rawEntry[index]))
        {
            index++;
        }

        if (index >= rawEntry.Length)
        {
            return index;
        }

        if (rawEntry[index] == '"')
        {
            index++;
            var escaped = false;
            for (; index < rawEntry.Length; index++)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (rawEntry[index] == '\\')
                {
                    escaped = true;
                }
                else if (rawEntry[index] == '"')
                {
                    return index + 1;
                }
            }

            return rawEntry.Length;
        }

        while (index < rawEntry.Length && rawEntry[index] != ',' && rawEntry[index] != '}')
        {
            index++;
        }

        return index;
    }

    private static bool IsIdentifierCharacter(char character) =>
        char.IsLetterOrDigit(character) || character == '_';

    private static string EscapeLuaString(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");

    private static int FindValueEnd(string text, int start)
    {
        if (start >= text.Length || text[start] != '{')
        {
            throw new InvalidDataException("宏数据缺少 Lua 表起始符。");
        }

        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var index = start; index < text.Length; index++)
        {
            var character = text[index];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (character == '"')
            {
                inString = true;
            }
            else if (character == '{')
            {
                depth++;
            }
            else if (character == '}' && --depth == 0)
            {
                return index + 1;
            }
        }

        throw new InvalidDataException("宏数据的 Lua 表未闭合。");
    }
}
