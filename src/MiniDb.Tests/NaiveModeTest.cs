namespace MiniDb.Tests;

/// <summary>
/// The same bank workload, but each lock is released right after the operation (no two-phase locking).
/// Two transfers read the same balance, both write — one update is lost, and the total drifts.
/// This test passes when the drift DOES appear: it shows why the locks must be held until commit.
/// </summary>
internal static class NaiveModeTest
{
    private const int Threads = 16;
    private const int TransfersPerThread = 200;

    public static void Run()
    {
        string dir = Helpers.NewTestDirectory("naive");
        var db = Database.Open(dir, new DatabaseOptions { NaiveLocking = true });
        Bank.Setup(db);

        Helpers.RunThreads(Threads, threadIndex =>
        {
            var random = new Random(threadIndex);
            for (int i = 0; i < TransfersPerThread; i++)
                Bank.RandomTransfer(db, null, random);
        });

        long total = Bank.Total(db, out bool anyNegative);
        db.Close();
        Console.WriteLine($"  naive mode: total = {total} (expected {Bank.ExpectedTotal}), drift = {total - Bank.ExpectedTotal}, negative balance: {anyNegative}");
        Helpers.Check(total != Bank.ExpectedTotal, "naive mode should lose updates, but the total did not drift");

        Directory.Delete(dir, true);
    }
}
