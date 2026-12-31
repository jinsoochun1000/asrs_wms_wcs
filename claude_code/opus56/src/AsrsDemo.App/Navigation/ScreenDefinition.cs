using Wpf.Ui.Controls;

namespace AsrsDemo.App.Navigation;

/// <summary>왼쪽 메뉴 한 항목. 번호는 요구사항 11장의 화면 번호다.</summary>
public sealed record ScreenDefinition(
    int Number,
    string Group,
    string Title,
    string Description,
    SymbolRegular Icon,
    Type ViewModelType);
