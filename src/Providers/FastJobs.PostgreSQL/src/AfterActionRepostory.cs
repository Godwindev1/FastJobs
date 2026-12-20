using Dapper;
using Npgsql;
using System.Data.Common;

namespace FastJobs.Persistence;

internal sealed class AfterActionRepository : IAfterActionRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public AfterActionRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    // -------------------------------------------------------------------------
    // CRUD
    // -------------------------------------------------------------------------

    /// <summary>
    /// Inserts a new AfterAction and returns its generated Id.
    /// </summary>
    public Task<long> InsertAsync(AfterActionModel action, CancellationToken cancellationToken = default)
    {
        return WithConnectionAsync(connection => InsertCoreAsync(connection, null, action, cancellationToken), cancellationToken);
    }

    public Task<long> InsertAsync(IUnitOfWork unitOfWork, AfterActionModel action, CancellationToken cancellationToken = default)
    {
        return InsertCoreAsync((NpgsqlConnection)unitOfWork.Connection, unitOfWork.Transaction, action, cancellationToken);
    }

    private static Task<long> InsertCoreAsync(NpgsqlConnection connection, DbTransaction? transaction, AfterActionModel action, CancellationToken cancellationToken)
    {
        const string sql = @"
            INSERT INTO AfterActions
                (TypeName, JobId, NextActionId, LastActionId, ChainNo, Payload)
            VALUES
                (@TypeName, @JobId, @NextActionId, @LastActionId, @ChainNo, @Payload)
            RETURNING Id;";

        return connection.ExecuteScalarAsync<long>(
            new CommandDefinition(sql, action, transaction: transaction, cancellationToken: cancellationToken));
    }

    public async Task<AfterActionModel?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM AfterActions WHERE Id = @Id;";

        return await connection.QuerySingleOrDefaultAsync<AfterActionModel>(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<List<AfterActionModel>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM AfterActions ORDER BY JobId, ChainNo;";

        var result = await connection.QueryAsync<AfterActionModel>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return result.ToList();
    }

    /// <summary>
    /// Returns all AfterActions belonging to a job, ordered by chain position.
    /// </summary>
    public async Task<List<AfterActionModel>> GetByJobIdAsync(long jobId, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT * FROM AfterActions
            WHERE JobId = @JobId
            ORDER BY ChainNo;";

        var result = await connection.QueryAsync<AfterActionModel>(
            new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: cancellationToken));

        return result.ToList();
    }

    /// <summary>
    /// Full record update for a given AfterAction.
    /// </summary>
    public Task<int> UpdateByIdAsync(AfterActionModel action, CancellationToken cancellationToken = default)
    {
        return WithConnectionAsync(connection => UpdateCoreAsync(connection, null, action, cancellationToken), cancellationToken);
    }

    public Task<int> UpdateByIdAsync(IUnitOfWork unitOfWork, AfterActionModel action, CancellationToken cancellationToken = default)
    {
        return UpdateCoreAsync((NpgsqlConnection)unitOfWork.Connection, unitOfWork.Transaction, action, cancellationToken);
    }

    private static Task<int> UpdateCoreAsync(NpgsqlConnection connection, DbTransaction? transaction, AfterActionModel action, CancellationToken cancellationToken)
    {
        const string sql = @"
            UPDATE AfterActions
            SET
                TypeName     = @TypeName,
                JobId        = @JobId,
                NextActionId = @NextActionId,
                LastActionId = @LastActionId,
                ChainNo      = @ChainNo,
                Payload      = @Payload
            WHERE Id = @Id;";

        return connection.ExecuteAsync(
            new CommandDefinition(sql, action, transaction: transaction, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Partial update — pass only the SET clause fragment, e.g. "Retries = @Retries".
    /// </summary>
    public Task<int> UpdateByIdAsync(
        long id,
        string sqlValues,
        AfterActionModel action,
        CancellationToken cancellationToken = default)
    {
        return WithConnectionAsync(connection => UpdatePartialCoreAsync(connection, null, id, sqlValues, action, cancellationToken), cancellationToken);
    }

    public Task<int> UpdateByIdAsync(
        IUnitOfWork unitOfWork,
        long id,
        string sqlValues,
        AfterActionModel action,
        CancellationToken cancellationToken = default)
    {
        return UpdatePartialCoreAsync((NpgsqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, sqlValues, action, cancellationToken);
    }

    private static Task<int> UpdatePartialCoreAsync(NpgsqlConnection connection, DbTransaction? transaction, long id, string sqlValues, AfterActionModel action, CancellationToken cancellationToken)
    {
        string sql = $@"
            UPDATE AfterActions
            SET {sqlValues}
            WHERE Id = {id};";

        return connection.ExecuteAsync(
            new CommandDefinition(sql, action, transaction: transaction, cancellationToken: cancellationToken));
    }

    private async Task<T> WithConnectionAsync<T>(Func<NpgsqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    public async Task<int> DeleteByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "DELETE FROM AfterActions WHERE Id = @Id;";

        return await connection.ExecuteAsync(
            new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Deletes all AfterActions tied to a job — useful on job cleanup/expiry.
    /// </summary>
    public async Task<int> DeleteByJobIdAsync(long jobId, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "DELETE FROM AfterActions WHERE JobId = @JobId;";

        return await connection.ExecuteAsync(
            new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: cancellationToken));
    }

    // -------------------------------------------------------------------------
    // Observability
    // -------------------------------------------------------------------------

    public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT COUNT(*) FROM AfterActions;";

        return await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<int> CountByJobIdAsync(long jobId, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT COUNT(*) FROM AfterActions WHERE JobId = @JobId;";

        return await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(sql, new { JobId = jobId }, cancellationToken: cancellationToken));
    }

    public async Task<double> AverageActionsPerJobAsync(CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
            SELECT COALESCE(AVG(action_count), 0)::float8 FROM (
                SELECT COUNT(*) AS action_count
                FROM AfterActions
                GROUP BY JobId
            ) AS per_job;";

        return await connection.ExecuteScalarAsync<double>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));
    }
}
