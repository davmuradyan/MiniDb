namespace MiniDb;

/// <summary>
/// The write-ahead log: one file, records appended at the end.
///
/// Group commit is Day 5's "logger as an actor": one log-writer thread owns the file.
/// Committing threads put their record into a blocking queue (Day 4) and sleep on a
/// CommitTicket (Day 4's future). The writer takes every record that is waiting,
/// writes them all, calls fsync ONCE, and then wakes all of their committers.
/// </summary>
internal sealed class WriteAheadLog
{
    private sealed class PendingCommit
    {
        public readonly byte[] Record;
        public readonly CommitTicket Ticket = new CommitTicket();

        public PendingCommit(byte[] record)
        {
            Record = record;
        }
    }

    private readonly FileStream file;                  // used only by the writer thread after Open
    private readonly BlockingQueue<PendingCommit> queue = new BlockingQueue<PendingCommit>(1024);
    private readonly Thread writer;
    private readonly bool groupCommit;
    private Exception? failure;                        // used only by the writer thread

    private WriteAheadLog(FileStream file, bool groupCommit)
    {
        this.file = file;
        this.groupCommit = groupCommit;
        writer = new Thread(WriterLoop) { Name = "log writer" };
        writer.Start();
    }

    /// <summary>
    /// Replays every valid record into the store, cuts off a broken tail, and opens the log for appending.
    /// </summary>
    public static WriteAheadLog OpenAndRecover(string path, Store store, bool groupCommit)
    {
        int validLength = Recover(path, store);

        var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (file.Length > validLength)
        {
            // A half-written or damaged last record. Remove it now: otherwise new records would be
            // written after the garbage, and the next recovery would stop before them.
            file.SetLength(validLength);
            file.Flush(true);
        }
        file.Seek(0, SeekOrigin.End);
        return new WriteAheadLog(file, groupCommit);
    }

    // Returns the length of the valid part of the log.
    private static int Recover(string path, Store store)
    {
        if (!File.Exists(path))
            return 0;

        byte[] log = File.ReadAllBytes(path);
        int offset = 0;
        while (LogRecord.TryDecode(log, offset, out Dictionary<string, string?> writes, out int recordLength))
        {
            store.Apply(writes);                       // replay, in log order
            offset += recordLength;
        }
        return offset;                                 // everything after this is ignored
    }

    /// <summary>Returns only when the record is on disk (written and fsync-ed).</summary>
    public void Append(byte[] record)
    {
        var pending = new PendingCommit(record);
        if (!queue.Push(pending))
            throw new InvalidOperationException("The database is closed.");
        pending.Ticket.WaitUntilDone();
    }

    /// <summary>Finishes the records already queued, then stops the writer thread and closes the file.</summary>
    public void Close()
    {
        queue.Close();
        writer.Join();
        file.Dispose();
    }

    private void WriterLoop()
    {
        var batch = new List<PendingCommit>();
        while (queue.Pop(out PendingCommit first))     // sleeps while there is nothing to write
        {
            batch.Clear();
            batch.Add(first);
            if (groupCommit)
            {
                // Everyone else who is already waiting joins this batch and shares its fsync.
                while (queue.TryPop(out PendingCommit next))
                    batch.Add(next);
            }

            WriteBatch(batch);

            foreach (PendingCommit pending in batch)
                pending.Ticket.Complete(failure);
        }
    }

    private void WriteBatch(List<PendingCommit> batch)
    {
        if (failure != null)
            return;                                    // the log is broken: refuse every later commit too

        try
        {
            foreach (PendingCommit pending in batch)
                file.Write(pending.Record, 0, pending.Record.Length);   // into the page cache (Day 7)
            file.Flush(true);                                           // fsync: now on the disk
        }
        catch (Exception e)
        {
            failure = e;
        }
    }
}
