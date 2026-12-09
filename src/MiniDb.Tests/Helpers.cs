namespace MiniDb.Tests;

internal static class Helpers
{
    public static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("CHECK FAILED: " + message);
    }

    /// <summary>A fresh, empty directory for one test's database.</summary>
    public static string NewTestDirectory(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "MiniDbTests", name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Starts n threads running body(threadIndex) and joins them all.
    /// An exception inside a thread is caught and re-thrown here, after the join.
    /// </summary>
    public static void RunThreads(int n, Action<int> body)
    {
        object m = new object();                       // guards firstError
        Exception? firstError = null;

        var threads = new List<Thread>();
        for (int i = 0; i < n; i++)
        {
            int index = i;
            var thread = new Thread(() =>
            {
                try
                {
                    body(index);
                }
                catch (Exception e)
                {
                    Monitor.Enter(m);
                    try
                    {
                        firstError ??= e;
                    }
                    finally
                    {
                        Monitor.Exit(m);
                    }
                }
            });
            threads.Add(thread);
            thread.Start();
        }

        foreach (Thread thread in threads)
            thread.Join();

        if (firstError != null)
            throw new Exception("A worker thread failed: " + firstError.Message, firstError);
    }
}
