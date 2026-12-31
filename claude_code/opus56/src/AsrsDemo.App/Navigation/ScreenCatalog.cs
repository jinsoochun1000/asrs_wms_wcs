using AsrsDemo.App.ViewModels;
using Wpf.Ui.Controls;

namespace AsrsDemo.App.Navigation;

public static class ScreenCatalog
{
    private const string Wms = "WMS";
    private const string Wcs = "WCS";
    private const string Common = "공통";

    public static IReadOnlyList<ScreenDefinition> All { get; } =
    [
        new(1, Wms, "대시보드", "적재율, 금일 입출고, 대기 작업, 알람 수, 시간대별 처리량", SymbolRegular.Board24, typeof(DashboardViewModel)),
        new(2, Wms, "품목 관리", "품목 등록, 수정, 삭제, ABC 등급", SymbolRegular.Box24, typeof(ItemsViewModel)),
        new(3, Wms, "입고 관리", "입고 오더 등록, 할당 결과, 진행 상태", SymbolRegular.ArrowDownload24, typeof(InboundOrdersViewModel)),
        new(4, Wms, "출고 관리", "출고 오더 등록, 할당 재고, 부족 수량", SymbolRegular.ArrowUpload24, typeof(OutboundOrdersViewModel)),
        new(5, Wms, "재고 조회", "품목·로트·LPN·로케이션 검색, 보류 설정, CSV 내보내기", SymbolRegular.Search24, typeof(StockViewModel)),
        new(6, Wms, "랙 현황 맵", "동별 칸×층 격자, 셀 상세, 사용금지 설정, 색상 기준 전환", SymbolRegular.Grid24, typeof(RackMapViewModel)),
        new(7, Wms, "입출고 이력", "기간·품목별 입출고 이력 조회", SymbolRegular.History24, typeof(HistoryViewModel)),
        new(8, Wcs, "크레인 모니터링", "동별 정면도, 크레인 애니메이션, 입출고대 버퍼, 크레인 상태", SymbolRegular.Desktop24, typeof(CraneMonitorViewModel)),
        new(9, Wcs, "작업 큐", "크레인별 대기·실행 작업, 우선순위 변경, 취소", SymbolRegular.TaskListLtr24, typeof(TaskQueueViewModel)),
        new(10, Wcs, "수동 조작", "Manual 모드에서 칸/층 이동, 적재, 하역, 홈 복귀", SymbolRegular.Wrench24, typeof(ManualControlViewModel)),
        new(11, Wcs, "알람", "현재 알람, 이력, 확인, 리셋, 조치 안내", SymbolRegular.Alert24, typeof(AlarmViewModel)),
        new(12, Wcs, "인터페이스 모니터", "WMS↔WCS 메시지 조회, 오류 재처리", SymbolRegular.PlugConnected24, typeof(InterfaceMonitorViewModel)),
        new(13, Common, "설정", "창고 구성, 크레인 사양, 정책과 가중치", SymbolRegular.Settings24, typeof(SettingsViewModel)),
        new(14, Common, "데모 제어", "시나리오 실행, 자동 오더 생성, 이상 주입, 데이터 초기화", SymbolRegular.Play24, typeof(DemoControlViewModel)),
        new(15, Common, "정책 비교", "같은 조건으로 정책별 KPI를 비교", SymbolRegular.DataBarVertical24, typeof(PolicyComparisonViewModel)),
    ];
}
