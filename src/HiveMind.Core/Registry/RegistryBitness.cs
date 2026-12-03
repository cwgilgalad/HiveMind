namespace HiveMind.Core.Registry;

/// <summary>
/// The registry view a tab browses (spec section 7.3): the 64-bit view opens keys with
/// <c>KEY_WOW64_64KEY</c>, the 32-bit view with <c>KEY_WOW64_32KEY</c>.
/// </summary>
public enum RegistryBitness
{
    /// <summary>The 64-bit view (<c>KEY_WOW64_64KEY</c>).</summary>
    Bits64,

    /// <summary>The 32-bit view (<c>KEY_WOW64_32KEY</c>).</summary>
    Bits32,
}
