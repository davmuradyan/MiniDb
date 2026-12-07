namespace MiniDb.Tests;

/// <summary>The bank used by the tests: 100 accounts, money moves between them, the total never changes.</summary>
internal static class Bank
{
    public const int Accounts = 100;
    public const long StartBalance = 1000;
    public const long ExpectedTotal = Accounts * StartBalance;

    private static long deadlockRetries;               // atomic counter (Day 5)

    public static long DeadlockRetries => Interlocked.Read(ref deadlockRetries);

    public static string AccountKey(int account) => "account:" + account;

    /// <summary>Creates the accounts in one transaction, unless they already exist.</summary>
    public static void Setup(Database db)
    {
        Transaction txn = db.Begin();
        if (txn.Get(AccountKey(0)) != null)
        {
            txn.Abort();
            return;
        }
        for (int i = 0; i < Accounts; i++)
            txn.Put(AccountKey(i), StartBalance.ToString());
        txn.Commit();
    }

    /// <summary>
    /// Moves amount from one account to another. Returns false if there is not enough money.
    /// If the transaction is chosen as a deadlock victim, it is retried after a backoff with jitter (Day 6).
    /// If marker is given, the same transaction also writes that key, so a test can later
    /// check that this exact commit survived.
    /// </summary>
    public static bool Transfer(Database db, int from, int to, long amount, string? marker, Random random)
    {
        for (int attempt = 1; ; attempt++)
        {
            Transaction txn = db.Begin();
            try
            {
                long fromBalance = long.Parse(txn.Get(AccountKey(from))!);
                long toBalance = long.Parse(txn.Get(AccountKey(to))!);
                if (fromBalance < amount)
                {
                    txn.Abort();
                    return false;
                }
                txn.Put(AccountKey(from), (fromBalance - amount).ToString());
                txn.Put(AccountKey(to), (toBalance + amount).ToString());
                if (marker != null)
                    txn.Put(marker, "1");
                txn.Commit();
                return true;
            }
            catch (DeadlockException)
            {
                // The transaction is already aborted. Wait a random part of a growing limit, then retry.
                Interlocked.Increment(ref deadlockRetries);
                int limitMs = 1 << Math.Min(attempt, 7);       // 2, 4, 8 … 128 ms
                Thread.Sleep(random.Next(0, limitMs + 1));
            }
        }
    }

    /// <summary>A random transfer between two different accounts.</summary>
    public static bool RandomTransfer(Database db, string? marker, Random random)
    {
        int from = random.Next(Accounts);
        int to = random.Next(Accounts - 1);
        if (to >= from)
            to++;
        return Transfer(db, from, to, random.Next(1, 101), marker, random);
    }

    /// <summary>Reads every account in one transaction. Also reports whether any balance is negative.</summary>
    public static long Total(Database db, out bool anyNegative)
    {
        while (true)
        {
            Transaction txn = db.Begin();
            try
            {
                long total = 0;
                anyNegative = false;
                for (int i = 0; i < Accounts; i++)
                {
                    string? value = txn.Get(AccountKey(i));
                    long balance = value == null ? 0 : long.Parse(value);
                    total += balance;
                    if (balance < 0)
                        anyNegative = true;
                }
                txn.Commit();
                return total;
            }
            catch (DeadlockException)
            {
                Thread.Sleep(10);
            }
        }
    }

    /// <summary>True if the key exists (read in its own transaction).</summary>
    public static bool Exists(Database db, string key)
    {
        Transaction txn = db.Begin();
        bool exists = txn.Get(key) != null;
        txn.Commit();
        return exists;
    }
}
