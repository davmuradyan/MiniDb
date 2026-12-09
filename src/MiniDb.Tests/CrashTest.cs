using System.Diagnostics;

namespace MiniDb.Tests;

/// <summary>
/// The database runs in a child process with 16 client threads doing transfers.
/// The parent kills it at a random moment (Process.Kill = TerminateProcess on Windows, like kill -9:
/// it cannot be caught), restarts the database, and checks the total and that every commit
/// the child reported as successful is present.
///
/// Honest limit: killing the process tests the recovery logic, not a power cut.
/// Data that write() put in the OS page cache survives a killed process anyway.
/// </summary>
internal static class CrashTest
{
    private const int Rounds = 5;
    private const int ChildThreads = 16;
    private const string CommittedPrefix = "COMMITTED ";
    private const string LineEnd = " OK";              // a line cut short by the kill has no " OK"

    public static void Run()
    {
        string dir = Helpers.NewTestDirectory("crash");
        var random = new Random();
        int checkedCommits = 0;

        for (int round = 1; round <= Rounds; round++)
        {
            List<string> committed = RunChildAndKill(dir, round, random.Next(300, 1500));

            var db = Database.Open(dir);
            long total = Bank.Total(db, out bool anyNegative);
            Helpers.Check(total == Bank.ExpectedTotal, $"round {round}: total is {total}");
            Helpers.Check(!anyNegative, $"round {round}: a balance is negative");
            foreach (string id in committed)
                Helpers.Check(Bank.Exists(db, "commit:" + id), $"round {round}: commit {id} returned success but is missing");
            db.Close();

            checkedCommits += committed.Count;
            Console.WriteLine($"  round {round}: killed, {committed.Count} reported commits all present, total = {total}");
        }

        Console.WriteLine($"  {checkedCommits} commits checked over {Rounds} kills");
        Directory.Delete(dir, true);
    }

    // Starts the child, waits until it is ready, lets it work for a while, kills it.
    // Returns the ids of the commits the child reported as successful.
    private static List<string> RunChildAndKill(string dir, int round, int workMs)
    {
        var start = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(CrashTest).Assembly.Location);   // started as "dotnet MiniDb.Tests.dll"
        start.ArgumentList.Add("crash-child");
        start.ArgumentList.Add(dir);
        start.ArgumentList.Add(round.ToString());

        using Process child = Process.Start(start)!;

        string? line = child.StandardOutput.ReadLine();
        Helpers.Check(line == "READY", $"round {round}: the child did not start (got '{line}')");

        // A reader thread collects the child's output while the parent sleeps.
        var committed = new List<string>();            // only the reader thread touches it until Join
        var reader = new Thread(() =>
        {
            string? next;
            while ((next = child.StandardOutput.ReadLine()) != null)
            {
                if (next.StartsWith(CommittedPrefix) && next.EndsWith(LineEnd))
                    committed.Add(next.Substring(CommittedPrefix.Length, next.Length - CommittedPrefix.Length - LineEnd.Length));
            }
        });
        reader.Start();

        Thread.Sleep(workMs);
        child.Kill();
        child.WaitForExit();
        reader.Join();                                 // the output ends when the child dies
        return committed;
    }

    /// <summary>The child process: open the database and transfer money forever, until killed.</summary>
    public static void RunChild(string dir, int round)
    {
        var db = Database.Open(dir);
        Bank.Setup(db);
        Console.WriteLine("READY");

        for (int t = 0; t < ChildThreads; t++)
        {
            int threadIndex = t;
            new Thread(() =>
            {
                var random = new Random();
                for (int n = 0; ; n++)
                {
                    string id = $"{round}-{threadIndex}-{n}";
                    if (Bank.RandomTransfer(db, "commit:" + id, random))
                        Console.WriteLine(CommittedPrefix + id + LineEnd);   // only after Commit returned
                }
            }).Start();
        }

        Thread.Sleep(Timeout.Infinite);                // the parent kills us
    }
}
