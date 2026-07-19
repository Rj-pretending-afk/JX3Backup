using System;
using System.Collections.Generic;
using System.IO;

namespace JX3ConfigSwitcher.Services;

public abstract record MingYiLuaValue;

public sealed record MingYiLuaString(string Value) : MingYiLuaValue;

public sealed record MingYiLuaNumber(double Value) : MingYiLuaValue;

public sealed record MingYiLuaBoolean(bool Value) : MingYiLuaValue;

public sealed record MingYiLuaTable(IReadOnlyList<MingYiLuaTableEntry> Entries) : MingYiLuaValue
{
    public MingYiLuaValue? FindStringKey(string key)
    {
        foreach (var entry in Entries)
        {
            if (entry.Key is MingYiLuaString stringKey
                && string.Equals(stringKey.Value, key, StringComparison.Ordinal))
            {
                return entry.Value;
            }
        }

        return null;
    }
}

public sealed record MingYiLuaTableEntry(MingYiLuaValue Key, MingYiLuaValue Value);

/// <summary>Reads the compact Lua-value encoding used by MingYi SQLite BLOB columns.</summary>
public sealed class MingYiLuaValueReader
{
    public MingYiLuaValue Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var cursor = new Cursor(bytes);
        var value = ReadValue(cursor);
        if (!cursor.End)
        {
            throw new InvalidDataException($"茗伊 Lua 值末尾存在 {cursor.Remaining} 个未解析字节。");
        }

        return value;
    }

    private static MingYiLuaValue ReadValue(Cursor cursor)
    {
        var tag = cursor.ReadByte();
        return tag switch
        {
            (byte)'s' => new MingYiLuaString(ChineseTextEncoding.Decode(cursor.ReadBytes(cursor.ReadUInt16()))),
            (byte)'n' => new MingYiLuaNumber(cursor.ReadDouble()),
            (byte)'b' => new MingYiLuaBoolean(cursor.ReadInt32() != 0),
            (byte)'t' => ReadTable(cursor),
            _ => throw new InvalidDataException($"未知的茗伊 Lua 值类型 0x{tag:X2}（偏移 {cursor.Position - 1}）。")
        };
    }

    private static MingYiLuaTable ReadTable(Cursor cursor)
    {
        var count = cursor.ReadUInt16();
        var entries = new List<MingYiLuaTableEntry>(count);
        for (var index = 0; index < count; index++)
        {
            entries.Add(new MingYiLuaTableEntry(ReadValue(cursor), ReadValue(cursor)));
        }

        return new MingYiLuaTable(entries);
    }

    private sealed class Cursor
    {
        private readonly byte[] _bytes;

        public Cursor(byte[] bytes)
        {
            _bytes = bytes;
        }

        public int Position { get; private set; }

        public int Remaining => _bytes.Length - Position;

        public bool End => Position == _bytes.Length;

        public byte ReadByte()
        {
            EnsureAvailable(1);
            return _bytes[Position++];
        }

        public ushort ReadUInt16()
        {
            EnsureAvailable(sizeof(ushort));
            var value = BitConverter.ToUInt16(_bytes, Position);
            Position += sizeof(ushort);
            return value;
        }

        public int ReadInt32()
        {
            EnsureAvailable(sizeof(int));
            var value = BitConverter.ToInt32(_bytes, Position);
            Position += sizeof(int);
            return value;
        }

        public double ReadDouble()
        {
            EnsureAvailable(sizeof(double));
            var value = BitConverter.ToDouble(_bytes, Position);
            Position += sizeof(double);
            return value;
        }

        public byte[] ReadBytes(int count)
        {
            EnsureAvailable(count);
            var value = _bytes.AsSpan(Position, count).ToArray();
            Position += count;
            return value;
        }

        private void EnsureAvailable(int count)
        {
            if (count < 0 || count > Remaining)
            {
                throw new InvalidDataException($"茗伊 Lua 值在偏移 {Position} 处被截断，需要 {count} 字节，剩余 {Remaining} 字节。");
            }
        }
    }
}
