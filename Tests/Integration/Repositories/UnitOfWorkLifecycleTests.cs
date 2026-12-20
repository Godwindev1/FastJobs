using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using FastJobs.Persistence;

public class UnitOfWorkLifecycleTests
{
    [Fact]
    public async Task DisposeRollsBackAndDisposesOwnedResources()
    {
        var connection = new TestDbConnection();
        var factory = new UnitOfWorkFactory(new TestDbConnectionFactory(connection));

        await using (var unitOfWork = await factory.BeginAsync())
        {
            Assert.Same(connection, unitOfWork.Connection);
            Assert.NotNull(unitOfWork.Transaction);
            Assert.Equal(ConnectionState.Open, connection.State);
        }

        Assert.Equal(1, connection.LastTransaction!.RollbackCount);
        Assert.True(connection.LastTransaction.IsDisposed);
        Assert.True(connection.IsDisposed);
    }

    [Fact]
    public async Task CommitPreventsRollbackAndDisposesOwnedResources()
    {
        var connection = new TestDbConnection();
        var factory = new UnitOfWorkFactory(new TestDbConnectionFactory(connection));

        await using (var unitOfWork = await factory.BeginAsync())
        {
            await unitOfWork.CommitAsync();
        }

        Assert.Equal(1, connection.LastTransaction!.CommitCount);
        Assert.Equal(0, connection.LastTransaction.RollbackCount);
        Assert.True(connection.LastTransaction.IsDisposed);
        Assert.True(connection.IsDisposed);
    }

    private sealed class TestDbConnectionFactory : DbConnectionFactory
    {
        private readonly TestDbConnection _connection;

        public TestDbConnectionFactory(TestDbConnection connection)
            : base(new FastJobsSqlStorageOptions())
        {
            _connection = connection;
        }

        protected override Task OpenConnectionAsync(DbConnection connection, CancellationToken cancellationToken)
        {
            return connection.OpenAsync(cancellationToken);
        }

        protected override DbConnection GetConnection() => _connection;
    }

    private sealed class TestDbConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        private string _connectionString = string.Empty;

        public TestDbTransaction? LastTransaction { get; private set; }
        public bool IsDisposed { get; private set; }

        [AllowNull]
        public override string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value ?? string.Empty;
        }

        public override string Database => "test";
        public override string DataSource => "test";
        public override string ServerVersion => "1";
        public override ConnectionState State => _state;

        public override void Open() => _state = ConnectionState.Open;

        public override void Close() => _state = ConnectionState.Closed;

        public override void ChangeDatabase(string databaseName)
        {
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            LastTransaction = new TestDbTransaction(this, isolationLevel);
            return LastTransaction;
        }

        protected override DbCommand CreateDbCommand()
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            Close();
            base.Dispose(disposing);
        }
    }

    private sealed class TestDbTransaction : DbTransaction
    {
        private readonly TestDbConnection _connection;

        public TestDbTransaction(TestDbConnection connection, IsolationLevel isolationLevel)
        {
            _connection = connection;
            IsolationLevel = isolationLevel;
        }

        public int CommitCount { get; private set; }
        public int RollbackCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public override IsolationLevel IsolationLevel { get; }
        protected override DbConnection DbConnection => _connection;

        public override void Commit() => CommitCount++;
        public override void Rollback() => RollbackCount++;

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
