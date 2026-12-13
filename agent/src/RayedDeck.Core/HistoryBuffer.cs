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

    public IReadOnlyList<double> Snapshot()
    {
        lock (_gate)
        {
            return _samples.ToArray();
        }
    }
}
