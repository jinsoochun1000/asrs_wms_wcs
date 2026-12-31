using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AsrsDemo.App.ViewModels;

/// <summary>설정 화면의 숫자 입력 칸. 잘못 입력한 값을 알 수 있도록 글자 그대로 보관한다.</summary>
public abstract partial class SettingField(string label) : ObservableObject
{
    public string Label { get; } = label;

    [ObservableProperty]
    public partial string Text { get; set; } = "";
}

/// <typeparam name="TSettings">값을 담는 설정 객체.</typeparam>
public sealed class SettingField<TSettings>(
    string label, Func<TSettings, double> get, Action<TSettings, double> set, bool isInteger = false) : SettingField(label)
{
    public void Load(TSettings settings) => Text = get(settings).ToString(CultureInfo.CurrentCulture);

    /// <returns>잘못 입력했으면 안내 문구, 정상이면 null. 허용 범위는 설정 객체가 따로 검사한다.</returns>
    public string? Apply(TSettings settings)
    {
        if (isInteger)
        {
            if (!int.TryParse(Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number))
            {
                return $"{Label}: 정수를 입력하세요.";
            }

            set(settings, number);
            return null;
        }

        if (!double.TryParse(Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value))
        {
            return $"{Label}: 숫자를 입력하세요.";
        }

        set(settings, value);
        return null;
    }
}
