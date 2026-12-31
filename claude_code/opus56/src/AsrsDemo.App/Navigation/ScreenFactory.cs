using Microsoft.Extensions.DependencyInjection;

namespace AsrsDemo.App.Navigation;

public interface IScreenFactory
{
    object Create(ScreenDefinition screen);
}

/// <summary>화면을 DI에서 가져온다. 단일 인스턴스라 메뉴를 옮겨도 검색 조건이 유지된다.</summary>
public sealed class ScreenFactory(IServiceProvider services) : IScreenFactory
{
    public object Create(ScreenDefinition screen) => services.GetRequiredService(screen.ViewModelType);
}
