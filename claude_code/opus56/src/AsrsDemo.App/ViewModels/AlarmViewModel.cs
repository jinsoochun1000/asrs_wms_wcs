using AsrsDemo.App.Controls;
using AsrsDemo.App.Services;
using AsrsDemo.Contracts.Cranes;
using AsrsDemo.Domain.Alarms;
using AsrsDemo.Domain.Cranes;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Wcs.Alarms;
using AsrsDemo.Wcs.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public sealed record AlarmFilterOption(string Name, bool OpenOnly);

/// <summary>알람의 확인·리셋·해제, 멈춘 작업의 처리.</summary>
public sealed partial class AlarmViewModel : ScreenViewModel, IAutoRefresh
{
    private readonly AlarmService _service;
    private readonly ICraneOperations _operations;
    private readonly IReadOnlyList<ICraneDriver> _drivers;
    private readonly IDialogService _dialogs;
    private int _reloadVersion;

    public AlarmViewModel(
        AlarmService service,
        ICraneOperations operations,
        FaultInjectionViewModel faultInjection,
        IReadOnlyList<ICraneDriver> drivers,
        IDialogService dialogs,
        ILogger<AlarmViewModel> logger) : base(logger)
    {
        _service = service;
        _operations = operations;
        FaultInjection = faultInjection;
        _drivers = drivers;
        _dialogs = dialogs;
        SelectedFilter = Filters[0];
    }

    public static IReadOnlyList<AlarmFilterOption> Filters { get; } = [new("현재 알람", true), new("전체 이력", false)];

    public FaultInjectionViewModel FaultInjection { get; }

    [ObservableProperty]
    public partial AlarmFilterOption SelectedFilter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AlarmRow> Alarms { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Guide), nameof(ActionNote))]
    [NotifyCanExecuteChangedFor(nameof(AcknowledgeCommand), nameof(ResetCommand), nameof(ClearCommand))]
    public partial AlarmRow? SelectedAlarm { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStoppedTasks))]
    public partial IReadOnlyList<StoppedTaskRow> StoppedTasks { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResumeCommand), nameof(CompleteCommand), nameof(CancelCommand))]
    public partial StoppedTaskRow? SelectedTask { get; set; }

    /// <summary>해제할 때 남길 조치 내용.</summary>
    [ObservableProperty]
    public partial string NoteText { get; set; } = "";

    public bool HasStoppedTasks => StoppedTasks.Count > 0;

    public string Guide => SelectedAlarm?.Guide ?? "알람을 선택하면 조치 방법이 표시됩니다.";

    public string ActionNote => SelectedAlarm?.ActionNote ?? "없음";

    private bool CanAcknowledge => SelectedAlarm is { Status: AlarmStatus.Raised };

    private bool CanReset => SelectedAlarm is
    {
        Code: CraneAlarmCodes.ForkTimeout or CraneAlarmCodes.EmergencyStop, Status: AlarmStatus.Acknowledged,
    };

    private bool CanClear => SelectedAlarm is { Status: AlarmStatus.Acknowledged };

    private bool IsTaskSelected => SelectedTask is not null;

    public override Task ActivateAsync() => RunAsync(ReloadAsync);

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    [RelayCommand(CanExecute = nameof(CanAcknowledge))]
    private Task AcknowledgeAsync() => RunAsync(async () =>
    {
        var alarm = SelectedAlarm!;
        await InBackground(() => _service.AcknowledgeAsync(alarm.Id));
        await ReloadAsync();
        ShowSuccess($"{alarm.Code} {alarm.Name} 알람을 확인했습니다.");
    });

    /// <summary>알람이 가리키는 크레인을 리셋한다. 비상정지면 멈춘 크레인을 모두 리셋한다.</summary>
    [RelayCommand(CanExecute = nameof(CanReset))]
    private Task ResetAsync() => RunAsync(async () =>
    {
        IReadOnlyList<int> craneNos = SelectedAlarm!.CraneNo is { } craneNo
            ? [craneNo]
            : [.. _drivers.Where(d => d.GetStatus().State == CraneState.EStop).Select(d => d.CraneNo)];
        if (craneNos.Count == 0)
        {
            ShowWarning("리셋할 크레인이 없습니다.");
            return;
        }

        foreach (var no in craneNos)
        {
            await InBackground(() => _operations.ResetAsync(no));
        }

        await ReloadAsync();
        ShowSuccess($"{string.Join(", ", craneNos.Select(no => $"{no}호기"))}를 리셋했습니다.");
    });

    [RelayCommand(CanExecute = nameof(CanClear))]
    private Task ClearAsync() => RunAsync(async () =>
    {
        var (alarm, note) = (SelectedAlarm!, NoteText);
        await InBackground(() => _service.ClearAsync(alarm.Id, note));
        NoteText = "";
        await ReloadAsync();
        ShowSuccess($"{alarm.Code} {alarm.Name} 알람을 해제했습니다.");
    });

    [RelayCommand(CanExecute = nameof(IsTaskSelected))]
    private Task ResumeAsync() => RecoverAsync(TaskRecovery.Resume, question: null, "다시 실행합니다");

    [RelayCommand(CanExecute = nameof(IsTaskSelected))]
    private Task CompleteAsync() => RecoverAsync(
        TaskRecovery.Complete,
        $"화물 {SelectedTask!.Lpn}을(를) {SelectedTask.ToPos}(으)로 직접 옮겼습니까?\n장부에도 옮긴 것으로 기록합니다.",
        "완료 처리했습니다");

    [RelayCommand(CanExecute = nameof(IsTaskSelected))]
    private Task CancelAsync() => RecoverAsync(
        TaskRecovery.Cancel,
        SelectedTask! switch
        {
            { IsLoaded: false } => "작업을 취소할까요?\n취소한 수량은 오더의 부족 수량으로 돌아갑니다.",
            { TaskType: WorkTaskType.Inbound } => "작업을 취소할까요?\n크레인에 실린 화물은 내려서 반려한 것으로 기록합니다.",
            { FromPos: var from } => $"작업을 취소할까요?\n크레인에 실린 화물은 {from}에 되돌려 놓은 것으로 기록합니다.",
        },
        "취소했습니다");

    private Task RecoverAsync(TaskRecovery recovery, string? question, string result) => RunAsync(async () =>
    {
        var task = SelectedTask!;
        if (question is not null && !_dialogs.Confirm(question))
        {
            return;
        }

        await InBackground(() => _operations.RecoverTaskAsync(task.CraneNo, task.TaskNo, recovery));
        await ReloadAsync();
        ShowSuccess($"작업 {task.TaskNo}을(를) {result}.");
    });

    partial void OnSelectedFilterChanged(AlarmFilterOption value) => _ = RefreshAsync();

    private async Task ReloadAsync()
    {
        var version = ++_reloadVersion;
        var openOnly = SelectedFilter.OpenOnly;
        var (alarms, tasks) = await InBackground(async () =>
            (await _service.GetAlarmsAsync(openOnly), await _service.GetStoppedTasksAsync()));
        if (version != _reloadVersion)
        {
            return;
        }

        if (!Alarms.SequenceEqual(alarms))
        {
            var selected = SelectedAlarm?.Id;
            Alarms = alarms;
            SelectedAlarm = alarms.FirstOrDefault(a => a.Id == selected);
        }

        if (!StoppedTasks.SequenceEqual(tasks))
        {
            var selected = SelectedTask?.TaskNo;
            StoppedTasks = tasks;
            SelectedTask = tasks.FirstOrDefault(t => t.TaskNo == selected);
        }
    }
}
