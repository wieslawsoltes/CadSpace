namespace CadSpace.Controls;

/// <summary>
/// A macro file opened through an <see cref="ICadMacroHost"/>.
/// </summary>
/// <param name="Name">The file name.</param>
/// <param name="Code">The macro source.</param>
public sealed record CadMacroFile(string Name, string Code);
