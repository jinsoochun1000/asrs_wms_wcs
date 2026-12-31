using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartWmsWcs.Application.Models;
using SmartWmsWcs.Application.Services;
using SmartWmsWcs.Domain.Entities;
using SmartWmsWcs.Domain.Enums;
using SmartWmsWcs.Domain.Interfaces;
using SmartWmsWcs.Infrastructure.Persistence;

namespace SmartWmsWcs.Presentation.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly WmsService _wms;
    private readonly WcsSimulationEngine _wcs;
    private readonly ILogWriter _logger;
    private readonly DispatcherTimer _simTimer;
    private readonly DispatcherTimer _autoOrderTimer;
    private DateTime _lastTickUtc;
    private double _uiRefreshAccum;
    private double _gridRefreshAccum;

    public event Action<SimulationSnapshot>? SnapshotUpdated;

    // ── 상단 KPI ──────────────────────────────────────────
    [ObservableProperty] private int _totalCells;
    [ObservableProperty] private double _occupancyPercent;
    [ObservableProperty] private int _pendingOrders;
    [ObservableProperty] private int _completedTasks;
    [ObservableProperty] private double _throughputPerHour;
    [ObservableProperty] private double _averageTaskSeconds;
    [ObservableProperty] private int _alarmCount;
    [ObservableProperty] private string _elapsedTimeText = "00:00:00";

    // ── 런타임 정책 / 배속 / 자동 시나리오 ─────────────────
    public IReadOnlyList<PutawayPolicyType> PutawayPolicies { get; } = Enum.GetValues<PutawayPolicyType>();
    public IReadOnlyList<PickingPolicyType> PickingPolicies { get; } = Enum.GetValues<PickingPolicyType>();
    public IReadOnlyList<SchedulingPolicyType> SchedulingPolicies { get; } = Enum.GetValues<SchedulingPolicyType>();
    public IReadOnlyList<int> AisleNumbers { get; } = [1, 2, 3];
    public IReadOnlyList<AbcClass> AbcClasses { get; } = Enum.GetValues<AbcClass>();

    [ObservableProperty] private PutawayPolicyType _selectedPutawayPolicy = PutawayPolicyType.AbcClass;
    [ObservableProperty] private PickingPolicyType _selectedPickingPolicy = PickingPolicyType.Fefo;
    [ObservableProperty] private SchedulingPolicyType _selectedSchedulingPolicy = SchedulingPolicyType.DualCommand;
    [ObservableProperty] private double _speedMultiplier = 2.0;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isAutoScenarioEnabled;
    [ObservableProperty] private int _autoScenarioIntervalSeconds = 4;
    [ObservableProperty] private bool _isSplitView = true;
    [ObservableProperty] private int _focusedAisle = 1;
    [ObservableProperty] private string _statusMessage = "시스템 준비 완료 (SQLite WAL 활성화)";

    // ── 선택된 셀 / 예외 테스트 ────────────────────────────
    [ObservableProperty] private CellRenderInfo? _selectedCell;
    [ObservableProperty] private int _exceptionTargetAisle = 1;
    [ObservableProperty] private WcsTask? _selectedTask;

    // ── 오더 생성 폼 ───────────────────────────────────────
    [ObservableProperty] private string? _orderSkuCode;
    [ObservableProperty] private int _orderQuantity = 30;
    [ObservableProperty] private string _orderLotNo = "";
    [ObservableProperty] private DateTime _orderExpiryDate = DateTime.Now.AddDays(120);
    [ObservableProperty] private int _orderBatchCount = 1;
    [ObservableProperty] private string _inventoryFilter = "";

    // ── 컬렉션 ─────────────────────────────────────────────
    public ObservableCollection<CraneSnapshot> Cranes { get; } = [];
    public ObservableCollection<WcsTask> Tasks { get; } = [];
    public ObservableCollection<EventLog> EventLogs { get; } = [];
    public ObservableCollection<ItemMaster> Items { get; } = [];
    public ObservableCollection<InventoryRowDto> InventoryRows { get; } = [];
    public ObservableCollection<WmsOrder> Orders { get; } = [];
    public ObservableCollection<AisleBalanceInfo> AisleBalances { get; } = [];

    // ── 알고리즘 비교 요약 ─────────────────────────────────
    [ObservableProperty] private PolicyMetricsBucket _scMetrics = new() { PolicyName = "Single Command (SC)" };
    [ObservableProperty] private PolicyMetricsBucket _dcMetrics = new() { PolicyName = "Dual Command (DC)" };
    [ObservableProperty] private PolicyMetricsBucket _agingMetrics = new() { PolicyName = "Aging (기아방지)" };

    public MainViewModel(
        WmsService wms,
        WcsSimulationEngine wcs,
        ILogWriter logger)
    {
        _wms = wms;
        _wcs = wcs;
        _logger = logger;

        if (_logger is SqliteLogWriter sqliteLog)
        {
            sqliteLog.LogAppended += log =>
            {
                App.Current?.Dispatcher.BeginInvoke(() =>
                {
                    EventLogs.Insert(0, log);
                    if (EventLogs.Count > 250)
                        EventLogs.RemoveAt(EventLogs.Count - 1);
                });
            };
        }

        _simTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(50) // 20 Hz simulation + animation
        };
        _simTimer.Tick += OnSimTick;

        _autoOrderTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4)
        };
        _autoOrderTimer.Tick += (_, _) =>
        {
            if (!IsPaused && IsAutoScenarioEnabled)
            {
                _wms.GenerateRandomScenarioOrders(2, SelectedSchedulingPolicy);
                RefreshGrids();
            }
        };
    }

    public async Task InitializeAsync()
    {
        var recentLogs = await _logger.GetRecentAsync(150);
        EventLogs.Clear();
        foreach (var l in recentLogs) EventLogs.Add(l);

        RefreshMasterData();
        RefreshGrids();
        PushSnapshot();

        _lastTickUtc = DateTime.UtcNow;
        _simTimer.Start();
        _autoOrderTimer.Start();
    }

    partial void OnSelectedPutawayPolicyChanged(PutawayPolicyType value)
    {
        _wms.SetPutawayPolicy(value);
        StatusMessage = $"입고 정책 전환: {value}";
    }

    partial void OnSelectedPickingPolicyChanged(PickingPolicyType value)
    {
        _wms.SetPickingPolicy(value);
        StatusMessage = $"출고 정책 전환: {value}";
    }

    partial void OnSelectedSchedulingPolicyChanged(SchedulingPolicyType value)
    {
        _wcs.SetSchedulingPolicy(value);
        StatusMessage = $"스케줄링 정책 전환: {value}";
    }

    partial void OnSpeedMultiplierChanged(double value)
    {
        _wcs.SpeedMultiplier = value;
        StatusMessage = $"시뮬레이션 배속: {value:0}x";
    }

    partial void OnIsPausedChanged(bool value)
    {
        _wcs.IsPaused = value;
        StatusMessage = value ? "시뮬레이션 일시정지" : $"시뮬레이션 실행중 ({SpeedMultiplier:0}x)";
    }

    partial void OnAutoScenarioIntervalSecondsChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 60);
        _autoOrderTimer.Interval = TimeSpan.FromSeconds(clamped);
    }

    partial void OnInventoryFilterChanged(string value)
    {
        RefreshInventoryList();
    }

    private void OnSimTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        double dt = Math.Clamp((now - _lastTickUtc).TotalSeconds, 0.0, 0.2);
        _lastTickUtc = now;

        _wcs.Step(dt);

        _uiRefreshAccum += dt;
        if (_uiRefreshAccum >= 0.06)
        {
            _uiRefreshAccum = 0;
            PushSnapshot();
        }

        _gridRefreshAccum += dt;
        if (_gridRefreshAccum >= 0.6)
        {
            _gridRefreshAccum = 0;
            RefreshGrids();
        }
    }

    private void PushSnapshot()
    {
        var snap = _wcs.CaptureSnapshot();
        TotalCells = snap.Kpi.TotalCells;
        OccupancyPercent = snap.Kpi.OccupancyRatePercent;
        PendingOrders = snap.Kpi.PendingOrders;
        CompletedTasks = snap.Kpi.CompletedTasks;
        ThroughputPerHour = snap.Kpi.ThroughputPerHour;
        AverageTaskSeconds = snap.Kpi.AverageTaskSeconds;
        AlarmCount = snap.Kpi.AlarmCount;

        var ts = TimeSpan.FromSeconds(snap.Kpi.SimulationElapsedSeconds);
        ElapsedTimeText = $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";

        Cranes.Clear();
        foreach (var c in snap.Cranes) Cranes.Add(c);

        AisleBalances.Clear();
        foreach (var b in snap.Comparison.AisleBalances) AisleBalances.Add(b);

        ScMetrics = snap.Comparison.SingleCommand;
        DcMetrics = snap.Comparison.DualCommand;
        AgingMetrics = snap.Comparison.Aging;

        if (SelectedCell is not null)
        {
            var updated = snap.Cells.FirstOrDefault(c => c.LocationId == SelectedCell.LocationId);
            if (updated is not null) SelectedCell = updated;
        }

        SnapshotUpdated?.Invoke(snap);
    }

    private void RefreshMasterData()
    {
        var items = _wms.GetItems();
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        if (string.IsNullOrEmpty(OrderSkuCode) && items.Count > 0)
            OrderSkuCode = items[0].SkuCode;
    }

    private void RefreshInventoryList()
    {
        var rows = _wms.GetInventoryRows(InventoryFilter);
        InventoryRows.Clear();
        foreach (var r in rows.Take(500)) InventoryRows.Add(r);
    }

    private void RefreshGrids()
    {
        var tasks = _wcs.GetRecentTasks(150);
        string? keepTaskId = SelectedTask?.TaskId;
        Tasks.Clear();
        foreach (var t in tasks) Tasks.Add(t);
        if (!string.IsNullOrEmpty(keepTaskId))
            SelectedTask = Tasks.FirstOrDefault(t => t.TaskId == keepTaskId);

        var orders = _wms.GetRecentOrders(150);
        Orders.Clear();
        foreach (var o in orders) Orders.Add(o);

        RefreshInventoryList();
    }

    public void SelectCell(CellRenderInfo cell)
    {
        SelectedCell = cell;
        StatusMessage = $"셀 선택: {cell.LocationId} ({cell.Status})";
    }

    [RelayCommand] private void SetSpeed(string speed) { if (double.TryParse(speed, out double s)) { SpeedMultiplier = s; IsPaused = false; } }
    [RelayCommand] private void TogglePause() => IsPaused = !IsPaused;
    [RelayCommand] private void StepOnce() { IsPaused = true; _wcs.StepSingle(0.8); PushSnapshot(); RefreshGrids(); }
    [RelayCommand] private void SetViewMode(string mode) => IsSplitView = mode == "Split";
    [RelayCommand] private void ToggleAutoScenario()
    {
        IsAutoScenarioEnabled = !IsAutoScenarioEnabled;
        StatusMessage = IsAutoScenarioEnabled
            ? $"자동 부하 테스트 시작 ({AutoScenarioIntervalSeconds}초 간격)"
            : "자동 부하 테스트 중지";
    }

    [RelayCommand]
    private void GenerateBurstOrders()
    {
        int created = _wms.GenerateRandomScenarioOrders(10, SelectedSchedulingPolicy);
        StatusMessage = $"랜덤 시나리오 오더 {created}건 생성 완료";
        RefreshGrids();
        PushSnapshot();
    }

    [RelayCommand]
    private void CreateInbound()
    {
        if (string.IsNullOrEmpty(OrderSkuCode)) return;
        int ok = 0;
        string lastMsg = "";
        for (int i = 0; i < Math.Clamp(OrderBatchCount, 1, 50); i++)
        {
            var res = _wms.CreateInboundOrder(OrderSkuCode, OrderQuantity, OrderLotNo, OrderExpiryDate, 5, SelectedSchedulingPolicy);
            lastMsg = res.Message;
            if (res.Success) ok++;
        }
        StatusMessage = $"입고 요청 {ok}/{Math.Clamp(OrderBatchCount, 1, 50)}건 처리 — {lastMsg}";
        RefreshGrids();
        PushSnapshot();
    }

    [RelayCommand]
    private void CreateOutbound()
    {
        if (string.IsNullOrEmpty(OrderSkuCode)) return;
        int ok = 0;
        string lastMsg = "";
        for (int i = 0; i < Math.Clamp(OrderBatchCount, 1, 50); i++)
        {
            var res = _wms.CreateOutboundOrder(OrderSkuCode, OrderQuantity, 5, SelectedSchedulingPolicy);
            lastMsg = res.Message;
            if (res.Success) ok++;
        }
        StatusMessage = $"출고 요청 {ok}/{Math.Clamp(OrderBatchCount, 1, 50)}건 처리 — {lastMsg}";
        RefreshGrids();
        PushSnapshot();
    }

    [RelayCommand]
    private void ToggleSelectedCellBlock()
    {
        if (SelectedCell is null) return;
        var res = _wms.ToggleBlockLocation(SelectedCell.LocationId);
        StatusMessage = res.Message;
        PushSnapshot();
    }

    [RelayCommand]
    private void ToggleCraneFault(int aisle)
    {
        _wcs.ToggleCraneFault(aisle);
        PushSnapshot();
    }

    [RelayCommand]
    private void InjectDoubleStorage()
    {
        StatusMessage = _wcs.InjectExceptionScenario(ExceptionTargetAisle, ExceptionScenarioType.DoubleStorage);
    }

    [RelayCommand]
    private void InjectEmptyRetrieval()
    {
        StatusMessage = _wcs.InjectExceptionScenario(ExceptionTargetAisle, ExceptionScenarioType.EmptyRetrieval);
    }

    [RelayCommand]
    private void RecoverTask(string actionName)
    {
        var task = SelectedTask ?? Tasks.FirstOrDefault(t => t.Status == WcsTaskStatus.Error);
        if (task is null)
        {
            StatusMessage = "복구할 에러 상태 작업이 없습니다.";
            return;
        }
        if (Enum.TryParse<RecoveryAction>(actionName, out var action))
        {
            var res = _wcs.RecoverErrorTask(task.TaskId, action);
            StatusMessage = res.Message;
            RefreshGrids();
            PushSnapshot();
        }
    }

    [RelayCommand]
    private void RefreshAll()
    {
        RefreshMasterData();
        RefreshGrids();
        PushSnapshot();
        StatusMessage = "데이터 새로고침 완료";
    }
}
