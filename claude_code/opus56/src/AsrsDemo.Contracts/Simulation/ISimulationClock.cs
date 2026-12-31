namespace AsrsDemo.Contracts.Simulation;

/// <summary>모든 업무 시간과 이동 계산의 기준 시계. DateTime.Now 대신 사용한다.</summary>
public interface ISimulationClock
{
    DateTime UtcNow { get; }

    /// <summary>
    /// 시뮬레이션 시각이 <paramref name="dueUtc"/>가 되면 실행한다. 이미 지난 시각이면 현재 시각으로 본다.
    /// 예약된 일은 시각순(같으면 예약한 순)으로 하나씩 실행하고, 실행이 끝날 때까지 <see cref="UtcNow"/>는
    /// 예약 시각에 멈춰 있다. 그래서 이어지는 처리의 시각이 배속이나 PC 속도에 영향을 받지 않는다.
    /// </summary>
    /// <returns>Dispose하면 예약을 취소한다.</returns>
    IDisposable Schedule(DateTime dueUtc, Func<Task> action);
}
