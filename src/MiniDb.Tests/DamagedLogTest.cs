namespace MiniDb.Tests;

/// <summary>
/// Cut or corrupt the last bytes of the log. Recovery must still work: every earlier commit is there,
/// the broken last record is ignored, and new commits after recovery survive the next restart.
/// </summary>
internal static class DamagedLogTest
{
    private const int Commits = 20;

    public static void Run()
    {
        RunCase("cut the last 3 bytes", lastSurvives: false, logPath =>
        {
            using var file = new FileStream(logPath, FileMode.Open, FileAccess.ReadWrite);
            file.SetLength(file.Length - 3);
        });

        RunCase("flip a byte inside the last record", lastSurvives: false, logPath =>
        {
            byte[] bytes = File.ReadAllBytes(logPath);
            bytes[bytes.Length - 6] ^= 0xFF;
            File.WriteAllBytes(logPath, bytes);
        });

        RunCase("add garbage after the last record", lastSurvives: true, logPath =>
        {
            using var file = new FileStream(logPath, FileMode.Append, FileAccess.Write);
            file.Write(new byte[] { 0x10, 0x00, 0x00, 0x00, 0xAB, 0xCD }, 0, 6);
        });
    }

    private static void RunCase(string name, bool lastSurvives, Action<string> damage)
    {
        string dir = Helpers.NewTestDirectory("damaged");
        string logPath = Path.Combine(dir, "wal.log");

        // Commits 1..20, one after another.
        var db = Database.Open(dir);
        Bank.Setup(db);
        var random = new Random(1);
        for (int i = 1; i <= Commits; i++)
            Helpers.Check(Bank.Transfer(db, i, i + 1, 10, "commit:" + i, random), "a transfer failed");
        db.Close();

        damage(logPath);

        // Reopen: the damaged record is ignored, everything else is there.
        db = Database.Open(dir);
        long total = Bank.Total(db, out bool anyNegative);
        Helpers.Check(total == Bank.ExpectedTotal, $"{name}: total is {total}");
        Helpers.Check(!anyNegative, $"{name}: a balance is negative");
        for (int i = 1; i < Commits; i++)
            Helpers.Check(Bank.Exists(db, "commit:" + i), $"{name}: commit {i} is missing");
        bool lastPresent = Bank.Exists(db, "commit:" + Commits);
        Helpers.Check(lastPresent == lastSurvives, $"{name}: last commit present = {lastPresent}, expected {lastSurvives}");

        // A new commit after recovery must survive the next restart.
        Helpers.Check(Bank.Transfer(db, 50, 51, 5, "commit:after", random), "the transfer after recovery failed");
        db.Close();

        db = Database.Open(dir);
        Helpers.Check(Bank.Exists(db, "commit:after"), $"{name}: the commit made after recovery is missing");
        total = Bank.Total(db, out _);
        Helpers.Check(total == Bank.ExpectedTotal, $"{name}: total is {total} after the second restart");
        db.Close();

        Console.WriteLine($"  {name}: commits 1..{Commits - 1} present, last commit present: {lastPresent}, total = {total}");
        Directory.Delete(dir, true);
    }
}
