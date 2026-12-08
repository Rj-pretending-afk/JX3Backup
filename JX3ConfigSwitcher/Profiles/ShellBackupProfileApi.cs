using System;
using System.Collections.Generic;
using System.Linq;
using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Services;
using JX3ConfigSwitcher.Views;

namespace JX3ConfigSwitcher.Profiles;

/// <summary>把备份器(ProfileRepository)与主壳的 ShellProfileStore 桥接：备份器按 Name/CharacterKey
/// 通过这个 host api 读写壳这边的 profile/角色分配（账本与备份共用同一套 profile）。</summary>

    public sealed class ShellBackupProfileApi : IBackupProfileHostApi
    {
        private readonly ShellProfileStore _profileStore;

        public ShellBackupProfileApi(ShellProfileStore profileStore)
        {
            _profileStore = profileStore;
        }

        public string? RequestCreateProfileName(IReadOnlyList<ProfileRecord> existingProfiles)
        {
            var name = InputDialog.Ask("新建主壳 Profile", "输入用户名称。这个 profile 会同时写入主壳，用于角色分配和备份筛选。", "");
            if (!string.IsNullOrWhiteSpace(name)
                && !_profileStore.GetProfiles().Any(profile => string.Equals(profile.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                _profileStore.CreateProfile(name);
            }

            return name;
        }

        public void OnProfileCreated(ProfileRecord profile)
        {
        }

        public IReadOnlySet<string> GetOwnedCharacterKeys(string profileName)
        {
            return _profileStore.GetCharacterKeysForProfileName(profileName);
        }

        public IReadOnlyList<string> GetHostProfileNames()
        {
            return _profileStore.GetProfiles().Select(profile => profile.Name).ToList();
        }

        public void UpsertScannedCharacters(IReadOnlyList<CharacterConfig> characters)
        {
            foreach (var character in characters)
            {
                _profileStore.UpsertRole(character);
            }
        }

        public IReadOnlySet<string> GetArchivedCharacterKeys()
        {
            return _profileStore.GetAssignments()
                .Where(item => item.IsArchived)
                .Select(item => item.CharacterKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        public IReadOnlyList<BackupHostAccountRecord> GetHostAccounts(bool includeArchived)
        {
            var profiles = _profileStore.GetProfiles().ToDictionary(profile => profile.Id);
            return _profileStore.GetAccountAssignments()
                .Select(account =>
                {
                    profiles.TryGetValue(account.ProfileId ?? -1, out var profile);
                    var roleCount = includeArchived
                        ? account.RoleCount
                        : Math.Max(0, account.RoleCount - account.ArchivedCount);
                    return new BackupHostAccountRecord(account.Account, profile?.Name, roleCount, account.ArchivedCount);
                })
                .Where(account => includeArchived || account.RoleCount > 0)
                .ToList();
        }

        public IReadOnlyList<BackupHostRoleRecord> GetHostRoles(bool includeArchived)
        {
            var profiles = _profileStore.GetProfiles().ToDictionary(profile => profile.Id);
            return _profileStore.GetAssignments()
                .Where(role => includeArchived || !role.IsArchived)
                .Select(role =>
                {
                    profiles.TryGetValue(role.ProfileId ?? -1, out var profile);
                    return new BackupHostRoleRecord(
                        role.CharacterKey,
                        role.Account,
                        role.Server,
                        role.CharacterName,
                        role.Sect,
                        role.Kungfu,
                        role.EquipmentScore,
                        profile?.Name,
                        role.IsArchived,
                        role.HasProfileOverride);
                })
                .ToList();
        }

        public void AssignAccountToProfile(string account, string? profileName)
        {
            var profile = string.IsNullOrWhiteSpace(profileName)
                ? null
                : _profileStore.GetProfiles().FirstOrDefault(item => string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
            _profileStore.AssignAccount(account, profile?.Id);
        }

        public void AssignRolesToProfile(IReadOnlyList<string> characterKeys, string? profileName)
        {
            var profile = string.IsNullOrWhiteSpace(profileName)
                ? null
                : _profileStore.GetProfiles().FirstOrDefault(item => string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
            foreach (var characterKey in characterKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                _profileStore.AssignRole(characterKey, profile?.Id);
            }
        }

        public void ResetRolesToAccount(IReadOnlyList<string> characterKeys)
        {
            foreach (var characterKey in characterKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                _profileStore.ResetRoleToAccount(characterKey);
            }
        }

        public void SetRoleArchived(string characterKey, bool isArchived)
        {
            _profileStore.SetRoleArchived(characterKey, isArchived);
        }

        public void DeleteRole(string characterKey)
        {
            _profileStore.DeleteRole(characterKey);
        }
}
