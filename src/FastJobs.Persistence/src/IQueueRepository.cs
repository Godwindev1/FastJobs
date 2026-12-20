namespace FastJobs.Persistence;
public interface IQueueRepository
{
    Task<long> EnqueueAsync(Queue jobEntry, CancellationToken cancellationToken = default);
    Task<long> EnqueueAsync(IUnitOfWork unitOfWork, Queue jobEntry, CancellationToken cancellationToken = default);
    Task<Queue?> GetQueueEntry(long id, CancellationToken cancellationToken = default);
    Task<Queue?> GetByJob(long id, CancellationToken cancellationToken = default);

    Task<List<Queue>> GetAllQueueEntries(CancellationToken cancellationToken = default);
    Task<bool> ExistsAny(CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(long id, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken = default);
    Task<Queue?> Dequeue(string  Queuename, CancellationToken cancellationToken = default);
    public Task<int> Update(Queue queueEntry, CancellationToken cancellationToken = default);

}