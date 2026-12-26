using System.Text.Json.Serialization;

namespace HiveMind.Core.Storage;

/// <summary>
/// The source-generated JSON contracts for the files in the data root (UX-11): readable, indented
/// JSON with enums by name. A file with an invalid enum name, a null where the type says non-null or
/// the same property twice fails to load and is set aside as damaged (R141); properties HiveMind
/// doesn't know are ignored, so a newer HiveMind's file still loads.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true,
    AllowDuplicateProperties = false,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(HiveMindSettings))]
[JsonSerializable(typeof(FavoritesFile))]
[JsonSerializable(typeof(SessionState))]
internal sealed partial class StorageJsonContext : JsonSerializerContext
{
}
