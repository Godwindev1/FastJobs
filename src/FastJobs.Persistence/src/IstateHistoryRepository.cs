
namespace FastJobs.Persistence;
public interface IStateHistoryRepository
{
    Task<long> InsertAsync(State job, CancellationToken cancellationToken = default);
    Task<long> InsertAsync(IUnitOfWork unitOfWork, State job, CancellationToken cancellationToken = default);
    Task<State?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<JobTimestamps?> GetTimestampsByJobIdAsync(long jobId, CancellationToken cancellationToken = default);

    Task InsertAsync(IEnumerable<State> states, CancellationToken cancellationToken = default);
    Task InsertAsync(IUnitOfWork unitOfWork, IEnumerable<State> states, CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft deletes a StateHistory entry by marking it with a DeletedAt timestamp.
    /// The entry remains in the database for audit purposes but is excluded from normal queries.
    /// This is used for rolling back failed state transitions while maintaining the audit trail.
    /// </summary>
    /// <param name="id">The ID of the state history entry to soft delete</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Number of rows affected (1 if successful, 0 if not found)</returns>
    Task<int> SoftDeleteByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<int> SoftDeleteByIdAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken = default);
}