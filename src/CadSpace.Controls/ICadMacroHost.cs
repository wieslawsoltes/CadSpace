using CadSpace.Engine;

namespace CadSpace.Controls;

/// <summary>
/// Supplies macro compilation, execution and file access to <see cref="CadMacroEditor"/>.
/// </summary>
/// <remarks>
/// The controls stay independent of the scripting implementation. The application decides on
/// which platforms macros can run.
/// </remarks>
public interface ICadMacroHost
{
    /// <summary>
    /// Gets <see langword="null"/> when macros can run; otherwise, a user-facing explanation.
    /// </summary>
    string? UnavailableReason { get; }

    /// <summary>
    /// Compiles a macro without running it.
    /// </summary>
    /// <param name="code">The macro source.</param>
    /// <param name="cancellationToken">A token that cancels compilation.</param>
    /// <returns>Diagnostics formatted as <c>(line,column) severity id: message</c>.</returns>
    Task<IReadOnlyList<string>> CheckAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a macro on the UI thread as one Undo step.
    /// </summary>
    /// <remarks>Implementations must not throw for macro failures.</remarks>
    /// <param name="code">The macro source.</param>
    /// <param name="session">The session the macro edits.</param>
    /// <param name="commands">The command engine bound to <paramref name="session"/>.</param>
    /// <param name="output">Receives printed lines and command messages.</param>
    /// <param name="cancellationToken">A token that stops the macro.</param>
    /// <returns>The outcome of the run.</returns>
    Task<CadMacroOutcome> RunAsync(
        string code,
        CadSession session,
        CommandEngine commands,
        Action<string> output,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lets the user pick a macro file to open.
    /// </summary>
    /// <returns>The file, or <see langword="null"/> when the user cancelled.</returns>
    Task<CadMacroFile?> OpenAsync();

    /// <summary>
    /// Lets the user save a macro file.
    /// </summary>
    /// <param name="suggestedName">The suggested file name.</param>
    /// <param name="code">The macro source.</param>
    /// <returns>The saved file name, or <see langword="null"/> when the user cancelled.</returns>
    Task<string?> SaveAsync(string suggestedName, string code);
}
