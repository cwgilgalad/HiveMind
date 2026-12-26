namespace HiveMind.ViewModels.Services;

/// <summary>How far a long operation has got.</summary>
/// <param name="Title">What the operation is doing now, already localized.</param>
/// <param name="Fraction">How much is done, from 0 to 1, or null when it can't tell.</param>
/// <param name="Detail">A detail line, such as the key being read, or null.</param>
public sealed record OperationProgress(string Title, double? Fraction, string? Detail);
