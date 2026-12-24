using System.Security.AccessControl;
using System.Security.Principal;
using HiveMind.Core.Storage;
using HiveMind.Interop.Platform;
using HiveMind.Testing;
using HiveMind.TestKit;

namespace HiveMind.Interop.Tests.Platform;

public sealed class PortableDataFolderTests
{
    private const string AuthenticatedUsers = "S-1-5-11";
    private const string LocalSystem = "S-1-5-18";
    private const string Administrators = "S-1-5-32-544";

    private const InheritanceFlags ToEverythingInside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    [Fact]
    public void Secure_NewFolder_IsCreatedLockedToTheUserSystemAndAdministrators()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);

        Assert.Equal(DataRootFallback.None, PortableDataFolder.Secure(folder, UserSid()));

        var security = new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access);
        Assert.True(security.AreAccessRulesProtected);
        var rules = Rules(security);
        Assert.All(rules, rule =>
        {
            Assert.False(rule.IsInherited);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
            Assert.Equal(ToEverythingInside, rule.InheritanceFlags);
            Assert.Equal(PropagationFlags.None, rule.PropagationFlags);
        });
        string[] expected = [UserSid(), LocalSystem, Administrators];
        Assert.Equal(expected.Order(), rules.Select(rule => rule.IdentityReference.Value).Order());
    }

    [Fact]
    public void Secure_ExistingFolderThatInheritsAGrantToOthers_IsLockedDown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        var parent = Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        var shared = parent.GetAccessControl(AccessControlSections.Access);
        shared.AddAccessRule(GrantToOthers(ToEverythingInside));
        parent.SetAccessControl(shared);
        Directory.CreateDirectory(folder);
        var file = new FileInfo(Path.Combine(folder, "settings.json"));
        File.WriteAllText(file.FullName, "{}");
        Assert.Contains(AuthenticatedUsers, Trustees(new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access)));
        Assert.Contains(AuthenticatedUsers, Trustees(file.GetAccessControl(AccessControlSections.Access)));

        Assert.Equal(DataRootFallback.None, PortableDataFolder.Secure(folder, UserSid()));

        Assert.DoesNotContain(AuthenticatedUsers, Trustees(new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access)));
        Assert.DoesNotContain(AuthenticatedUsers, Trustees(file.GetAccessControl(AccessControlSections.Access)));
        Assert.Equal("{}", File.ReadAllText(file.FullName));
    }

    [Fact]
    public void Secure_FolderIsAJunction_IsRefused_AndItsTargetIsUntouched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        var target = Directory.CreateDirectory(Path.Combine(dir.Path, "target")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        Junctions.Create(folder, target);
        try
        {
            var before = Sddl(target);
            Assert.Equal(DataRootFallback.PortableFolderNotProtected, PortableDataFolder.Secure(folder, UserSid()));
            Assert.Equal(before, Sddl(target));
        }
        finally
        {
            // Not recursive: this removes the link and leaves its target alone.
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void Secure_ExistingFolderHoldsAJunction_IsRefused_AndItsTargetIsUntouched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        var target = Directory.CreateDirectory(Path.Combine(dir.Path, "target")).FullName;
        var junction = Path.Combine(folder, "journal", "link");
        Directory.CreateDirectory(Path.GetDirectoryName(junction)!);
        Junctions.Create(junction, target);
        try
        {
            File.SetAttributes(junction, File.GetAttributes(junction) | FileAttributes.Hidden);
            var before = Sddl(target);
            Assert.Equal(DataRootFallback.PortableFolderNotProtected, PortableDataFolder.Secure(folder, UserSid()));
            Assert.Equal(before, Sddl(target));
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    [Fact]
    public void Secure_ExistingFolderHoldsAFileGrantedToOthers_IsRefused()
    {
        // A rule set on the file itself survives the lock, and others could still open it by its path.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        Directory.CreateDirectory(folder);
        var file = new FileInfo(Path.Combine(folder, "settings.json"));
        File.WriteAllText(file.FullName, "{}");
        var security = file.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(GrantToOthers(InheritanceFlags.None));
        file.SetAccessControl(security);

        Assert.Equal(DataRootFallback.PortableFolderNotProtected, PortableDataFolder.Secure(folder, UserSid()));
    }

    [Fact]
    public void Secure_ParentIsAJunction_IsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        var parent = Path.GetDirectoryName(folder)!;
        var target = Directory.CreateDirectory(Path.Combine(dir.Path, "target")).FullName;
        Junctions.Create(parent, target);
        try
        {
            Assert.Equal(DataRootFallback.PortableFolderNotProtected, PortableDataFolder.Secure(folder, UserSid()));
            Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        }
        finally
        {
            Directory.Delete(parent);
        }
    }

    [Fact]
    public void Secure_Twice_KeepsTheSameLock()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);

        Assert.Equal(DataRootFallback.None, PortableDataFolder.Secure(folder, UserSid()));
        var first = Sddl(folder);
        Assert.Equal(DataRootFallback.None, PortableDataFolder.Secure(folder, UserSid()));
        Assert.Equal(first, Sddl(folder));
    }

    [Fact]
    public void Secure_FolderCantBeCreated_SaysNotWritable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var folder = UserFolder(dir);
        File.WriteAllText(Path.GetDirectoryName(folder)!, "in the way");

        Assert.Equal(DataRootFallback.PortableFolderNotWritable, PortableDataFolder.Secure(folder, UserSid()));
    }

    [Fact]
    public void Secure_InvalidArguments_Throw()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Throws<ArgumentNullException>(() => PortableDataFolder.Secure(null!, UserSid()));
        Assert.Throws<ArgumentException>(() => PortableDataFolder.Secure(string.Empty, UserSid()));
        Assert.Throws<ArgumentNullException>(() => PortableDataFolder.Secure("folder", null!));
        Assert.Throws<ArgumentException>(() => PortableDataFolder.Secure("folder", string.Empty));
        Assert.Throws<ArgumentException>(() => PortableDataFolder.Secure("folder", "not a SID"));
    }

    private static string UserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    }

    private static string UserFolder(TempDirectory dir) => Path.Combine(dir.Path, "HiveMind-data", UserSid());

    private static FileSystemAccessRule GrantToOthers(InheritanceFlags inheritance) =>
        new(new SecurityIdentifier(AuthenticatedUsers), FileSystemRights.Modify, inheritance, PropagationFlags.None, AccessControlType.Allow);

    private static FileSystemAccessRule[] Rules(FileSystemSecurity security) =>
        [.. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()];

    private static IEnumerable<string> Trustees(FileSystemSecurity security) =>
        Rules(security).Select(rule => rule.IdentityReference.Value);

    private static string Sddl(string folder)
    {
        const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Access;
        return new DirectoryInfo(folder).GetAccessControl(Sections).GetSecurityDescriptorSddlForm(Sections);
    }
}
