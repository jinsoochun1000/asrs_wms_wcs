using AsrsDemo.Domain.Cranes;

namespace AsrsDemo.Contracts.Cranes;

/// <summary>
/// WCS가 크레인을 다루는 유일한 통로. 시뮬레이터가 구현하며 추후 PLC 드라이버로 교체할 수 있다.
/// 통신이 끊기면 상태는 마지막 값에 멈추고, 이벤트는 오지 않으며, 비상정지를 뺀 명령은 <see cref="CraneUnreachableException"/>을 던진다.
/// </summary>
public interface ICraneDriver
{
    int CraneNo { get; }

    CraneStatus GetStatus();

    Task<CommandAck> SendAsync(CraneCommand command, CancellationToken ct);

    /// <summary>운전 모드를 바꾼다. 동작 중이면 거부한다.</summary>
    Task<ModeChangeResult> ChangeModeAsync(CraneMode mode, CancellationToken ct);

    /// <summary>비상정지. 통신과 별개인 배선으로 전달되므로 통신이 끊겨도 동작한다. 동작 중이던 명령은 중단되며 완료 이벤트가 오지 않는다.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary>Fault·EStop을 푼다. 포크가 나와 있으면 중앙으로 되돌린 뒤 Idle이 된다. 중단된 명령은 다시 보내야 한다.</summary>
    Task ResetAsync(CancellationToken ct);

    /// <summary>완료, 이상, 상태 변경 통지.</summary>
    event EventHandler<CraneEvent>? EventRaised;
}
