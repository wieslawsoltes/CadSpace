using CadSpace.Engine;
using Microsoft.UI.Xaml.Controls;

namespace CadSpace.Controls;

/// <summary>
/// The C# macro editor dialog of <see cref="CadWorkspace"/>.
/// </summary>
public sealed partial class CadWorkspace
{
    private string _macroCode = CadMacroEditor.Sample;
    private string _macroName = "macro.csx";

    /// <summary>
    /// Gets or sets the application-supplied macro host. When <see langword="null"/>, the editor can only show source.
    /// </summary>
    public ICadMacroHost? MacroHost { get; set; }

    private async void ShowMacroEditor()
    {
        if (_optionsDialog || _styleDialog || _selectionDialog || _session is null || XamlRoot is null)
        {
            return;
        }

        _optionsDialog = true;
        CadMacroEditor? editor = null;
        try
        {
            editor = new CadMacroEditor(MacroHost, GetMacroTarget, _macroCode, _macroName);
            editor.Message += CommandLine.AddMessage;

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "C# Macros",
                Content = editor,
                CloseButtonText = "Close",
            };
            dialog.Resources["ContentDialogMaxWidth"] = 960.0;
            CadUi.DescribeDialog(dialog, "macro.dialog");

            // Closing the dialog stops a running macro; the runner then restores the drawing.
            dialog.Closing += (_, _) => editor.Cancel();
            await dialog.ShowAsync();
        }
        catch (Exception error)
        {
            CommandLine.AddMessage(error.Message);
        }
        finally
        {
            if (editor is not null)
            {
                _macroCode = editor.Code.Text;
                _macroName = editor.FileName;
                editor.Message -= CommandLine.AddMessage;
            }

            _optionsDialog = false;
            CommandLine.FocusInput();
        }
    }

    private (CadSession Session, CommandEngine Commands)? GetMacroTarget()
    {
        return _session is not null && _commands is not null ? (_session, _commands) : null;
    }
}
