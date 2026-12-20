using System.Data;
using System.Data.Common;
using Dapper;
using Microsoft.Data.SqlClient;


namespace FastJobs.Persistence;
internal sealed class StateHistoryRepository : IStateHistoryRepository
{
    
    private readonly DbConnectionFactory _connectionFactory;

    public StateHistoryRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public Task<long> InsertAsync(State job, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => InsertCoreAsync(connection, null, job, cancellationToken), cancellationToken);
    }

    public Task<long> InsertAsync(IUnitOfWork unitOfWork, State job, CancellationToken cancellationToken)
    {
        return InsertCoreAsync((SqlConnection)unitOfWork.Connection, unitOfWork.Transaction, job, cancellationToken);
    }

    private static async Task<long> InsertCoreAsync(SqlConnection connection, DbTransaction? transaction, State job, CancellationToken cancellationToken)
    {
        const string sql = @"
        INSERT INTO State
        (StateName, data, Reason, JobId, CreatedAt)
        VALUES
        (@StateName, @data, @Reason, @JobId, @CreatedAt);

        SELECT SCOPE_IDENTITY()";
        
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, job, transaction: transaction, cancellationToken: cancellationToken));
    }

    public Task InsertAsync(IEnumerable<State> states, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => InsertManyCoreAsync(connection, null, states, cancellationToken), cancellationToken);
    }

    public Task InsertAsync(IUnitOfWork unitOfWork, IEnumerable<State> states, CancellationToken cancellationToken)
    {
        return InsertManyCoreAsync((SqlConnection)unitOfWork.Connection, unitOfWork.Transaction, states, cancellationToken);
    }

    private static Task InsertManyCoreAsync(SqlConnection connection, DbTransaction? transaction, IEnumerable<State> states, CancellationToken cancellationToken)
    {
        const string sql = @"
            INSERT INTO State
            (StateName, Data, Reason, JobId, CreatedAt)
            VALUES
            (@StateName, @Data, @Reason, @JobId, @CreatedAt);";

        return connection.ExecuteAsync(
            new CommandDefinition(sql, states, transaction: transaction, cancellationToken: cancellationToken)
        );
    }
    public async Task<State?> GetByIdAsync(long id, CancellationToken cancellationToken )
    {
        using SqlConnection _connection = (SqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT * FROM State WHERE Id = @Id AND DeletedAt IS NULL
        ";

        return await _connection.QuerySingleOrDefaultAsync<State>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }


    public Task<int> SoftDeleteByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return WithConnectionAsync(connection => SoftDeleteCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<int> SoftDeleteByIdAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken = default)
    {
        return SoftDeleteCoreAsync((SqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static Task<int> SoftDeleteCoreAsync(SqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = @"
            UPDATE State
            SET DeletedAt = @DeletedAt
            WHERE Id = @Id AND DeletedAt IS NULL
        ";

        return connection.ExecuteAsync(
            new CommandDefinition(sql, new { DeletedAt = DateTimeOffset.UtcNow, Id = id }, transaction: transaction, cancellationToken: cancellationToken)
        );
    }

    private async Task<T> WithConnectionAsync<T>(Func<SqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using SqlConnection connection = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    private async Task WithConnectionAsync(Func<SqlConnection, Task> operation, CancellationToken cancellationToken)
    {
        using SqlConnection connection = (SqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        await operation(connection);
    }

    // In StateHistoryRepository

    public async Task<JobTimestamps?> GetTimestampsByJobIdAsync(long jobId, CancellationToken cancellationToken = default)
    {
        using SqlConnection _connection = (SqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT
                s.EnqueuedAt,
                s.StartedAt,
                (SELECT MIN(c.CreatedAt)
                 FROM State c
                 WHERE c.JobId = @JobId
                   AND c.DeletedAt IS NULL
                   AND c.StateName IN ('Completed', 'Failed')
                   AND c.CreatedAt >= s.StartedAt) AS CompletedAt
            FROM (
                SELECT
                    MAX(CASE WHEN StateName = 'Enqueued'   THEN CreatedAt END) AS EnqueuedAt,
                    MAX(CASE WHEN StateName = 'Processing' THEN CreatedAt END) AS StartedAt
                FROM State
                WHERE JobId = @JobId
                AND DeletedAt IS NULL
            ) s";

        return await _connection.QuerySingleOrDefaultAsync<JobTimestamps>(
            new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: cancellationToken)
        );
    }

}