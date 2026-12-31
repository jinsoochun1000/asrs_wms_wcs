using System.Globalization;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Settings;
using AsrsDemo.Domain.Warehouse;

namespace AsrsDemo.Infrastructure.Settings;

/// <summary>설정 객체를 SystemSetting 행으로 바꾼다. 키는 "섹션:속성" 형식이라 구성 바인딩으로 다시 읽을 수 있다.</summary>
public static class SettingRows
{
    public const string WarehouseSection = "Warehouse";
    public const string CraneSection = "Crane";
    public const string PolicySection = "Policy";

    public static IReadOnlyList<SystemSetting> From(WarehouseLayout layout) =>
    [
        Create("Warehouse:Aisles", layout.Aisles, "동 수"),
        Create("Warehouse:Sides", layout.Sides, "동당 랙 면 수"),
        Create("Warehouse:Bays", layout.Bays, "칸 수"),
        Create("Warehouse:Levels", layout.Levels, "층 수"),
        Create("Warehouse:Depths", layout.Depths, "깊이"),
        Create("Warehouse:BayPitchMeters", layout.BayPitchMeters, "칸 간격(m)"),
        Create("Warehouse:LevelPitchMeters", layout.LevelPitchMeters, "층 간격(m)"),
        Create("Warehouse:StationBufferCapacity", layout.StationBufferCapacity, "입고대·출고대 버퍼(파렛트)"),
        Create("Warehouse:CellMaxWeightKg", layout.CellMaxWeightKg, "셀 허용 중량(kg)"),
        Create("Warehouse:HighLevelCount", layout.HighLevelCount, "높이 등급이 High인 위쪽 층 수"),
    ];

    public static IReadOnlyList<SystemSetting> From(CraneSpec crane) =>
    [
        Create("Crane:TravelSpeedMetersPerMinute", crane.TravelSpeedMetersPerMinute, "주행 최고속도(m/min)"),
        Create("Crane:TravelAcceleration", crane.TravelAcceleration, "주행 가속도(m/s²)"),
        Create("Crane:LiftSpeedMetersPerMinute", crane.LiftSpeedMetersPerMinute, "승강 최고속도(m/min)"),
        Create("Crane:LiftAcceleration", crane.LiftAcceleration, "승강 가속도(m/s²)"),
        Create("Crane:ForkExtendSeconds", crane.ForkExtendSeconds, "포크 전진 시간(초)"),
        Create("Crane:ForkTransferSeconds", crane.ForkTransferSeconds, "이재(미세 승강) 시간(초)"),
        Create("Crane:ForkRetractSeconds", crane.ForkRetractSeconds, "포크 후진 시간(초)"),
        Create("Crane:MaxLoadKg", crane.MaxLoadKg, "크레인 최대 적재 중량(kg)"),
    ];

    public static IReadOnlyList<SystemSetting> From(PolicySettings policy) =>
    [
        new("Policy:Putaway", policy.Putaway.ToString(), "입고 할당 정책"),
        new("Policy:Retrieval", policy.Retrieval.ToString(), "출고 할당 정책"),
        new("Policy:IdlePosition", policy.IdlePosition.ToString(), "크레인 유휴 대기 위치"),
        new("Policy:DualCommand", policy.DualCommand.ToString(), "복합 동작 사용"),
        new("Policy:Relocation", policy.Relocation.ToString(), "유휴 시 재배치 사용"),
        Create("Policy:MinEmptyCellsPerAisle", policy.MinEmptyCellsPerAisle, "동별 최소 공셀 수"),
        Create("Policy:TravelTimeWeight", policy.TravelTimeWeight, "가중치: 이동시간"),
        Create("Policy:PendingTaskWeight", policy.PendingTaskWeight, "가중치: 동 대기작업 비율"),
        Create("Policy:FillRateWeight", policy.FillRateWeight, "가중치: 동 적재율"),
        Create("Policy:ZoneMismatchWeight", policy.ZoneMismatchWeight, "가중치: ABC 구역 불일치"),
        Create("Policy:ItemConcentrationWeight", policy.ItemConcentrationWeight, "가중치: 동일 품목 집중도"),
        Create("Policy:HeavyHighWeight", policy.HeavyHighWeight, "가중치: 중량비 × 층 비율"),
    ];

    private static SystemSetting Create(string key, IFormattable value, string description) =>
        new(key, value.ToString(null, CultureInfo.InvariantCulture), description);
}
