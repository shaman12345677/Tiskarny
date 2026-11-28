namespace Tiskarny.Models;

public sealed class Printer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool HasCustomName { get; set; }
    public string Host { get; set; } = "";
    public string? Location { get; set; }
    public string Community { get; set; } = "public";
    public int Port { get; set; } = 161;
    /// <summary>0 = automaticky, 1 = SNMPv1, 2 = SNMPv2c.</summary>
    public int SnmpVersion { get; set; }
    public int LastSnmpVersion { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Online { get; set; }
    public string Status { get; set; } = "unknown";
    public string Message { get; set; } = "Zatím nezkontrolováno.";
    public string? Model { get; set; }
    public string? Serial { get; set; }
    public string? Display { get; set; }
    public int? PageCount { get; set; }
    public int? PageCountMono { get; set; }
    public int? PageCountColor { get; set; }
    public string ProblemState { get; set; } = "";
    /// <summary>Aktivní fingerprinty už odeslaných / přečtených problémů (jeden klíč na řádek).</summary>
    public string NotifiedState { get; set; } = "";
    public DateTime? LastPollUtc { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime CreatedUtc { get; set; }

    public List<Supply> Supplies { get; set; } = [];
    public List<PrinterAlert> Alerts { get; set; } = [];
    public List<PageMonth> PageMonths { get; set; } = [];
}

public sealed class PageMonth
{
    public Guid Id { get; set; }
    public Guid PrinterId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public int? StartTotal { get; set; }
    public int? StartMono { get; set; }
    public int? StartColor { get; set; }
    public int? LastTotal { get; set; }
    public int? LastMono { get; set; }
    public int? LastColor { get; set; }
    public Printer? Printer { get; set; }
}

public sealed class Supply
{
    public Guid Id { get; set; }
    public Guid PrinterId { get; set; }
    public string SnmpIndex { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "other";
    public string Color { get; set; } = "other";
    public int? Level { get; set; }
    public int? MaxCapacity { get; set; }
    public int? Percent { get; set; }
    public Printer? Printer { get; set; }
}

public sealed class PushDevice
{
    public Guid Id { get; set; }
    public string Token { get; set; } = "";
    /// <summary>null = neznámé (zkusit production i sandbox); true = App Store/TestFlight; false = Xcode.</summary>
    public bool? Production { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
}

public sealed class PrinterAlert
{
    public Guid Id { get; set; }
    public Guid PrinterId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public string Severity { get; set; } = "info";
    public string Message { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public bool IsRead { get; set; }
    public bool Notified { get; set; }
    public Printer? Printer { get; set; }
}

public sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class ApiToken
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public string? Label { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? LastUsedUtc { get; set; }
}
