using System.ComponentModel.DataAnnotations;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Services.Imports;

public sealed class CustomerCsvImportValidator(CsvImportParser parser, MdmsDbContext db)
{
    public async Task<IReadOnlyList<CustomerImportRow>> ValidateAsync(string content, CancellationToken ct)
    {
        var parsed = parser.Parse(content).Where(row => row.Any(value => !string.IsNullOrWhiteSpace(value))).ToArray();
        if (parsed.Length < 2 || parsed.Length > 1001) throw new FormatException("The CSV needs a header and 1 to 1000 customer rows.");
        var headers = parsed[0].Select(value => value.Trim()).ToArray();
        var nameColumn = Array.FindIndex(headers, value => value.Equals("FullName", StringComparison.OrdinalIgnoreCase));
        var emailColumn = Array.FindIndex(headers, value => value.Equals("Email", StringComparison.OrdinalIgnoreCase));
        if (nameColumn < 0 || emailColumn < 0 || nameColumn == emailColumn)
            throw new FormatException("Include distinct FullName and Email columns in the header.");

        var rows = new List<CustomerImportRow>(parsed.Length - 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < parsed.Length; index++)
        {
            var values = parsed[index];
            var errors = new List<string>();
            if (values.Count <= Math.Max(nameColumn, emailColumn))
            {
                rows.Add(new CustomerImportRow(index + 1, "", "", ["The row is malformed or has missing columns."]));
                continue;
            }
            var fullName = values[nameColumn].Trim();
            var email = values[emailColumn].Trim().ToLowerInvariant();
            if (fullName.Length is < 2 or > 160) errors.Add("FullName must contain 2 to 160 characters.");
            if (email.Length > 320 || !new EmailAddressAttribute().IsValid(email)) errors.Add("Email must be a valid address of at most 320 characters.");
            if (email.Length > 0 && !seen.Add(email)) errors.Add("Email is duplicated in this file.");
            rows.Add(new CustomerImportRow(index + 1, fullName, email, errors));
        }

        var candidates = rows.Where(row => row.Email.Length > 0).Select(row => row.Email).Distinct().ToArray();
        var existing = (await db.Users.AsNoTracking().Where(user => candidates.Contains(user.Email.ToLower())).Select(user => user.Email).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return rows.Select(row => existing.Contains(row.Email)
            ? row with { Errors = row.Errors.Append("An account with this email already exists.").ToArray() }
            : row).ToArray();
    }
}
