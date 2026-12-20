using Dapper;
using FastJobs;
using MySqlConnector;
using System.Data;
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
        return EnqueueCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, jobEntry, cancellationToken);
    }

    private static Task<long> EnqueueCoreAsync(MySqlConnection connection, DbTransaction? transaction, Queue jobEntry, CancellationToken cancellationToken)
    {
        const string sql = @"
        INSERT INTO Queue
        (QueueName, JobId, Priority, DequeuedAt, isDequeued, IsMisfireRecovery)
        VALUES
        (@QueueName, @JobId, @priority, @DequeuedAt, @isDequeued, @IsMisfireRecovery);

        SELECT LAST_INSERT_ID()";

        var command = new CommandDefinition(sql, new
        {
            QueueName = jobEntry.QueueName,
            JobId = jobEntry.JobId,
            Priority = jobEntry.Priority,
            DequeuedAt = jobEntry.DequeuedAt,
            isDequeued = jobEntry.isDequeued,
            IsMisfireRecovery = jobEntry.IsMisfireRecovery
        }, transaction: transaction, cancellationToken: cancellationToken);

        return connection.ExecuteScalarAsync<long>(command);
    }

    private async Task<T> WithConnectionAsync<T>(Func<MySqlConnection, Task<T>> operation, CancellationToken cancellationToken)
    {
        using MySqlConnection connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync(cancellationToken);
        return await operation(connection);
    }

    public async Task<Queue?> GetQueueEntry(long id, CancellationToken cancellationToken )
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @" 
            SELECT * FROM Queue WHERE Id = @Id;
        ";  

        var command = new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken);
        var value  = await _connection.QueryAsync<Queue>(command);
        return value.FirstOrDefault();
    }


      public async Task <List<Queue>> GetAllQueueEntries(CancellationToken cancellationToken = default)
      {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @" 
            SELECT * FROM Queue;
        ";  

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        var value  = await _connection.QueryAsync<Queue>(command);
        return value.ToList();
      }

    public async Task<bool> ExistsAny(CancellationToken cancellationToken = default)
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = "SELECT 1 FROM Queue LIMIT 1";

        var command = new CommandDefinition(sql, cancellationToken: cancellationToken);
        var result = await _connection.QueryFirstOrDefaultAsync(command);
        return result != null;
    }


    public Task<bool> RemoveAsync(long id, CancellationToken cancellationToken)
    {
        return WithConnectionAsync(connection => RemoveCoreAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<bool> RemoveAsync(IUnitOfWork unitOfWork, long id, CancellationToken cancellationToken)
    {
        return RemoveCoreAsync((MySqlConnection)unitOfWork.Connection, unitOfWork.Transaction, id, cancellationToken);
    }

    private static async Task<bool> RemoveCoreAsync(MySqlConnection connection, DbTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        const string sql = "DELETE FROM Queue WHERE Id = @Id;";
        var command = new CommandDefinition(sql, new { Id = id }, transaction: transaction, cancellationToken: cancellationToken);
        return await connection.ExecuteAsync(command) > 0;
    }

    public async Task<int> Update(Queue queueEntry, CancellationToken cancellationToken )
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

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

    public async Task<Queue?> Dequeue(string queueName, CancellationToken cancellationToken )
    {
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        using var transaction = _connection.BeginTransaction();

        try
        {
            string sql = @"
                SELECT *
                FROM Queue
                WHERE QueueName = @_queuename 
                AND isDequeued = false 
                ORDER BY Priority DESC, Id ASC
                LIMIT 1
            ";

            CommandDefinition command = new CommandDefinition(sql, new { _queuename = queueName }, transaction: transaction, cancellationToken: cancellationToken);

            var job = await _connection.QueryFirstOrDefaultAsync<Queue>(
             command
            );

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
        using MySqlConnection _connection = (MySqlConnection)await _connectionFactory.CreateConnectionAsync();

        const string sql = @" 
            SELECT * FROM Queue WHERE JobId = @JobId;
        ";  

        var command = new CommandDefinition(sql, new { JobId = id }, cancellationToken: cancellationToken);
        var value = await _connection.QueryAsync<Queue>(command);
        return value.FirstOrDefault();
    }

}