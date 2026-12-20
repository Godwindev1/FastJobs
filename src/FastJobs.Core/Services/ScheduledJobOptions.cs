using Microsoft.Extensions.DependencyInjection;
using FastJobs.Persistence;
namespace FastJobs {
  public class ScheduledJobOptions<TJob> where TJob : class, IBackGroundJob
{
    private readonly Job _job;
    private readonly IServiceScopeFactory _scopeFactory;
    private DateTimeOffset _scheduledTime = DateTimeOffset.UtcNow.AddHours(1); // Default: 1 hour from now
    private readonly List<Action<AfterActionBuilder>> _afterActionConfigs = new();

    internal ScheduledJobOptions(Job job, IServiceScopeFactory factory)
    {
        _job = job;
        _scopeFactory = factory;

        SetPriority(JobPriority.High);
    }

    public ScheduledJobOptions<TJob> WithMisfirePolicy(MisfirePolicy policy)
    {
        _job.misfirePolicy = (int)policy;
        return this;
    }

    public ScheduledJobOptions<TJob> SetPriority(JobPriority priority)
    {
        _job.Priority = (int)priority;
        return this;
    }

    public ScheduledJobOptions<TJob> AddAfterAction(Action<AfterActionBuilder> configure)
    {
        _afterActionConfigs.Add(configure);
        return this;
    }


    public ScheduledJobOptions<TJob> RunAt(DateTime scheduledTime)
    {
        var scheduledOffset = scheduledTime.ToUtcOffsetStrict();
        if (scheduledOffset <= DateTimeOffset.UtcNow)
        {
            throw new ArgumentException("Scheduled time must be in the future.", nameof(scheduledTime));
        }
        _scheduledTime = scheduledOffset;
        return this;
    }

    public ScheduledJobOptions<TJob> WaitDelay(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
        {
            throw new ArgumentException("Delay must be greater than zero.", nameof(delay));
        }
        _scheduledTime = DateTimeOffset.UtcNow.Add(delay);
        return this;
    } 

    public ScheduledJobOptions<TJob> SetMaxRetryCount(int retryCount)
    {
        _job.MaxRetries = retryCount;
        return this;
    }

    public ScheduledJobOptions<TJob> SetExpiresAt(DateTime expiresAt)
    {
        _job.ExpiresAt = expiresAt.ToUtcOffsetStrict();
        return this;
    }

    /// <summary>
    /// Saves the job and schedules it for later execution.
    /// Job is stored but NOT enqueued - it will be picked up by ScheduledJobService when its scheduled time arrives.
    /// </summary>
    public async Task Start(CancellationToken cancellationToken = default)
    {
        using var Scope = new ScopeManager(this._scopeFactory);

        var jobRepository             = Scope.Resolve<IJobRepository>();
        var stateHistoryRepository    = Scope.Resolve<IStateHistoryRepository>();
        var scheduledJobRepository    = Scope.Resolve<IScheduledJobRepository>();
        var afterActionRepository      = Scope.Resolve<IAfterActionRepository>();
        var ProcessingServer = Scope.Resolve<ProcessingServer>();
        await using var unitOfWork = await Scope.Resolve<IUnitOfWorkFactory>().BeginAsync(cancellationToken);

        // Insert the job
        var jobId = await jobRepository.InsertAsync(unitOfWork, _job, cancellationToken);

        // Create state history entry
        var state = new State
        {
            JobID     = jobId,
            StateName = QueueStateTypes.Scheduled,
            Reason    = $"Scheduled Job #{_job.Id} for execution at {_scheduledTime:O}",
            data      = $"Scheduled to {_scheduledTime:O}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var stateId = await stateHistoryRepository.InsertAsync(unitOfWork, state, cancellationToken);

        // Update job with state ID and mark as Scheduled type
        await jobRepository.UpdateByIdAsync(unitOfWork, jobId, "stateID = @stateID, StateName = @StateName, JobType = @JobType",
            new Job 
            { 
                stateID = stateId, 
                StateName = QueueStateTypes.Scheduled,
                JobType = JobTypes.Scheduled
            }, cancellationToken);


        // Insert into ScheduledJobs table - will NOT be in active queue yet
        var scheduledJobInfo = new ScheduledJobInfo
        {
            JobId = jobId,
            ScheduledTo = _scheduledTime
        };

        await scheduledJobRepository.InsertAsync(unitOfWork, scheduledJobInfo, cancellationToken);

        await BuildAfterActionChainAsync(unitOfWork, jobId, afterActionRepository, jobRepository, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
        ProcessingServer.NotifyScheduledJobAdded();

    }


    private async Task BuildAfterActionChainAsync(
        IUnitOfWork unitOfWork,
        long jobId,
        IAfterActionRepository afterActionRepository,
        IJobRepository jobRepository,
        CancellationToken cancellationToken)
        {
            if (_afterActionConfigs.Count == 0) return;

            long lastInsertedId = 0;

            for (int i = 0; i < _afterActionConfigs.Count; i++)
            {
                var builder = new AfterActionBuilder();
                _afterActionConfigs[i](builder);

                var model = builder.Build(jobId, chainNo: i, lastActionId: lastInsertedId);
                var insertedId = await afterActionRepository.InsertAsync(unitOfWork, model, cancellationToken);

                // Link the previous action's NextActionId to this one
                if (lastInsertedId != 0)
                {
                    await afterActionRepository.UpdateByIdAsync(
                        unitOfWork,
                        lastInsertedId,
                        "NextActionId = @NextActionId",
                        new AfterActionModel { NextActionID = insertedId },
                        cancellationToken);
                }

                if(i == 0)
                {
                    //Update Job With First ID
                    await jobRepository.UpdateByIdAsync(unitOfWork, jobId, "AfterActionId = @AfterActionId",
                    new Job { AfterActionId = insertedId }, cancellationToken);
                }

                lastInsertedId = insertedId;
            }
        }

    }
}



