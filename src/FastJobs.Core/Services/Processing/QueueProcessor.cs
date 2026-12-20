using FastJobs.Persistence;
using Microsoft.Extensions.Logging;

namespace FastJobs;
public class QueueNames
{
    public const string Default = "Default";
    public const string Critical = "Critical";
    public const string LowPriority = "LowPriority";
}

/// <summary>
/// QueueProcessor is Responsible for Rettrieving A Job From the DB queue And Locking The DB entry And Returning Lock and Entry 
/// </summary>
internal class QueueProcessor
{
    private readonly IQueueRepository _queueRepo;
    private readonly IJobRepository _JobRepository;
    private readonly LockProvider _lockProvider;
    private readonly StateHelpers _stateHelpers;
    private readonly IUnitOfWorkFactory _unitOfWorkFactory;
    private ILogger<QueueProcessor> _logger;

    public QueueProcessor(IQueueRepository queueRepository, IJobRepository jobRepository, IStateHistoryRepository stateRepo, IUnitOfWorkFactory unitOfWorkFactory, LockProvider lockProvider, ILogger<QueueProcessor> logger)
    {
        _queueRepo = queueRepository;
        _JobRepository = jobRepository;
        _lockProvider = lockProvider;
        _unitOfWorkFactory = unitOfWorkFactory;
        _stateHelpers = new StateHelpers(jobRepository, stateRepo, unitOfWorkFactory);
        _logger = logger;
    }

    private Task<SessionDatabaseLock?> LockQueueItem(string QueueEntryID, string JobID, CancellationToken cancellationToken)
    {
      return  _lockProvider.AcquireLock($"FastJobs.{QueueEntryID}.{JobID}", TimeSpan.FromMinutes(5), cancellationToken);   
    }


    public async Task<bool> IsQueueEmpty(string QueueName, CancellationToken cancellationToken)
    {
        var result = await _queueRepo.Dequeue(QueueName, cancellationToken);
        if(result == null)
        {
            return true;
        }

        return false;
    }

    public async Task<bool> AllQueuesEmpty(CancellationToken cancellationToken)
    {
       bool exists = await _queueRepo.ExistsAny(cancellationToken);
       return !exists;
    }

    public async Task<Tuple<Queue, SessionDatabaseLock>?> Dequeue(CancellationToken cancellationToken)
    {
        Queue<string> QueueNamesToCheck = new Queue<string>();
        QueueNamesToCheck.Enqueue(QueueNames.Critical);
        QueueNamesToCheck.Enqueue(QueueNames.Default);  
        QueueNamesToCheck.Enqueue(QueueNames.LowPriority);

        //Dequeue from each queue in order of priority until we find a job to process or exhaust all queues
        while (QueueNamesToCheck.Count > 0)
        {
            var queueName = QueueNamesToCheck.Dequeue();
            var result = await DequeueAsync(queueName, cancellationToken);
            if (result != null)
            {
                return result;
            }
        }

        return null;
    }

    public async Task<Tuple<Queue, SessionDatabaseLock>?> DequeueAsync(string QueueName, CancellationToken cancellationToken)
    {
        Queue? Entry = await _queueRepo.Dequeue(QueueName, cancellationToken);

        if (Entry != null)
        {
            SessionDatabaseLock CurrentWorkerHeldLock = await LockQueueItem(Entry.Id.ToString(), Entry.JobId.ToString(), cancellationToken);

            try
            {
                var Job = await _JobRepository.GetByIdAsync(Entry.JobId, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"Job {Entry.JobId} referenced by queue entry {Entry.Id} was not found.");

                var JobId = Job.Id
                    ?? throw new InvalidOperationException(
                        $"Job referenced by queue entry {Entry.Id} has no Id.");

                await _stateHelpers.UpdateJobStateAsync(
                    JobId,
                    QueueStateTypes.Dequeued,
                    $"Job #{JobId} of Type {Job.MethodDeclaringTypeName} Has Been Dequeued",
                    data: "",
                    cancellationToken);

                Entry.isDequeued = true;
                await _queueRepo.Update(Entry, cancellationToken);

                return new Tuple<Queue, SessionDatabaseLock>(Entry, CurrentWorkerHeldLock);
            }
            catch
            {
                try
                {
                    await CurrentWorkerHeldLock.DisposeAsync();
                }
                catch (Exception ReleaseEx)
                {
                    _logger.LogError(ReleaseEx, "Failed to release lock for queue entry {QueueId} after a dequeue failure.", Entry.Id);
                }
                throw;
            }
        }

        return null;
    }

