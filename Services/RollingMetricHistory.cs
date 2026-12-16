namespace Monitoring.Blazor.Services;

internal sealed class RollingMetricHistory
{
    private const int RecalculateAfterOperations = 1_024;
    private readonly Queue<double> _values = new();
    private double _mean;
    private double _squaredDeviationTotal;
    private int _operationsSinceRecalculation;

    public int Count => _values.Count;

    public (double Mean, double StdDev) GetStats() => Count == 0
        ? (0, 0)
        : (_mean, Math.Sqrt(Math.Max(0, _squaredDeviationTotal / Count)));

    public void Enqueue(double value)
    {
        var nextCount = Count + 1;
        var delta = value - _mean;
        _mean += delta / nextCount;
        _squaredDeviationTotal += delta * (value - _mean);
        _values.Enqueue(value);
        RecalculateIfNeeded();
    }

    public double Dequeue()
    {
        var value = _values.Dequeue();
        var remainingCount = Count;
        if (remainingCount == 0)
        {
            _mean = 0;
            _squaredDeviationTotal = 0;
            RecalculateIfNeeded();
            return value;
        }

        if (remainingCount == 1)
        {
            _mean = _values.Peek();
            _squaredDeviationTotal = 0;
            RecalculateIfNeeded();
            return value;
        }

        var delta = value - _mean;
        var nextMean = _mean - delta / remainingCount;
        _squaredDeviationTotal -= delta * (value - nextMean);
        _mean = nextMean;
        if (_squaredDeviationTotal < 0)
        {
            _squaredDeviationTotal = 0;
        }

        RecalculateIfNeeded();
        return value;
    }

    private void RecalculateIfNeeded()
    {
        _operationsSinceRecalculation++;
        if (_operationsSinceRecalculation < RecalculateAfterOperations)
        {
            return;
        }

        _mean = 0;
        _squaredDeviationTotal = 0;
        var count = 0;
        foreach (var value in _values)
        {
            count++;
            var delta = value - _mean;
            _mean += delta / count;
            _squaredDeviationTotal += delta * (value - _mean);
        }

        _operationsSinceRecalculation = 0;
    }
}
