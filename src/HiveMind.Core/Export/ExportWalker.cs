using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>The exact skip reasons the exporters report (Task 8 and R148).</summary>
internal static class SkipReasons
{
    public const string Locked = "SAM and SECURITY are locked";
    public const string AccessDenied = "Access denied";
    public const string Deleted = "The key was deleted during the export";
    public const string NulInName = "The name contains a NUL character, which .reg files can't carry";
    public const string NotInCodePage = "REGEDIT4 can't carry these characters; export as REGEDIT5";
    public const string Unreadable = "The key couldn't be read";

    // R148 as amended: a raw CR or LF in a name would start a new line, which an import reads as a
    // key or a value of its own, so .reg exports leave such a name out like a NUL one.
    public const string LineBreakInName = "The name contains a line break, which .reg files can't carry";
}

/// <summary>What a format writes as the walk meets each key and value.</summary>
internal interface IExportTarget
{
    /// <summary>Whether <see cref="BeginKey"/> needs the key's details (its class name and last write time).</summary>
    bool NeedsKeyDetails { get; }

    /// <summary>Why a key with this name can't be written, or <see langword="null"/> when it can.</summary>
    string? CheckKeyName(string name);

    /// <summary>Why a value with this name can't be written, or <see langword="null"/> when it can.</summary>
    string? CheckValueName(string name);

    /// <summary>Starts a key. <paramref name="details"/> is null unless <see cref="NeedsKeyDetails"/>.</summary>
    void BeginKey(RegistryPath path, KeyDetails? details);

    /// <summary>
    /// Writes a value whose name passed <see cref="CheckValueName"/>. Returns why it can't be written,
    /// having written nothing, or <see langword="null"/> once it is written.
    /// </summary>
    string? WriteValue(string name, RegValueType type, byte[] data);

    /// <summary>Ends the key <see cref="BeginKey"/> started.</summary>
    void EndKey();
}

