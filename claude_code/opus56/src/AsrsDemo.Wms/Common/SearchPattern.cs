namespace AsrsDemo.Wms.Common;

internal static class SearchPattern
{
    public const string Escape = "\\";

    /// <summary>입력한 글자를 그대로 포함하는지 찾는 LIKE 패턴. %와 _도 일반 글자로 취급한다.</summary>
    public static string Contains(string text) =>
        $"%{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
