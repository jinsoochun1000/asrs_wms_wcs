namespace SmartWmsWcs.Domain.Enums;

public enum LocationSide
{
    L = 0, // Left rack
    R = 1  // Right rack
}

public enum LocationStatus
{
    Empty = 0,       // 빈셀
    ReservedIn = 1,  // 입고예약
    Occupied = 2,    // 적재중
    ReservedOut = 3, // 출고예약
    Blocked = 4,     // 사용불가/점검중
    Fault = 5        // 장애/이상 셀 (이중입고/공출고)
}

public enum AbcClass
{
    A = 0, // 고회전 (하단/포트 인근)
    B = 1, // 중회전
    C = 2  // 저회전 (상단/후방)
}

public enum OrderType
{
    Inbound = 0,
    Outbound = 1
}

public enum OrderStatus
{
    Pending = 0,
    Assigned = 1,
    InProgress = 2,
    Completed = 3,
    Failed = 4,
    Cancelled = 5
}

public enum CraneState
{
    Idle = 0,          // 대기
    MovingToPick = 1,  // 피킹이동
    Picking = 2,       // 포크적재
    MovingToPlace = 3, // 적재이동
    Placing = 4,       // 포크하역
    MovingToHome = 5,  // 원점복귀
    Fault = 6          // 장애/알람
}

public enum WcsTaskType
{
    Inbound = 0,
    Outbound = 1,
    Relocation = 2
}

public enum WcsTaskStatus
{
    Queued = 0,
    Active = 1,
    Completed = 2,
    Error = 3,
    Cancelled = 4
}

public enum PutawayPolicyType
{
    Nearest = 0,        // 최단거리 우선
    AbcClass = 1,       // 회전율 기반
    RandomUniform = 2,  // 균등 분산
    LevelAisleBalance = 3 // 동/레벨 밸런싱
}

public enum PickingPolicyType
{
    Fifo = 0,    // 선입선출
    Fefo = 1,    // 선출선만료
    Nearest = 2  // 최단거리
}

public enum SchedulingPolicyType
{
    SingleCommand = 0, // SC: 단건 복귀
    DualCommand = 1,   // DC: 입고 후 연속 출고
    Aging = 2          // 기아 방지 가중치
}

public enum ExceptionScenarioType
{
    None = 0,
    DoubleStorage = 1,  // 이중입고
    EmptyRetrieval = 2  // 공출고
}

public enum RecoveryAction
{
    Reallocate = 0,    // 재할당
    Cancel = 1,        // 취소
    ForceComplete = 2  // 강제완료
}

public enum EventLogLevel
{
    Info = 0,
    Warning = 1,
    Error = 2,
    Policy = 3,
    Alarm = 4
}
