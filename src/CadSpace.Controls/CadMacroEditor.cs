using CadSpace.Engine;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace CadSpace.Controls;

/// <summary>
/// A reusable C# macro editor with source, check, run, stop, open, save and output.
/// </summary>
public sealed class CadMacroEditor : UserControl
{
    /// <summary>
    /// The example macro shown in a new editor.
    /// </summary>
    public const string Sample = """
        // C# macro. Globals: P, Polar, Line, Circle, Arc, Polyline, Rectangle, Text, UseLayer,
        // Entities, Selection, Select, Move, Rotate, Scale, Copy, Replace, Erase, Command, Print.
        // The whole run is one Undo step; an exception restores the drawing.
        UseLayer("Macro", 0xFF4A9DE9);
        var center = P(0, 0);
        for (var i = 0; i < 12; i++)
        {
            var p = Polar(center, 100, i * 30);
            Circle(p, 10);
            Line(center, p);
        }

        Print($"Visible objects: {Entities.Count()}");
        """;

    private const string IndentText = "    ";

    private readonly ICadMacroHost? _host;
    private readonly Func<(CadSession Session, CommandEngine Commands)?> _target;
    private readonly TextBox _output;
    private readonly TextBlock _title = CadTheme.Text(string.Empty, 12, CadTheme.Muted);
    private readonly Button _runButton;
    private readonly Button _checkButton;
    private readonly Button _stopButton;
    private readonly Button _openButton;
    private readonly Button _saveButton;
    private CancellationTokenSource? _running;

    /// <summary>
    /// Initializes a new instance of the <see cref="CadMacroEditor"/> class.
    /// </summary>
    /// <param name="host">The macro host, or <see langword="null"/> to allow viewing only.</param>
    /// <param name="target">Returns the active session and command engine, or <see langword="null"/>.</param>
    /// <param name="code">The initial macro source.</param>
    /// <param name="fileName">The initial file name.</param>
    public CadMacroEditor(
        ICadMacroHost? host,
        Func<(CadSession Session, CommandEngine Commands)?> target,
        string code,
        string fileName)
    {
        _host = host;
        _target = target ?? throw new ArgumentNullException(nameof(target));
        FileName = fileName;

        var monospace = new FontFamily("Consolas, Cascadia Mono, Menlo, DejaVu Sans Mono, monospace");

        Code = new TextBox
        {
            Text = code,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = monospace,
            FontSize = 12,
            Height = 330,
            IsSpellCheckEnabled = false,
        };
        CadUi.Identify(Code, "macro.code", "C# macro source");
        ScrollViewer.SetHorizontalScrollBarVisibility(Code, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(Code, ScrollBarVisibility.Auto);
        Code.KeyDown += OnCodeKeyDown;

        _output = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = monospace,
            FontSize = 11,
            Height = 130,
            PlaceholderText = "Macro output",
        };
        CadUi.Identify(_output, "macro.output", "Macro output");
        ScrollViewer.SetVerticalScrollBarVisibility(_output, ScrollBarVisibility.Auto);

        _runButton = CadUi.TextButton("Run (F5)", () => _ = RunAsync(), "macro.run");
        _checkButton = CadUi.TextButton("Check", () => _ = CheckAsync(), "macro.check");
        _stopButton = CadUi.TextButton("Stop", Cancel, "macro.stop");
        _openButton = CadUi.TextButton("Open…", () => _ = OpenAsync(), "macro.open");
        _saveButton = CadUi.TextButton("Save…", () => _ = SaveAsync(), "macro.save");
        var sampleButton = CadUi.TextButton("Example", () => Code.Text = Sample, "macro.sample");
        var clearButton = CadUi.TextButton("Clear output", () => _output.Text = string.Empty, "macro.clear");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var button in new[] { _runButton, _checkButton, _stopButton, _openButton, _saveButton, sampleButton, clearButton })
        {
            buttons.Children.Add(button);
        }

        var panel = new StackPanel { Spacing = 8, MinWidth = 560 };
        panel.Children.Add(_title);
        panel.Children.Add(Code);
        panel.Children.Add(buttons);
        panel.Children.Add(_output);
        Content = panel;

