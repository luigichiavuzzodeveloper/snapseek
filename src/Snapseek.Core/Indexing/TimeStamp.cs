namespace Snapseek.Core.Indexing;

/// <summary>Modification times are stored as unsigned seconds since 1970-01-01 UTC (4 bytes, valid until 2106).</summary>
public static class TimeStamp
{
    private static readonly long EpochTicks = DateTime.UnixEpoch.Ticks;

    public static uint FromDateTime(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
        var seconds = (utc.Ticks - EpochTicks) / TimeSpan.TicksPerSecond;
        return (uint)Math.Clamp(seconds, 0, uint.MaxValue);
    }

    public static uint FromDateTimeOffset(DateTimeOffset value) => FromDateTime(value.UtcDateTime);

    public static DateTime ToDateTime(uint stamp) =>
        new(EpochTicks + (stamp * TimeSpan.TicksPerSecond), DateTimeKind.Utc);
}
