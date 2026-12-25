namespace QuantTrading.TradingCalendar;

public static class TaifexHolidayCalendarExtensions
{
    public static DateOnly GetPreviousTradingDay(this TaifexHolidayCalendar calendar, DateOnly from)
    {
        var cursor = from.AddDays(-1);
        while (!calendar.IsTradingDay(cursor))
        {
            cursor = cursor.AddDays(-1);
        }

        return cursor;
    }

    public static DateOnly AddTradingDays(this TaifexHolidayCalendar calendar, DateOnly from, int tradingDayDelta)
    {
        if (tradingDayDelta == 0)
        {
            return from;
        }

        var cursor = from;
        var step = tradingDayDelta > 0 ? 1 : -1;
        var remaining = Math.Abs(tradingDayDelta);
        while (remaining > 0)
        {
            cursor = cursor.AddDays(step);
            if (calendar.IsTradingDay(cursor))
            {
                remaining--;
            }
        }

        return cursor;
    }
}