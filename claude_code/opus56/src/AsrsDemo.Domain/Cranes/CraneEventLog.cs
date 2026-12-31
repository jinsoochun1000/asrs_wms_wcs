namespace AsrsDemo.Domain.Cranes;

public sealed class CraneEventLog(int craneNo, CraneState state, double bay, double level, string? taskNo, DateTime occurredAt)
{
    public long Id { get; private set; }
    public int CraneNo { get; private set; } = craneNo;
    public CraneState State { get; private set; } = state;
    public double Bay { get; private set; } = bay;
    public double Level { get; private set; } = level;
    public string? TaskNo { get; private set; } = taskNo;
    public DateTime OccurredAt { get; private set; } = occurredAt;
}
