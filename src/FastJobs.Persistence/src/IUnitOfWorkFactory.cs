namespace FastJobs.Persistence;

/// <summary>Creates explicit units of work using the configured database connection factory.</summary>
public interface IUnitOfWorkFactory
{
    /// <summary>Opens a connection and begins a transaction owned by the returned unit of work.</summary>
    Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken = default);
}
