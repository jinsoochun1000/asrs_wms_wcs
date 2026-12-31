using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Contracts.Cranes;

/// <summary>조회 시점의 크레인 상태. 이동 중이면 위치와 속도는 속도 곡선에 따른 순간값이다.</summary>
public sealed record CraneStatus
{
    public required int CraneNo { get; init; }
    public required CraneMode Mode { get; init; }
    public required CraneState State { get; init; }
    public required CranePosition Position { get; init; }

    /// <summary>이동 중일 때의 목적지.</summary>
    public required CranePosition? Target { get; init; }

    /// <summary>주행 속도(m/s).</summary>
    public required double TravelSpeed { get; init; }

    /// <summary>승강 속도(m/s).</summary>
    public required double LiftSpeed { get; init; }

    /// <summary>포크가 나온 정도. 0은 중앙, 1은 끝까지 나온 상태.</summary>
    public required double ForkExtension { get; init; }

    public required RackSide ForkSide { get; init; }
    public required string? LoadedLpn { get; init; }

    /// <summary>실행 중인 명령. 없으면 다음 명령을 받을 수 있다.</summary>
    public required CraneCommand? CurrentCommand { get; init; }

    /// <summary>마지막으로 끝난 명령의 결과. 통신이 끊긴 사이 놓친 완료를 확인할 때 쓴다.</summary>
    public required CraneCommandResult? LastResult { get; init; }

    /// <summary>프로그램 시작 후 누적 주행거리(m).</summary>
    public required double TravelDistanceMeters { get; init; }

    /// <summary>크레인이 이 상태를 보낸 시각. 통신이 끊기면 마지막으로 받은 시각에 멈춘다.</summary>
    public required DateTime ReportedAtUtc { get; init; }

    public bool IsForkCentered => ForkExtension == 0;
}

/// <param name="AlarmCode">정상 완료면 null.</param>
public sealed record CraneCommandResult(Guid CommandId, string? AlarmCode);
