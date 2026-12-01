using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace HiveMind.TestKit;

/// <summary>What <see cref="HiveFixtureBuilder.Populate"/> wrote.</summary>
/// <param name="Keys">The number of keys created: group keys plus leaf keys, not the root.</param>
/// <param name="Values">The number of values written.</param>
/// <param name="Fingerprint">
/// The uppercase hex SHA-256 of every key path (relative to the root) and value name, joined with
/// <c>\n</c> in creation order. It doesn't depend on the seed.
/// </param>
public sealed record FixtureShape(int Keys, int Values, string Fingerprint);

/// <summary>Fills a hive with a predictable tree of keys and values (decision R9).</summary>
public static class HiveFixtureBuilder
{
    private const string Token = "tls";
    private const int LeavesPerGroup = 100;
    private const int TokenInterval = 97;
    private const int BinaryLength = 16;

    /// <summary>
    /// Writes <paramref name="keyCount"/> leaf keys <c>g{group:D4}\k{index:D6}</c>, 100 to a group key,
    /// each with <paramref name="valuesPerKey"/> values named <c>v0</c> onwards. Value types cycle
    /// through REG_SZ, REG_DWORD, REG_QWORD, REG_BINARY and REG_MULTI_SZ on a global value counter.
    /// Every value whose one-based global number is divisible by 97 is instead a REG_SZ whose data
    /// contains <c>tls</c>. No other name or data contains it.
    /// </summary>
    /// <param name="root">The key to build under, normally a <see cref="TempHive"/> root.</param>
    /// <param name="keyCount">The number of leaf keys.</param>
    /// <param name="valuesPerKey">The number of values in each leaf key.</param>
    /// <param name="seed">Seeds the random data payloads. Names and structure don't depend on it.</param>
    /// <returns>The number of keys and values written, and their fingerprint.</returns>
    public static FixtureShape Populate(RegistryKey root, int keyCount, int valuesPerKey, int seed)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentOutOfRangeException.ThrowIfNegative(keyCount);
        ArgumentOutOfRangeException.ThrowIfNegative(valuesPerKey);

        var random = new Random(seed);
        using var fingerprint = new Fingerprint();
        var keys = 0;
        var values = 0;
        RegistryKey? group = null;
        try
        {
            for (var leaf = 0; leaf < keyCount; leaf++)
            {
                var groupName = string.Create(CultureInfo.InvariantCulture, $"g{leaf / LeavesPerGroup:D4}");
                if (leaf % LeavesPerGroup == 0)
                {
                    group?.Dispose();
                    group = root.CreateSubKey(groupName);
                    keys++;
                    fingerprint.Add(groupName);
                }

                var leafName = string.Create(CultureInfo.InvariantCulture, $"k{leaf:D6}");
                using var key = group!.CreateSubKey(leafName);
                keys++;
                fingerprint.Add($@"{groupName}\{leafName}");

                for (var n = 0; n < valuesPerKey; n++)
                {
                    var valueName = string.Create(CultureInfo.InvariantCulture, $"v{n}");
                    WriteValue(key, valueName, values, random);
                    values++;
                    fingerprint.Add(valueName);
                }
            }
        }
        finally
        {
            group?.Dispose();
        }

        return new FixtureShape(keys, values, fingerprint.ToHex());
    }

    // i is the global zero-based value counter. Payload strings are hex, which can never spell the token.
    private static void WriteValue(RegistryKey key, string name, int i, Random random)
    {
        if ((i + 1) % TokenInterval == 0)
        {
            key.SetValue(name, $"{Token}-{Hex(random)}", RegistryValueKind.String);
            return;
        }

        switch (i % 5)
        {
            case 0:
                key.SetValue(name, Hex(random), RegistryValueKind.String);
                break;
            case 1:
                key.SetValue(name, random.Next(), RegistryValueKind.DWord);
                break;
            case 2:
                key.SetValue(name, random.NextInt64(), RegistryValueKind.QWord);
                break;
            case 3:
                var data = new byte[BinaryLength];
                random.NextBytes(data);
                key.SetValue(name, data, RegistryValueKind.Binary);
                break;
            default:
                key.SetValue(name, new[] { Hex(random), Hex(random) }, RegistryValueKind.MultiString);
                break;
        }
    }

    private static string Hex(Random random) => random.Next().ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>SHA-256 over items joined with <c>\n</c>, hashed as they arrive.</summary>
    private sealed class Fingerprint : IDisposable
    {
        private static readonly byte[] _separator = "\n"u8.ToArray();

        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private bool _first = true;

        public void Add(string item)
        {
            if (!_first)
            {
                _hash.AppendData(_separator);
            }

            _first = false;
            _hash.AppendData(Encoding.UTF8.GetBytes(item));
        }

        public string ToHex() => Convert.ToHexString(_hash.GetHashAndReset());

        public void Dispose() => _hash.Dispose();
    }
}
