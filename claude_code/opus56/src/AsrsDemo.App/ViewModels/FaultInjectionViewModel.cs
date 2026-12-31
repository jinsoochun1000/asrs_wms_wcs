using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Contracts.Simulation;
using AsrsDemo.Wcs.Alarms;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AsrsDemo.App.ViewModels;

public sealed record FaultOption(string Name, string Code);

/// <summary>시연용 이상 주입. 알람 화면과 데모 제어 화면이 함께 쓴다.</summary>
public sealed partial class FaultInjectionViewModel : ObservableObject
{
    private readonly IFaultInjector _injector;

    public FaultInjectionViewModel(IFaultInjector injector, IReadOnlyList<ICraneDriver> drivers)
    {
        _injector = injector;
        Cranes = [.. drivers.Select(d => new CraneOption($"{d.CraneNo}호기", d.CraneNo))];
        SelectedCrane = Cranes[0];
        SelectedFault = Faults[0];
    }

    public static IReadOnlyList<FaultOption> Faults { get; } =
        [.. IFaultInjector.Codes.Select(code => new FaultOption($"{code} {AlarmCatalog.Get(code).Name}", code))];

    public IReadOnlyList<CraneOption> Cranes { get; }

    [ObservableProperty]
    public partial CraneOption SelectedCrane { get; set; }

    [ObservableProperty]
    public partial FaultOption SelectedFault { get; set; }

    /// <summary>방금 한 일과 이상이 드러나는 시점.</summary>
    [ObservableProperty]
    public partial string Result { get; private set; } = "";

    [RelayCommand]
    private void Inject()
    {
        var (crane, fault) = (SelectedCrane, SelectedFault);
        _injector.Inject(crane.CraneNo!.Value, fault.Code);
        Result = fault.Code switch
        {
            CraneAlarmCodes.LinkLost => $"{crane.Name}의 통신을 끊었습니다. 5초(시뮬레이션 시간) 뒤 오프라인이 됩니다.",
            CraneAlarmCodes.DoubleStorage => $"{crane.Name}가 다음에 셀에 화물을 내릴 때 {fault.Name}이(가) 발생합니다.",
            CraneAlarmCodes.EmptyRetrieval => $"{crane.Name}가 다음에 셀에서 화물을 꺼낼 때 {fault.Name}이(가) 발생합니다.",
            CraneAlarmCodes.Overweight => $"{crane.Name}가 다음에 입고대에서 화물을 실을 때 {fault.Name}이(가) 발생합니다.",
            _ => $"{crane.Name}가 다음에 포크를 움직일 때 {fault.Name}이(가) 발생합니다.",
        };
    }

    [RelayCommand]
    private void RestoreLink()
    {
        _injector.RestoreLink(SelectedCrane.CraneNo!.Value);
        Result = $"{SelectedCrane.Name}의 통신을 연결했습니다.";
    }
}
