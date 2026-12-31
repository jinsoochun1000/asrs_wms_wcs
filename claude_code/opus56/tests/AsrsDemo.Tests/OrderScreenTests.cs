using AsrsDemo.App.Services;
using AsrsDemo.App.ViewModels;
using AsrsDemo.Contracts.Messages;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Domain.Orders;
using AsrsDemo.Domain.Policies;
using AsrsDemo.Domain.Tasks;
using AsrsDemo.Infrastructure.Interfacing;
using AsrsDemo.Wms.Items;
using Microsoft.Extensions.Logging.Abstractions;
using Wpf.Ui.Controls;

namespace AsrsDemo.Tests;

/// <summary>5단계 화면(입고·출고 관리, 인터페이스 모니터, 설정)의 동작.</summary>
public sealed class OrderScreenTests : IAsyncLifetime
{
    private readonly FakeDialogs _dialogs = new();
    private OrderFixture _fixture = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _fixture = await OrderFixture.CreateAsync();

    public ValueTask DisposeAsync()
    {
        _fixture.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Registering_several_lines_shows_the_new_order_and_its_tasks()
    {
        var vm = CreateInbound();
        await vm.ActivateAsync();
        Assert.Contains("가중치 점수", vm.PolicyText);
        (vm.SelectedItem, vm.PalletQty) = (vm.ItemOptions[0], "2");
        vm.AddLineCommand.Execute(null);
        Assert.Null(vm.SelectedItem);
        // 두 번째 품목은 '행 추가'를 누르지 않고 바로 등록한다.
        (vm.SelectedItem, vm.LotNo) = (vm.ItemOptions[1], "MYLOT");

        await vm.RegisterCommand.ExecuteAsync(null);

        Assert.Equal(InfoBarSeverity.Success, vm.NoticeSeverity);
        Assert.Equal((3, 0), (vm.SelectedOrder!.PalletQty, vm.SelectedOrder.ShortageQty));
        Assert.Equal((2, 3), (vm.Lines.Count, vm.Tasks.Count));
        Assert.Equal("MYLOT", vm.Tasks[2].LotNo);
        Assert.Empty(vm.DraftLines);
        Assert.False(vm.ReallocateCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("1000")]
    public async Task Invalid_quantity_is_reported_and_kept(string qty)
    {
        var vm = CreateInbound();
        await vm.ActivateAsync();
        (vm.SelectedItem, vm.PalletQty) = (vm.ItemOptions[0], qty);

        await vm.RegisterCommand.ExecuteAsync(null);

        Assert.Equal((InfoBarSeverity.Warning, qty), (vm.NoticeSeverity, vm.PalletQty));
        Assert.Empty(vm.Orders);
    }

    [Fact]
    public async Task Shortage_is_warned_and_can_be_reallocated()
    {
        var vm = CreateOutbound();
        await vm.ActivateAsync();
        (vm.SelectedItem, vm.PalletQty) = (vm.ItemOptions[0], "200");

        await vm.RegisterCommand.ExecuteAsync(null);

        Assert.Equal(InfoBarSeverity.Warning, vm.NoticeSeverity);
        Assert.True(vm.SelectedOrder!.ShortageQty > 0);
        Assert.True(vm.ReallocateCommand.CanExecute(null));
        await vm.ReallocateCommand.ExecuteAsync(null);
        Assert.Contains("0 파렛트를 할당", vm.Notice);
    }

    [Fact]
    public async Task Refresh_follows_the_wcs_and_keeps_selection_and_notice()
    {
        var vm = CreateOutbound();
        await vm.ActivateAsync();
        (vm.SelectedItem, vm.PalletQty) = (vm.ItemOptions[0], "2");
        await vm.RegisterCommand.ExecuteAsync(null);
        vm.SelectedTask = vm.Tasks[1];
        var (notice, orders) = (vm.Notice, vm.Orders);

        await vm.RefreshAsync();
        Assert.Same(orders, vm.Orders);
        await _fixture.PumpAsync();
        await vm.RefreshAsync();

        Assert.Equal((notice, WorkTaskStatus.Queued), (vm.Notice, vm.SelectedTask!.Status));

        await vm.CancelTaskCommand.ExecuteAsync(null);
        await _fixture.PumpAsync();
        await vm.RefreshAsync();
        Assert.Equal((1, WorkTaskStatus.Cancelled), (vm.SelectedOrder!.ShortageQty, vm.SelectedTask!.Status));
        Assert.False(vm.CancelTaskCommand.CanExecute(null));
    }

    [Fact]
    public async Task Order_cancel_needs_confirmation()
    {
        var vm = CreateInbound();
        await vm.ActivateAsync();
        vm.SelectedItem = vm.ItemOptions[0];
        await vm.RegisterCommand.ExecuteAsync(null);

        _dialogs.Answer = false;
        await vm.CancelOrderCommand.ExecuteAsync(null);
        Assert.False(vm.SelectedOrder!.CancelRequested);
        _dialogs.Answer = true;
        await vm.CancelOrderCommand.ExecuteAsync(null);
        Assert.Equal("취소 처리 중", App.DisplayNames.Of(vm.SelectedOrder!));
        Assert.False(vm.CancelOrderCommand.CanExecute(null));

        await _fixture.PumpAsync();
        await vm.RefreshAsync();
        Assert.Equal(OrderStatus.Cancelled, vm.SelectedOrder!.Status);
    }

    [Fact]
    public async Task Monitor_filters_messages_and_retries_errors()
    {
        await using (var db = _fixture.Database.Open())
        {
            db.SendToWcs(InterfaceMessageType.TaskCancel, "T-BAD", new TaskCancelPayload("시험"), FixedClock.AtDemoStart.UtcNow);
            await db.SaveChangesAsync(Ct);
        }

        await _fixture.Orders.RegisterAsync(OrderType.Inbound, 5, [new("ITM-A01", null, 1)], Ct);
        for (var i = 0; i <= InterfaceMessage.MaxRetryCount; i++)
        {
            await _fixture.PumpAsync();
        }

        var vm = new InterfaceMonitorViewModel(
            new InterfaceMonitorService(_fixture.Database.ContextFactory, NullLogger<InterfaceMonitorService>.Instance),
            NullLogger<InterfaceMonitorViewModel>.Instance);
        await vm.ActivateAsync();
        Assert.Equal(3, vm.Messages.Count);
        vm.SelectedMessage = vm.Messages.Single(m => m.TaskNo == "T-BAD");
        Assert.Contains("시험", vm.PayloadText);

        await vm.RetryCommand.ExecuteAsync(null);

        Assert.Equal((InterfaceMessageStatus.New, InfoBarSeverity.Success), (vm.SelectedMessage!.Status, vm.NoticeSeverity));
        Assert.False(vm.RetryCommand.CanExecute(null));
        vm.TaskNoText = "bad";
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Single(vm.Messages);
    }

    [Fact]
    public async Task Settings_reject_bad_input_and_save_policy()
    {
        var restarter = new FakeRestarter();
        var vm = new SettingsViewModel(
            SettingsServiceTests.CreateService(_fixture.Database), _dialogs, restarter, NullLogger<SettingsViewModel>.Instance);
        await vm.ActivateAsync();
        Assert.Equal((PutawayPolicyType.Weighted, "0.3"), (vm.Putaway, vm.PolicyFields[1].Text));

        vm.PolicyFields[1].Text = "많이";
        await vm.SavePolicyCommand.ExecuteAsync(null);
        Assert.Equal((InfoBarSeverity.Warning, "많이"), (vm.NoticeSeverity, vm.PolicyFields[1].Text));
        (vm.PolicyFields[1].Text, vm.Putaway) = ("0.5", PutawayPolicyType.Nearest);
        (vm.DualCommand, vm.Relocation) = (!vm.DualCommand, !vm.Relocation);
        await vm.SavePolicyCommand.ExecuteAsync(null);
        await vm.ReloadCommand.ExecuteAsync(null);
        Assert.Equal((PutawayPolicyType.Nearest, "0.5"), (vm.Putaway, vm.PolicyFields[1].Text));

        // 확인하지 않으면 데이터를 지우지 않는다.
        vm.LayoutFields[0].Text = "2";
        _dialogs.Answer = false;
        await vm.ChangeLayoutCommand.ExecuteAsync(null);
        Assert.Equal((0, 600), (restarter.Count, CellCount()));
        _dialogs.Answer = true;
        await vm.ChangeLayoutCommand.ExecuteAsync(null);
        Assert.Equal((1, 400), (restarter.Count, CellCount()));
    }

    [Fact]
    public async Task Every_setting_has_an_input_field()
    {
        var vm = new SettingsViewModel(
            SettingsServiceTests.CreateService(_fixture.Database), _dialogs, new FakeRestarter(), NullLogger<SettingsViewModel>.Instance);
        await vm.ActivateAsync();

        Assert.Equal(Settable<Domain.Cranes.CraneSpec>(), vm.CraneFields.Count);
        Assert.Equal(Settable<Domain.Warehouse.WarehouseLayout>(), vm.LayoutFields.Count);
        // 정책 두 가지와 유휴 대기 위치는 목록에서, 복합 동작과 재배치는 체크 상자로 고른다.
        Assert.Equal(Settable<PolicySettings>() - 5, vm.PolicyFields.Count);
    }

    private static int Settable<T>() => typeof(T).GetProperties().Count(p => p.CanWrite);

    private int CellCount()
    {
        using var db = _fixture.Database.Open();
        return db.Locations.Count();
    }

    private InboundOrdersViewModel CreateInbound() => new(
        _fixture.Orders, Items, SettingsServiceTests.CreateService(_fixture.Database), _dialogs, NullLogger<InboundOrdersViewModel>.Instance);

    private OutboundOrdersViewModel CreateOutbound() => new(
        _fixture.Orders, Items, SettingsServiceTests.CreateService(_fixture.Database), _dialogs, NullLogger<OutboundOrdersViewModel>.Instance);

    private ItemService Items => new(_fixture.Database.ContextFactory, NullLogger<ItemService>.Instance);

    private sealed class FakeDialogs : IDialogService
    {
        public bool Answer { get; set; } = true;

        public bool Confirm(string message) => Answer;

        public string? ShowSaveCsv(string defaultFileName) => null;
    }

    private sealed class FakeRestarter : IApplicationRestarter
    {
        public int Count { get; private set; }

        public void Restart() => Count++;
    }
}
