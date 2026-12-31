using AsrsDemo.App.Services;
using AsrsDemo.Wms.Items;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AsrsDemo.App.ViewModels;

public sealed partial class ItemsViewModel(ItemService service, IDialogService dialogs, ILogger<ItemsViewModel> logger)
    : ScreenViewModel(logger)
{
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ItemRow> Items { get; private set; } = [];

    [ObservableProperty]
    public partial ItemRow? SelectedItem { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial ItemEditor Editor { get; private set; } = new();

    private bool CanDelete => !Editor.IsNew;

    public override Task ActivateAsync() => SearchAsync();

    [RelayCommand]
    private Task SearchAsync() => RunAsync(() => ReloadAsync(SelectedItem?.ItemCode));

    [RelayCommand]
    private void New()
    {
        SelectedItem = null;
        Editor = new ItemEditor();
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        var input = Editor.ToInput();
        var isNew = Editor.IsNew;
        await InBackground(() => isNew ? service.CreateAsync(input) : service.UpdateAsync(input));
        if (isNew)
        {
            // 검색 조건에 가려 방금 등록한 품목이 안 보이는 일을 막는다.
            SearchText = "";
        }

        await ReloadAsync(input.ItemCode);
        ShowSuccess($"품목 {input.ItemCode}을(를) {(isNew ? "등록" : "수정")}했습니다.");
    });

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var itemCode = Editor.ItemCode;
        if (!dialogs.Confirm($"품목 {itemCode}을(를) 삭제할까요?"))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await InBackground(() => service.DeleteAsync(itemCode));
            await ReloadAsync(null);
            New();
            ShowSuccess($"품목 {itemCode}을(를) 삭제했습니다.");
        });
    }

    partial void OnSelectedItemChanged(ItemRow? value)
    {
        if (value is not null)
        {
            Editor = new ItemEditor(value);
        }
    }

    private async Task ReloadAsync(string? selectCode)
    {
        var search = SearchText;
        Items = await InBackground(() => service.SearchAsync(search));
        SelectedItem = Items.FirstOrDefault(i => i.ItemCode == selectCode);
        if (SelectedItem is null && !Editor.IsNew)
        {
            // 목록에서 사라진 품목을 계속 수정하지 않게 한다.
            Editor = new ItemEditor();
        }
    }
}
