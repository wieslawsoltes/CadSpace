using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using CadSpace.Engine;
using CadSpace.Geometry;
using CadSpace.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

namespace CadSpace.Scripting;

/// <summary>
/// Compiles and runs C# script macros against a <see cref="MacroContext"/>.
/// </summary>
/// <remarks>
/// A run is one <see cref="CadTransaction"/>: success creates one Undo step, while errors and
/// cancellation restore the drawing. Macros are trusted, unsandboxed .NET code that runs with
/// the permissions of the application.
/// </remarks>
public sealed class MacroRunner
{
    /// <summary>
    /// The virtual file name of the macro source, used in stack traces and diagnostics.
    /// </summary>
    public const string ScriptPath = "macro.csx";

    /// <summary>
    /// The largest macro source accepted, in characters.
    /// </summary>
    public const int MaximumCharacters = 1_000_000;

    private const int CacheCapacity = 16;

    private readonly object _gate = new();
    private readonly Dictionary<string, Script<object>> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="MacroRunner"/> class.
    /// </summary>
    /// <param name="baseDirectory">
    /// The directory used to resolve <c>#load</c> and <c>#r</c> directives, or <see langword="null"/>.
    /// </param>
    public MacroRunner(string? baseDirectory = null)
    {
        var references = new[]
            {
                typeof(object),
                typeof(Enumerable),
                typeof(ImmutableArray),
                typeof(Vec3),
                typeof(Drawing),
                typeof(CadSession),
                typeof(MacroContext),
            }
            .Select(type => type.Assembly)
            .Distinct();

        var filePath = baseDirectory is null ? ScriptPath : Path.Combine(baseDirectory, ScriptPath);
        var options = ScriptOptions.Default
            .WithReferences(references)
            .WithImports(Imports)
            .WithEmitDebugInformation(true)
            .WithFileEncoding(Encoding.UTF8)
            .WithFilePath(filePath)
            .WithOptimizationLevel(OptimizationLevel.Debug)
            .WithAllowUnsafe(false);

        if (baseDirectory is not null)
        {
            options = options
                .WithSourceResolver(ScriptSourceResolver.Default.WithBaseDirectory(baseDirectory))
                .WithMetadataResolver(ScriptMetadataResolver.Default.WithBaseDirectory(baseDirectory));
        }

        Options = options;
    }

    /// <summary>
    /// Gets the namespaces imported into every macro. <c>System.Math</c> is imported statically.
    /// </summary>
    public static ImmutableArray<string> Imports { get; } =
    [
        "System",
        "System.Linq",
        "System.Text",
        "System.Collections.Generic",
        "System.Collections.Immutable",
        "System.Threading.Tasks",
        "CadSpace.Geometry",
        "CadSpace.Model",
        "CadSpace.Engine",
        "CadSpace.Scripting",
        "System.Math",
    ];

    /// <summary>
    /// Gets the Roslyn options used to compile macros.
    /// </summary>
    public ScriptOptions Options { get; }

    /// <summary>
    /// Compiles a macro, or reuses a cached compilation, without running it.
    /// </summary>
    /// <remarks>This method is safe to call on a background thread before <see cref="RunAsync"/>.</remarks>
    /// <param name="code">The macro source.</param>
    /// <param name="cancellationToken">A token that cancels compilation.</param>
    /// <returns>The compiler errors and warnings.</returns>
    public ImmutableArray<MacroDiagnostic> Compile(string code, CancellationToken cancellationToken = default)
    {
        return Prepare(code, cancellationToken).Diagnostics;
    }

