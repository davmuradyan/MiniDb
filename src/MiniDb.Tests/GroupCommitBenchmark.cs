namespace MiniDb.Tests;

/// <summary>
/// Commits per second with and without group commit.
/// 16 threads commit small transactions on their own keys (no lock conflicts) for a few seconds.
/// </summary>
internal static class GroupCommitBenchmark
{
    private const int Threads = 16;
    private const int DurationMs = 3000;

    public static void Run()
    {
        double without = Measure(groupCommit: false);
        double with = Measure(groupCommit: true);
        Console.WriteLine($"  without group commit: {without,8:F0} commits/s");
        Console.WriteLine($"  with group commit:    {with,8:F0} commits/s   ({with / without:F1}x)");
    }

    private static double Measure(bool groupCommit)
    {
        string dir = Helpers.NewTestDirectory("bench");
        var db = Database.Open(dir, new DatabaseOptions { GroupCommit = groupCommit });

        long[] commitsPerThread = new long[Threads];   // a counter per thread (Day 5): no sharing
        var stop = new CancellationTokenSource();      // the stop flag (Day 5: C# CancellationToken)
        CancellationToken token = stop.Token;

        var timer = new Thread(() =>
        {
            Thread.Sleep(DurationMs);
            stop.Cancel();
        });
        timer.Start();

        Helpers.RunThreads(Threads, threadIndex =>
        {
            string key = "bench:" + threadIndex;
            long n = 0;
            while (!token.IsCancellationRequested)
            {
                Transaction txn = db.Begin();
                txn.Put(key, n.ToString());
                txn.Commit();
                n++;
            }
            commitsPerThread[threadIndex] = n;
        });
        timer.Join();
        db.Close();
        Directory.Delete(dir, true);

        return commitsPerThread.Sum() / (DurationMs / 1000.0);
    }
}
