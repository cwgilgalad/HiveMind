using System.Diagnostics.CodeAnalysis;

namespace HiveMind.Interop.Tests;

/// <summary>
/// Tests that change process-wide state, such as the DLL search path or the current directory. They
/// never run in parallel with other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "xUnit collection definitions are named after the collection they define.")]
public sealed class ProcessWideCollection
{
    public const string Name = "ProcessWide";
}
