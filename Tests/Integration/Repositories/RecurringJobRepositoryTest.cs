using FastJobs;
using FastJobs.Persistence;
using Microsoft.Extensions.DependencyInjection;

[Collection("FastjobsCollection")]
public abstract class RecurringJobRepositoryTest<TFixture>  where TFixture : FastJobsHostFixtureBase  
{
    private readonly TFixture _fixture;
    private readonly IRecurringJobRepository _repository;
    private readonly IJobRepository _jobRepository;

    public RecurringJobRepositoryTest(TFixture fixture)
    {
        _fixture = fixture;
        _repository = fixture.Host.Services.GetRequiredService<IRecurringJobRepository>();
        _jobRepository = fixture.Host.Services.GetRequiredService<IJobRepository>();
    }

    [Fact]
    public async Task RecurringJobRepository_InsertGetUpdateDelete()
    {
        var jobId = await InsertJobAsync();
        var job = await _jobRepository.GetByIdAsync(jobId);
        Assert.NotNull(job);

        var recurringJob = CreateRecurringJob(jobId);
        var insertedId = await _repository.InsertAsync(recurringJob);
        Assert.True(insertedId > 0, "Expected a positive auto-generated ID");

        var byId = await _repository.GetByIdAsync(insertedId);
        Assert.NotNull(byId);
        Assert.Equal(jobId, byId!.JobId);

        var byJob = await _repository.GetByJob(job!);
        Assert.NotNull(byJob);
        Assert.Equal(insertedId, byJob!.id);

        byId.CronExpression = "0 * * * *";
        byId.NextScheduledTime = DateTime.UtcNow.AddHours(1);
        byId.ExecutedInstances = 2;

        var updatedRows = await _repository.UpdateByIdAsync(byId);
        Assert.Equal(1, updatedRows);

        var updated = await _repository.GetByIdAsync(insertedId);
        Assert.NotNull(updated);
        Assert.Equal("0 * * * *", updated!.CronExpression);
        Assert.Equal(2, updated.ExecutedInstances);

        var deletedRows = await _repository.DeleteByIdAsync(insertedId);
        Assert.Equal(1, deletedRows);
        Assert.Null(await _repository.GetByIdAsync(insertedId));
    }

    [Fact]
    public async Task RecurringJobRepository_GetAllAndQueryHelpers()
    {
        var jobId = await InsertJobAsync();
        var dueRecurring = CreateRecurringJob(jobId, DateTime.UtcNow.AddMinutes(-2));
        var futureRecurring = CreateRecurringJob(jobId, DateTime.UtcNow.AddMinutes(10), cronExpression: "0 0 * * *");

        var dueId = await _repository.InsertAsync(dueRecurring);
        var futureId = await _repository.InsertAsync(futureRecurring);

        var all = await _repository.GetAllAsync();
        Assert.Contains(all, item => item.id == dueId);
        Assert.Contains(all, item => item.id == futureId);

        //Tests new expired state filtrt of the function
        var orphaned = await _repository.GetOrphanedRecurringJobsAsync();
        Assert.Contains(orphaned, item => item.id == dueId);

        var due = await _repository.GetDueAsync();
        Assert.Contains(due, item => item.id == dueId);

        var next = await _repository.GetNextScheduledRecurringJob();
        Assert.True(next is null || next.id > 0);
    }

    [Fact]
    public async Task RecurringJobRepository_UnitOfWorkInsertAndUpdate()
    {
        using var scope = _fixture.Host.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRecurringJobRepository>();
        var jobRepository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
        var unitOfWorkFactory = scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>();
        var jobId = await jobRepository.InsertAsync(CreateJob());
        var recurringJob = CreateRecurringJob(jobId);
        long recurringJobId;

        await using (var unitOfWork = await unitOfWorkFactory.BeginAsync())
        {
            recurringJobId = await repository.InsertAsync(unitOfWork, recurringJob);
            recurringJob.id = recurringJobId;
            recurringJob.ExecutedInstances = 3;
            Assert.Equal(1, await repository.UpdateByIdAsync(unitOfWork, recurringJob));
            await unitOfWork.CommitAsync();
        }

        var savedRecurringJob = await repository.GetByIdAsync(recurringJobId);
        Assert.NotNull(savedRecurringJob);
        Assert.Equal(3, savedRecurringJob!.ExecutedInstances);
    }

    private async Task<long> InsertJobAsync()
    {
        var job = CreateJob();
        return await _jobRepository.InsertAsync(job);
    }

    private static Job CreateJob()
    {
        return new Job
        {
            AfterActionId = null,
            JobType = "Enqueued",
            TypeName = "LibraryTest.FailTestJob",
            MethodName = "FailTestJob",
            MethodDeclaringTypeName = "LibraryTest.FailTestJob",
            ParameterTypeNamesJson = "[]",
            ArgumentsJson = "[]",
            Queue = "Default",
            stateID = 0,
            StateName = QueueStateTypes.Enqueued,
            RetryCount = 0,
            MaxRetries = 3,
            Priority = 0,
            misfirePolicy = (int)MisfirePolicy.FireOnce,
            CreatedAt = DateTime.UtcNow,
            ScheduledRunAt = DateTime.UtcNow.AddMinutes(5),
            ExpiresAt = null
        };
    }

    private static RecurringJob CreateRecurringJob(long jobId, DateTime? nextScheduledTime = null, string? cronExpression = null)
    {
        var now = DateTime.UtcNow;
        return new RecurringJob
        {
            JobId = jobId,
            NextScheduledID = null,
            CronExpression = cronExpression ?? "*/5 * * * *",
            StartTime = now,
            IntervalTicks = null,
            NextScheduledTime = nextScheduledTime ?? now.AddMinutes(5),
            IsConcurrent = true,
            IsCron = true,
            ExecutingInstances = 0,
            ExecutedInstances = 0
        };
    }
}

[Collection("MSSQLHostFixture_Collection")]
[Trait("Provider", "MSSQL")]
public class MsSql_Recurring_repositoryTest : RecurringJobRepositoryTest<MsSqlFastJobsHostFixture>
{
    public MsSql_Recurring_repositoryTest(MsSqlFastJobsHostFixture fixture) : base(fixture) { }
}

[Collection("MariaDBHostFixture_Collection")]
[Trait("Provider", "MariaDB")]
public class MariaDB_Recurring_repositoryTest : RecurringJobRepositoryTest<MariaDbFastJobsHostFixture>
{
    public MariaDB_Recurring_repositoryTest(MariaDbFastJobsHostFixture fixture) : base(fixture) { }
}

[Collection("PostgresHostFixture_Collection")]
[Trait("Provider", "PostgreSQL")]
public class Postgres_Recurring_repositoryTest : RecurringJobRepositoryTest<PostgresFastJobsHostFixture>
{
    public Postgres_Recurring_repositoryTest(PostgresFastJobsHostFixture fixture) : base(fixture) { }
}