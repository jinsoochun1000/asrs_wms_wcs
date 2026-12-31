using System.Globalization;
using AsrsDemo.Domain.Common;

namespace AsrsDemo.App.ViewModels;

/// <summary>입력 칸의 숫자. 잘못 입력하면 항목 이름을 담은 <see cref="BusinessRuleException"/>을 던진다.</summary>
internal static class NumberText
{
    public static string Format(double value) => value.ToString(CultureInfo.CurrentCulture);

    public static double Parse(string text, string label) => Parse(text, label, NumberStyles.Float, "숫자를");

    public static int ParseInteger(string text, string label) => (int)Parse(text, label, NumberStyles.Integer, "정수를");

    private static double Parse(string text, string label, NumberStyles styles, string expected) =>
        double.TryParse(text, styles, CultureInfo.CurrentCulture, out var value) && Math.Abs(value) <= int.MaxValue
            ? value
            : throw new BusinessRuleException($"{label}: {expected} 입력하세요.");
}
