namespace MiniDb;

/// <summary>
/// Day 4's bounded blocking queue: some state + a lock + a condition variable.
///
/// C# note: Monitor.Enter / Monitor.Exit are the mutex's lock() / unlock(),
/// and Monitor.Wait / Monitor.PulseAll are the condition variable's wait / notifyAll.
/// A C# monitor has only ONE waiting room, so "not full" and "not empty" share it:
/// we always wake everyone (PulseAll) and every sleeper re-checks its own condition in a loop.
/// </summary>
internal sealed class BlockingQueue<T>
{
    private readonly object m = new object();      // guards items and closed
    private readonly Queue<T> items = new Queue<T>();
    private readonly int capacity;
    private bool closed;

    public BlockingQueue(int capacity)
    {
        this.capacity = capacity;
    }

    /// <summary>Waits while the queue is full. Returns false if the queue is closed.</summary>
    public bool Push(T item)
    {
        Monitor.Enter(m);
        try
        {
            while (items.Count == capacity && !closed)
                Monitor.Wait(m);                    // full: give the lock back and sleep
            if (closed)
                return false;
            items.Enqueue(item);
            Monitor.PulseAll(m);                    // "something changed — look again"
            return true;
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Waits while the queue is empty. Returns false once the queue is closed and empty.</summary>
    public bool Pop(out T item)
    {
        Monitor.Enter(m);
        try
        {
            while (items.Count == 0 && !closed)
                Monitor.Wait(m);                    // empty: give the lock back and sleep
            if (items.Count == 0)                   // closed, and nothing left
            {
                item = default!;
                return false;
            }
            item = items.Dequeue();
            Monitor.PulseAll(m);
            return true;
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Never waits ("balk"): returns false at once if the queue is empty.</summary>
    public bool TryPop(out T item)
    {
        Monitor.Enter(m);
        try
        {
            if (items.Count == 0)
            {
                item = default!;
                return false;
            }
            item = items.Dequeue();
            Monitor.PulseAll(m);
            return true;
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>After Close, Push returns false; Pop drains what is left, then returns false.</summary>
    public void Close()
    {
        Monitor.Enter(m);
        try
        {
            closed = true;
            Monitor.PulseAll(m);                    // every sleeper must wake up and see "closed"
        }
        finally
        {
            Monitor.Exit(m);
        }
    }
}
