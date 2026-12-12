namespace CadSpace.Model;

/// <summary>
/// Groups several <see cref="CadDocument.Edit"/> calls into one Undo step.
/// </summary>
/// <remarks>
/// Disposing the transaction without calling <see cref="Commit"/> restores the drawing that
/// existed when the transaction started. Create transactions with <see cref="CadDocument.BeginTransaction"/>.
/// </remarks>
public sealed class CadTransaction : IDisposable
{
    private readonly CadDocument _document;

    internal CadTransaction(CadDocument document, string name, Drawing start)
    {
        _document = document;
        Name = name;
        Start = start;
    }

    /// <summary>
    /// Gets the name of the Undo step created by <see cref="Commit"/>.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the drawing that existed when the transaction started.
    /// </summary>
    public Drawing Start { get; }

    /// <summary>
    /// Gets a value indicating whether the transaction was committed or rolled back.
    /// </summary>
    public bool IsCompleted { get; private set; }

    /// <summary>
    /// Publishes all edits made since the transaction started as one Undo step.
    /// </summary>
    public void Commit()
    {
        Complete(commit: true);
    }

    /// <summary>
    /// Restores the drawing from the start of the transaction without creating an Undo step.
    /// </summary>
    public void Rollback()
    {
        Complete(commit: false);
    }

    /// <summary>
    /// Rolls back the transaction unless it was already committed.
    /// </summary>
    public void Dispose()
    {
        Rollback();
    }

    private void Complete(bool commit)
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        _document.EndTransaction(this, commit);
    }
}
