using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace JX3ConfigSwitcher.Services;

public sealed record TotalDataFileManifest(string Path, long Length, string Sha256);
public sealed record TotalDataManifest(
    int SchemaVersion,
    string AppVersion,
    DateTime CreatedAtUtc,
    IReadOnlyList<TotalDataFileManifest> Files);
public sealed record TotalDataInspection(bool IsValid, TotalDataManifest? Manifest, IReadOnlyList<string> Errors);
public sealed record TotalDataProgress(string Stage, int CompletedFiles, int TotalFiles, long CompletedBytes, long TotalBytes);
public sealed record PendingTotalImport(string StagingDirectory, DateTime CreatedAtUtc, string SourceName);

public sealed class TotalDataBackupService
{
    public const int CurrentSchemaVersion = 1;
    private const string ManifestName = "manifest.json";
    private const string PendingMarkerName = "pending-total-import.json";
    private const string PendingDirectoryName = ".pending-total-import";
    private readonly PortablePaths _paths;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public TotalDataBackupService(PortablePaths paths)
    {
        _paths = paths;
    }

    public TotalDataManifest Export(string destinationPath, IProgress<TotalDataProgress>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("导出路径不能为空。", nameof(destinationPath));
        _paths.EnsureCreated();
        var destination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var staging = Path.Combine(Path.GetTempPath(), "JX3BackupSwitcherTotalExport", Guid.NewGuid().ToString("N"));
        var stagedData = Path.Combine(staging, "data");
        Directory.CreateDirectory(stagedData);
        try
        {
            var sources = EnumeratePortableDataFiles().ToList();
            var totalBytes = sources.Sum(item => item.Length);
            long completedBytes = 0;
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var relative = Path.GetRelativePath(_paths.DataDirectory, source.FullName);
                var target = Path.Combine(stagedData, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (IsLiveDatabase(relative))
                    SnapshotSqlite(source.FullName, target);
                else
                    File.Copy(source.FullName, target, true);
                completedBytes += source.Length;
                progress?.Report(new TotalDataProgress("正在收集数据", index + 1, sources.Count, completedBytes, totalBytes));
            }

            var files = Directory.EnumerateFiles(stagedData, "*", SearchOption.AllDirectories)
                .Select(path => new TotalDataFileManifest(
                    NormalizeEntryPath(Path.Combine("data", Path.GetRelativePath(stagedData, path))),
                    new FileInfo(path).Length,
                    ComputeSha256(path)))
                .OrderBy(item => item.Path, StringComparer.Ordinal)
                .ToList();
            var manifest = new TotalDataManifest(
                CurrentSchemaVersion,
                Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0",
                DateTime.UtcNow,
                files);

            var temporaryArchive = destination + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var archive = ZipFile.Open(temporaryArchive, ZipArchiveMode.Create))
                {
                    var manifestEntry = archive.CreateEntry(ManifestName, CompressionLevel.Optimal);
                    using (var stream = manifestEntry.Open()) JsonSerializer.Serialize(stream, manifest, _jsonOptions);
                    for (var index = 0; index < files.Count; index++)
                    {
                        var item = files[index];
                        var source = Path.Combine(staging, item.Path.Replace('/', Path.DirectorySeparatorChar));
                        archive.CreateEntryFromFile(source, item.Path, CompressionLevel.Optimal);
                        progress?.Report(new TotalDataProgress("正在写入数据包", index + 1, files.Count,
                            files.Take(index + 1).Sum(file => file.Length), files.Sum(file => file.Length)));
                    }
                }
                File.Move(temporaryArchive, destination, true);
            }
            finally
            {
                if (File.Exists(temporaryArchive)) File.Delete(temporaryArchive);
            }
            return manifest;
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    public TotalDataInspection Inspect(string packagePath)
    {
        var errors = new List<string>();
        if (!File.Exists(packagePath)) return new TotalDataInspection(false, null, ["文件不存在。"]) ;
        try
        {
            using var archive = ZipFile.OpenRead(packagePath);
            var entries = archive.Entries.ToDictionary(entry => NormalizeEntryPath(entry.FullName), StringComparer.OrdinalIgnoreCase);
            if (!entries.TryGetValue(ManifestName, out var manifestEntry))
                return new TotalDataInspection(false, null, ["数据包缺少 manifest.json。"]);
            TotalDataManifest? manifest;
            using (var stream = manifestEntry.Open()) manifest = JsonSerializer.Deserialize<TotalDataManifest>(stream, _jsonOptions);
            if (manifest is null) return new TotalDataInspection(false, null, ["manifest.json 无法解析。"]);
            if (manifest.SchemaVersion <= 0 || manifest.SchemaVersion > CurrentSchemaVersion)
                errors.Add($"不支持的数据包版本：{manifest.SchemaVersion}。");
            if (manifest.Files.Count == 0) errors.Add("数据包没有可导入文件。");
            foreach (var required in new[] { "data/app.db", "data/couchpotato.db" })
            {
                if (!manifest.Files.Any(item => string.Equals(NormalizeEntryPath(item.Path), required, StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"总数据包缺少核心数据库：{required}");
            }
            var duplicatePaths = manifest.Files.GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key);
            errors.AddRange(duplicatePaths.Select(path => $"清单包含重复路径：{path}"));
            foreach (var file in manifest.Files)
            {
                if (!IsSafePayloadPath(file.Path))
                {
                    errors.Add($"清单包含不安全路径：{file.Path}");
                    continue;
                }
                if (!entries.TryGetValue(NormalizeEntryPath(file.Path), out var entry))
                {
                    errors.Add($"数据包缺少文件：{file.Path}");
                    continue;
                }
                if (entry.Length != file.Length) errors.Add($"文件长度不匹配：{file.Path}");
                using var stream = entry.Open();
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase)) errors.Add($"SHA-256 校验失败：{file.Path}");
            }
            return new TotalDataInspection(errors.Count == 0, manifest, errors);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or ArgumentException)
        {
            errors.Add($"无法读取数据包：{ex.Message}");
            return new TotalDataInspection(false, null, errors);
        }
    }

    public PendingTotalImport StageImport(string packagePath)
    {
        var inspection = Inspect(packagePath);
        if (!inspection.IsValid || inspection.Manifest is null)
            throw new InvalidDataException(string.Join(Environment.NewLine, inspection.Errors));

        var pendingRoot = Path.Combine(_paths.BaseDirectory, PendingDirectoryName);
        Directory.CreateDirectory(pendingRoot);
        var staging = Path.Combine(pendingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = ZipFile.OpenRead(packagePath);
            var entries = archive.Entries.ToDictionary(entry => NormalizeEntryPath(entry.FullName), StringComparer.OrdinalIgnoreCase);
            foreach (var file in inspection.Manifest.Files)
            {
                var entry = entries[NormalizeEntryPath(file.Path)];
                var target = Path.GetFullPath(Path.Combine(staging, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(Path.GetFullPath(staging) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"拒绝解压不安全路径：{file.Path}");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
            }
            File.WriteAllText(Path.Combine(staging, ManifestName), JsonSerializer.Serialize(inspection.Manifest, _jsonOptions));
            var pending = new PendingTotalImport(staging, DateTime.UtcNow, Path.GetFileName(packagePath));
            File.WriteAllText(Path.Combine(_paths.BaseDirectory, PendingMarkerName), JsonSerializer.Serialize(pending, _jsonOptions));
            return pending;
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    public static string? ApplyPendingImportIfPresent(string? baseDirectory = null)
    {
        var root = Path.GetFullPath(baseDirectory ?? AppContext.BaseDirectory);
        var markerPath = Path.Combine(root, PendingMarkerName);
        if (!File.Exists(markerPath)) return null;
        var pending = JsonSerializer.Deserialize<PendingTotalImport>(File.ReadAllText(markerPath))
            ?? throw new InvalidDataException("待导入标记无法解析。");
        var allowedRoot = Path.GetFullPath(Path.Combine(root, PendingDirectoryName)) + Path.DirectorySeparatorChar;
        var staging = Path.GetFullPath(pending.StagingDirectory);
        if (!staging.StartsWith(allowedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("待导入目录不在允许范围内。");
        var importedData = Path.Combine(staging, "data");
        if (!Directory.Exists(importedData)) throw new InvalidDataException("待导入数据目录不存在。");
        ValidateStagedImport(staging);

        var currentData = Path.Combine(root, "data");
        var rollback = Path.Combine(root, $"data-pre-import-{DateTime.Now:yyyyMMdd-HHmmss}");
        try
        {
            if (Directory.Exists(currentData)) Directory.Move(currentData, rollback);
            Directory.Move(importedData, currentData);
            File.Delete(markerPath);
            TryDeleteDirectory(staging);
            return rollback;
        }
        catch
        {
            if (!Directory.Exists(currentData) && Directory.Exists(rollback)) Directory.Move(rollback, currentData);
            throw;
        }
    }

    private IEnumerable<FileInfo> EnumeratePortableDataFiles()
    {
        if (!Directory.Exists(_paths.DataDirectory)) yield break;
        foreach (var path in Directory.EnumerateFiles(_paths.DataDirectory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(_paths.DataDirectory, path);
            var first = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (first.Equals("logs", StringComparison.OrdinalIgnoreCase)
                || first.Equals(PendingDirectoryName, StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                continue;
            yield return new FileInfo(path);
        }
    }

    private static bool IsLiveDatabase(string relative) =>
        relative.Equals("app.db", StringComparison.OrdinalIgnoreCase)
        || relative.Equals("couchpotato.db", StringComparison.OrdinalIgnoreCase);

    private static void SnapshotSqlite(string sourcePath, string destinationPath)
    {
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        using var destination = new SqliteConnection($"Data Source={destinationPath};Pooling=False");
        source.Open();
        destination.Open();
        source.BackupDatabase(destination);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string NormalizeEntryPath(string value) => value.Replace('\\', '/').TrimStart('/');

    private static bool IsSafePayloadPath(string value)
    {
        var normalized = NormalizeEntryPath(value);
        return normalized.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
            && !normalized.Contains("../", StringComparison.Ordinal)
            && !Path.IsPathRooted(normalized)
            && normalized.Length < 512;
    }

    private static void ValidateStagedImport(string staging)
    {
        var manifestPath = Path.Combine(staging, ManifestName);
        if (!File.Exists(manifestPath)) throw new InvalidDataException("待导入目录缺少 manifest.json。");
        var manifest = JsonSerializer.Deserialize<TotalDataManifest>(File.ReadAllText(manifestPath))
            ?? throw new InvalidDataException("待导入 manifest 无法解析。");
        foreach (var file in manifest.Files)
        {
            if (!IsSafePayloadPath(file.Path)) throw new InvalidDataException($"待导入清单包含不安全路径：{file.Path}");
            var path = Path.GetFullPath(Path.Combine(staging, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!File.Exists(path)) throw new InvalidDataException($"待导入文件不存在：{file.Path}");
            var info = new FileInfo(path);
            if (info.Length != file.Length || !string.Equals(ComputeSha256(path), file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"待导入文件校验失败：{file.Path}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch { }
    }
}