/// <summary>
/// Walks an export's keys depth first, parent before children, in the order the source lists them
/// (R148), and hands each key and value to a format. It never reads SAM or SECURITY (SEC-06).
/// </summary>
internal static class ExportWalker
{
    /// <summary>Checks the arguments every export takes, before anything is written.</summary>
    public static void Validate(ExportScope scope, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(destination);
        if (scope.Key is null)
        {
            throw new ArgumentException("The scope has no key.", nameof(scope));
        }

        if (!Enum.IsDefined(scope.Bitness))
        {
            throw new ArgumentException("The scope's registry view is not one HiveMind knows.", nameof(scope));
        }

        if (scope.ValueNames is not null && scope.ValueNames.Any(name => name is null))
        {
            throw new ArgumentException("The scope's value names include a null.", nameof(scope));
        }

        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream can't be written.", nameof(destination));
        }
    }

    /// <summary>
    /// Walks <paramref name="scope"/>. A <see cref="RegistrySourceException"/> on the scope's own key
    /// propagates; on any key below it the key is reported and the walk goes on without its subtree.
    /// </summary>
    public static ExportResult Walk(
        IRegistrySource source,
        ExportScope scope,
        IExportTarget target,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var skipped = new List<SkippedItem>();
        var scopeKey = scope.Key;

        // A protected scope key, or one whose name the format can't carry, leaves the file with only
        // its header (R148).
        var scopeReason = ProtectedHives.IsProtected(scopeKey) ? SkipReasons.Locked : CheckPath(target, scopeKey);
        if (scopeReason is not null)
        {
            skipped.Add(new SkippedItem(scopeKey, null, scopeReason));
            return new ExportResult(0, 0, skipped);
        }

        var wanted = scope.ValueNames is null ? null : new HashSet<string>(scope.ValueNames, StringComparer.OrdinalIgnoreCase);
        var keysVisited = 0;
        var keysWritten = 0;
        var valuesWritten = 0;
        var pending = new Stack<RegistryPath>();
        pending.Push(scopeKey);
        while (pending.TryPop(out var path))
        {
            var isScopeKey = keysVisited == 0;
            keysVisited++;
            progress?.Report(new ExportProgress(keysVisited, path));
            cancellationToken.ThrowIfCancellationRequested();

            KeyDetails? details;
            IReadOnlyList<ValueEntry> values;
            List<KeyEntry> subkeys;
            try
            {
                details = target.NeedsKeyDetails ? source.QueryKey(path, scope.Bitness) : null;
                values = source.ReadValues(path, scope.Bitness, cancellationToken);
                subkeys = scope.IncludeSubkeys ? [.. source.EnumerateSubKeys(path, scope.Bitness, cancellationToken)] : [];
            }
            catch (RegistrySourceException ex) when (!isScopeKey)
            {
                skipped.Add(new SkippedItem(path, null, ReasonFor(ex.Failure)));
                continue;
            }

            target.BeginKey(path, details);
            keysWritten++;
            foreach (var value in values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isScopeKey && wanted is not null && !wanted.Contains(value.Name))
                {
                    continue;
                }

                var reason = target.CheckValueName(value.Name);
                if (reason is null)
                {
                    if (!TryReadData(source, scope.Bitness, path, value, out var data, out reason))
                    {
                        if (reason is not null)
                        {
                            skipped.Add(new SkippedItem(path, value.Name, reason));
                        }

                        continue;
                    }

                    reason = target.WriteValue(value.Name, value.Type, data);
                }

                if (reason is null)
                {
                    valuesWritten++;
                }
                else
                {
                    skipped.Add(new SkippedItem(path, value.Name, reason));
                }
            }

            target.EndKey();

            // Children are checked in listing order, so Skipped reads in that order, and pushed in
            // reverse, so they come off the stack in that order too.
            var children = new List<RegistryPath>(subkeys.Count);
            foreach (var subkey in subkeys)
            {
                var child = path.Child(subkey.Name);
                var childReason = ProtectedHives.IsProtected(child) ? SkipReasons.Locked : target.CheckKeyName(subkey.Name);
                if (childReason is null)
                {
                    children.Add(child);
                }
                else
                {
                    skipped.Add(new SkippedItem(child, null, childReason));
                }
            }

            for (var i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }

        return new ExportResult(keysWritten, valuesWritten, skipped);
    }

    // Gets a value's full data. On failure, reason says why, or is null for a value deleted between
    // the listing and its read, which is left out without a SkippedItem (R148).
    private static bool TryReadData(
        IRegistrySource source,
        RegistryBitness bitness,
        RegistryPath path,
        ValueEntry value,
        out byte[] data,
        out string? reason)
    {
        reason = null;
        if (!value.IsTruncated)
        {
            // The listing already holds every byte of a value no larger than the preview, so reading
            // it again would only open the key once more per value.
            data = value.Preview.ToArray();
            return true;
        }

        try
        {
            data = source.ReadValueData(path, value.Name, bitness);
            return true;
        }
        catch (RegistrySourceException ex)
        {
            data = [];
            reason = ex.Failure switch
            {
                RegistrySourceFailure.NotFound => null,
                RegistrySourceFailure.AccessDenied => SkipReasons.AccessDenied,
                _ => SkipReasons.Unreadable,
            };
            return false;
        }
    }

    private static string? CheckPath(IExportTarget target, RegistryPath path)
    {
        foreach (var name in path.Segments)
        {
            var reason = target.CheckKeyName(name);
            if (reason is not null)
            {
                return reason;
            }
        }

        return null;
    }

    private static string ReasonFor(RegistrySourceFailure failure) => failure switch
    {
        RegistrySourceFailure.AccessDenied => SkipReasons.AccessDenied,
        RegistrySourceFailure.NotFound => SkipReasons.Deleted,
        _ => SkipReasons.Unreadable,
    };
}
