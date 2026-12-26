using System;
using System.Globalization;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

// Keep the original period object for the v1 choice signature. A custom
// anchor sets the phase in both directions, independent of the local time.
internal sealed class PlanPeriod(Row document)
{
    internal Row Document { get; } = document;
    internal string Unit { get; } = Json.GetString(document, "unit") ?? "";
    internal string Slot { get; } = Json.GetString(document, "slot") ?? "";
    private readonly long? _days = Json.GetLong(document, "days");
    internal int Days => Unit == "custom" ? (int)_days!.Value : (int)(_days ?? 1);

    internal DateTime Start(DateTime at)
    {
        var day = at.Date;
        switch (Unit)
        {
            case "day": return day;
            case "week": return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            case "month": return day.AddDays(1 - day.Day);
            case "custom":
                var anchor = DateTime.ParseExact(Json.GetString(Document, "anchor") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture);
                int offset = (((day - anchor).Days % Days) + Days) % Days;
                return day.Ticks < offset * TimeSpan.TicksPerDay ? DateTime.MinValue : day.AddDays(-offset);
            default: throw new ArgumentException("切换周期无效。");
        }
    }

    internal DateTime Sample(DateTime at, int index)
    {
        if (index == 0) return at;
        var start = Start(at);
        return Unit == "month" ? start.AddMonths(index) : start.AddDays((Unit == "week" ? 7 : Days) * index);
    }

    internal string Stamp(DateTime clock) => Start(clock).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    // Existing profiles compare this exact JSON, including field order and nulls.
    internal string SelectionKey(ThemePlan target)
    {
        target.Document.TryGetValue("tags", out var tags);
        target.Document.TryGetValue("draw", out var draw);
        return Json.Serialize(new object?[] { Document, target.Id, target.Source.RoundKey, target.Mode, tags, draw });
    }
}
