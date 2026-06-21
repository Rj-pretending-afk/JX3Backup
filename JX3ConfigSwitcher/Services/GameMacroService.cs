using System;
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
    private static readonly Encoding PayloadEncoding = Encoding.Latin1;
    private static readonly Regex MacroCountPattern = new(@"\bszMacro\s*=", RegexOptions.Compiled);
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
            Convert.ToBase64String(PayloadEncoding.GetBytes(luaValue)),
            MacroCountPattern.Matches(luaValue).Count);
    }

    public void RestoreToCharacter(string characterPath, GameMacroSnapshot snapshot)
    {
        var path = Path.Combine(characterPath, CustomFileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("目标角色缺少 custom.dat，请先登录该角色生成配置。", path);
        }

        var macroValue = PayloadEncoding.GetString(Convert.FromBase64String(snapshot.LuaValueBase64));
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

    private static void ValidateMacroValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] != '{' || FindValueEnd(value, 0) != value.Length)
        {
            throw new InvalidDataException("宏快照不是完整的 Lua 表。");
        }
    }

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
