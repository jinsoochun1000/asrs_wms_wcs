using System.Collections.ObjectModel;
using System.Globalization;
using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Infrastructure.Settings;
using AsrsDemo.Wms.Items;
using AsrsDemo.Wms.Orders;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <summary>등록하기 전의 오더 행.</summary>
public sealed record OrderLineDraft(string ItemCode, string ItemName, string LotNo, int PalletQty);

/// <summary>입고 관리와 출고 관리의 공통 동작.</summary>
public abstract partial class OrdersViewModel(
    OrderType type, OrderService orders, ItemService items, SettingsService settings, IDialogService dialogs, ILogger logger)
    : ScreenViewModel(logger), IAutoRefresh
{
    private const int DefaultPriority = 5;

    private int _reloadVersion;
    private bool _isReplacingOrders;

    public abstract string Title { get; }

    public abstract string LotHint { get; }

    /// <summary>할당 결과 목록의 제목.</summary>
    public abstract string TasksTitle { get; }

    public static IReadOnlyList<int> Priorities { get; } =
        [.. Enumerable.Range(WorkOrder.MinPriority, WorkOrder.MaxPriority - WorkOrder.MinPriority + 1)];

    [ObservableProperty]
    public partial string PolicyText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ItemRow> ItemOptions { get; private set; } = [];

    [ObservableProperty]
    public partial ItemRow? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string LotNo { get; set; } = "";

    [ObservableProperty]
    public partial string PalletQty { get; set; } = "1";

    [ObservableProperty]
    public partial int Priority { get; set; } = DefaultPriority;

    public ObservableCollection<OrderLineDraft> DraftLines { get; } = [];

    [ObservableProperty]
    public partial bool OpenOnly { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OrderRow> Orders { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReallocateCommand), nameof(CancelOrderCommand))]
    public partial OrderRow? SelectedOrder { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OrderLineRow> Lines { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<OrderTaskRow> Tasks { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelTaskCommand))]
    public partial OrderTaskRow? SelectedTask { get; set; }

    private bool CanReallocate => SelectedOrder is { CanReallocate: true };

    private bool CanCancelOrder => SelectedOrder is { CanCancel: true };

    private bool CanCancelTask => SelectedTask is { CanCancel: true };

    public override Task ActivateAsync() => RunAsync(async () =>
    {
        var policy = (await InBackground(() => settings.LoadAsync())).Policy;
        PolicyText = $"현재 할당 정책: {GetPolicyName(policy)}";

        var options = await InBackground(() => items.SearchAsync(null));
        var selectedCode = SelectedItem?.ItemCode;
        ItemOptions = options;
        SelectedItem = options.FirstOrDefault(i => i.ItemCode == selectedCode);
        await ReloadAsync();
    });

    public Task RefreshAsync() => RefreshQuietlyAsync(() => ReloadAsync());

    protected abstract string GetPolicyName(PolicySettings policy);

    [RelayCommand]
    private void AddLine()
    {
        if (TryCreateDraft() is not { } draft)
        {
            return;
        }

        DraftLines.Add(draft);
        SelectedItem = null;
        LotNo = "";
        PalletQty = "1";
    }

    [RelayCommand]
    private void RemoveLine(OrderLineDraft line) => DraftLines.Remove(line);

    [RelayCommand]
    private async Task RegisterAsync()
    {
        // 품목을 고르고 '행 추가'를 누르지 않은 입력도 버리지 않고 함께 등록한다.
        var drafts = DraftLines.ToList();
        if (SelectedItem is not null || drafts.Count == 0)
        {
            if (TryCreateDraft() is not { } last)
            {
                return;
            }

            drafts.Add(last);
        }

        var lines = drafts.ConvertAll(d => new OrderLineInput(d.ItemCode, d.LotNo, d.PalletQty));
        var priority = Priority;
        await RunAsync(async () =>
        {
            var result = await InBackground(() => orders.RegisterAsync(type, priority, lines));
            DraftLines.Clear();
            SelectedItem = null;
            LotNo = "";
            PalletQty = "1";
            Priority = DefaultPriority;
            await ReloadAsync(result.OrderNo);
            ShowAllocation("등록", result);
        });
    }

    [RelayCommand(CanExecute = nameof(CanReallocate))]
    private Task ReallocateAsync() => RunAsync(async () =>
    {
        var orderNo = SelectedOrder!.OrderNo;
        var result = await InBackground(() => orders.ReallocateAsync(orderNo));
        await ReloadAsync();
        ShowAllocation("재할당", result);
    });

    [RelayCommand(CanExecute = nameof(CanCancelOrder))]
    private async Task CancelOrderAsync()
    {
        var orderNo = SelectedOrder!.OrderNo;
        if (!dialogs.Confirm($"오더 {orderNo}을(를) 취소할까요?\n시작하지 않은 작업은 취소하고, 이미 실행 중인 작업은 끝까지 진행합니다."))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await InBackground(() => orders.CancelOrderAsync(orderNo));
            await ReloadAsync();
            ShowSuccess($"오더 {orderNo}의 취소를 요청했습니다. WCS가 응답하면 예약이 풀립니다.");
        });
    }

    [RelayCommand(CanExecute = nameof(CanCancelTask))]
    private Task CancelTaskAsync() => RunAsync(async () =>
    {
        var taskNo = SelectedTask!.TaskNo;
        await InBackground(() => orders.CancelTaskAsync(taskNo));
        await ReloadAsync();
        ShowSuccess($"작업 {taskNo}의 취소를 요청했습니다. WCS가 응답하면 예약이 풀립니다.");
    });

    partial void OnOpenOnlyChanged(bool value) => _ = RunAsync(() => ReloadAsync());

    partial void OnSelectedOrderChanged(OrderRow? value)
    {
        if (!_isReplacingOrders)
        {
            Lines = [];
            Tasks = [];
            _ = RunAsync(LoadDetailAsync);
        }
    }

    private void ShowAllocation(string action, AllocationResult result)
    {
        var message = $"오더 {result.OrderNo} {action}: {result.RequestedQty:N0} 파렛트 중 {result.AllocatedQty:N0} 파렛트를 할당했습니다.";
        if (result.ShortageQty == 0)
        {
            ShowSuccess(message);
        }
        else
        {
            ShowWarning($"{message} {result.ShortageQty:N0} 파렛트가 부족합니다. 조건이 바뀐 뒤 '재할당'을 누르세요.");
        }
    }

    private OrderLineDraft? TryCreateDraft()
    {
        if (SelectedItem is not { } item)
        {
            ShowWarning("품목을 선택하세요.");
            return null;
        }

        if (!int.TryParse(PalletQty, NumberStyles.Integer, CultureInfo.CurrentCulture, out var qty)
            || qty is < 1 or > OrderService.MaxPalletQty)
        {
            ShowWarning($"파렛트 수는 1~{OrderService.MaxPalletQty} 사이의 정수여야 합니다.");
            return null;
        }

        return new OrderLineDraft(item.ItemCode, item.Name, LotNo.Trim(), qty);
    }

    /// <param name="selectOrderNo">선택할 오더. null이면 지금 선택을 유지한다.</param>
    private async Task ReloadAsync(string? selectOrderNo = null)
    {
        // 늦게 끝난 이전 조회가 새 결과를 덮어쓰지 않게 한다.
        var version = ++_reloadVersion;
        var openOnly = OpenOnly;
        var rows = await InBackground(() => orders.GetOrdersAsync(type, openOnly));
        if (version != _reloadVersion)
        {
            return;
        }

        var target = selectOrderNo ?? SelectedOrder?.OrderNo;
        _isReplacingOrders = true;
        try
        {
            // 바뀐 것이 없으면 그대로 두어 스크롤 위치가 흔들리지 않게 한다.
            if (!Orders.SequenceEqual(rows))
            {
                Orders = rows;
            }

            SelectedOrder = Orders.FirstOrDefault(o => o.OrderNo == target);
        }
        finally
        {
            _isReplacingOrders = false;
        }

        await LoadDetailAsync();
    }

    private async Task LoadDetailAsync()
    {
        if (SelectedOrder?.OrderNo is not { } orderNo)
        {
            Lines = [];
            Tasks = [];
            return;
        }

        var detail = await InBackground(() => orders.GetDetailAsync(orderNo));
        if (SelectedOrder?.OrderNo != orderNo)
        {
            return;
        }

        if (!Lines.SequenceEqual(detail.Lines))
        {
            Lines = detail.Lines;
        }

        if (!Tasks.SequenceEqual(detail.Tasks))
        {
            var selected = SelectedTask?.TaskNo;
            Tasks = detail.Tasks;
            SelectedTask = Tasks.FirstOrDefault(t => t.TaskNo == selected);
        }
    }
}

public sealed class InboundOrdersViewModel(
    OrderService orders, ItemService items, SettingsService settings, IDialogService dialogs, ILogger<InboundOrdersViewModel> logger)
    : OrdersViewModel(OrderType.Inbound, orders, items, settings, dialogs, logger)
{
    public override string Title => "입고 관리";

    public override string LotHint => "비우면 입고일로 자동 생성";

    public override string TasksTitle => "할당 결과 (입고할 셀)";

    protected override string GetPolicyName(PolicySettings policy) => DisplayNames.Of(policy.Putaway);
}

public sealed class OutboundOrdersViewModel(
    OrderService orders, ItemService items, SettingsService settings, IDialogService dialogs, ILogger<OutboundOrdersViewModel> logger)
    : OrdersViewModel(OrderType.Outbound, orders, items, settings, dialogs, logger)
{
    public override string Title => "출고 관리";

    public override string LotHint => "비우면 모든 로트";

    public override string TasksTitle => "할당 재고";

    protected override string GetPolicyName(PolicySettings policy) => DisplayNames.Of(policy.Retrieval);
}
