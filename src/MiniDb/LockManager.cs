namespace MiniDb;

/// <summary>
/// A read lock (shared) and a write lock (exclusive) for every key — Day 4's readers–writer lock,
/// built with Day 4's recipe: the lock table (state) + one mutex + one condition variable.
///
/// Many transactions may read one key at once; a writer is alone.
/// Writers are not starved: while a writer waits for a key, NEW readers of that key wait behind it.
/// (Without this, readers kept arriving, the waiting writers never got the key, and nothing progressed.)
///
/// A transaction that waits longer than the timeout is treated as a deadlock victim
/// (Day 4: "time out — waits up to a limit, then gives up"; Day 6: a timeout is the only detector you have).
/// </summary>
internal sealed class LockManager
{
    private const long NoWriter = 0;

    /// <summary>Who holds the locks of one key, and how many transactions wait to write it.</summary>
    private sealed class KeyLock
    {
        public readonly HashSet<long> Readers = new HashSet<long>();
        public long Writer = NoWriter;
        public int WaitingWriters;

        public bool Unused => Writer == NoWriter && Readers.Count == 0 && WaitingWriters == 0;
    }

    private readonly object m = new object();                                  // guards table
    private readonly Dictionary<string, KeyLock> table = new Dictionary<string, KeyLock>();
    private readonly int timeoutMs;

    public LockManager(int timeoutMs)
    {
        this.timeoutMs = timeoutMs;
    }

    public void LockForRead(long txn, string key)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        Monitor.Enter(m);
        try
        {
            while (true)
            {
                // Look the key up again on every pass: while we slept, its entry may have been removed.
                KeyLock keyLock = GetOrCreate(key);
                if (keyLock.Writer == txn || keyLock.Readers.Contains(txn))
                    return;                                     // we already hold a lock that lets us read
                if (keyLock.Writer == NoWriter && keyLock.WaitingWriters == 0)
                {
                    keyLock.Readers.Add(txn);
                    return;
                }
                WaitOrGiveUp(deadline, txn, key);               // someone writes it, or waits to write it
            }
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Also upgrades our own read lock: we wait until we are the only reader left.</summary>
    public void LockForWrite(long txn, string key)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        Monitor.Enter(m);
        try
        {
            KeyLock keyLock = GetOrCreate(key);
            if (keyLock.Writer == txn)
                return;

            keyLock.WaitingWriters++;                           // from now on, new readers wait behind us
            try
            {
                while (true)
                {
                    bool otherWriter = keyLock.Writer != NoWriter;
                    bool otherReaders = keyLock.Readers.Count > (keyLock.Readers.Contains(txn) ? 1 : 0);
                    if (!otherWriter && !otherReaders)
                    {
                        keyLock.Readers.Remove(txn);            // a read lock becomes a write lock
                        keyLock.Writer = txn;
                        return;
                    }
                    WaitOrGiveUp(deadline, txn, key);
                }
            }
            finally
            {
                keyLock.WaitingWriters--;
                if (keyLock.Unused)
                    table.Remove(key);
                Monitor.PulseAll(m);                            // readers that waited behind us may go on
            }
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Releases this transaction's locks on the given keys and wakes every waiter.</summary>
    public void Release(long txn, IEnumerable<string> keys)
    {
        Monitor.Enter(m);
        try
        {
            foreach (string key in keys)
            {
                if (!table.TryGetValue(key, out KeyLock? keyLock))
                    continue;
                keyLock.Readers.Remove(txn);
                if (keyLock.Writer == txn)
                    keyLock.Writer = NoWriter;
                if (keyLock.Unused)
                    table.Remove(key);                          // nobody holds it or waits for it: forget it
            }
            Monitor.PulseAll(m);                                // waiters re-check their condition
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    // Called with m held.
    private KeyLock GetOrCreate(string key)
    {
        if (!table.TryGetValue(key, out KeyLock? keyLock))
        {
            keyLock = new KeyLock();
            table[key] = keyLock;
        }
        return keyLock;
    }

    // Called with m held. Monitor.Wait gives m back while sleeping and takes it again on waking.
    private void WaitOrGiveUp(long deadline, long txn, string key)
    {
        long left = deadline - Environment.TickCount64;
        if (left <= 0)
            throw new DeadlockException($"Transaction {txn} waited more than {timeoutMs} ms for a lock on '{key}'.");
        Monitor.Wait(m, (int)left);
    }
}
