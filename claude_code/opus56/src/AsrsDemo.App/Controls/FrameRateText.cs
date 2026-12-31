using System.Windows.Controls;
using System.Windows.Media;

namespace AsrsDemo.App.Controls;

/// <summary>보이는 동안 1초마다 실제로 그려진 화면 수를 보여준다.</summary>
public sealed class FrameRateText : TextBlock
{
    private TimeSpan _windowStart;
    private TimeSpan _lastFrame;
    private int _frames;

    public FrameRateText()
    {
        Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // 한 화면에 이벤트가 두 번 올 수 있으므로 그리는 시각이 바뀐 것만 센다.
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame)
        {
            return;
        }

        _lastFrame = time;
        _frames++;
        var elapsed = time - _windowStart;
        if (elapsed < TimeSpan.FromSeconds(1))
        {
            return;
        }

        // 화면을 다시 연 직후에는 닫혀 있던 시간이 섞이므로 건너뛴다.
        if (elapsed < TimeSpan.FromSeconds(3))
        {
            Text = $"{_frames / elapsed.TotalSeconds:N0} FPS";
        }

        _windowStart = time;
        _frames = 0;
    }
}
