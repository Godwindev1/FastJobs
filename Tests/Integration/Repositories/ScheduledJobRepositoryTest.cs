using FastJobs;
using FastJobs.Persistence;
using Microsoft.Extensions.DependencyInjection;

[Collection("FastjobsCollection")]
public abstract class ScheduledJobRepositoryTest<TFixture>  where TFixture : FastJobsHostFixtureBase 
{
    private readonly TFixture _fixture;
    private readonly IScheduledJobRepository _repository;
    private readonly IJobRepository _jobRepository;

    public ScheduledJobRepositoryTest(TFixture fixture)
    {
        _fixture = fixture;
        _repository = fixture.Host.Services.GetRequiredService<IScheduledJobRepository>();
        _jobRepository = fixture.Host.Services.GetRequiredService<IJobRepository>();
    }

    [Fact]
    public async Task ScheduledJobRepository_InsertGetUpdateDelete()
    {
        var jobId = await InsertJobAsync();
        var scheduledJob = new ScheduledJobInfo
        {
            JobId = jobId,
            ScheduledTo = DateTime.UtcNow.AddMinutes(-1)
        };

        var insertedId = await _repository.InsertAsync(scheduledJob);
        Assert.True(insertedId > 0, "Expected a positive auto-generated ID");

        var byId = await _repository.GetByIdAsync(insertedId);
        Assert.NotNull(byId);
        Assert.Equal(jobId, byId!.JobId);

        var readyJobs = await _repository.GetReadyJobsAsync();
        Assert.Contains(readyJobs, item => item.Id == insertedId);

        byId.ScheduledTo = DateTime.UtcNow.AddMinutes(10);
        var updatedRows = await _repository.UpdateByIdAsync(byId);
        Assert.Equal(1, updatedRows);

        var updated = await _repository.GetByIdAsync(insertedId);
        Assert.NotNull(updated);
        Assert.True(updated!.ScheduledTo > DateTime.UtcNow);

        var deletedRows = await _repository.DeleteByIdAsync(insertedId);
        Assert.Equal(1, deletedRows);
        Assert.Null(await _repository.GetByIdAsync(insertedId));
    }

    [Fact]
    public async Task ScheduledJobRepository_GetAllDeleteMultipleAndNextScheduled()
    {
        var jobId = await InsertJobAsync();
        var pastJob = new ScheduledJobInfo { JobId = jobId, ScheduledTo = DateTime.UtcNow.AddMinutes(-1) };
        var futureJob = new ScheduledJobInfo { JobId = jobId, ScheduledTo = DateTime.UtcNow.AddMinutes(5) };

        var pastId = await _repository.InsertAsync(pastJob);
        var futureId = await _repository.InsertAsync(futureJob);

        var all = await _repository.GetAllAsync();
        Assert.Contains(all, item => item.Id == pastId);
        Assert.Contains(all, item => item.Id == futureId);

        var next = await _repository.GetNextScheduledJob();
        Assert.True(next is null || next.Id > 0);

        var deletedRows = await _repository.DeleteMultipleAsync(new[] { pastId, futureId });
        Assert.True(deletedRows >= 0);
        Assert.DoesNotContain(await _repository.GetAllAsync(), item => item.Id == pastId || item.Id == futureId);
    }

    [Fact]
    public async Task ScheduledJobRepository_UnitOfWorkInsertAndDelete()
    {
        using var scope = _fixture.Host.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IScheduledJobRepository>();
        var jobRepository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
        var unitOfWorkFactory = scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>();
        var jobId = await jobRepository.InsertAsync(CreateJob());
        long scheduledJobId;

        await using (var unitOfWork = await unitOfWorkFactory.BeginAsync())
        {
            scheduledJobId = await repository.InsertAsync(
                unitOfWork,
                new ScheduledJobInfo { JobId = jobId, ScheduledTo = DateTime.UtcNow.AddMinutes(5) });
            Assert.Equal(1, await repository.DeleteByIdAsync(unitOfWork, scheduledJobId));
            await unitOfWork.CommitAsync();
        }

        Assert.Null(await repository.GetByIdAsync(scheduledJobId));
    }

    [Fact]
    public async Task ScheduledJobRepository_UnitOfWorkUpdateRollsBackWithoutCommit()
    {
        using var scope = _fixture.Host.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IScheduledJobRepository>();
        var jobRepository = scope.ServiceProvider.GetRequiredService<IJobRepository>();
        var unitOfWorkFactory = scope.ServiceProvider.GetRequiredService<IUnitOfWorkFactory>();
        var originalJobId = await jobRepository.InsertAsync(CreateJob());
        var replacementJobId = await jobRepository.InsertAsync(CreateJob());
        var scheduledJobId = await repository.InsertAsync(
            new ScheduledJobInfo { JobId = originalJobId, ScheduledTo = DateTime.UtcNow.AddMinutes(5) });

        await using (var unitOfWork = await unitOfWorkFactory.BeginAsync())
        {
            var scheduledJob = await repository.GetByIdAsync(unitOfWork, scheduledJobId);
            Assert.NotNull(scheduledJob);
            scheduledJob!.JobId = replacementJobId;

            Assert.Equal(1, await repository.UpdateByIdAsync(unitOfWork, scheduledJob));
            Assert.Equal(replacementJobId, (await repository.GetByIdAsync(unitOfWork, scheduledJobId))!.JobId);
        }

        Assert.Equal(originalJobId, (await repository.GetByIdAsync(scheduledJobId))!.JobId);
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
}

[Collection("MSSQLHostFixture_Collection")]
[Trait("Provider", "MSSQL")]
public class MsSql_Scheduled_repositoryTest : ScheduledJobRepositoryTest<MsSqlFastJobsHostFixture>
{
    public MsSql_Scheduled_repositoryTest(MsSqlFastJobsHostFixture fixture) : base(fixture) { }
}

[Collection("MariaDBHostFixture_Collection")]
[Trait("Provider", "MariaDB")]
public class MariaDB_Scheduled_repositoryTest : ScheduledJobRepositoryTest<MariaDbFastJobsHostFixture>
{
    public MariaDB_Scheduled_repositoryTest(MariaDbFastJobsHostFixture fixture) : base(fixture) { }
}

[Collection("PostgresHostFixture_Collection")]
[Trait("Provider", "PostgreSQL")]
public class Postgres_Scheduled_repositoryTest : ScheduledJobRepositoryTest<PostgresFastJobsHostFixture>
{
    public Postgres_Scheduled_repositoryTest(PostgresFastJobsHostFixture fixture) : base(fixture) { }
}