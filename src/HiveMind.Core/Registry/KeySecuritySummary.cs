namespace HiveMind.Core.Registry;

/// <summary>A short summary of a key's security descriptor, as the key details show it.</summary>
/// <param name="OwnerSid">The owner's SID, such as <c>S-1-5-32-544</c>.</param>
/// <param name="OwnerName">The owner's account name, or <see langword="null"/> when it can't be looked up.</param>
/// <param name="CurrentUserAccess">What the current user may do with the key.</param>
/// <param name="AceCount">The number of entries in the key's DACL.</param>
/// <param name="HasExplicitAces">Whether any DACL entry is set on the key itself rather than inherited.</param>
/// <param name="InheritanceProtected">Whether the DACL is protected from inheriting its parent's entries.</param>
/// <param name="IntegrityLabel">
/// The mandatory integrity label, such as <c>Low</c>, or <see langword="null"/> when the key has none.
/// </param>
public sealed record KeySecuritySummary(
    string OwnerSid,
    string? OwnerName,
    KeyAccess CurrentUserAccess,
    int AceCount,
    bool HasExplicitAces,
    bool InheritanceProtected,
    string? IntegrityLabel);