    public async Task ExpireJobAsync(Queue JobQueueEntry, SessionDatabaseLock QueueLock)
    {
        //NOTE: Intentionally no CancellationToken — finalisation operation must complete to avoid orphaned locks
        try
        {
            
            // Update job state with atomic state history creation and rollback support
            await _stateHelpers.UpdateJobStateAsync(
                JobQueueEntry.JobId,
                QueueStateTypes.Expired,
                 $"Job #{JobQueueEntry.JobId} Has Expired",
                data: "");

            await _queueRepo.RemoveAsync(JobQueueEntry.Id);
        }
        finally
        {
            await QueueLock.DisposeAsync();
        }
                        
    }

    public async Task CompleteJobAsync(Queue JobQueueEntry, SessionDatabaseLock QueueLock)
    {
        //NOTE: Intentionally no CancellationToken — finalisation operation must complete to avoid orphaned locks
        try
        {
            
            // Update job state with atomic state history creation and rollback support
            await _stateHelpers.UpdateJobStateAsync(
                JobQueueEntry.JobId,
                QueueStateTypes.Completed,
                $"Job #{JobQueueEntry.JobId}  Has Been  Completed",
                data: "");

            await _queueRepo.RemoveAsync(JobQueueEntry.Id);
        }
        finally
        {
            await QueueLock.DisposeAsync();
        }
    }




    internal async Task FailJobAsync(Job job, Queue QueueEntry, SessionDatabaseLock QueueLock, string ExceptionMessage)
    {
        //NOTE: Intentionally no CancellationToken — compensating operation must complete
        // Update job state with atomic state history creation and rollback support
        try {
        await _stateHelpers.UpdateJobStateAsync(
            job.Id ?? 0,
            QueueStateTypes.Failed,
            $"Job #{job.Id} of Type {job.MethodDeclaringTypeName} Has Failed As Many As {job.MaxRetries} Times Or Was Intentionally Terminated",
            data: ExceptionMessage);

        
            await _queueRepo.RemoveAsync(QueueEntry.Id);
        }
        finally
        {
            await QueueLock.DisposeAsync();
        }
            
    }

    public async Task RequeueJobAsync(Queue JobQueueEntry, SessionDatabaseLock QueueLock, ScopeManager Scope,  string ExceptionMessage = "")
    {  
        //TODO: REqueue Would Now Take in A TimeSpan And Use Scheduling to Schedule The JOB with Exponential Backopff Properly 
        //NOTE: Intentionally no CancellationToken — compensating operation must complete to maintain job state consistency
        try {
            var Job = await _JobRepository.GetByIdAsync(JobQueueEntry.JobId);
            
            if (Job == null)
            {
                return;
            }

            if(Job.RetryCount >= Job.MaxRetries)
            {
                await FailJobAsync(Job, JobQueueEntry, QueueLock,  ExceptionMessage);
                return;
            }

            FastJobsOptions Options = Scope.Resolve<FastJobsOptions>();
            var ScehduledJobRepository = Scope.Resolve<IScheduledJobRepository>();

            var TimeSpan = Math.Min(Options.MaxJobRetryDelay.TotalSeconds, 
                                Math.Pow(2, Job.RetryCount) * Options.JobRetryDelayBase.TotalSeconds)
                                + Random.Shared.NextDouble() * Options.Jitter.TotalSeconds;
            
            Scope.Resolve<ILogger<QueueProcessor>>().LogInformation("TImespan For Backoff {Time}", TimeSpan);

            var processingServer = Scope.Resolve<ProcessingServer>();
            await using (var unitOfWork = await _unitOfWorkFactory.BeginAsync())
            {
                var removed = await _queueRepo.RemoveAsync(unitOfWork, JobQueueEntry.Id);
                if (!removed)
                    throw new InvalidOperationException($"Queue entry {JobQueueEntry.Id} could not be removed for retry.");

                await JobRetryScheduler.RescheduleAsync(
                    unitOfWork: unitOfWork,
                    job: Job,
                    scheduledTime: DateTimeOffset.UtcNow.AddSeconds(TimeSpan),
                    jobRepository: _JobRepository,
                    stateHelpers: _stateHelpers,
                    scheduledJobRepository: ScehduledJobRepository);
                await unitOfWork.CommitAsync();
            }

            processingServer.NotifyScheduledJobAdded();

        }
        finally 
        {
            await QueueLock.DisposeAsync();
        }

       
    }

}
