using MiniDb.Tests;

// Usage:
//   dotnet run --project src/MiniDb.Tests              run every test
//   dotnet run --project src/MiniDb.Tests -- bank      run one test (bank, naive, damaged, crash, bench)
//   crash-child <dir> <round>                          used by the crash test to start the child process

if (args.Length == 3 && args[0] == "crash-child")
{
    CrashTest.RunChild(args[1], int.Parse(args[2]));
    return 0;
}

var tests = new List<(string Name, Action Run)>
{
    ("bank", BankTest.Run),
    ("naive", NaiveModeTest.Run),
    ("damaged", DamagedLogTest.Run),
    ("crash", CrashTest.Run),
    ("bench", GroupCommitBenchmark.Run),
};

int failed = 0;
foreach (var test in tests)
{
    if (args.Length > 0 && !args.Contains(test.Name))
        continue;

    Console.WriteLine($"[{test.Name}]");
    try
    {
        test.Run();
        Console.WriteLine("  PASS");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine("  FAIL: " + e.Message);
    }
}

Console.WriteLine(failed == 0 ? "All tests passed." : $"{failed} test(s) failed.");
return failed == 0 ? 0 : 1;
