namespace MDMS.Application.Common;

public static class CsvWriter
{
    public static string Cell(string? value)
    {
        value ??= "";
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    public static string Row(params string?[] cells) => string.Join(",", cells.Select(Cell));
}
