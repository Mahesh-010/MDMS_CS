namespace MDMS.API.Services.Imports;

public sealed record CustomerImportRow(int RowNumber, string FullName, string Email, IReadOnlyList<string> Errors);
public sealed record CustomerImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<CustomerImportRow> Rows);

public sealed record MeterImportRow(
    int RowNumber, string SerialNumber, string OwnerEmail, string Address, string TariffCategory,
    string InstalledOn, string Status, IReadOnlyList<string> Errors);
public sealed record MeterImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<MeterImportRow> Rows);

public sealed record ImportOperationResult<T>(int StatusCode, T? Body, string? Message = null);
