namespace MiniDb;

/// <summary>
/// The committed data, in memory: key → value.
/// Many transactions apply their writes at the same time, so one mutex guards the dictionary
/// (Day 5: "a whole structure — map, queue, list: a mutex").
/// </summary>
internal sealed class Store
{
    private readonly object m = new object();                           // guards data
    private readonly Dictionary<string, string> data = new Dictionary<string, string>();

    public string? Get(string key)
    {
        Monitor.Enter(m);
        try
        {
            return data.TryGetValue(key, out string? value) ? value : null;
        }
        finally
        {
            Monitor.Exit(m);
        }
    }

    /// <summary>Applies one transaction's writes. A null value means "delete".</summary>
    public void Apply(Dictionary<string, string?> writes)
    {
        Monitor.Enter(m);
        try
        {
            foreach (var write in writes)
            {
                if (write.Value == null)
                    data.Remove(write.Key);
                else
                    data[write.Key] = write.Value;
            }
        }
        finally
        {
            Monitor.Exit(m);
        }
    }
}
