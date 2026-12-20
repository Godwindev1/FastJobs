using Cronos;
using Microsoft.Extensions.DependencyInjection;
using FastJobs.Persistence;

namespace FastJobs;
public class RecurringJobOptions<TJob> where TJob : class, IBackGroundJob
{
    private readonly Job _job;
    private readonly IServiceScopeFactory _scopeFactory;

    // Recurring-specific state
    private DateTimeOffset? _startTime        = null;
    private long?           _intervalTicks    = null;
    private string?         _cronExpression   = null;
    private bool            _isConcurrent     = false;
    private DateTimeOffset? _expiresAt        = null;
    private AfterActionExecutionMode _afterActionExecutionMode = AfterActionExecutionMode.RunPerInstance;

    private readonly List<Action<AfterActionBuilder>> _afterActionConfigs = new();


    private bool _isCronType = false;
    internal RecurringJobOptions(Job job, IServiceScopeFactory factory)
    {
        _job          = job;
        _scopeFactory = factory;

        SetPriority(JobPriority.High);
        
    }

    public RecurringJobOptions<TJob> SetPriority(JobPriority priority)
    {
        _job.Priority = (int)priority;
        return this;
    }

    public RecurringJobOptions<TJob> WithMisfirePolicy(MisfirePolicy policy)
    {
        _job.misfirePolicy = (int)policy;
        return this;
    }

    /// <summary>
    /// Sets the After action chain That Runs After the Final Completion.
    /// </summary>
    public RecurringJobOptions<TJob> AddAfterAction(Action<AfterActionBuilder> configure)
    {
        _afterActionConfigs.Add(configure);
        return this;
    }

    /// <summary>
    /// Controls when the after-action chain runs: on every instance completion (<see cref="AfterActionExecutionMode.RunPerInstance"/>,
    /// the default), or only once this recurring job has no further occurrences left (<see cref="AfterActionExecutionMode.RunAfterFinalCompletion"/>).
    /// </summary>
    public RecurringJobOptions<TJob> SetAfterActionExecutionMode(AfterActionExecutionMode mode)
    {
        _afterActionExecutionMode = mode;
        return this;
    }


    /// <summary>
    /// Sets the absolute UTC time at which the recurring job should first run.
    /// </summary>
    public RecurringJobOptions<TJob> RunAt(DateTime startTime)
    {
        var startOffset = startTime.ToUtcOffsetStrict();
        if (startOffset <= DateTimeOffset.UtcNow)
            throw new ArgumentException("Start time must be in the future.", nameof(startTime));

        _startTime = startOffset;
        return this;
    }

    /// <summary>
    /// Sets the first run time relative to now via a delay.
    /// </summary>
    public RecurringJobOptions<TJob> WaitDelay(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
            throw new ArgumentException("Delay must be greater than zero.", nameof(delay));

        _startTime = DateTimeOffset.UtcNow.Add(delay);
        return this;
    }

    /// <summary>
    /// Sets how often the job repeats after each successful execution.
    /// </summary>
    public RecurringJobOptions<TJob> WithInterval(TimeSpan interval, DateTime startTime)
    {
        var startOffset = startTime.ToUtcOffsetStrict();
        if (startOffset <= DateTimeOffset.UtcNow)
            throw new ArgumentException("Start time must be in the future.", nameof(startTime));

        _startTime = startOffset;

        _isCronType = false;
        if (interval <= TimeSpan.Zero)
            throw new ArgumentException("Interval must be greater than zero.", nameof(interval));

        _intervalTicks = interval.Ticks;
        return this;
    }

    /// <summary>
    /// Attaches an explicit cron expression (5-field standard or 6-field with seconds).
    /// </summary>
    public RecurringJobOptions<TJob> AddCronExpression(string cronExpression)
    {
        _isCronType = true;
        if (string.IsNullOrWhiteSpace(cronExpression))
            throw new ArgumentException("Cron expression cannot be empty.", nameof(cronExpression));

        // Validate eagerly so the error surfaces at registration time, not at scheduling time.
        ParseCron(cronExpression);

        _cronExpression = cronExpression;
        return this;
    }


    /// <summary>
    /// Sets the maximum number of times this job will be retried on failure.
    /// </summary>
    public RecurringJobOptions<TJob> SetMaxRetryCount(int retryCount)
    {
        if (retryCount < 0)
            throw new ArgumentException("Retry count cannot be negative.", nameof(retryCount));

        _job.MaxRetries = retryCount;
        return this;
    }


    /// <summary>
    /// Sets the UTC datetime after which this recurring job will no longer be scheduled.
    /// </summary>
    public RecurringJobOptions<TJob> SetExpiresAt(DateTime expiresAt)
    {
        var expiresOffset = expiresAt.ToUtcOffsetStrict();
        if (expiresOffset <= _startTime)
            throw new ArgumentException("Expiry must be after the job start time.", nameof(expiresAt));

        _expiresAt = expiresOffset;
        return this;
    }


    /// <summary>
    /// Allows a new instance of this job to start even if a previous instance is still running.
    /// Defaults to false (non-concurrent) if not called.
    /// </summary>
    public RecurringJobOptions<TJob> AllowConcurrentExecution()
    {
        _isConcurrent = true;
        return this;
    }

