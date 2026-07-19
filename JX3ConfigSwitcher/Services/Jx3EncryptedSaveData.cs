using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JX3ConfigSwitcher.Services;

public sealed record Jx3SaveDataFlags(bool HasCrc, bool IsCompressed);

/// <summary>Decrypts the AES wrapper used by encrypted JX3 SaveData files.</summary>
public sealed class Jx3EncryptedSaveData
{
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("2RSDGFGDSGH34SFS");

    public byte[] Decrypt(byte[] encrypted, string pluginKey)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        ArgumentNullException.ThrowIfNull(pluginKey);
        if (encrypted.Length < 17 || encrypted.Length % 16 != 1)
        {
            throw new InvalidDataException("加密 JX3 数据长度必须为 16n+1，且至少包含一个 AES 块。");
        }

        var paddingLength = encrypted[^1];
        var cipherLength = encrypted.Length - 1;
        if (paddingLength > 15 || paddingLength > cipherLength)
        {
            throw new InvalidDataException($"加密 JX3 数据的末尾裁剪长度无效：{paddingLength}。");
        }

        var derived = DeriveKey(pluginKey);
        using var aes = Aes.Create();
        aes.KeySize = 128;
        aes.BlockSize = 128;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        aes.Key = derived;
        aes.IV = derived;
        using var decryptor = aes.CreateDecryptor();
        var padded = decryptor.TransformFinalBlock(encrypted, 0, cipherLength);
        return padded.AsSpan(0, padded.Length - paddingLength).ToArray();
    }

    public static bool TryReadSaveDataFlags(ReadOnlySpan<byte> decrypted, out Jx3SaveDataFlags? flags)
    {
        flags = null;
        if (decrypted.Length < 4 || decrypted[2] != (byte)'D' || decrypted[3] != (byte)'K')
        {
            return false;
        }

        var hasCrc = decrypted[0] switch
        {
            (byte)'C' => true,
            (byte)'N' => false,
            _ => (bool?)null
        };
        var compressed = decrypted[1] switch
        {
            (byte)'F' => true,
            (byte)'N' => false,
            _ => (bool?)null
        };
        if (hasCrc is null || compressed is null)
        {
            return false;
        }

        flags = new Jx3SaveDataFlags(hasCrc.Value, compressed.Value);
        return true;
    }

    private static byte[] DeriveKey(string pluginKey)
    {
        var keyBytes = Encoding.UTF8.GetBytes(pluginKey);
        var usedLength = Math.Min(keyBytes.Length, 240);
        var material = new byte[usedLength + Salt.Length];
        keyBytes.AsSpan(0, usedLength).CopyTo(material);
        Salt.CopyTo(material, usedLength);
        return MD5.HashData(material);
    }
}
