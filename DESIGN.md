# Mini Transactional Database — Design

A key → value store on disk. A group of changes (a transaction) is all-or-nothing,
survives a crash, and many clients can use it at once without seeing each other's
half-finished work (ACID).

## Interface

```csharp
Database db = Database.Open(directory);   // loads data, recovers from the log
Transaction txn = db.Begin();
string? v = txn.Get(key);                 // null = no such key
txn.Put(key, value);
txn.Delete(key);
txn.Commit();                             // returns only when the data is on disk
txn.Abort();
db.Close();
```

- `Get`, `Put`, `Delete` can throw `DeadlockException`: the transaction was chosen as the
  victim, it is **already aborted**, and the client retries it.
- Contract: a `Transaction` is used by one thread (like a connection). Many threads
  run many transactions at once.
- After `Commit` or `Abort`, any other call throws `InvalidOperationException`.
  `Abort` itself may be called again; it does nothing (idempotent).

## Parts

| File | Job |
|---|---|
| `Database.cs` | `Open` / `Begin` / `Close`; hands out transaction ids with `Interlocked.Increment` (an atomic `fetch_add`) |
| `Transaction.cs` | write set in memory, the keys it has locked, commit and abort |
| `LockManager.cs` | read lock and write lock per key, timeout → `DeadlockException` |
| `Store.cs` | the committed data in memory: one dictionary, one mutex |
| `WriteAheadLog.cs` | the log-writer thread, group commit, recovery |
| `LogRecord.cs` | record format: encode / decode / check |
| `BlockingQueue.cs` | bounded blocking queue with `Close()` (Day 4) |
| `CommitTicket.cs` | a hand-made future: "your record is on disk" (Day 4) |
| `Crc32.cs` | checksum of each record |

## Shared state, and what protects it

The first question of the course: find the shared state.

| Shared state | Who touches it | Protected by |
|---|---|---|
| lock table (`LockManager`) | every client thread | one mutex + one condition variable |
| committed data (`Store`) | committing threads, readers | one mutex |
| commit queue | client threads push, the writer pops | the queue's mutex + condition variable |
| each `CommitTicket` | one committer waits, the writer completes it | its own mutex + condition variable |
| the log file | only the log-writer thread | nobody else touches it (one owner, like an actor) |
| a transaction's write set and locked keys | only its own client thread | not shared |
| next transaction id | every thread | an atomic counter |

C# mapping: the course's `m.lock()` / `m.unlock()` is written as `Monitor.Enter(m)` /
`Monitor.Exit(m)` (with `try`/`finally`, so the unlock always happens); the condition
variable's `wait` / `notifyAll` is `Monitor.Wait(m)` / `Monitor.PulseAll(m)`.
A C# monitor has **one** waiting room, so where the course has two conditions (for example
"not full" and "not empty") everybody is woken with `PulseAll` and each thread re-checks
its own condition in a `while` loop.

## Isolation: strict two-phase locking

- Every key has a **read lock** (shared) and a **write lock** (exclusive). Many readers
  at once, or one writer alone: Day 4's readers–writer lock, built from state + mutex +
  condition variable.
- `Get` takes the read lock, `Put` / `Delete` take the write lock, the first time the
  transaction touches the key.
- All locks are released **only** in `Commit` (after the data is on disk and in memory)
  or `Abort`. So no other transaction ever sees half-finished work.
- **Upgrade** (read → write): the transaction waits until it is the only reader left.
- **Writers are not starved:** while a writer waits for a key, *new* readers of that key
  wait behind it. Without this rule, two transactions trying to upgrade the same key could
  never get it, because new readers kept arriving. The system stopped making progress (we
  saw this in testing).

## Deadlocks: a lock timeout

Users choose the order in which they touch keys, so ordering cannot prevent deadlock.
Two transactions that both read X and then both want to write X wait for each other forever.

We use a **lock timeout** (default 100 ms, `DatabaseOptions.LockTimeoutMs`): a transaction
that waits longer is chosen as the victim. It is aborted (its locks are released, which
lets the others go on) and `DeadlockException` is thrown. The client retries after a
random, growing pause (backoff with jitter), so the two victims don't collide again.

Trade-off: a transaction that is only *slow* (not deadlocked) can also time out. That costs
a retry, never correctness. We chose a timeout over finding cycles in a wait-for graph
because timeouts are the technique taught in the course.

## Atomicity and durability: the write-ahead log

**Commit, step by step:**

