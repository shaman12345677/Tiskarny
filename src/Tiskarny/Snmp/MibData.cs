namespace Tiskarny.Snmp;

public sealed record MibBinding(string Oid, MibData Data);

public abstract record MibData
{
    public sealed record Int(long Value) : MibData;
    public sealed record Text(string Value) : MibData;
    public sealed record Raw(byte[] Value) : MibData;
}

public static class Oids
{
    public const string SysDescr = "1.3.6.1.2.1.1.1.0";
    public const string SysName = "1.3.6.1.2.1.1.5.0";
    public const string HrPrinterStatus = "1.3.6.1.2.1.25.3.5.1.1";
    public const string HrPrinterError = "1.3.6.1.2.1.25.3.5.1.2";
    public const string HrDeviceDescr = "1.3.6.1.2.1.25.3.2.1.3";
    public const string PrinterName = "1.3.6.1.2.1.43.5.1.1.16";
    public const string Serial = "1.3.6.1.2.1.43.5.1.1.17";
    public const string Supplies = "1.3.6.1.2.1.43.11.1.1";
    public const string LifeCount = "1.3.6.1.2.1.43.10.2.1.4";
    public const string Console = "1.3.6.1.2.1.43.16.5.1.2";
    public const string Alerts = "1.3.6.1.2.1.43.18.1.1";
    /// <summary>Printer-MIB prtInputTable — zásobníky papíru (level/status).</summary>
    public const string Inputs = "1.3.6.1.2.1.43.8.2.1";
    public const string HrPrinterTable = "1.3.6.1.2.1.25.3.5";
    /// <summary>HP LaserJet: celkem / čb / barevně.</summary>
    public const string HpTotalPages = "1.3.6.1.4.1.11.2.3.9.4.2.1.4.1.2.5.0";
    public const string HpMonoPages = "1.3.6.1.4.1.11.2.3.9.4.2.1.4.1.2.6.0";
    public const string HpColorPages = "1.3.6.1.4.1.11.2.3.9.4.2.1.4.1.2.7.0";
}
