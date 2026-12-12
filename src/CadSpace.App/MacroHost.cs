using CadSpace.Controls;
using CadSpace.Engine;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Provider;
#if CADSPACE_MACROS
using CadSpace.Scripting;
#endif

namespace CadSpace.App;

/// <summary>
/// Connects the reusable macro editor to Roslyn on desktop and to the platform file pickers.
/// </summary>
internal sealed class MacroHost : ICadMacroHost
{
    private const int MaximumCharacters = 1_000_000;

#if CADSPACE_MACROS
    private readonly MacroRunner _runner = new();

    /// <inheritdoc/>
    public string? UnavailableReason => null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> CheckAsync(string code, CancellationToken cancellationToken)
    {
        var diagnostics = await Task.Run(() => _runner.Compile(code, cancellationToken), cancellationToken);
        return diagnostics.Select(d => d.ToString()).ToArray();
    }

    /// <inheritdoc/>
    public async Task<CadMacroOutcome> RunAsync(
        string code,
        CadSession session,
        CommandEngine commands,
        Action<string> output,
        CancellationToken cancellationToken)
    {
        // Compile off the UI thread. The run itself stays on the UI thread because it edits the bound session.
        try
        {
            await Task.Run(() => _runner.Compile(code, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return new CadMacroOutcome(false, "Macro cancelled before it started.");
        }

        var context = new MacroContext(session, commands, output, cancellationToken);
        var result = await _runner.RunAsync(code, context);

        // Errors are part of the summary; warnings are reported separately.
        foreach (var warning in result.Diagnostics.Where(d => !d.IsError))
        {
            output(warning.ToString());
        }

        return new CadMacroOutcome(result.Success, result.Summary);
    }
#else
    /// <inheritdoc/>
    public string? UnavailableReason =>
        "C# macros run in the desktop app. The browser build does not include the C# compiler; "
        + "you can still open, edit and save .csx files here.";

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> CheckAsync(string code, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<string>>([UnavailableReason!]);
    }

    /// <inheritdoc/>
    public Task<CadMacroOutcome> RunAsync(
        string code,
        CadSession session,
        CommandEngine commands,
        Action<string> output,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new CadMacroOutcome(false, UnavailableReason!));
    }
#endif

    /// <inheritdoc/>
    public async Task<CadMacroFile?> OpenAsync()
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            ViewMode = PickerViewMode.List,
        };
        picker.FileTypeFilter.Add(".csx");
        picker.FileTypeFilter.Add(".cs");

        var file = await picker.PickSingleFileAsync();
        if (file is null)
        {
            return null;
        }

        // UTF-8 uses at most four bytes per character, so this rejects oversized files before reading them.
        var properties = await file.GetBasicPropertiesAsync();
        if (properties.Size > MaximumCharacters * 4UL)
        {
            throw new InvalidOperationException("The macro file is too large.");
        }

        var text = await FileIO.ReadTextAsync(file);
        if (text.Length > MaximumCharacters)
        {
            throw new InvalidOperationException("The macro file is too large.");
        }

        return new CadMacroFile(file.Name, text);
    }

    /// <inheritdoc/>
    public async Task<string?> SaveAsync(string suggestedName, string code)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
        };
        picker.FileTypeChoices.Add("C# macro", new List<string> { ".csx" });

        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return null;
        }

        CachedFileManager.DeferUpdates(file);
        await FileIO.WriteTextAsync(file, code);

        // The browser fallback starts the download only when the update completes.
        var status = await CachedFileManager.CompleteUpdatesAsync(file);
        if (status is not (FileUpdateStatus.Complete or FileUpdateStatus.CompleteAndRenamed))
        {
            throw new IOException($"The file provider did not complete saving {file.Name} ({status}).");
        }

        return file.Name;
    }
}
