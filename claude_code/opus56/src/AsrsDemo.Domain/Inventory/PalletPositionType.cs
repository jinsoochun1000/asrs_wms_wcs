namespace AsrsDemo.Domain.Inventory;

public enum PalletPositionType
{
    /// <summary>LPN만 발번됐고 아직 입고대에 도착하지 않음.</summary>
    Expected,

    /// <summary>입고대.</summary>
    InboundStation,

    /// <summary>크레인 위.</summary>
    Crane,

    /// <summary>랙. 이 상태만 재고로 센다.</summary>
    Rack,

    /// <summary>출고대. 재고는 이미 차감됐고 반출을 기다린다.</summary>
    OutboundStation,

    /// <summary>반출 완료.</summary>
    Shipped,

    /// <summary>입고 취소 또는 반려.</summary>
    Returned,
}
