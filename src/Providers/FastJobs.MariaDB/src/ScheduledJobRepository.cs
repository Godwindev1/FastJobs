using System.Data;
using System.Data.Common;
using Dapper;
using FastJobs;
using MySqlConnector;

namespace FastJobs.Persistence;

internal sealed class ScheduledJobRepository : IScheduledJobRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public ScheduledJobRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    /// Inserts a new scheduled job into the ScheduledJobs table
    /// </summary>
    public Task<long> InsertAsync(ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => InsertCoreAsync(connection, null, scheduledJob, cancellationToken), cancellationToken);
    }

    public Task<long> InsertAsync(IUnitOfWork unitOfWork, ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        return InsertCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, scheduledJob, cancellationToken);
    }

    private static async Task<long> InsertCoreAsync(MySqlConnection connection, DbTransaction? transaction, ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        const string sql = @"
        INSERT INTO ScheduledJobs 
        (JobId, ScheduledTo)
        VALUES 
        (@JobId, @ScheduledTo);

        SELECT LAST_INSERT_ID();";

        var command = new CommandDefinition(sql, new
        {
            scheduledJob.JobId,
            scheduledJob.ScheduledTo
        }, transaction: transaction, cancellationToken: cancellationToken);

        return await connection.ExecuteScalarAsync<long>(command);
    }

    private async Task<T> WithConnectionAsync<T>(Func<MySqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    /// <summary>
    /// Retrieves a scheduled job by its ID
    /// </summary>
    public Task<ScheduledJobInfo?> GetByIdAsync(long id, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => GetByIdCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<ScheduledJobInfo?> GetByIdAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken)
    {
        return GetByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static Task<ScheduledJobInfo?> GetByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = "SELECT * FROM ScheduledJobs WHERE Id = @Id;";
        var command = new CommandDefinition(sql, new { Id = id }, transaction: transaction, cancellationToken: cancellationToken);
        return connection.QuerySingleOrDefaultAsync<ScheduledJobInfo>(command);
    }

    public async Task<List<ScheduledJobInfo>> GetAllAsync(CancellationToken cancellationToken)
    {
        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM ScheduledJobs;";

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        var result = await connection.QueryAsync<ScheduledJobInfo>(command);
        return result.ToList();
    }

    /// <summary>
    /// Deletes a scheduled job by its ID
    /// </summary>
    public Task<int> DeleteByIdAsync(long id, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => DeleteByIdCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<int> DeleteByIdAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken)
    {
        return DeleteByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static Task<int> DeleteByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = "DELETE FROM ScheduledJobs WHERE Id = @Id;";

        var command = new CommandDefinition(sql, new { Id = id }, transaction: transaction, cancellationToken: cancellationToken);
        return connection.ExecuteAsync(command);
    }

    /// <summary>
    /// Updates a complete scheduled job record
    /// </summary>
    public Task<int> UpdateByIdAsync(ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => UpdateByIdCoreAsync(connection, null, scheduledJob, cancellationToken), cancellationToken);
    }

    public Task<int> UpdateByIdAsync(IUnitOfWork unitOfWork, ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        return UpdateByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, scheduledJob, cancellationToken);
    }

    private static Task<int> UpdateByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, ScheduledJobInfo scheduledJob, CancellationToken cancellationToken)
    {
        const string sql = @"
        UPDATE ScheduledJobs
        SET
            JobId = @JobId,
            ScheduledTo = @ScheduledTo
        WHERE Id = @Id;";
        var command = new CommandDefinition(sql, new
        {
            scheduledJob.Id,
            scheduledJob.JobId,
            scheduledJob.ScheduledTo
        }, transaction: transaction, cancellationToken: cancellationToken);
        return connection.ExecuteAsync(command);
    }

    /// <summary>
    /// Retrieves all scheduled jobs that are ready to be executed (ScheduledTo <= current UTC time)
    /// </summary>
    public async Task<IEnumerable<ScheduledJobInfo>> GetReadyJobsAsync(CancellationToken cancellationToken)
    {
        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
        SELECT * FROM ScheduledJobs 
        WHERE ScheduledTo <= @CurrentTime
        ORDER BY ScheduledTo ASC;";

        var command = new CommandDefinition(sql, 
            new { CurrentTime = DateTimeOffset.UtcNow }, 
            cancellationToken: cancellationToken);

        var result = await connection.QueryAsync<ScheduledJobInfo>(command);
        return result;
    }

    /// <summary>
    /// Removes multiple scheduled jobs by their IDs
    /// </summary>
    public async Task<int> DeleteMultipleAsync(IEnumerable<long> ids, CancellationToken cancellationToken)
    {
        if (!ids.Any())
            return 0;

        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "DELETE FROM ScheduledJobs WHERE Id IN @Ids;";

        var command = new CommandDefinition(sql, 
            new { Ids = ids }, 
            cancellationToken: cancellationToken);

        return await connection.ExecuteAsync(command);
    }


    public async Task<ScheduledJobInfo?> GetNextScheduledJob(CancellationToken ct)
    {
        using var connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT * FROM ScheduledJobs
            WHERE ScheduledTo > @CurrentTime
            ORDER BY ScheduledTo ASC
            LIMIT 1;";

        return await connection.QueryFirstOrDefaultAsync<ScheduledJobInfo>(
            new CommandDefinition(sql, 
                new { CurrentTime = DateTimeOffset.UtcNow }, 
                cancellationToken: ct));

    }
}
