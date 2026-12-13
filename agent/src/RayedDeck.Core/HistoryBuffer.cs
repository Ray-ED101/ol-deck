namespace RayedDeck.Core;

/// <summary>Thread-safe fixed-capacity ring of samples, oldest first.</summary>
public sealed class HistoryBuffer
{
    private readonly Queue<double> _samples = new();
    private readonly object _gate = new();

    public HistoryBuffer(int capacity = 60)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    public int Capacity { get; }

    public void Add(double value)
    {
        lock (_gate)
        {
            _samples.Enqueue(value);
            while (_samples.Count > Capacity)
            {
                _samples.Dequeue();
            }
        }
    }

    /// <summary>Drops every sample, e.g. when the metric behind the buffer
    /// changes and old samples would no longer mean the same thing.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _samples.Clear();
        }
    }

    public IReadOnlyList<double> Snapshot()
    {
        lock (_gate)
        {
            return _samples.ToArray();
        }
    }
}
