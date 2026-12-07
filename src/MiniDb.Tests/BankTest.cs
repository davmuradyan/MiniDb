namespace MiniDb.Tests;

/// <summary>
/// 100 accounts, 16 threads doing random transfers at once.
/// The total money never changes, and no balance goes negative.
/// </summary>
internal static class BankTest
{
    private const int Threads = 16;
    private const int TransfersPerThread = 200;

    public static void Run()
    {
        string dir = Helpers.NewTestDirectory("bank");
        long retriesBefore = Bank.DeadlockRetries;

        var db = Database.Open(dir);
        Bank.Setup(db);

        Helpers.RunThreads(Threads, threadIndex =>
        {
            var random = new Random(threadIndex);
            for (int i = 0; i < TransfersPerThread; i++)
                Bank.RandomTransfer(db, null, random);
        });

        long total = Bank.Total(db, out bool anyNegative);
        db.Close();
        Console.WriteLine($"  {Threads * TransfersPerThread} transfers, {Bank.DeadlockRetries - retriesBefore} deadlock retries, total = {total}");
        Helpers.Check(total == Bank.ExpectedTotal, $"total is {total}, expected {Bank.ExpectedTotal}");
        Helpers.Check(!anyNegative, "a balance went negative");

        // The same after a restart: everything comes back from the log.
        db = Database.Open(dir);
        total = Bank.Total(db, out anyNegative);
        db.Close();
        Console.WriteLine($"  after reopening: total = {total}");
        Helpers.Check(total == Bank.ExpectedTotal, $"after reopening, total is {total}");
        Helpers.Check(!anyNegative, "after reopening, a balance is negative");

        Directory.Delete(dir, true);
    }
}
