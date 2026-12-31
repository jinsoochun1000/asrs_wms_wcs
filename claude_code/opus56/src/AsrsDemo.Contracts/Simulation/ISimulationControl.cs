namespace AsrsDemo.Contracts.Simulation;

/// <summary>시뮬레이션 시계의 배속과 일시정지.</summary>
public interface ISimulationControl
{
    /// <summary>선택할 수 있는 배속.</summary>
    static IReadOnlyList<int> Speeds { get; } = [1, 5, 20];

    int Speed { get; }

    bool IsPaused { get; }

    void SetSpeed(int speed);

    void Pause();

    void Resume();
}
