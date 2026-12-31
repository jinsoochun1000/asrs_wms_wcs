using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Alarms;

namespace AsrsDemo.Wcs.Alarms;

/// <param name="Guide">작업자에게 보여줄 조치 안내.</param>
public sealed record AlarmDefinition(string Code, string Name, AlarmSeverity Severity, string Guide);

/// <summary>이상 코드별 이름, 심각도, 조치 안내(8장).</summary>
public static class AlarmCatalog
{
    private static readonly Dictionary<string, AlarmDefinition> Definitions = new AlarmDefinition[]
    {
        new(CraneAlarmCodes.DoubleStorage, "이중입고", AlarmSeverity.Warning,
            "셀에 장부에 없는 화물이 있어 사용금지로 바꾸고 같은 동의 다른 셀로 자동 재할당합니다. 셀의 실물을 확인한 뒤 랙 현황 맵에서 사용금지를 푸세요."),
        new(CraneAlarmCodes.EmptyRetrieval, "공출고", AlarmSeverity.Warning,
            "셀이 비어 있어 셀은 사용금지, 재고는 보류로 바꾸고 다른 재고로 자동 재할당합니다. 화물의 위치를 찾은 뒤 재고 조회에서 보류를, 랙 현황 맵에서 사용금지를 푸세요."),
        new(CraneAlarmCodes.ForkTimeout, "포크 이상", AlarmSeverity.Error,
            "포크가 걸려 크레인이 멈췄습니다. 포크와 화물을 확인하고 [확인] → [리셋]을 누른 뒤, 멈춘 작업을 어떻게 할지 고르세요. 시작하지 않은 작업은 가능하면 다른 동으로 옮겨집니다."),
        new(CraneAlarmCodes.Overweight, "과중량", AlarmSeverity.Warning,
            "허용 중량을 넘어 적재를 거부했습니다. 입고 화물은 입고대에서 반려되고, 부족 수량은 입고 관리에서 재할당할 수 있습니다."),
        new(CraneAlarmCodes.LinkLost, "통신 끊김", AlarmSeverity.Error,
            "크레인 상태가 5초 이상 오지 않아 오프라인으로 바꿨습니다. 통신이 복구되면 상태를 다시 조회해 자동으로 이어서 합니다."),
        new(CraneAlarmCodes.EmergencyStop, "비상정지", AlarmSeverity.Critical,
            "모든 크레인을 멈췄습니다. 현장이 안전한지 확인하고 상단의 [비상정지 해제]를 누른 다음, [확인] → [리셋]으로 크레인을 다시 가동하세요."),
    }.ToDictionary(d => d.Code);

    public static AlarmDefinition Get(string code) => Definitions[code];
}
