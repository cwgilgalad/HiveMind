using System.Runtime.InteropServices;
using System.Text;
using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;

namespace HiveMind.Core.Tests.Export;

/// <summary>
/// The fixture the exporter tests share (Task 8): <c>HKLM\SOFTWARE\Contoso</c> with one value of
/// each common type, and its subkey <c>Child</c>. The golden files hold this fixture's export.
/// </summary>
internal static class ExportFixture
{
    public const string LockedReason = "SAM and SECURITY are locked";
    public const string DeniedReason = "Access denied";
    public const string DeletedReason = "The key was deleted during the export";
    public const string NulReason = "The name contains a NUL character, which .reg files can't carry";
    public const string Regedit4Reason = "REGEDIT4 can't carry these characters; export as REGEDIT5";
    public const string UnreadableReason = "The key couldn't be read";
    public const string LineBreakReason = "The name contains a line break, which .reg files can't carry";

    public static RegistryPath Contoso => Hklm("SOFTWARE", "Contoso");

    public static RegistryPath Child => Contoso.Child("Child");

    public static RegistryPath Hklm(params string[] names) => RegistryPath.Create(RootKey.LocalMachine, names);

    /// <summary>
    /// A REG_SZ's data: the text's UTF-16 LE code units as they are, so a lone surrogate stays one
    /// (Encoding.Unicode would replace it), and one NUL.
    /// </summary>
    public static byte[] Sz(string text) => MemoryMarshal.AsBytes((text + "\0").AsSpan()).ToArray();

    /// <summary>Contoso and its subkeys, in the 64-bit view.</summary>
    public static ExportScope Scope() => new(Contoso, RegistryBitness.Bits64, IncludeSubkeys: true);

    public static FakeRegistrySource Create()
    {
        var fake = new FakeRegistrySource();
        fake.SetValue(Contoso, "", RegValueType.Sz, Sz("Default text"));
        fake.SetValue(Contoso, "Path", RegValueType.Sz, Sz(@"C:\Program Files\Contoso"));
        fake.SetValue(Contoso, "Quote", RegValueType.Sz, Sz("say \"hi\""));
        fake.SetValue(Contoso, "Start", RegValueType.DWord, [0x03, 0x00, 0x00, 0x00]);
        fake.SetValue(Contoso, "Big", RegValueType.QWord, [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01]);
        fake.SetValue(Contoso, "Blob", RegValueType.Binary, [.. Enumerable.Range(0, 40).Select(i => (byte)i)]);
        fake.SetValue(Contoso, "Expand", RegValueType.ExpandSz, Sz(@"%SystemRoot%\x"));
        fake.SetValue(Contoso, "Multi", RegValueType.MultiSz, Encoding.Unicode.GetBytes("a\0b\0\0"));
        fake.SetValue(Contoso, "None", RegValueType.None, [0x00, 0xFF]);
        fake.SetValue(Child, "Flag", RegValueType.DWord, [0x01, 0x00, 0x00, 0x00]);
        return fake;
    }

    /// <summary>A value too big for the 64 KiB preview, so the exporters must read it in full.</summary>
    public static byte[] LargeData() => [.. Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7))];

    public static string GoldenPath(string name) => Path.Combine(AppContext.BaseDirectory, "Export", "Golden", name);

    public static byte[] GoldenBytes(string name) => File.ReadAllBytes(GoldenPath(name));
}

/// <summary>Reports on the calling thread, unlike <see cref="Progress{T}"/>.</summary>
internal sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

/// <summary>
/// Passes every call to a <see cref="FakeRegistrySource"/>, but fails the reads of one key, or the
/// full read of one value, with the failure the test picks: what the fake can't do by itself.
/// </summary>
internal sealed class FaultySource(FakeRegistrySource inner) : IRegistrySource
{
    public RegistryPath? FailingKey { get; init; }

    public string? FailingValue { get; init; }

    public RegistrySourceFailure Failure { get; init; }

    public string DisplayName => inner.DisplayName;

    public SourceCapabilities Capabilities => inner.Capabilities;

    public IReadOnlyList<RootKey> Roots => inner.Roots;

    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        ThrowIfFailing(path);
        return inner.QueryKey(path, bitness);
    }

    public IEnumerable<KeyEntry> EnumerateSubKeys(RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing(path);
        return inner.EnumerateSubKeys(path, bitness, cancellationToken);
    }

    public IReadOnlyList<ValueEntry> ReadValues(RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing(path);
        return inner.ReadValues(path, bitness, cancellationToken);
    }

    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness) =>
        valueName == FailingValue ? throw Fail(path) : inner.ReadValueData(path, valueName, bitness);

    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness) =>
        inner.GetSecuritySummary(path, bitness);

    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed) =>
        inner.Watch(path, bitness, changed);

    private void ThrowIfFailing(RegistryPath path)
    {
        if (path == FailingKey)
        {
            throw Fail(path);
        }
    }

    private RegistrySourceException Fail(RegistryPath path) => new(path, Failure, 0, "A failure the test injected.");
}
