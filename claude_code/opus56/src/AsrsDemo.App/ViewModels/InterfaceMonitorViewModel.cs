using System.Text.Encodings.Web;
using System.Text.Json;
using AsrsDemo.App.Controls;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Interfacing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

/// <param name="Status">null이면 전체.</param>
public sealed record MessageStatusOption(string Name, InterfaceMessageStatus? Status);

public sealed partial class InterfaceMonitorViewModel(InterfaceMonitorService service, ILogger<InterfaceMonitorViewModel> logger)
    : ScreenViewModel(logger), IAutoRefresh
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private int _reloadVersion;

    public static IReadOnlyList<MessageStatusOption> StatusOptions { get; } =
    [
        new("전체", null),
        .. Enum.GetValues<InterfaceMessageStatus>().Select(s => new MessageStatusOption(DisplayNames.Of(s), s)),
    ];

    [ObservableProperty]
    public partial MessageStatusOption SelectedStatus { get; set; } = StatusOptions[0];

    [ObservableProperty]
    public partial string TaskNoText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial IReadOnlyList<InterfaceMessageRow> Messages { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PayloadText))]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial InterfaceMessageRow? SelectedMessage { get; set; }

    public string Summary =>
        $"최근 {Messages.Count:N0}건 · 대기 {Count(InterfaceMessageStatus.New):N0} · 처리됨 {Count(InterfaceMessageStatus.Processed):N0} · 오류 {Count(InterfaceMessageStatus.Error):N0}";

    public string PayloadText => SelectedMessage is { } message ? Format(message.Payload) : "목록에서 메시지를 선택하세요.";

    private bool CanRetry => SelectedMessage is { Status: InterfaceMessageStatus.Error };

    public override Task ActivateAsync() => SearchAsync();

    public Task RefreshAsync() => RefreshQuietlyAsync(ReloadAsync);

    [RelayCommand]
    private Task SearchAsync() => RunAsync(ReloadAsync);

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync() => RunAsync(async () =>
    {
        var message = SelectedMessage!;
        await InBackground(() => service.RetryAsync(message.Direction, message.Seq));
        await ReloadAsync();
        ShowSuccess($"작업 {message.TaskNo}의 {message.MessageType} 메시지를 다시 처리합니다.");
    });

    partial void OnSelectedStatusChanged(MessageStatusOption value) => _ = SearchAsync();

    private int Count(InterfaceMessageStatus status) => Messages.Count(m => m.Status == status);

    private async Task ReloadAsync()
    {
        var version = ++_reloadVersion;
        var (status, taskNo) = (SelectedStatus.Status, TaskNoText);
        var rows = await InBackground(() => service.GetRecentAsync(status, taskNo));
        if (version != _reloadVersion || Messages.SequenceEqual(rows))
        {
            return;
        }

        var selected = SelectedMessage?.MessageId;
        Messages = rows;
        SelectedMessage = rows.FirstOrDefault(m => m.MessageId == selected);
    }

    private static string Format(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(document.RootElement, Indented);
        }
        catch (JsonException)
        {
            // 형식이 깨진 메시지는 원문 그대로 보여주는 편이 원인을 찾기 쉽다.
            return json;
        }
    }
}
