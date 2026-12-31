using System.Globalization;
using System.Text;

namespace AsrsDemo.Wms.Stock;

public static class StockCsvWriter
{
    private static readonly string[] Header =
        ["LPN", "품목코드", "품명", "ABC", "로트", "수량", "중량(kg)", "입고일시", "유통기한", "경과일", "로케이션", "보류"];

    /// <summary>엑셀에서 한글이 깨지지 않도록 BOM이 있는 UTF-8로 저장한다. 입고일시는 PC의 현지 시간이다.</summary>
    public static async Task WriteAsync(string path, IEnumerable<StockRow> rows, CancellationToken ct = default)
    {
        var csv = new StringBuilder();
        AppendLine(csv, Header);
        foreach (var row in rows)
        {
            AppendLine(csv,
            [
                row.Lpn, row.ItemCode, row.ItemName, row.AbcClass.ToString(), row.LotNo,
                row.Qty.ToString(CultureInfo.InvariantCulture),
                row.Weight.ToString("0.##", CultureInfo.InvariantCulture),
                row.InboundAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                row.ExpireDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                row.AgeDays.ToString(CultureInfo.InvariantCulture),
                row.LocationCode,
                row.HoldFlag ? "Y" : "N",
            ]);
        }

        await File.WriteAllTextAsync(path, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
    }

    private static void AppendLine(StringBuilder csv, IEnumerable<string> values) =>
        csv.AppendJoin(',', values.Select(Escape)).Append("\r\n");

    private static string Escape(string value) =>
        value.AsSpan().ContainsAny(",\"\r\n") ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
