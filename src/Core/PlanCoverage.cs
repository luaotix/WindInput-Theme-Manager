using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Wtm.Core;

public sealed partial class ThemePlans
{
    // Day zero is Monday. An overnight window is one interval on its starting
    // day, with an end past 1440. The same intervals drive matching and the map.
    private sealed class Window
    {
        private static int Day(string date,int fallback) => date.Length==0 ? fallback :
            (int)(DateTime.ParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture).Ticks/TimeSpan.TicksPerDay);
        private static int Minute(string time) =>
            int.Parse(time.Substring(0,2),CultureInfo.InvariantCulture)*60+int.Parse(time.Substring(3),CultureInfo.InvariantCulture);
        internal readonly int First,Last,Start,End;
        private readonly string _days;
        internal Window(Row rule)
        {
            First=Day(S(rule,"from"),0);
            Last=Day(S(rule,"to"),MaxDay);
            _days=S(rule,"days");
            Start=S(rule,"start")==""?0:Minute(S(rule,"start"));
            End=S(rule,"end")==""?1440:Minute(S(rule,"end"));
            if(End<=Start) End+=1440;
        }
        internal bool Active(int day) => day>=First && day<=Last && _days.IndexOf((char)('1'+day%7))>=0;
        internal int Offset(int minute) => minute+1440<End ? 1 : 0;
        internal bool Matches(DateTime at)
        {
            int minute=at.Hour*60+at.Minute, offset=Offset(minute);
            minute+=offset*1440;
            return minute>=Start && minute<End && Active((int)(at.Ticks/TimeSpan.TicksPerDay)-offset);
        }
        internal bool Expired(DateTime now)
        {
            for(int day=Last;day>=Math.Max(First,Last-6);day--)
                if(Active(day)) return (day*1440L+End)<=now.Ticks/TimeSpan.TicksPerMinute;
            return false;
        }
    }

    private static readonly int MaxDay=(int)(DateTime.MaxValue.Ticks/TimeSpan.TicksPerDay);
    private static DateTime PeriodClock(Row owner,int number,DateTime at)
    {
        if(number==0)return at;
        var window=new Window(Rules(owner)[number-1]);
        return at.AddDays(-window.Offset(at.Hour*60+at.Minute));
    }

    // Sweep minute boundaries only. Endpoints belong to the next segment.
    private static void Sweep(Window[] windows,int day,Action<int,int,SortedSet<int>> visit)
    {
        var events=new List<(int time,int rule)>();
        for(int i=0;i<windows.Length;i++)
        {
            var w=windows[i];
            if(w.End>1440 && w.Active(day-1))
            {
                events.Add((0,i+1));events.Add((w.End-1440,-i-1));
            }
            if(w.Active(day))
            {
                events.Add((w.Start,i+1));events.Add((Math.Min(1440,w.End),-i-1));
            }
        }
        events.Sort();
        var active=new SortedSet<int>();
        int start=0;
        foreach(var (time,rule) in events)
        {
            if(time>start) visit(start,time,active);
            if(rule<0) active.Remove(-rule);else active.Add(rule);
            start=time;
        }
        if(start<1440) visit(start,1440,active);
    }

    internal static Row Coverage(Row plan,DateTime at,DateTime now)
    {
        var windows=Rules(plan).Select(r=>new Window(r)).ToArray();
        var won=new bool[windows.Length+1];
        var blocked=won.Select(_=>new SortedSet<int>()).ToArray();
        // Between date boundaries the weekday pattern repeats exactly. Include
        // the following day as a boundary for spillover from the previous night.
        var cuts=new SortedSet<int>{0,MaxDay+1};
        foreach(var w in windows)
            foreach(int d in new[]{w.First,w.Last+1})
            {
                cuts.Add(d);
                if(w.End>1440 && d<=MaxDay) cuts.Add(d+1);
            }
        var bounds=cuts.ToArray();
        for(int i=1;i<bounds.Length;i++)
            for(int day=bounds[i-1];day<Math.Min(bounds[i],bounds[i-1]+7);day++)
                Sweep(windows,day,(_,_,active)=>{
                    int winner=active.Count==0?0:active.Min;
                    won[winner]=true;
                    foreach(int n in active) if(n!=winner) blocked[n].Add(winner);
                });

        bool backup=Field(plan,"fallback") is not (null or "");
        var notices=new List<Row>();
        void Warn(int n,string message) => notices.Add(new Row{["number"]=n,["message"]=message});
        for(int n=1;n<=windows.Length;n++)
        {
            string preceding="条件 "+string.Join("、",blocked[n]);
            if(!won[n] && blocked[n].Count==0) Warn(n,"日期范围内没有所选星期");
            else if(windows[n-1].Expired(now)) Warn(n,"已过期");
            else if(!won[n]) Warn(n,"完全被"+preceding+"覆盖，无法命中");
            else if(blocked[n].Count>0) Warn(n,"部分时段由"+preceding+"优先执行");
        }
        if(backup && !won[0]) Warn(0,"所有时段均已覆盖，备用目标不会执行");
        int today=(int)(at.Ticks/TimeSpan.TicksPerDay),monday=today-today%7;
        var week=new List<Row>();
        int free=0,overlap=0;
        for(int d=monday;d<=Math.Min(MaxDay,monday+6);d++)
        {
            var parts=new List<Row>();
            Sweep(windows,d,(start,end,active)=>{
                if(active.Count==0) free+=end-start;
                if(active.Count>1) overlap+=end-start;
                parts.Add(new Row{["start"]=start,["end"]=end,["matches"]=active.ToArray()});
            });
            week.Add(new Row {
                ["date"]=new DateTime(d*TimeSpan.TicksPerDay).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                ["parts"]=parts
            });
        }
        return new Row{["week"]=week,["free"]=free,["overlap"]=overlap,["backup"]=backup,["notices"]=notices};
    }
}
