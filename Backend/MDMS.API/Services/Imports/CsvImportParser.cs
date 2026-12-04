using System.Text;

namespace MDMS.API.Services.Imports;

/// <summary>Parses comma-separated records with escaped quotes and quoted line breaks.</summary>
public sealed class CsvImportParser
{
    public IReadOnlyList<IReadOnlyList<string>> Parse(string content)
    {
        var rows = new List<IReadOnlyList<string>>();
        var columns = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var closedQuote = false;

        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < content.Length && content[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') { quoted = false; closedQuote = true; }
                else field.Append(c);
                continue;
            }

            if (closedQuote && c is not ',' and not '\r' and not '\n' and not ' ' and not '\t')
                throw new FormatException("A quoted CSV value has unexpected characters after its closing quote.");
            if (c == '"' && field.Length == 0 && !closedQuote) { quoted = true; continue; }
            if (c == ',' || c is '\r' or '\n')
            {
                columns.Add(field.ToString()); field.Clear(); closedQuote = false;
                if (c == ',') continue;
                if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                rows.Add(columns); columns = [];
                continue;
            }
            field.Append(c);
        }

        if (quoted) throw new FormatException("A quoted CSV value is not closed.");
        if (field.Length > 0 || columns.Count > 0 || (content.Length > 0 && content[^1] == ','))
        {
            columns.Add(field.ToString());
            rows.Add(columns);
        }
        return rows;
    }
}
