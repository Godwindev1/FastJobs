
namespace FastJobs;
using FastJobs.Persistence;
/// <summary>
/// Provides decoupled helper functions for managing job state transitions and state history.
/// Handles atomicity of state changes by ensuring StateHistory entries and Job updates are coordinated.
/// </summary>
public class StateHelpers
{
    private readonly IJobRepository _jobRepository;
    private readonly IStateHistoryRepository _stateHistoryRepository;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;

    public StateHelpers(IJobRepository jobRepository, IStateHistoryRepository stateHistoryRepository, IUnitOfWorkFactory unitOfWorkFactory)
    {
        _jobRepository = jobRepository;
        _stateHistoryRepository = stateHistoryRepository;
        _unitOfWorkFactory = unitOfWorkFactory;
    }

    /// <summary>
    /// Updates a job's state and creates a corresponding state history entry atomically.
    /// 
    /// This method performs the following operations in order:
    /// 1. Retrieves the current job by ID
    /// 2. Creates a StateHistory entry with the new state information
    /// 3. Updates the Job with the new state and the new StateHistory ID
    /// 
    /// The state history insert and job update are committed or rolled back together.
    /// </summary>
    /// <param name="jobId">The ID of the job to update</param>
    /// <param name="newStateName">The new state name (e.g., QueueStateTypes.Completed, QueueStateTypes.Failed)</param>
    /// <param name="reason">The reason for the state change (e.g., "Job Has Been Completed", "Max Retries Exceeded")</param>
    /// <param name="data">Additional context data associated with the state change (e.g., exception message)</param>
    /// <param name="cancellationToken">Cancellation token for async operation</param>
    /// <returns>The ID of the created StateHistory entry</returns>
    /// <exception cref="InvalidOperationException">Thrown if the job is not found</exception>
    /// <exception cref="InvalidOperationException">Thrown if state creation or job update fails</exception>
    public async Task<long> UpdateJobStateAsync(
        long jobId,
        string newStateName,
        string reason,
        string data = "",
        CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await _unitOfWorkFactory.BeginAsync(cancellationToken);
        var stateHistoryId = await UpdateJobStateAsync(
            unitOfWork,
            jobId,
            newStateName,
            reason,
            data,
            cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
        return stateHistoryId;
    }

    /// <summary>
    /// Updates a job state within a caller-owned unit of work. The caller is responsible for committing it.
    /// </summary>
    public async Task<long> UpdateJobStateAsync(
        IUnitOfWork unitOfWork,
        long jobId,
        string newStateName,
        string reason,
        string data = "",
        CancellationToken cancellationToken = default)
    {

        var originalJob = await _jobRepository.GetByIdAsync(unitOfWork, jobId, cancellationToken);
        if (originalJob == null)
        {
            throw new InvalidOperationException($"Job with ID {jobId} not found. Cannot update state of non-existent job.");
        }

        var stateEntry = new State
        {
            JobID = jobId,
            StateName = newStateName,
            Reason = reason,
            data = data,
            CreatedAt = DateTimeOffset.UtcNow
        };

        long createdStateHistoryId;
        try
        {
            createdStateHistoryId = await _stateHistoryRepository.InsertAsync(unitOfWork, stateEntry, cancellationToken);
        }
        catch (Exception stateEx)
        {
            throw new InvalidOperationException(
                $"Failed to create StateHistory entry for job {jobId}. State: {newStateName}, Reason: {reason}",
                stateEx);
        }

        var jobToUpdate = await _jobRepository.GetByIdAsync(unitOfWork, jobId, cancellationToken);
        if (jobToUpdate == null)
        {
            throw new InvalidOperationException($"Job with ID {jobId} was deleted between read and write operations.");
        }

        jobToUpdate.StateName = newStateName;
        jobToUpdate.stateID = createdStateHistoryId;

        try
        {
            var updateResult = await _jobRepository.UpdateByIdAsync(unitOfWork, jobToUpdate, cancellationToken);
            if (updateResult == 0)
                throw new InvalidOperationException($"Job update returned 0 rows affected. Job ID: {jobId}");
        }
        catch (Exception jobUpdateEx)
        {
            throw new InvalidOperationException(
                $"Failed to update job {jobId} with new state {newStateName}. Created StateHistory ID: {createdStateHistoryId}.",
                jobUpdateEx);
        }

        return createdStateHistoryId;
    }

    /// <summary>
    /// Validates that the provided state name is a known state type.
    /// </summary>
    /// <param name="stateName">The state name to validate</param>
    /// <returns>true if valid, false otherwise</returns>
    public bool IsValidStateName(string stateName)
    {
        return stateName == QueueStateTypes.Enqueued ||
               stateName == QueueStateTypes.Scheduled ||
               stateName == QueueStateTypes.Processing ||
               stateName == QueueStateTypes.Completed ||
               stateName == QueueStateTypes.Failed;
    }
}
