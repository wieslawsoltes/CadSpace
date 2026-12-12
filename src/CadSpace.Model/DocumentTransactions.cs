namespace CadSpace.Model;

/// <summary>
/// Transaction support for <see cref="CadDocument"/>.
/// </summary>
public sealed partial class CadDocument
{
    private CadTransaction? _transaction;

    /// <summary>
    /// Gets a value indicating whether a transaction is open.
    /// </summary>
    public bool InTransaction => _transaction is not null;

    /// <summary>
    /// Starts a transaction that turns all following edits into one Undo step.
    /// </summary>
    /// <remarks>Transactions do not nest. Undo, Redo and Load are refused while one is open.</remarks>
    /// <param name="name">The name of the resulting Undo step.</param>
    /// <returns>The open transaction. Dispose it to roll back unless it was committed.</returns>
    /// <exception cref="InvalidOperationException">Another transaction is open.</exception>
    public CadTransaction BeginTransaction(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A transaction name is required.", nameof(name));
        }

        if (_transaction is not null)
        {
            throw new InvalidOperationException($"The transaction '{_transaction.Name}' is still open.");
        }

        _transaction = new CadTransaction(this, name, Drawing);
        return _transaction;
    }

    internal void EndTransaction(CadTransaction transaction, bool commit)
    {
        if (!ReferenceEquals(transaction, _transaction))
        {
            return;
        }

        _transaction = null;
        if (Drawing == transaction.Start)
        {
            return;
        }

        if (commit)
        {
            PushUndo(transaction.Name, transaction.Start);
        }
        else
        {
            Drawing = transaction.Start;
            Notify();
        }
    }

    private void PushUndo(string name, Drawing state)
    {
        _undo.Push((name, state));
        _redo.Clear();

        if (_undo.Count > MaximumUndoSteps)
        {
            var retained = _undo.Take(MaximumUndoSteps).Reverse().ToArray();
            _undo.Clear();
            foreach (var item in retained)
            {
                _undo.Push(item);
            }
        }
    }

    private void ThrowIfInTransaction()
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                $"Undo, Redo and Load are unavailable while '{_transaction.Name}' is running.");
        }
    }
}
