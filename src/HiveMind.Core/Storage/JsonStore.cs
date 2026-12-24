using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace HiveMind.Core.Storage;

/// <summary>
/// One JSON file in the data root, read and written through <see cref="StorageJsonContext"/>
/// (UX-11). A damaged file is set aside as <c>&lt;name&gt;.corrupt-&lt;UTC stamp&gt;</c> and never
/// stops HiveMind from starting (R141).
/// </summary>
/// <typeparam name="T">The file's contract.</typeparam>
internal sealed class JsonStore<T>
    where T : class
{
    private const string VersionProperty = "SchemaVersion";

    private readonly string _dataRoot;
    private readonly string _fileName;
    private readonly string _path;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<T, string?> _findProblem;
    private readonly string _fallback;
    private readonly TimeProvider _clock;
    private readonly T? _defaults;

    /// <summary>Creates a store for one file in the data root.</summary>
    /// <param name="dataRoot">The folder that holds the file.</param>
    /// <param name="fileName">The file's name, such as <c>settings.json</c>.</param>
    /// <param name="typeInfo">The source-generated contract.</param>
    /// <param name="findProblem">
    /// Says, in words a user can act on, what makes a value unusable beyond what the contract checks,
    /// or returns null when it is fine. Load treats a problem as damage, and Save refuses it.
    /// </param>
    /// <param name="fallback">What the app uses instead of a damaged file, such as "the default settings".</param>
    /// <param name="clock">The clock that stamps the damaged copy's name.</param>
    /// <param name="defaults">
    /// The values a property missing from the file takes, or null to leave it at the type's default.
    /// </param>
    public JsonStore(string dataRoot, string fileName, JsonTypeInfo<T> typeInfo, Func<T, string?> findProblem, string fallback, TimeProvider clock, T? defaults = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataRoot);
        ArgumentNullException.ThrowIfNull(clock);
        _dataRoot = dataRoot;
        _fileName = fileName;
        _path = Path.Combine(dataRoot, fileName);
        _typeInfo = typeInfo;
        _findProblem = findProblem;
        _fallback = fallback;
        _clock = clock;
        _defaults = defaults;
    }

    /// <summary>
    /// What went wrong in the last <see cref="Load"/>, in words a user can act on, or null when the
    /// file loaded or there was none.
    /// </summary>
    public string? LastLoadProblem { get; private set; }

    /// <summary>Reads the file. Never throws for a damaged or unreadable file (R141).</summary>
    /// <returns>The file's contents, or null when there is no file or it can't be used.</returns>
    public T? Load()
    {
        LastLoadProblem = null;
        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastLoadProblem = $"HiveMind couldn't read {_fileName} ({ex.Message}), so it is using {_fallback}.";
            return null;
        }

        var problem = Parse(text, out var value);
        if (problem is null)
        {
            return value;
        }

        SetAside(problem);
        return null;
    }

    /// <summary>
    /// Writes the file in one step (<see cref="AtomicFile"/>), creating the data root when it is
    /// missing.
    /// </summary>
    /// <exception cref="ArgumentException">The value has a problem Load would call damage.</exception>
    /// <exception cref="IOException">The file couldn't be written; the old one is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; the old file is as it was.</exception>
    public void Save(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        // Never write a file the next Load would set aside.
        var problem = _findProblem(value);
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(value));
        }

        var text = ToJson(value);
        Directory.CreateDirectory(_dataRoot);
        AtomicFile.WriteAllText(_path, text);
    }

    /// <summary>Writes a value in the file's format, without checking it or saving it.</summary>
    /// <param name="value">The value to write.</param>
    /// <returns>The JSON text.</returns>
    public string ToJson(T value) => JsonSerializer.Serialize(value, _typeInfo);

    /// <summary>
    /// Reads text in the file's format, without the extra checks Load makes. A property the text
    /// leaves out takes its value from the defaults, when the store has them.
    /// </summary>
    /// <param name="text">The JSON text.</param>
    /// <returns>The value, or null when the text is the JSON literal <c>null</c>.</returns>
    /// <exception cref="JsonException">The text isn't valid JSON or doesn't fit the contract.</exception>
    public T? FromJson(string text)
    {
        if (_defaults is null)
        {
            return JsonSerializer.Deserialize(text, _typeInfo);
        }

        // The source generator passes init-only properties like constructor arguments, so one the
        // text leaves out would get default(T), not its initializer. Laying the text's properties
        // over the serialized defaults keeps the defaults. Names match exactly, as the contract's do.
        // The format version is never assumed: a file without one reads as format 0, which is
        // damage (R141), as it is in the stores without defaults.
        var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        if (node is not JsonObject properties)
        {
            return node is null ? null : node.Deserialize(_typeInfo);
        }

        var merged = JsonSerializer.SerializeToNode(_defaults, _typeInfo)!.AsObject();
        merged.Remove(VersionProperty);
        foreach (var (name, value) in properties)
        {
            merged[name] = value?.DeepClone();
        }

        try
        {
            return merged.Deserialize(_typeInfo);
        }
        catch (JsonException ex)
        {
            // The line number counts lines of the merged object, not of the text: keep only the path.
            throw new JsonException(ex.Message, ex.Path, lineNumber: null, bytePositionInLine: null, ex);
        }
    }

    private string? Parse(string text, out T? value)
    {
        value = null;
        T? parsed;
        try
        {
            parsed = FromJson(text);
        }
        catch (JsonException ex)
        {
            const string Problem = "it isn't valid JSON, or a value in it isn't one HiveMind accepts";
            return (ex.LineNumber, ex.Path) switch
            {
                ({ } line, var at) => string.Create(CultureInfo.InvariantCulture, $"{Problem} (line {line + 1}, at {at ?? "$"})"),
                (null, { } at) => $"{Problem} (at {at})",
                _ => Problem,
            };
        }

        if (parsed is null)
        {
            return "it holds null instead of HiveMind's data";
        }

        var problem = _findProblem(parsed);
        if (problem is null)
        {
            value = parsed;
        }

        return problem;
    }

    // Renames the damaged file to <name>.corrupt-<UTC yyyyMMdd'T'HHmmss'Z'>, adding -2, -3, ... when
    // that name is taken (R141).
    private void SetAside(string problem)
    {
        var stamp = _clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var stem = $"{_fileName}.corrupt-{stamp}";
        var copy = stem;
        for (var n = 2; File.Exists(Path.Combine(_dataRoot, copy)) || Directory.Exists(Path.Combine(_dataRoot, copy)); n++)
        {
            copy = string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}");
        }

        try
        {
            File.Move(_path, Path.Combine(_dataRoot, copy));
            LastLoadProblem = $"{_fileName} was damaged: {problem}. HiveMind kept it as {copy} and is using {_fallback}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastLoadProblem = $"{_fileName} is damaged: {problem}. HiveMind couldn't move the file aside ({ex.Message}), so it is using {_fallback}. Copy the file elsewhere to keep it: HiveMind replaces it the next time it saves.";
        }
    }
}