        UpdateState();
        if (host?.UnavailableReason is string reason)
        {
            AppendOutput(reason);
        }
    }

    /// <summary>
    /// Occurs when a run completes, with a one-line summary for the command history.
    /// </summary>
    public event Action<string>? Message;

    /// <summary>
    /// Gets the macro source text box.
    /// </summary>
    public TextBox Code { get; }

    /// <summary>
    /// Gets the name of the macro file shown in the editor.
    /// </summary>
    public string FileName { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a check or run is in progress.
    /// </summary>
    public bool IsRunning => _running is not null;

    /// <summary>
    /// Requests cancellation of the current check or run.
    /// </summary>
    public void Cancel()
    {
        _running?.Cancel();
    }

    private void OnCodeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F5)
        {
            _ = RunAsync();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Tab)
        {
            InsertIndent();
            e.Handled = true;
        }
    }

    private void InsertIndent()
    {
        var start = Code.SelectionStart;
        var text = Code.Text;
        Code.Text = text[..start] + IndentText + text[(start + Code.SelectionLength)..];
        Code.SelectionStart = start + IndentText.Length;
    }

    private void UpdateState()
    {
        var available = _host is not null && _host.UnavailableReason is null;
        var busy = IsRunning;

        _runButton.IsEnabled = available && !busy;
        _checkButton.IsEnabled = available && !busy;
        _stopButton.IsEnabled = busy;
        _openButton.IsEnabled = _host is not null && !busy;
        _saveButton.IsEnabled = _host is not null && !busy;
        Code.IsReadOnly = busy;
        _title.Text = busy ? $"{FileName} — running…" : FileName;
    }

    private void AppendOutput(string line)
    {
        _output.Text = _output.Text.Length == 0 ? line : $"{_output.Text}\n{line}";
        _output.SelectionStart = _output.Text.Length;
    }

    private async Task CheckAsync()
    {
        if (_host is null || IsRunning)
        {
            return;
        }

        _running = new CancellationTokenSource();
        UpdateState();
        try
        {
            var diagnostics = await _host.CheckAsync(Code.Text, _running.Token);
            AppendOutput(diagnostics.Count == 0 ? "No errors or warnings." : string.Join("\n", diagnostics));
        }
        catch (OperationCanceledException)
        {
            AppendOutput("Check cancelled.");
        }
        catch (Exception error)
        {
            AppendOutput(error.Message);
        }
        finally
        {
            EndRun();
        }
    }

    private async Task RunAsync()
    {
        if (_host is null || IsRunning || _host.UnavailableReason is not null)
        {
            return;
        }

        if (_target() is not var (session, commands))
        {
            AppendOutput("No active drawing.");
            return;
        }

        _running = new CancellationTokenSource();
        UpdateState();
        AppendOutput($"— Running {FileName} —");
        try
        {
            var outcome = await _host.RunAsync(Code.Text, session, commands, AppendOutput, _running.Token);
            AppendOutput(outcome.Summary);
            Message?.Invoke($"Macro {FileName}: {outcome.Summary.Split('\n')[0]}");
        }
        catch (Exception error)
        {
            AppendOutput(error.Message);
        }
        finally
        {
            EndRun();
        }
    }

    private void EndRun()
    {
        _running?.Dispose();
        _running = null;
        UpdateState();
    }

    private async Task OpenAsync()
    {
        if (_host is null)
        {
            return;
        }

        try
        {
            var file = await _host.OpenAsync();
            if (file is null)
            {
                return;
            }

            Code.Text = file.Code;
            FileName = file.Name;
            UpdateState();
            AppendOutput($"Opened {file.Name}.");
        }
        catch (Exception error)
        {
            AppendOutput(error.Message);
        }
    }

    private async Task SaveAsync()
    {
        if (_host is null)
        {
            return;
        }

        try
        {
            var name = await _host.SaveAsync(FileName, Code.Text);
            if (name is null)
            {
                return;
            }

            FileName = name;
            UpdateState();
            AppendOutput($"Saved {name}.");
        }
        catch (Exception error)
        {
            AppendOutput(error.Message);
        }
    }
}
