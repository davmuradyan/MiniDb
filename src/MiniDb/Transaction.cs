namespace MiniDb;

/// <summary>
/// One transaction. Contract: it is used by one thread only (like a connection).
///
/// Isolation: strict two-phase locking: a lock is taken when a key is first touched,
/// and all locks are released only in Commit or Abort.
/// Atomicity: writes are kept here, in memory, until Commit.
/// Durability: Commit returns only after the transaction's log record is on disk.
/// </summary>
public sealed class Transaction
{
    private readonly Database db;
    private readonly long id;
    private readonly Dictionary<string, string?> writes = new Dictionary<string, string?>();  // null = deleted
    private readonly HashSet<string> lockedKeys = new HashSet<string>();
    private bool finished;

    internal Transaction(Database db, long id)
    {
        this.db = db;
        this.id = id;
    }

    /// <summary>Returns the value, or null if the key does not exist. Sees this transaction's own writes.</summary>
    public string? Get(string key)
    {
        CheckActive();
        if (writes.TryGetValue(key, out string? ownValue))
            return ownValue;

        TakeLock(key, forWrite: false);
        string? value = db.Store.Get(key);
        AfterOperation(key);
        return value;
    }

    public void Put(string key, string value)
    {
        CheckActive();
        ArgumentNullException.ThrowIfNull(value);
        TakeLock(key, forWrite: true);
        writes[key] = value;
        AfterOperation(key);
    }

    public void Delete(string key)
    {
        CheckActive();
        TakeLock(key, forWrite: true);
        writes[key] = null;
        AfterOperation(key);
    }

    /// <summary>
    /// Writes one log record with all the writes, waits for the fsync, applies the writes
    /// to memory, and only then releases the locks.
    /// </summary>
    public void Commit()
    {
        CheckActive();
        finished = true;
        try
        {
            if (writes.Count > 0)                      // a read-only transaction has nothing to log
            {
                db.Log.Append(LogRecord.Encode(writes));
                db.Store.Apply(writes);
            }
        }
        finally
        {
            ReleaseLocks();
        }
    }

    /// <summary>Forgets the writes and releases the locks. Calling it again does nothing.</summary>
    public void Abort()
    {
        if (finished)
            return;
        finished = true;
        ReleaseLocks();
    }

    private void TakeLock(string key, bool forWrite)
    {
        try
        {
            if (forWrite)
                db.Locks.LockForWrite(id, key);
            else
                db.Locks.LockForRead(id, key);
        }
        catch (DeadlockException)
        {
            Abort();                                   // the victim lets go of everything
            throw;
        }
        lockedKeys.Add(key);
    }

    // Naive mode (for the test only): the lock is released right after each operation,
    // which breaks two-phase locking and lets updates get lost.
    private void AfterOperation(string key)
    {
        if (!db.NaiveLocking)
            return;
        db.Locks.Release(id, new[] { key });
        lockedKeys.Remove(key);
    }

    private void ReleaseLocks()
    {
        db.Locks.Release(id, lockedKeys);
        lockedKeys.Clear();
    }

    private void CheckActive()
    {
        if (finished)
            throw new InvalidOperationException("The transaction has already been committed or aborted.");
    }
}
