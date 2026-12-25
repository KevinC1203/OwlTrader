namespace QuantTrading.DataEngine.Tests;

using QuantTrading.DataEngine;

public sealed class TaipeiBarBucketMathSessionCloseTests
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    [Theory]
    [InlineData(13, 45, "regular", 5, 13, 40)]
    [InlineData(13, 45, "regular", 15, 13, 30)]
    [InlineData(13, 45, "regular", 30, 13, 15)]
    [InlineData(13, 45, "regular", 60, 12, 45)]
    [InlineData(5, 0, "afterhours", 5, 4, 55)]
    [InlineData(5, 0, "afterhours", 15, 4, 45)]
    [InlineData(5, 0, "afterhours", 30, 4, 30)]
    [InlineData(5, 0, "afterhours", 60, 4, 0)]
    public void REQ_SymbolSettings_AC23_BucketMath_FoldsCloseMinuteIntoPriorBucket(
        int hour,
        int minute,
        string session,
        int intervalMinutes,
        int expectedHour,
        int expectedMinute)
    {
        var day = hour < 8 ? 3 : 2;
        var ns = TaipeiLocalNs(2026, 6, day, hour, minute);
        Assert.True(
            TaipeiBarBucketMath.TryResolveBucketStartNs(ns, intervalMinutes, session, null, out var bucketStartNs, out _));
        var start = TimeZoneInfo.ConvertTimeFromUtc(
            DateTimeOffset.FromUnixTimeMilliseconds(bucketStartNs / 1_000_000L).UtcDateTime,
            Taipei);
        Assert.Equal(expectedHour, start.Hour);
        Assert.Equal(expectedMinute, start.Minute);
    }

  private static long TaipeiLocalNs(int y, int m, int d, int hour, int minute)
  {
    var local = new DateTime(y, m, d, hour, minute, 0, DateTimeKind.Unspecified);
    var utc = TimeZoneInfo.ConvertTimeToUtc(local, Taipei);
    return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
  }
}