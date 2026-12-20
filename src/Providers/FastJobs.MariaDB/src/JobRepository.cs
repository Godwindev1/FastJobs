using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using FastJobs;
using Dapper;
using System.Security.Cryptography;
using MySqlConnector;

namespace FastJobs.Persistence;
internal sealed class JobRepository : IJobRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    //TODO Use Connection String Instead To Allow Multiple Threads Use 
    public JobRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }


    /// <summary>
    /// Inserts New Job To Jobs persistence Store
    /// </summary>
    /// <param name="job"></param>
    /// <returns>Returns Id of inserted Job</returns>
    public Task<long> InsertAsync(Job job, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => InsertCoreAsync(connection, null, job, cancellationToken), cancellationToken);
    }

    public Task<long> InsertAsync(IUnitOfWork unitOfWork, Job job, CancellationToken cancellationToken)
    {
        return InsertCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, job, cancellationToken);
    }

    private static async Task<long> InsertCoreAsync(MySqlConnection connection, DbTransaction? transaction, Job job, CancellationToken cancellationToken)
    {
        const string sql = @"
        INSERT INTO Jobs
        (AfterActionId, TypeName, JobType, MethodName, MethodDeclaringTypeName, StateID, ParameterTypeNamesJson, ArgumentsJson,
        Queue, StateName, RetryCount, MaxRetries, misfirePolicy, CreatedAt, ScheduledRunAt, ExpiresAt)
        VALUES
        (@AfterActionId, @TypeName,@JobType, @MethodName, @MethodDeclaringTypeName,  @StateID, @ParameterTypeNamesJson, @ArgumentsJson,
        @Queue, @StateName, @RetryCount, @MaxRetries, @misfirePolicy, @CreatedAt, @ScheduledRunAt, @ExpiresAt);

        SELECT LAST_INSERT_ID();
        ";

        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, job, transaction: transaction, cancellationToken: cancellationToken));
    }


    public async Task<List<Job>> GetAllAsync(CancellationToken cancellationToken)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM Jobs ORDER BY CreatedAt DESC;"; //WHERE DeletedAt IS NULL

        var result = await _connection.QueryAsync<Job>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return result.ToList();
    }
    public Task<Job?> GetByIdAsync(long id, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => GetByIdCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<Job?> GetByIdAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken)
    {
        return GetByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static Task<Job?> GetByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = "SELECT * FROM Jobs WHERE Id = @Id";

        return connection.QuerySingleOrDefaultAsync<Job>(
            new CommandDefinition(sql, new { Id = id }, transaction: transaction, cancellationToken: cancellationToken));
    }

    public async Task<int> DeleteByIdAsync(long id, CancellationToken cancellationToken )
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        string sql  = $@"
            DELETE FROM Jobs WHERE Id = {id} 
        ";

        return await _connection.ExecuteAsync(new CommandDefinition (sql, cancellationToken: cancellationToken) );
    }

    /// <summary>
    /// Updates the Complete Job record  
    /// </summary>
    /// <param name="id"></param>
    /// <param name="job"></param>
    /// <returns> returns affected rows</returns>
    public Task<int> UpdateByIdAsync(Job job, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => UpdateByIdCoreAsync(connection, null, job, cancellationToken), cancellationToken);
    }

    public Task<int> UpdateByIdAsync(IUnitOfWork unitOfWork, Job job, CancellationToken cancellationToken)
    {
        return UpdateByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, job, cancellationToken);
    }

    private static async Task<int> UpdateByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, Job job, CancellationToken cancellationToken)
    {
        const string sql = @"
        UPDATE Jobs
        SET 
            AfterActionId = @AfterActionId,
            TypeName = @TypeName,
            JobType = @JobType,
            MethodName = @MethodName,
            MethodDeclaringTypeName = @MethodDeclaringTypeName, 
            StateId = @StateID,
            ParameterTypeNamesJson = @ParameterTypeNamesJson,
            ArgumentsJson = @ArgumentsJson,
            Queue = @Queue,
            StateName = @StateName,
            RetryCount = @RetryCount,
            MaxRetries = @MaxRetries,
            misfirePolicy = @misfirePolicy,
            CreatedAt = @CreatedAt,
            ScheduledRunAt = @ScheduledRunAt,
            ExpiresAt = @ExpiresAt
        WHERE Id = @Id;";

        var command = new CommandDefinition(sql, new
        {
            Id = job.Id,
            job.AfterActionId,
            job.TypeName,
            job.JobType,
            job.MethodName,
            job.MethodDeclaringTypeName,
            job.stateID,
            job.ParameterTypeNamesJson,
            job.ArgumentsJson,
            job.Queue,
            job.StateName,
            job.RetryCount,
            job.MaxRetries,
            job.misfirePolicy,
            job.CreatedAt, 
            job.ScheduledRunAt,
            job.ExpiresAt
        }, transaction: transaction, cancellationToken: cancellationToken);

        return await connection.ExecuteAsync(command);
    }

    /// <summary>
    /// Updates Select Fields Within a Job Record
    /// </summary>
    /// <param name="id">id of Job </param>
    /// <param name="SqlValues"> Values formatted By @value <dapper format> </param>
    /// <param name="job"></param>
    /// <returns></returns>
    public Task<int> UpdateByIdAsync(long id, string SqlValues, Job job, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => UpdatePartialByIdCoreAsync(connection, null, id, SqlValues, job, cancellationToken), cancellationToken);
    }

    public Task<int> UpdateByIdAsync(IUnitOfWork unitOfWork, long id, string SqlValues, Job job, CancellationToken cancellationToken)
    {
        return UpdatePartialByIdCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, SqlValues, job, cancellationToken);
    }

    private static Task<int> UpdatePartialByIdCoreAsync(MySqlConnection connection, DbTransaction? transaction, long id, string SqlValues, Job job, CancellationToken cancellationToken)
    {
        string sql = $@"
        UPDATE Jobs
        SET 
          {SqlValues}
        WHERE Id = {id}";

        return connection.ExecuteAsync(new CommandDefinition(sql, job, transaction: transaction, cancellationToken: cancellationToken));
    }

    private async Task<T> WithConnectionAsync<T>(Func<MySqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    public async Task<int> CountByStateAsync(string stateName, CancellationToken cancellationToken = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COUNT(*) FROM Jobs 
            WHERE StateName = @StateName 
           "; // AND DeletedAt IS NULL

        return await _connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { StateName = stateName }, cancellationToken: cancellationToken));
    }

    public async Task<int> CountRetryingAsync(CancellationToken cancellationToken = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COUNT(*) FROM Jobs 
            WHERE RetryCount > 1 
            AND StateName = @StateName
           "; // AND DeletedAt IS NULL

        return await _connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { StateName = QueueStateTypes.Processing }, cancellationToken: cancellationToken));
    }

    public async Task<int> CountCompletedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COUNT(*) FROM Jobs
            WHERE StateName = @StateName
            AND CreatedAt >= @Since
           ";// AND DeletedAt IS NULL

        return await _connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { StateName = QueueStateTypes.Completed, Since = since }, cancellationToken: cancellationToken));
    }

    public async Task<int> CountFailedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COUNT(*) FROM Jobs
            WHERE StateName = @StateName
            AND CreatedAt >= @Since
            ";// AND DeletedAt IS NULL

        return await _connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { StateName = QueueStateTypes.Failed, Since = since }, cancellationToken: cancellationToken));
    }

    public async Task<int> CountStateBetween( string statename, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
        {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COUNT(*) FROM Jobs
            WHERE StateName = @StateName
            AND CreatedAt >= @From
            AND CreatedAt <= @To
           "; //AND DeletedAt IS NULL

        return await _connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { StateName = statename, From = from, To = to }, cancellationToken: cancellationToken));
    }

    
    //TODO: Select only needed Columns Instead of Whole Job Object
    public async Task<List<Job>> GetMisfiredJobsAsync(DateTimeOffset cutoff, CancellationToken ct = default)
    {
        //Misfired Job Cannot be Completed or Failed 
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        
        const string sql = @"
            SELECT * FROM Jobs
            WHERE ScheduledRunAt <= @Cutoff
            AND JobType = @JobType
            AND StateName IN (@ProcessingState, @DequeuedState)
           ";

        var result = await _connection.QueryAsync<Job>(
            new CommandDefinition(sql, new { Cutoff = cutoff, JobType = JobTypes.Recurring, ProcessingState = QueueStateTypes.Processing, DequeuedState = QueueStateTypes.Dequeued }, cancellationToken: ct));

        return result.ToList();
    }


    //Return Count of jobs deleted
    public async Task<int> PruneCompletedJobs(CancellationToken ct = default)
    {
         using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();
   
        const string sql = @"
            DELETE FROM Jobs
            WHERE StateName = @CompletedState
        ";

       var result =  await _connection.ExecuteAsync(sql, new { CompletedState = QueueStateTypes.Completed });
       return result;
    }


    //Return Count of jobs deleted
    public async Task<int> PruneExpiredJobs(CancellationToken ct = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();
   
        const string sql = @"
            DELETE FROM Jobs
            WHERE UTC_TIMESTAMP() > ExpiresAt;
        ";

       var result =  await _connection.ExecuteAsync(sql, new { CompletedState = QueueStateTypes.Completed });
       return result;
    }

}