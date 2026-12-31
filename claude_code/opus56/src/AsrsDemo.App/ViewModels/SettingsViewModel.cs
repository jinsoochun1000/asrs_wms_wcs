using AsrsDemo.App.Services;
using AsrsDemo.Domain.Common;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Warehouse;
using AsrsDemo.Infrastructure.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public sealed partial class SettingsViewModel(
    SettingsService service, IDialogService dialogs, IApplicationRestarter restarter, ILogger<SettingsViewModel> logger)
    : ScreenViewModel(logger)
{
    public static IReadOnlyList<PutawayPolicyType> PutawayPolicies { get; } = Enum.GetValues<PutawayPolicyType>();

    public static IReadOnlyList<RetrievalPolicyType> RetrievalPolicies { get; } = Enum.GetValues<RetrievalPolicyType>();

    public static IReadOnlyList<IdlePositionType> IdlePositions { get; } = Enum.GetValues<IdlePositionType>();

    [ObservableProperty]
    public partial PutawayPolicyType Putaway { get; set; }

    [ObservableProperty]
    public partial RetrievalPolicyType Retrieval { get; set; }

    [ObservableProperty]
    public partial IdlePositionType IdlePosition { get; set; }

    [ObservableProperty]
    public partial bool DualCommand { get; set; }

    [ObservableProperty]
    public partial bool Relocation { get; set; }

    public IReadOnlyList<SettingField<PolicySettings>> PolicyFields { get; } =
    [
        new("동별 최소 공셀 수", p => p.MinEmptyCellsPerAisle, (p, v) => p.MinEmptyCellsPerAisle = (int)v, isInteger: true),
        new("w1 이동시간", p => p.TravelTimeWeight, (p, v) => p.TravelTimeWeight = v),
        new("w2 동 대기작업 비율", p => p.PendingTaskWeight, (p, v) => p.PendingTaskWeight = v),
        new("w3 동 적재율", p => p.FillRateWeight, (p, v) => p.FillRateWeight = v),
        new("w4 ABC 구역 불일치", p => p.ZoneMismatchWeight, (p, v) => p.ZoneMismatchWeight = v),
        new("w5 동일 품목 집중도", p => p.ItemConcentrationWeight, (p, v) => p.ItemConcentrationWeight = v),
        new("w6 중량비 × 층 비율", p => p.HeavyHighWeight, (p, v) => p.HeavyHighWeight = v),
    ];

    public IReadOnlyList<SettingField<CraneSpec>> CraneFields { get; } =
    [
        new("주행 최고속도 (m/min)", c => c.TravelSpeedMetersPerMinute, (c, v) => c.TravelSpeedMetersPerMinute = v),
        new("주행 가속도 (m/s²)", c => c.TravelAcceleration, (c, v) => c.TravelAcceleration = v),
        new("승강 최고속도 (m/min)", c => c.LiftSpeedMetersPerMinute, (c, v) => c.LiftSpeedMetersPerMinute = v),
        new("승강 가속도 (m/s²)", c => c.LiftAcceleration, (c, v) => c.LiftAcceleration = v),
        new("포크 전진 (초)", c => c.ForkExtendSeconds, (c, v) => c.ForkExtendSeconds = v),
        new("이재 (초)", c => c.ForkTransferSeconds, (c, v) => c.ForkTransferSeconds = v),
        new("포크 후진 (초)", c => c.ForkRetractSeconds, (c, v) => c.ForkRetractSeconds = v),
        new("최대 적재 중량 (kg)", c => c.MaxLoadKg, (c, v) => c.MaxLoadKg = v),
    ];

    public IReadOnlyList<SettingField<WarehouseLayout>> LayoutFields { get; } =
    [
        new("동 수", w => w.Aisles, (w, v) => w.Aisles = (int)v, isInteger: true),
        new("동당 랙 면 수 (1~2)", w => w.Sides, (w, v) => w.Sides = (int)v, isInteger: true),
        new("칸 수", w => w.Bays, (w, v) => w.Bays = (int)v, isInteger: true),
        new("층 수", w => w.Levels, (w, v) => w.Levels = (int)v, isInteger: true),
        new("깊이 (1만 가능)", w => w.Depths, (w, v) => w.Depths = (int)v, isInteger: true),
        new("칸 간격 (m)", w => w.BayPitchMeters, (w, v) => w.BayPitchMeters = v),
        new("층 간격 (m)", w => w.LevelPitchMeters, (w, v) => w.LevelPitchMeters = v),
        new("입출고대 버퍼 (파렛트)", w => w.StationBufferCapacity, (w, v) => w.StationBufferCapacity = (int)v, isInteger: true),
        new("셀 허용 중량 (kg)", w => w.CellMaxWeightKg, (w, v) => w.CellMaxWeightKg = v),
        new("High 층 수 (위쪽부터)", w => w.HighLevelCount, (w, v) => w.HighLevelCount = (int)v, isInteger: true),
    ];

    public override Task ActivateAsync() => ReloadAsync();

    /// <summary>저장하지 않은 입력을 버리고 저장된 값을 다시 읽는다.</summary>
    [RelayCommand]
    private Task ReloadAsync() => RunAsync(async () =>
    {
        var all = await InBackground(() => service.LoadAsync());
        Show(all.Policy);
        Load(CraneFields, all.Crane);
        Load(LayoutFields, all.Layout);
    });

    /// <summary>요구사항의 기본값을 입력 칸에 채운다. 저장은 따로 해야 한다.</summary>
    [RelayCommand]
    private void ResetPolicy() => Show(new PolicySettings());

    [RelayCommand]
    private Task SavePolicyAsync() => RunAsync(async () =>
    {
        var policy = new PolicySettings
        {
            Putaway = Putaway, Retrieval = Retrieval, IdlePosition = IdlePosition, DualCommand = DualCommand, Relocation = Relocation,
        };
        Apply(PolicyFields, policy);
        await InBackground(() => service.SavePolicyAsync(policy));
        ShowSuccess("정책을 저장했습니다. 다음 할당부터 적용됩니다.");
    });

    [RelayCommand]
    private Task SaveCraneAsync() => RunAsync(async () =>
    {
        var spec = new CraneSpec();
        Apply(CraneFields, spec);
        await InBackground(() => service.SaveCraneSpecAsync(spec));
        ShowSuccess("크레인 사양을 저장하고 ABC 구역을 다시 계산했습니다. 크레인 동작에는 다시 시작한 뒤 적용됩니다.");
        if (dialogs.Confirm("크레인 사양은 프로그램을 다시 시작해야 적용됩니다. 지금 다시 시작할까요?"))
        {
            restarter.Restart();
        }
    });

    [RelayCommand]
    private Task ChangeLayoutAsync() => RunAsync(async () =>
    {
        var layout = new WarehouseLayout();
        Apply(LayoutFields, layout);
        if (layout.Validate() is { Count: > 0 } errors)
        {
            throw new BusinessRuleException(string.Join(" ", errors));
        }

        if (!dialogs.Confirm(
            $"창고를 {layout.TotalCells:N0}셀로 다시 만듭니다.\n\n현재 재고, 오더, 작업, 이력, 등록한 품목이 모두 지워지고 초기 데이터로 바뀝니다. "
            + "되돌릴 수 없습니다.\n정책과 크레인 사양은 유지하며, 끝나면 프로그램을 다시 시작합니다.\n\n계속할까요?"))
        {
            return;
        }

        await InBackground(() => service.ChangeLayoutAsync(layout));
        restarter.Restart();
    });

    private void Show(PolicySettings policy)
    {
        Putaway = policy.Putaway;
        Retrieval = policy.Retrieval;
        IdlePosition = policy.IdlePosition;
        DualCommand = policy.DualCommand;
        Relocation = policy.Relocation;
        Load(PolicyFields, policy);
    }

    private static void Load<T>(IEnumerable<SettingField<T>> fields, T settings)
    {
        foreach (var field in fields)
        {
            field.Load(settings);
        }
    }

    private static void Apply<T>(IEnumerable<SettingField<T>> fields, T settings)
    {
        var errors = fields.Select(f => f.Apply(settings)).OfType<string>().ToList();
        if (errors.Count > 0)
        {
            throw new BusinessRuleException(string.Join(" ", errors));
        }
    }
}
