using System;
using System.Collections.Generic;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Views;

namespace JX3ConfigSwitcher.Services;

public interface IBackupProfileHostApi
{
    string? RequestCreateProfileName(IReadOnlyList<ProfileRecord> existingProfiles);

    void OnProfileCreated(ProfileRecord profile);

    IReadOnlySet<string> GetOwnedCharacterKeys(string profileName);

    IReadOnlyList<string> GetHostProfileNames();

    void UpsertScannedCharacters(IReadOnlyList<CharacterConfig> characters);

    IReadOnlySet<string> GetArchivedCharacterKeys();

    IReadOnlyList<BackupHostAccountRecord> GetHostAccounts(bool includeArchived);

    IReadOnlyList<BackupHostRoleRecord> GetHostRoles(bool includeArchived);

    void AssignAccountToProfile(string account, string? profileName);

    void AssignRolesToProfile(IReadOnlyList<string> characterKeys, string? profileName);

    void ResetRolesToAccount(IReadOnlyList<string> characterKeys);

    void SetRoleArchived(string characterKey, bool isArchived);

    void DeleteRole(string characterKey);
}

public sealed record BackupHostAccountRecord(
    string Account,
    string? ProfileName,
    int RoleCount,
    int ArchivedCount);

public sealed record BackupHostRoleRecord(
    string CharacterKey,
    string Account,
    string Server,
    string CharacterName,
    string? Sect,
    string? Kungfu,
    int? EquipmentScore,
    string? ProfileName,
    bool IsArchived,
    bool HasProfileOverride);

public sealed class DialogBackupProfileHostApi : IBackupProfileHostApi
{
    public string? RequestCreateProfileName(IReadOnlyList<ProfileRecord> existingProfiles)
    {
        return InputDialog.Ask("新建 Profile", "输入用户名称，例如：我、她、朋友A", "");
    }

    public void OnProfileCreated(ProfileRecord profile)
    {
    }

    public IReadOnlySet<string> GetOwnedCharacterKeys(string profileName)
    {
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> GetHostProfileNames()
    {
        return Array.Empty<string>();
    }

    public void UpsertScannedCharacters(IReadOnlyList<CharacterConfig> characters)
    {
    }

    public IReadOnlySet<string> GetArchivedCharacterKeys()
    {
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<BackupHostAccountRecord> GetHostAccounts(bool includeArchived)
    {
        return Array.Empty<BackupHostAccountRecord>();
    }

    public IReadOnlyList<BackupHostRoleRecord> GetHostRoles(bool includeArchived)
    {
        return Array.Empty<BackupHostRoleRecord>();
    }

    public void AssignAccountToProfile(string account, string? profileName)
    {
    }

    public void AssignRolesToProfile(IReadOnlyList<string> characterKeys, string? profileName)
    {
    }

    public void ResetRolesToAccount(IReadOnlyList<string> characterKeys)
    {
    }

    public void SetRoleArchived(string characterKey, bool isArchived)
    {
    }

    public void DeleteRole(string characterKey)
    {
    }
}
