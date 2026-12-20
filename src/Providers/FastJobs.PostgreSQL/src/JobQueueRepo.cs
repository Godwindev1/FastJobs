using Dapper;
using Npgsql;
using System.Data.Common;

namespace FastJobs.Persistence;

internal sealed class QueueRepository : IQueueRepository
{
    private readonly DbConnectionFactory _connectionFactory;

    public QueueRepository(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public Task<long> EnqueueAsync(Queue jobEntry, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => EnqueueCoreAsync(connection, null, jobEntry, cancellationToken), cancellationToken);
    }

    public Task<long> EnqueueAsync(IUnitOfWork unitOfWork, Queue jobEntry, CancellationToken cancellationToken)
    {
        return EnqueueCoreAsync((NpgsqlConnection)unitOfWork.Connection, unitOfWork.Transaction, jobEntry, cancellationToken);
    }

    private static Task<long> EnqueueCoreAsync(NpgsqlConnection connection, DbTransaction? transaction, Queue jobEntry, CancellationToken cancellationToken)
    {
        const string sql = @"
        INSERT INTO Queue
        (QueueName, JobId, Priority, DequeuedAt, isDequeued, IsMisfireRecovery)
        VALUES
        (@QueueName, @JobId, @Priority, @DequeuedAt, @isDequeued, @IsMisfireRecovery)
        RETURNING Id;";

        var command = new CommandDefinition(sql, new
        {
            jobEntry.QueueName,
            jobEntry.JobId,
            jobEntry.Priority,
            jobEntry.DequeuedAt,
            jobEntry.isDequeued,
            jobEntry.IsMisfireRecovery
        }, transaction: transaction, cancellationToken: cancellationToken);

        return connection.ExecuteScalarAsync<long>(command);
    }

    private async Task<T> WithConnectionAsync<T>(Func<NpgsqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using NpgsqlConnection connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    public async Task<Queue?> GetQueueEntry(long id, CancellationToken cancellationToken)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM Queue WHERE Id = @Id;";

        var command = new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken);
        var value = await _connection.QueryAsync<Queue>(command);
        return value.FirstOrDefault();
    }

    public async Task<List<Queue>> GetAllQueueEntries(CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM Queue;";

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        var value = await _connection.QueryAsync<Queue>(command);
        return value.ToList();
    }

    public async Task<bool> ExistsAny(CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT EXISTS (SELECT 1 FROM Queue)";

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        return await _connection.ExecuteScalarAsync<bool>(command);
    }

    public Task<bool> RemoveAsync(long id, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => RemoveCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<bool> RemoveAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken)
    {
        return RemoveCoreAsync((NpgsqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static async Task<bool> RemoveCoreAsync(NpgsqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = "DELETE FROM Queue WHERE Id = @Id;";
        var command = new CommandDefinition(sql, new { Id = id }, transaction: transaction, cancellationToken: cancellationToken);
        return await connection.ExecuteAsync(command) > 0;
    }

    public async Task<int> Update(Queue queueEntry, CancellationToken cancellationToken)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @"
        UPDATE Queue
        SET
            QueueName = @QueueName,
            isDequeued = @isDequeued,
            DequeuedAt = @DequeuedAt,
            Priority = @Priority,
            JobId = @JobId,
            IsMisfireRecovery = @IsMisfireRecovery
        WHERE Id = @Id;";

        var command = new CommandDefinition(sql, new
        {
            Id = queueEntry.Id,
            queueEntry.QueueName,
            queueEntry.isDequeued,
            queueEntry.DequeuedAt,
            queueEntry.Priority,
            queueEntry.JobId,
            queueEntry.IsMisfireRecovery
        }, cancellationToken: cancellationToken);

        return await _connection.ExecuteAsync(command);
    }

    public async Task<Queue?> Dequeue(string queueName, CancellationToken cancellationToken)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        using var transaction = _connection.BeginTransaction();

        try
        {
            // SKIP LOCKED lets concurrent workers each claim a different row instead of blocking on the same one.
            const string sqlSelect = @"
                SELECT *
                FROM Queue
                WHERE QueueName = @_queuename
                AND isDequeued = FALSE
                ORDER BY Priority DESC, Id ASC
                LIMIT 1
                FOR UPDATE SKIP LOCKED";

            var selectCommand = new CommandDefinition(sqlSelect, new { _queuename = queueName }, transaction: transaction, cancellationToken: cancellationToken);
            var job = await _connection.QueryFirstOrDefaultAsync<Queue>(selectCommand);

            if (job != null)
            {
                const string sqlUpdate = "UPDATE Queue SET isDequeued = TRUE WHERE Id = @Id";
                var updateCommand = new CommandDefinition(sqlUpdate, new { Id = job.Id }, transaction: transaction, cancellationToken: cancellationToken);
                await _connection.ExecuteAsync(updateCommand);
            }

            transaction.Commit();
            return job;
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public async Task<Queue?> GetByJob(long id, CancellationToken cancellationToken = default)
    {
        using NpgsqlConnection _connection = (NpgsqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT * FROM Queue WHERE JobId = @JobId;";

        var command = new CommandDefinition(sql, new { JobId = id }, cancellationToken: cancellationToken);
        var value = await _connection.QueryAsync<Queue>(command);
        return value.FirstOrDefault();
    }
}
