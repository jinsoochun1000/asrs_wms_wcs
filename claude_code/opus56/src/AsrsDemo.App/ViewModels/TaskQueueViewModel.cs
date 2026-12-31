using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Wcs.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <param name="CraneNo">null이면 전체.</param>
public sealed record CraneOption(string Name, int? CraneNo);

public sealed partial class TaskQueueViewModel : ScreenViewModel, IAutoRefresh
{
    private readonly TaskQueueService _service;
    private readonly IDialogService _dialogs;
    private int _reloadVersion;

    public TaskQueueViewModel(
        TaskQueueService service, IReadOnlyList<ICraneDriver> drivers, IDialogService dialogs, ILogger<TaskQueueViewModel> logger)
        : base(logger)
    {
        _service = service;
        _dialogs = dialogs;
        CraneOptions = [new("전체", null), .. drivers.Select(d => new CraneOption($"{d.CraneNo}호기", d.CraneNo))];
        SelectedCrane = CraneOptions[0];
    }

    public IReadOnlyList<CraneOption> CraneOptions { get; }

    public static IReadOnlyList<int> Priorities { get; } =
        [.. Enumerable.Range(WorkOrder.MinPriority, WorkOrder.MaxPriority - WorkOrder.MinPriority + 1)];

    [ObservableProperty]
    public partial CraneOption SelectedCrane { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial IReadOnlyList<TaskQueueRow> Tasks { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangePriorityCommand), nameof(CancelCommand))]
    public partial TaskQueueRow? SelectedTask { get; set; }

    [ObservableProperty]
    public partial int NewPriority { get; set; } = WorkOrder.MaxPriority;

    public string Summary =>
        $"실행 중 {Count(WorkTaskStatus.Executing):N0} · 대기 {Count(WorkTaskStatus.Queued):N0} · 오류 {Count(WorkTaskStatus.Error):N0}";

    private bool IsWaitingSelected => SelectedTask is { IsWaiting: true };

    public override Task ActivateAsync() => RunAsync(ReloadAsync);

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    [RelayCommand(CanExecute = nameof(IsWaitingSelected))]
    private Task ChangePriorityAsync() => RunAsync(async () =>
    {
        var (taskNo, priority) = (SelectedTask!.TaskNo, NewPriority);
        await InBackground(() => _service.ChangePriorityAsync(taskNo, priority));
        await ReloadAsync();
        ShowSuccess($"작업 {taskNo}의 우선순위를 {priority}(으)로 바꿨습니다.");
    });

    [RelayCommand(CanExecute = nameof(IsWaitingSelected))]
    private Task CancelAsync() => RunAsync(async () =>
    {
        var taskNo = SelectedTask!.TaskNo;
        if (!_dialogs.Confirm($"작업 {taskNo}을(를) 취소할까요?\n취소한 수량은 오더의 부족 수량으로 돌아갑니다."))
        {
            return;
        }

        await InBackground(() => _service.CancelAsync(taskNo));
        await ReloadAsync();
        ShowSuccess($"작업 {taskNo}을(를) 취소했습니다.");
    });

    partial void OnSelectedCraneChanged(CraneOption value) => _ = RefreshAsync();

    private int Count(WorkTaskStatus status) => Tasks.Count(t => t.Status == status);

    private async Task ReloadAsync()
    {
        var version = ++_reloadVersion;
        var craneNo = SelectedCrane.CraneNo;
        var rows = await InBackground(() => _service.GetActiveAsync(craneNo));
        if (version != _reloadVersion || Tasks.SequenceEqual(rows))
        {
            return;
        }

        var selected = SelectedTask?.TaskNo;
        Tasks = rows;
        SelectedTask = rows.FirstOrDefault(t => t.TaskNo == selected);
    }
}
