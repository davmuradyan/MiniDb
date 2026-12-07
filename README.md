# Mini Transactional Database (C#)

A key → value database with ACID transactions: strict two-phase locking, deadlock
handling by lock timeout, a write-ahead log with checksums and group commit.
See [DESIGN.md](DESIGN.md) for how it works.

## Requirements

.NET SDK 10 or newer.

## Build

```powershell
dotnet build -c Release
```

## Run the tests

All tests (about 20 seconds):

```powershell
dotnet run -c Release --project src/MiniDb.Tests
```

One test: `bank`, `naive`, `damaged`, `crash` or `bench`:

```powershell
dotnet run -c Release --project src/MiniDb.Tests -- crash
```

Test databases are created under the system temp folder (`%TEMP%\MiniDbTests`) and
deleted when a test passes.

## Use it

```csharp
using MiniDb;

using var db = Database.Open("data");
while (true)
{
    Transaction txn = db.Begin();
    try
    {
        long a = long.Parse(txn.Get("A") ?? "0");
        long b = long.Parse(txn.Get("B") ?? "0");
        txn.Put("A", (a - 100).ToString());
        txn.Put("B", (b + 100).ToString());
        txn.Commit();          // on disk when this returns
        break;
    }
    catch (DeadlockException)
    {
        // already aborted: try again (better: after a short random pause)
    }
}
```

## Layout

```text
src/MiniDb/         the database (class library)
src/MiniDb.Tests/   console test runner: bank, naive, damaged, crash, bench
DESIGN.md           design, shared state, honest limits
```
