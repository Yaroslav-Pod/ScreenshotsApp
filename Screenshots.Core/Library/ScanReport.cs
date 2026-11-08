namespace Screenshots.Core.Library;

/// <summary>How many screenshots a scan found new, changed and gone.</summary>
public sealed record ScanReport(int Added, int Changed, int Removed);
