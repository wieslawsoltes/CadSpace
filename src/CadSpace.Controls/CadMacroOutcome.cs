namespace CadSpace.Controls;

/// <summary>
/// The result of a macro run reported by an <see cref="ICadMacroHost"/>.
/// </summary>
/// <param name="Success">Whether the macro completed and its edits were committed.</param>
/// <param name="Summary">A user-facing description of the outcome.</param>
public sealed record CadMacroOutcome(bool Success, string Summary);
