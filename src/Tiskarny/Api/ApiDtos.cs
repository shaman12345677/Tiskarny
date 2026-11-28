namespace Tiskarny.Api;

public sealed record LoginRequest(string? Password);

public sealed record RegisterDeviceRequest(string? Token, bool? Production = null);

public sealed record LoginResponse(string Token, DateTime ExpiresUtc, string AppVersion);

public sealed record SummaryDto(
    int Errors,
    int Warnings,
    int Offline,
    int Paused,
    int Total,
    string IntervalText,
    string AppVersion);

public sealed record PrinterListItemDto(
    Guid Id,
    string Name,
    string Host,
    string? Location,
    string Status,
    string StatusLabel,
    string Message,
    bool Online,
    bool Enabled,
    DateTime? LastPollUtc,
    int? LowestTonerPercent,
    string? Model = null,
    string? Display = null,
    IReadOnlyList<SupplyDto>? Supplies = null,
    int? PageCount = null,
    int? PageCountMono = null,
    int? PageCountColor = null,
    string? LifetimeText = null,
    string? ThisMonthText = null);

public sealed record SupplyDto(
    string Name,
    string Kind,
    string Color,
    int? Percent);

public sealed record AlertDto(
    Guid Id,
    Guid PrinterId,
    string PrinterName,
    string Severity,
    string Message,
    DateTime CreatedUtc,
    bool IsRead);

public sealed record PrinterDetailDto(
    Guid Id,
    string Name,
    string Host,
    string? Location,
    string Status,
    string StatusLabel,
    string Message,
    bool Online,
    bool Enabled,
    string? Model,
    string? Serial,
    string? Display,
    int? PageCount,
    int? PageCountMono,
    int? PageCountColor,
    DateTime? LastPollUtc,
    DateTime? LastSuccessUtc,
    IReadOnlyList<SupplyDto> Supplies,
    IReadOnlyList<AlertDto> RecentAlerts);