    /// <summary>
    /// Persists the recurring job configuration and registers it for repeated execution.
    /// The first run time is determined by <see cref="RunAt"/> or <see cref="WaitDelay"/>;
    /// subsequent runs are driven by <see cref="WithInterval"/> or the attached cron expression.
    /// </summary>
    public async Task Start(CancellationToken cancellationToken = default)
    {
        // Validate exactly one schedule type is set
        if (_isCronType && string.IsNullOrWhiteSpace(_cronExpression))
            throw new InvalidOperationException("Cron expression must be set for cron-based scheduling.");
        if (!_isCronType && !_intervalTicks.HasValue)
            throw new InvalidOperationException("Interval must be set for interval-based scheduling.");
        if (_isCronType && _intervalTicks.HasValue)
            throw new InvalidOperationException("Cannot set both cron expression and interval.");

        if (_startTime == null)
        {
            if (_isCronType)
            {
                var nextOccurrence = ComputeNextOccurrence(_cronExpression!, DateTime.UtcNow)
                    ?? throw new InvalidOperationException($"Cron expression '{_cronExpression}' produces no occurrences.");
                _startTime = nextOccurrence.ToUtcOffsetStrict();
            }
            else
            {
                _startTime = DateTimeOffset.UtcNow;
            }
        }

        using var scope = new ScopeManager(_scopeFactory);

        var jobRepository = scope.Resolve<IJobRepository>();
        var stateHistoryRepository = scope.Resolve<IStateHistoryRepository>();
        var recurringJobRepository = scope.Resolve<IRecurringJobRepository>();
        var scheduledJobRepository = scope.Resolve<IScheduledJobRepository>();
        var afterActionRepository   = scope.Resolve<IAfterActionRepository>();
        var processingServer = scope.Resolve<ProcessingServer>();
        await using var unitOfWork = await scope.Resolve<IUnitOfWorkFactory>().BeginAsync(cancellationToken);

        // Compute first run
        var recurringJobTemp = new RecurringJob
        {
            CronExpression = _cronExpression,
            IntervalTicks = _intervalTicks,
            IsCron = _isCronType
        };
        var firstRun = recurringJobTemp.ComputeNextRun(_startTime.Value);

        // Set expiry on Job entity if specified
        if (_expiresAt.HasValue)
        {
            _job.ExpiresAt = _expiresAt.Value;
        }

        var jobId = await jobRepository.InsertAsync(unitOfWork, _job, cancellationToken);

        var state = new State
        {
            JobID = jobId,
            StateName = QueueStateTypes.Scheduled,
            Reason = $"Recurring job #{_job.Id} registered. First run at {firstRun:O}.",
            data = $"StartTime={_startTime:O}; Cron={_cronExpression}; IntervalTicks={_intervalTicks}",
            CreatedAt = DateTimeOffset.UtcNow
        };

        var stateId = await stateHistoryRepository.InsertAsync(unitOfWork, state, cancellationToken);

        await jobRepository.UpdateByIdAsync(
            unitOfWork,
            jobId,
            "stateID = @stateID, StateName = @StateName, JobType = @JobType",
            new Job
            {
                stateID = stateId,
                StateName = QueueStateTypes.Scheduled,
                JobType = JobTypes.Recurring
            },
            cancellationToken);

        var recurringJob = new RecurringJob
        {
            JobId = jobId,
            NextScheduledID = null, // Will set after inserting scheduled job
            CronExpression = _cronExpression,
            StartTime = _startTime.Value,
            IntervalTicks = _intervalTicks,
            NextScheduledTime = firstRun.Value,
            IsConcurrent = _isConcurrent,
            IsCron = _isCronType,
            AfterActionExecutionMode = _afterActionExecutionMode
        };

        var recurringId = await recurringJobRepository.InsertAsync(unitOfWork, recurringJob, cancellationToken);

        // Insert first scheduled job
        var scheduledJob = new ScheduledJobInfo
        {
            JobId = jobId,
            ScheduledTo = firstRun.Value
        };
        var scheduledId = await scheduledJobRepository.InsertAsync(unitOfWork, scheduledJob, cancellationToken);

        // Update recurring job with NextScheduledID
        recurringJob.id = recurringId;
        recurringJob.NextScheduledID = scheduledId;
        await recurringJobRepository.UpdateByIdAsync(unitOfWork, recurringJob, cancellationToken);

        await BuildAfterActionChainAsync(unitOfWork, jobId, afterActionRepository, jobRepository, cancellationToken);

        await unitOfWork.CommitAsync(cancellationToken);
        processingServer.NotifyScheduledJobAdded();
    }

     /// <summary>Parses a 5- or 6-field cron expression, throwing on invalid input.</summary>
    private static CronExpression ParseCron(string expression)
    {
        var format = expression.Split(' ').Length == 6
            ? CronFormat.IncludeSeconds
            : CronFormat.Standard;

        return CronExpression.Parse(expression, format);
    }

    /// <summary>Returns the first UTC occurrence of the cron on or after <paramref name="from"/>.</summary>
    internal static DateTime? ComputeNextOccurrence(string cronExpression, DateTime from)
    {
        var format = cronExpression.Split(' ').Length == 6
            ? CronFormat.IncludeSeconds
            : CronFormat.Standard;
        var parsed = Cronos.CronExpression.Parse(cronExpression, format);
        return parsed.GetNextOccurrence(from, TimeZoneInfo.Utc);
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