1. The transaction's writes are kept in memory until commit (nobody else sees them).
2. At commit they become **one** log record: `[length][payload][CRC-32]`.
   (The length goes first so the reader knows where a record ends: Day 6's framing.)
3. The record goes into the commit queue; the committer sleeps on its `CommitTicket`.
4. The log-writer thread writes it, then calls `FileStream.Flush(true)`, which is `fsync`:
   wait until the data is really on the disk.
5. The writer wakes the committer. Only now are the writes applied to memory and the locks
   released, and `Commit` returns.

So a commit that returned is on the disk, and the record holds the whole transaction:
it is all there or not there at all. No undo is needed: nothing reaches the data before
its record is on the disk.

**Recovery (`Open`):** read the log from the start and replay each valid record in order.
Stop at the first record that is cut short or whose checksum doesn't match. Since every
record is fsync-ed before the next commit is acknowledged, only the last one can be
half-written. The broken tail is then **cut off** (and the cut is fsync-ed). Otherwise new
records would be written after the garbage, and the next recovery would stop before them.

A read-only transaction writes no log record.

## Group commit

`fsync` is slow (around a millisecond here). One fsync per commit caps the database at
about 1,000–2,000 commits/s.

The log writer is one thread that owns the file (Day 5's logger actor). It **blocks** for
the first record, then takes every other record already waiting **without blocking** (Day 4's
"balk"), writes them all, and calls fsync **once** for the whole batch. When 16 transactions
commit at the same moment, they share one fsync.

Measured on this machine (16 threads, 3 s each, `bench` test):

| | commits/s |
|---|---|
| without group commit | ~1,400–2,000 |
| with group commit | ~9,700–15,000 (6–8×) |

## Commit order in the log matches lock order

If two transactions conflict (touch the same key, at least one writes), the second cannot
get its lock until the first releases it. The first releases only after its record is on
disk. So the second's record always comes later in the log, and replaying the log in order
gives the same result. Transactions that don't conflict touch different keys, so their
order doesn't matter.

## Shutdown

`Close()` closes the commit queue. The writer finishes the records already queued, sees
"closed and empty", and exits; `Close` joins it and closes the file. A `Commit` after
`Close` throws `InvalidOperationException`.

## Errors

If writing or fsync-ing the log fails, the waiting commits throw `IOException`, and every
later commit is refused too. The file may now hold a partial record, so appending after it
would be unsafe. The data in memory is not changed for those transactions. Restart the
database to recover.

## Tests (`src/MiniDb.Tests`)

| Test | What it checks |
|---|---|
| `bank` | 100 accounts, 16 threads, 3,200 random transfers. The total never changes, no balance is negative, and the same holds after reopening |
| `naive` | Same work, but locks are released right after each operation. Updates are lost and the total drifts (e.g. −1,321, +1,200, −4,548). The test passes when the drift appears |
| `damaged` | Cut the last bytes / flip a byte in the last record / add garbage. Recovery works, all earlier commits are there, and a commit made after recovery survives the next restart |
| `crash` | 5 times: a child process runs 16 client threads and is killed at a random moment. After restart the total is right and **every commit the child reported as successful is present** (2,000+ checked per run) |
| `bench` | commits/s with and without group commit |

## What the crash test does and does not prove (honest limits)

- **Killing the process is not a power cut.** `Process.Kill()` (on Windows `TerminateProcess`,
  like `kill -9`) stops the program, but the operating system keeps running. Data that
  `write()` already handed to the OS page cache still reaches the disk. So the crash test
  proves the **recovery logic** (replay, half-written record, broken tail), not that the data
  survives power loss.
- **What `fsync` guarantees:** when `Flush(true)` returns, the OS has asked the disk to store
  the file's data and the disk said it did. On Windows this is `FlushFileBuffers`.
  It does **not** protect against a disk that lies about it (a write cache with no battery),
  or against damage to the disk itself.
- **macOS:** plain `fsync` there only sends data to the disk's cache. A real guarantee needs
  `fcntl(F_FULLFSYNC)`. This project was built and tested on Windows.
- **The directory:** the log file is created once, at the first `Open`. On Linux, making
  that new file's directory entry durable needs an `fsync` of the directory too (Day 7).
  .NET has no portable way to do that, so the very first commit after creating a new
  database is the one weak spot.
- **The checksum** catches a cut-off or damaged record. It is not protection against someone
  editing the file on purpose.

## Out of scope (as in the spec)

SQL, indexes, range scans, B-trees, data bigger than RAM. Also not done (stretch goals):
checkpoints / shrinking the log, snapshot reads (MVCC).
