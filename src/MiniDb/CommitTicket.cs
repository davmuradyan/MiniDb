namespace MiniDb;

/// <summary>
/// Day 4's future, built from the same recipe: a "done" flag + a lock + a condition variable.
/// The committing thread waits on it; the log-writer thread completes it after the fsync.
/// </summary>
internal sealed class CommitTicket
{
    private readonly object m = new object();      // guards done and error
    private bool done;
    private Exception? error;

    /// <summary>Called once by the log-writer thread. error is null when the record is on disk.</summary>
    public void Complete(Exception? error)
    {
        Monitor.Enter(m);
        try
        {
            done = true;
            this.error = error;
            Monitor.PulseAll(m);
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Sleeps until the record is on disk. Throws if writing the log failed.</summary>
    public void WaitUntilDone()
    {
        Exception? failure;
        Monitor.Enter(m);
        try
        {
            while (!done)
                Monitor.Wait(m);
            failure = error;
        }
        finally
        {
            Monitor.Exit(m);
        }

        if (failure != null)
            throw new IOException("Commit failed: the log could not be written.", failure);
    }
}
