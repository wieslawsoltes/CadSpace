using System.Collections.Immutable;

namespace CadSpace.Scripting;

/// <summary>
/// The outcome of a macro run.
/// </summary>
/// <param name="Success">Whether the macro completed and its edits were committed.</param>
/// <param name="Cancelled">Whether the run was cancelled. The drawing was restored.</param>
/// <param name="ReturnValue">The value returned by the macro, if any.</param>
/// <param name="Error">The runtime error description, or <see langword="null"/>.</param>
/// <param name="Diagnostics">The compiler errors and warnings.</param>
/// <param name="Elapsed">The time spent compiling and running.</param>
public sealed record MacroResult(
    bool Success,
    bool Cancelled,
    object? ReturnValue,
    string? Error,
    ImmutableArray<MacroDiagnostic> Diagnostics,
    TimeSpan Elapsed)
{
    /// <summary>
    /// Gets a one-paragraph, user-facing description of the outcome.
    /// </summary>
    public string Summary
    {
        get
        {
            if (Cancelled)
            {
                return "Macro cancelled; the drawing was restored.";
            }

            if (Success)
            {
                var result = ReturnValue is null ? string.Empty : $" Result: {ReturnValue}";
                return $"Macro completed in {Elapsed.TotalMilliseconds:0} ms.{result}";
            }

            var reason = Error ?? string.Join("\n", Diagnostics.Where(d => d.IsError));
            return $"Macro failed; the drawing was restored. {reason}";
        }
    }
}
