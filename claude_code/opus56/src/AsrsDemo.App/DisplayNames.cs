using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Inventory;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Wms.Orders;

namespace AsrsDemo.App;

/// <summary>열거형 값의 화면 표시 이름.</summary>
public static class DisplayNames
{
    public static string Of(LocationStatus status) => status switch
    {
        LocationStatus.Empty => "공셀",
        LocationStatus.InReserved => "입고예약",
        LocationStatus.Occupied => "적재",
        LocationStatus.OutReserved => "출고예약",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static string Of(CraneMode mode) => mode switch
    {
        CraneMode.Auto => "자동",
        CraneMode.Manual => "수동",
        CraneMode.Offline => "오프라인",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static string Of(CraneState state) => state switch
    {
        CraneState.Idle => "대기",
        CraneState.MovingToSource => "적재 위치로 이동",
        CraneState.Loading => "적재 중",
        CraneState.MovingToDest => "하역 위치로 이동",
        CraneState.Unloading => "하역 중",
        CraneState.Fault => "이상",
        CraneState.EStop => "비상정지",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static string Of(OrderStatus status) => status switch
    {
        OrderStatus.Created => "등록",
        OrderStatus.Allocated => "할당 완료",
        OrderStatus.PartiallyAllocated => "일부 할당",
        OrderStatus.InProgress => "진행 중",
        OrderStatus.Completed => "완료",
        OrderStatus.Cancelled => "취소",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static string Of(OrderRow order) => order.IsCancelling ? "취소 처리 중" : Of(order.Status);

    public static string Of(WorkTaskStatus status) => status switch
    {
        WorkTaskStatus.Created => "생성",
        WorkTaskStatus.Sent => "WCS 전송",
        WorkTaskStatus.Queued => "대기",
        WorkTaskStatus.Executing => "실행 중",
        WorkTaskStatus.Completed => "완료",
        WorkTaskStatus.Error => "오류",
        WorkTaskStatus.Cancelled => "취소",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static string Of(WorkTaskType type) => type switch
    {
        WorkTaskType.Inbound => "입고",
        WorkTaskType.Outbound => "출고",
        WorkTaskType.Relocation => "재배치",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string Of(PutawayPolicyType type) => type switch
    {
        PutawayPolicyType.Nearest => "최단 거리",
        PutawayPolicyType.AisleBalance => "동 부하 균형",
        PutawayPolicyType.AbcZone => "ABC 구역",
        PutawayPolicyType.Weighted => "가중치 점수",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string Of(RetrievalPolicyType type) => type switch
    {
        RetrievalPolicyType.Fifo => "선입선출 (FIFO)",
        RetrievalPolicyType.Fefo => "유통기한 우선 (FEFO)",
        RetrievalPolicyType.Lifo => "후입선출 (LIFO)",
        RetrievalPolicyType.Nearest => "최단 거리",
        RetrievalPolicyType.LotSpecified => "로트 지정",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string Of(IdlePositionType type) => type switch
    {
        IdlePositionType.Stay => "현 위치",
        IdlePositionType.Station => "입출고대",
        IdlePositionType.Center => "중앙",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string Of(StockTransactionType type) => type switch
    {
        StockTransactionType.Initial => "초기 재고",
        StockTransactionType.Inbound => "입고",
        StockTransactionType.Outbound => "출고",
        StockTransactionType.Relocation => "재배치",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string Of(InterfaceMessageStatus status) => status switch
    {
        InterfaceMessageStatus.New => "대기",
        InterfaceMessageStatus.Processed => "처리됨",
        InterfaceMessageStatus.Error => "⚠ 오류",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static string Of(InterfaceDirection direction) =>
        direction == InterfaceDirection.WmsToWcs ? "WMS → WCS" : "WCS → WMS";

    public static string Of(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Warning => "▲ 주의",
        AlarmSeverity.Error => "■ 이상",
        AlarmSeverity.Critical => "◆ 긴급",
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    public static string Of(AlarmStatus status) => status switch
    {
        AlarmStatus.Raised => "발생",
        AlarmStatus.Acknowledged => "확인",
        AlarmStatus.Cleared => "해제",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>시간의 길이. 한 시간이 넘어도 분으로 적는다.</summary>
    public static string Of(TimeSpan duration) => $"{(int)duration.TotalMinutes:N0}분 {duration.Seconds:00}초";

    public static string Of(RackSide side) => side == RackSide.Left ? "좌측" : "우측";
}