    /// <summary>
    /// Runs a macro on the calling thread, which is the UI thread in the application.
    /// </summary>
    /// <remarks>
    /// Command messages are forwarded to the context output. Macro failures never throw;
    /// inspect the returned <see cref="MacroResult"/> instead.
    /// </remarks>
    /// <param name="code">The macro source.</param>
    /// <param name="context">The globals and the session the macro edits.</param>
    /// <param name="transactionName">The name of the resulting Undo step.</param>
    /// <returns>The outcome of the run.</returns>
    public async Task<MacroResult> RunAsync(string code, MacroContext context, string transactionName = "Macro")
    {
        ArgumentNullException.ThrowIfNull(context);

        var watch = Stopwatch.StartNew();
        var cancellationToken = context.CancellationToken;
        ImmutableArray<MacroDiagnostic> diagnostics = [];

        try
        {
            var (script, prepared) = Prepare(code, cancellationToken);
            diagnostics = prepared;
            if (script is null)
            {
                return new MacroResult(false, false, null, null, diagnostics, watch.Elapsed);
            }

            var commands = context.Commands;
            commands.Cancel();

            using var transaction = context.Document.BeginTransaction(transactionName);
            void Forward(string message) => context.Print(message);
            commands.Message += Forward;
            try
            {
                var state = await script.RunAsync(context, cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return new MacroResult(true, false, state.ReturnValue, null, diagnostics, watch.Elapsed);
            }
            finally
            {
                commands.Message -= Forward;
                if (commands.IsActive)
                {
                    commands.Cancel();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new MacroResult(false, true, null, null, diagnostics, watch.Elapsed);
        }
        catch (CompilationErrorException error)
        {
            var errors = error.Diagnostics.Select(Convert).ToImmutableArray();
            return new MacroResult(false, false, null, null, errors, watch.Elapsed);
        }
        catch (Exception error)
        {
            return new MacroResult(false, false, null, Describe(error), diagnostics, watch.Elapsed);
        }
    }

    /// <summary>
    /// Describes an exception, including the macro line number when the stack contains a macro frame.
    /// </summary>
    /// <param name="error">The exception thrown by a macro.</param>
    /// <returns>A message such as <c>Line 3: InvalidOperationException: message</c>.</returns>
    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);

        while (error is TargetInvocationException or AggregateException && error.InnerException is not null)
        {
            error = error.InnerException;
        }

        var frame = new StackTrace(error, true)
            .GetFrames()
            .FirstOrDefault(f =>
                f.GetFileName()?.EndsWith(ScriptPath, StringComparison.OrdinalIgnoreCase) == true
                && f.GetFileLineNumber() > 0);

        var location = frame is null ? string.Empty : $"Line {frame.GetFileLineNumber()}: ";
        return $"{location}{error.GetType().Name}: {error.Message}";
    }

    private (Script<object>? Script, ImmutableArray<MacroDiagnostic> Diagnostics) Prepare(
        string code,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);

        if (code.Length > MaximumCharacters)
        {
            var tooLarge = new MacroDiagnostic(
                "error", 0, 0, "CAD0001", $"Macros are limited to {MaximumCharacters:N0} characters.");
            return (null, [tooLarge]);
        }

        Script<object>? script;
        lock (_gate)
        {
            _cache.TryGetValue(code, out script);
        }

        script ??= CSharpScript.Create<object>(code, Options, typeof(MacroContext));

        var diagnostics = script.Compile(cancellationToken)
            .Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(Convert)
            .ToImmutableArray();

        if (diagnostics.Any(d => d.IsError))
        {
            return (null, diagnostics);
        }

        lock (_gate)
        {
            if (_cache.TryAdd(code, script))
            {
                _cacheOrder.Enqueue(code);
                while (_cacheOrder.Count > CacheCapacity)
                {
                    _cache.Remove(_cacheOrder.Dequeue());
                }
            }
        }

        return (script, diagnostics);
    }

    private static MacroDiagnostic Convert(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetMappedLineSpan();
        var line = span.IsValid ? span.StartLinePosition.Line + 1 : 0;
        var column = span.IsValid ? span.StartLinePosition.Character + 1 : 0;
        var severity = diagnostic.Severity == DiagnosticSeverity.Error ? "error" : "warning";
        var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
        return new MacroDiagnostic(severity, line, column, diagnostic.Id, message);
    }
}
