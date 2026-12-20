namespace FastJobs.Persistence;

public sealed class UnitOfWorkFactory : IUnitOfWorkFactory
{
    private readonly DbConnectionFactory _connectionFactory;

    public UnitOfWorkFactory(DbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken = default)
    {
        var connection = await _connectionFactory.CreateConnectionAsync(cancellationToken);
        var unitOfWork = new UnitOfWork(connection);

        try
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
            return unitOfWork;
        }
        catch
        {
            await unitOfWork.DisposeAsync();
            throw;
        }
    }
}
