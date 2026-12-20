using System.Data.Common;

namespace FastJobs.Persistence;

public sealed class UnitOfWork : IUnitOfWork
{
    private bool _committed;
    private bool _disposed;

    public DbConnection Connection { get; }
    public DbTransaction? Transaction { get; private set; }

    public UnitOfWork(DbConnection connection)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
    }

    public async Task BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Transaction is not null || _committed)
            throw new InvalidOperationException("The unit of work transaction has already been started or completed.");

        Transaction = await Connection.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Transaction is null)
            throw new InvalidOperationException("The unit of work has no active transaction.");

        if (_committed)
            throw new InvalidOperationException("The unit of work transaction has already been committed.");

        await Transaction.CommitAsync(cancellationToken);
        _committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;

        try
        {
            if (Transaction is not null && !_committed)
                await Transaction.RollbackAsync(CancellationToken.None);
        }
        finally
        {
            try
            {
                if (Transaction is not null)
                    await Transaction.DisposeAsync();
            }
            finally
            {
                await Connection.DisposeAsync();
            }
        }
    }
}
