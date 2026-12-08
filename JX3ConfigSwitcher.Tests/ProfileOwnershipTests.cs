using JX3ConfigSwitcher.Models;
using JX3ConfigSwitcher.Profiles;

namespace JX3ConfigSwitcher.Tests;

public sealed class ProfileOwnershipTests
{
    [Fact]
    public void AccountAssignment_ReplacesActiveRoleOverride()
    {
        using var temp = new TemporaryDirectory();
        var store = new ShellProfileStore(temp.Path);
        var firstProfile = Assert.Single(store.GetProfiles());
        var secondProfile = store.CreateProfile("第二个用户");
        var firstRole = Character("account", "角色一");
        var secondRole = Character("account", "角色二");

        store.AssignAccount("account", firstProfile.Id);
        store.UpsertRole(firstRole);
        store.UpsertRole(secondRole);
        store.AssignRole(secondRole.Key, secondProfile.Id);
        store.AssignAccount("account", null);

        var assignments = store.GetAssignments().ToDictionary(item => item.CharacterKey);
        Assert.Null(assignments[firstRole.Key].ProfileId);
        Assert.False(assignments[firstRole.Key].HasProfileOverride);
        Assert.Null(assignments[secondRole.Key].ProfileId);
        Assert.False(assignments[secondRole.Key].HasProfileOverride);
    }

    [Fact]
    public void ResetRoleToAccount_RemovesOverrideAndUsesCurrentDefault()
    {
        using var temp = new TemporaryDirectory();
        var store = new ShellProfileStore(temp.Path);
        var accountProfile = Assert.Single(store.GetProfiles());
        var overrideProfile = store.CreateProfile("角色专属");
        var role = Character("account", "角色");

        store.AssignAccount("account", accountProfile.Id);
        store.UpsertRole(role);
        store.AssignRole(role.Key, overrideProfile.Id);
        store.ResetRoleToAccount(role.Key);

        var assignment = Assert.Single(store.GetAssignments());
        Assert.Equal(accountProfile.Id, assignment.ProfileId);
        Assert.False(assignment.HasProfileOverride);
    }

    [Fact]
    public void ArchiveAndRestore_PreserveRoleOwnership()
    {
        using var temp = new TemporaryDirectory();
        var store = new ShellProfileStore(temp.Path);
        var profile = Assert.Single(store.GetProfiles());
        var role = Character("account", "角色");
        store.UpsertRole(role);
        store.AssignRole(role.Key, profile.Id);

        store.SetRoleArchived(role.Key, true);
        store.SetRoleArchived(role.Key, false);

        var assignment = Assert.Single(store.GetAssignments());
        Assert.Equal(profile.Id, assignment.ProfileId);
        Assert.False(assignment.IsArchived);
        Assert.True(assignment.HasProfileOverride);
    }

    [Fact]
    public void ArchivedRole_IsNotChangedByAccountAssignment()
    {
        using var temp = new TemporaryDirectory();
        var store = new ShellProfileStore(temp.Path);
        var originalProfile = Assert.Single(store.GetProfiles());
        var newAccountProfile = store.CreateProfile("账号新归属");
        var role = Character("account", "角色");
        store.UpsertRole(role);
        store.AssignRole(role.Key, originalProfile.Id);
        store.SetRoleArchived(role.Key, true);

        store.AssignAccount("account", newAccountProfile.Id);
        store.SetRoleArchived(role.Key, false);

        var assignment = Assert.Single(store.GetAssignments());
        Assert.Equal(originalProfile.Id, assignment.ProfileId);
        Assert.False(assignment.IsArchived);
    }

    private static CharacterConfig Character(string account, string name) =>
        new(account, "电信区/斗转星移", name, $"C:\\game\\{name}", Array.Empty<string>());

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"jx3-ownership-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { }
        }
    }
}
