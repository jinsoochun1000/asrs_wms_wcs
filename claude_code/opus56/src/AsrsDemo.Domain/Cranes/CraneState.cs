namespace AsrsDemo.Domain.Cranes;

public enum CraneState
{
    Idle,
    MovingToSource,
    Loading,
    MovingToDest,
    Unloading,
    Fault,
    EStop,
}
