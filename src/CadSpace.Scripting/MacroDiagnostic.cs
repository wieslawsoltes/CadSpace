namespace CadSpace.Scripting;

/// <summary>
/// A compiler diagnostic reported for a macro.
/// </summary>
/// <param name="Severity">Either <c>error</c> or <c>warning</c>.</param>
/// <param name="Line">The one-based line in the macro source, or 0 when the location is unknown.</param>
/// <param name="Column">The one-based column in the macro source, or 0 when the location is unknown.</param>
/// <param name="Id">The compiler diagnostic identifier, for example <c>CS0103</c>.</param>
/// <param name="Message">The diagnostic message.</param>
public sealed record MacroDiagnostic(string Severity, int Line, int Column, string Id, string Message)
{
    /// <summary>
    /// Gets a value indicating whether the diagnostic prevents the macro from running.
    /// </summary>
    public bool IsError => Severity == "error";

    /// <inheritdoc/>
    public override string ToString()
    {
        return Line > 0
            ? $"({Line},{Column}) {Severity} {Id}: {Message}"
            : $"{Severity} {Id}: {Message}";
    }
}
