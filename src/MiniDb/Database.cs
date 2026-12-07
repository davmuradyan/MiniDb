namespace MiniDb;

public sealed class DatabaseOptions
{
    /// <summary>Commits that arrive at the same moment share one fsync. Off: one fsync per commit.</summary>
    public bool GroupCommit { get; set; } = true;

    /// <summary>How long a transaction may wait for a lock before it is aborted as a deadlock victim.</summary>
    public int LockTimeoutMs { get; set; } = 100;

    /// <summary>For the test only: release each lock right after the operation (breaks isolation).</summary>
    public bool NaiveLocking { get; set; } = false;
}

public sealed class Database : IDisposable
{
    private const string LogFileName = "wal.log";

    private long lastTransactionId;                    // atomic counter (Day 5): Interlocked.Increment

    internal Store Store { get; }
    internal LockManager Locks { get; }
    internal WriteAheadLog Log { get; }
    internal bool NaiveLocking { get; }

    private Database(Store store, LockManager locks, WriteAheadLog log, bool naiveLocking)
    {
        Store = store;
        Locks = locks;
        Log = log;
        NaiveLocking = naiveLocking;
    }

    /// <summary>Loads the data by replaying the log in the directory (created if missing).</summary>
    public static Database Open(string directory, DatabaseOptions? options = null)
    {
        options ??= new DatabaseOptions();
        Directory.CreateDirectory(directory);

        var store = new Store();
        var log = WriteAheadLog.OpenAndRecover(Path.Combine(directory, LogFileName), store, options.GroupCommit);
        return new Database(store, new LockManager(options.LockTimeoutMs), log, options.NaiveLocking);
    }

    public Transaction Begin()
    {
        long id = Interlocked.Increment(ref lastTransactionId);   // one step: every caller gets a different id
        return new Transaction(this, id);
    }

    /// <summary>Waits for queued commits to reach the disk, then closes the log.</summary>
    public void Close()
    {
        Log.Close();
    }

    public void Dispose()
    {
        Close();
    }
}
