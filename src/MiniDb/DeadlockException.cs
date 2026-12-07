namespace MiniDb;

/// <summary>
/// The transaction waited too long for a lock and was chosen as the deadlock victim.
/// It has already been aborted (all its locks are released). The client should retry it.
/// </summary>
public sealed class DeadlockException : Exception
{
    public DeadlockException(string message) : base(message)
    {
    }
}
