using System.Data.Common;

namespace FastJobs.Persistence;

/// <summary>
/// Owns one database connection and its transaction for an explicit workflow.
/// Use sequentially; a connection and transaction must not be shared by concurrent operations.
/// Disposing before commit rolls back the transaction.
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    /// <summary>The connection shared by repository calls that receive this unit of work.</summary>
    DbConnection Connection { get; }

    /// <summary>The active transaction, or null before a transaction is started.</summary>
    DbTransaction? Transaction { get; }

    Task BeginTransactionAsync(CancellationToken cancellationToken = default);
    Task CommitAsync(CancellationToken cancellationToken = default);
}
