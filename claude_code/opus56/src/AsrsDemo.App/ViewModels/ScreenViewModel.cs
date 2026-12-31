using AsrsDemo.Domain.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Wpf.Ui.Controls;

namespace AsrsDemo.App.ViewModels;

/// <summary>DB를 사용하는 화면의 공통 동작: 처리 중 표시, 안내 문구, 예외 처리.</summary>
public abstract partial class ScreenViewModel(ILogger logger) : ObservableObject
{
    private bool _isRefreshing;
    private bool _hasRefreshFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial InfoBarSeverity NoticeSeverity { get; private set; }

    public bool HasNotice => Notice is not null;

    /// <summary>메뉴에서 화면을 열 때마다 호출된다. 최신 데이터를 다시 읽는다.</summary>
    public abstract Task ActivateAsync();

    /// <summary>
    /// 작업을 실행하고 실패하면 안내 문구로 알린다. 이미 처리 중이면 실행하지 않는다.
    /// SQLite는 비동기 호출도 호출한 스레드에서 실행되므로 서비스 호출은 <see cref="InBackground{T}"/>로 감싼다.
    /// </summary>
    protected async Task RunAsync(Func<Task> work)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        Notice = null;
        try
        {
            await work();
        }
        catch (BusinessRuleException ex)
        {
            ShowWarning(ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "화면 작업 중 오류가 발생했습니다");
            NoticeSeverity = InfoBarSeverity.Error;
            Notice = $"처리하지 못했습니다. 자세한 내용은 로그를 확인하세요. ({ex.Message})";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// 화면을 열어 둔 동안의 주기적 갱신. 작업자의 조작을 막거나 안내 문구를 지우지 않으며, 다른 처리 중이면 건너뛴다.
    /// </summary>
    protected async Task RefreshQuietlyAsync(Func<Task> work)
    {
        if (IsBusy || _isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            await work();
            _hasRefreshFailed = false;
        }
        catch (Exception ex)
        {
            // 주기마다 같은 오류가 로그에 쌓이지 않도록 처음 한 번만 알린다.
            if (!_hasRefreshFailed)
            {
                logger.LogError(ex, "화면 자동 갱신 중 오류가 발생했습니다");
                NoticeSeverity = InfoBarSeverity.Error;
                Notice = $"자동 갱신에 실패했습니다. 자세한 내용은 로그를 확인하세요. ({ex.Message})";
            }

            _hasRefreshFailed = true;
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    protected static Task<T> InBackground<T>(Func<Task<T>> work) => Task.Run(work);

    protected static Task InBackground(Func<Task> work) => Task.Run(work);

    protected void ShowSuccess(string message)
    {
        NoticeSeverity = InfoBarSeverity.Success;
        Notice = message;
    }

    protected void ShowWarning(string message)
    {
        NoticeSeverity = InfoBarSeverity.Warning;
        Notice = message;
    }
}
