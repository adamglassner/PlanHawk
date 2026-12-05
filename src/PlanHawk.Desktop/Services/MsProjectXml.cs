using System.IO;
using System.Globalization;
using System.Xml.Linq;
using PlanHawk.Models;

namespace PlanHawk.Services;

/// <summary>
/// Microsoft Project XML (MSPDI), the format Project uses to share plans with other apps (File > Save As > XML).
/// Reads tasks, outline, durations, % complete, notes, links (with lag), resources and assignments, and the
/// calendar's working days and exceptions. Writes the same back out so Project can open PlanHawk plans.
/// </summary>
public static class MsProjectXml
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/project";

    public sealed record ImportResult(Project Project, int ConvertedLinks, int SkippedLinks);

    private static string? Val(XElement e, string name) => e.Element(Ns + name)?.Value ?? e.Element(name)?.Value;

    private static IEnumerable<XElement> All(XElement e, string name) => e.Elements(Ns + name).Concat(e.Elements(name));

    private static XElement? One(XElement e, string name) => e.Element(Ns + name) ?? e.Element(name);

    /// <summary>"PT40H0M0S" → working days (8-hour days).</summary>
    private static int DurationDays(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        try
        {
            var span = System.Xml.XmlConvert.ToTimeSpan(text);
            return (int)Math.Round(span.TotalHours / 8.0);
        }
        catch { return 0; }
    }

    private static DateTime? Date(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public static ImportResult Import(string path)
    {
        var doc = XDocument.Load(path);
        var root = doc.Root ?? throw new FormatException("The file is empty.");
        if (root.Name.LocalName != "Project") throw new FormatException("This isn't a Microsoft Project XML file.");

        string name = Val(root, "Title") is { Length: > 0 } title ? title : Val(root, "Name") is { Length: > 0 } n ? Path.GetFileNameWithoutExtension(n) : Path.GetFileNameWithoutExtension(path);
        var p = new Project
        {
            Name = name,
            Color = ProjectStore.NextColor(),
            StartDate = Date(Val(root, "StartDate"))?.Date ?? DateTime.Today,
            Manager = Val(root, "Manager") ?? "",
            Category = Val(root, "Category") ?? "Imported",
        };

        // Calendar: the project's base calendar (working weekdays and exceptions).
        var calUid = Val(root, "CalendarUID");
        var calendars = One(root, "Calendars");
        var cal = calendars == null ? null : All(calendars, "Calendar").FirstOrDefault(c => Val(c, "UID") == calUid) ?? All(calendars, "Calendar").FirstOrDefault(c => Val(c, "IsBaseCalendar") == "1");
        if (cal != null)
        {
            var days = (bool[])p.Calendar.WorkingDays.Clone();
            var weekDays = One(cal, "WeekDays");
            if (weekDays != null)
                foreach (var wd in All(weekDays, "WeekDay"))
                {
                    if (!int.TryParse(Val(wd, "DayType"), out int type)) continue;
                    bool working = Val(wd, "DayWorking") == "1";
                    if (type >= 1 && type <= 7) days[(type + 5) % 7] = working; // Project: 1 = Sunday
                    else if (type == 0 && One(wd, "TimePeriod") is { } period && Date(Val(period, "FromDate")) is { } from && Date(Val(period, "ToDate")) is { } to && !working)
                        p.Calendar.Holidays.Add(new Holiday(from.Date, to.Date, "Day off"));
                }
            p.Calendar.SetWorkingDays(days);
            var exceptions = One(cal, "Exceptions");
            if (exceptions != null)
                foreach (var ex in All(exceptions, "Exception"))
                    if (Val(ex, "DayWorking") != "1" && One(ex, "TimePeriod") is { } tp && Date(Val(tp, "FromDate")) is { } f && Date(Val(tp, "ToDate")) is { } t)
                        p.Calendar.Holidays.Add(new Holiday(f.Date, t.Date, Val(ex, "Name") is { Length: > 0 } en ? en : "Day off"));
        }

        // Tasks (ID 0 / outline level 0 is Project's own summary row: skipped).
        var tasks = One(root, "Tasks") is { } ts ? All(ts, "Task").ToList() : [];
        var byUid = new Dictionary<string, ProjectTask>();
        var linkSource = new List<(ProjectTask Task, XElement Element)>();
        foreach (var x in tasks)
        {
            int level = int.TryParse(Val(x, "OutlineLevel"), out int l) ? l : 1;
            if (level <= 0 || Val(x, "IsNull") == "1") continue;
            var t = new ProjectTask
            {
                Name = Val(x, "Name") is { Length: > 0 } tn ? tn : "Untitled task",
                Level = level - 1,
                // Summary rows take their dates and % from the tasks under them.
                Duration = Val(x, "Milestone") == "1" || Val(x, "Summary") == "1" ? 0 : Math.Max(0, DurationDays(Val(x, "Duration"))),
                Progress = Val(x, "Summary") == "1" ? 0 : double.TryParse(Val(x, "PercentComplete"), NumberStyles.Any, CultureInfo.InvariantCulture, out double pc) ? Math.Clamp(pc, 0, 100) : 0,
                Notes = Val(x, "Notes") ?? "",
                BaselineStart = One(x, "Baseline") is { } b ? Date(Val(b, "Start"))?.Date : null,
                BaselineFinish = One(x, "Baseline") is { } b2 ? Date(Val(b2, "Finish"))?.Date : null,
            };
            if (Val(x, "Milestone") != "1" && t.Duration == 0 && Val(x, "Summary") != "1") t.Duration = 1;
            p.Tasks.Add(t);
            if (Val(x, "UID") is { } uid) byUid[uid] = t;
            linkSource.Add((t, x));
        }
        if (p.Tasks.Count == 0) throw new FormatException("There are no tasks in this file.");
        // Fix any skipped outline levels so the outline is valid.
        for (int i = 0; i < p.Tasks.Count; i++) p.Tasks[i].Level = Math.Min(p.Tasks[i].Level, i == 0 ? 0 : p.Tasks[i - 1].Level + 1);
        p.Schedule(); // assigns IDs

        int converted = 0, skipped = 0;
        foreach (var (task, x) in linkSource)
        {
            var links = new List<Link>();
            foreach (var pl in All(x, "PredecessorLink"))
            {
                if (Val(pl, "PredecessorUID") is not { } pu || !byUid.TryGetValue(pu, out var pred)) { skipped++; continue; }
                int type = int.TryParse(Val(pl, "Type"), out int ty) ? ty : 1; // 0 FF, 1 FS, 2 SF, 3 SS
                int lag = int.TryParse(Val(pl, "LinkLag"), out int lagTenths) ? (int)Math.Round(lagTenths / 4800.0) : 0; // tenths of a minute, 8h days
                if (type is 0 or 2) converted++;
                var link = new Link(pred.Id, type == 3 ? LinkType.SS : LinkType.FS, lag);
                if (!links.Any(k => k.PredecessorId == link.PredecessorId)) links.Add(link);
            }
            if (p.CheckLinks(task, links) == null) task.Predecessors = links.ToArray();
            else skipped += links.Count;
        }

        // Resources and assignments.
        var names = new Dictionary<string, string>();
        if (One(root, "Resources") is { } rs)
            foreach (var r in All(rs, "Resource"))
                if (Val(r, "UID") is { } ru && Val(r, "Name") is { Length: > 0 } rn) { names[ru] = rn; p.ResourcePool.Add(rn); }
        if (One(root, "Assignments") is { } asg)
            foreach (var a in All(asg, "Assignment"))
                if (Val(a, "TaskUID") is { } tu && byUid.TryGetValue(tu, out var at) && Val(a, "ResourceUID") is { } ru && names.TryGetValue(ru, out var rn))
                    if (!at.Resources.Contains(rn)) at.Resources = [.. at.Resources, rn];

        foreach (var t in p.Tasks) t.OnTimeline = t.IsMilestone || (t.Level == 0 && t.IsSummary);
        p.Schedule();
        return new ImportResult(p, converted, skipped);
    }

    private static string D(DateTime d, int hour) => d.Date.AddHours(hour).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

    public static void Export(Project p, string path)
    {
        var x = new XElement(Ns + "Project",
            new XElement(Ns + "SaveVersion", 14),
            new XElement(Ns + "Name", Path.GetFileName(path)),
            new XElement(Ns + "Title", p.Name),
            new XElement(Ns + "Manager", p.Manager),
            new XElement(Ns + "Category", p.Category),
            new XElement(Ns + "ScheduleFromStart", 1),
            new XElement(Ns + "StartDate", D(p.StartDate, 8)),
            new XElement(Ns + "FinishDate", D(p.FinishDate, 17)),
            new XElement(Ns + "CalendarUID", 1),
            new XElement(Ns + "MinutesPerDay", 480),
            new XElement(Ns + "MinutesPerWeek", 480 * p.Calendar.WorkingDays.Count(w => w)),
            new XElement(Ns + "DaysPerMonth", 20),
            new XElement(Ns + "Calendars", new XElement(Ns + "Calendar",
                new XElement(Ns + "UID", 1), new XElement(Ns + "Name", "Standard"), new XElement(Ns + "IsBaseCalendar", 1),
                new XElement(Ns + "WeekDays", Enumerable.Range(1, 7).Select(type =>
                {
                    bool working = p.Calendar.WorkingDays[(type + 5) % 7];
                    var wd = new XElement(Ns + "WeekDay", new XElement(Ns + "DayType", type), new XElement(Ns + "DayWorking", working ? 1 : 0));
                    if (working)
                        wd.Add(new XElement(Ns + "WorkingTimes",
                            new XElement(Ns + "WorkingTime", new XElement(Ns + "FromTime", "08:00:00"), new XElement(Ns + "ToTime", "12:00:00")),
                            new XElement(Ns + "WorkingTime", new XElement(Ns + "FromTime", "13:00:00"), new XElement(Ns + "ToTime", "17:00:00"))));
                    return wd;
                })),
                new XElement(Ns + "Exceptions", p.Calendar.Holidays.Select(h => new XElement(Ns + "Exception",
                    new XElement(Ns + "EnteredByOccurrences", 0),
                    new XElement(Ns + "TimePeriod", new XElement(Ns + "FromDate", D(h.Start, 0)), new XElement(Ns + "ToDate", D(h.End, 23))),
                    new XElement(Ns + "Occurrences", 1), new XElement(Ns + "Name", h.Name), new XElement(Ns + "Type", 1), new XElement(Ns + "DayWorking", 0)))))),
            new XElement(Ns + "Tasks", p.Tasks.Select(t => new XElement(Ns + "Task",
                new XElement(Ns + "UID", t.Id),
                new XElement(Ns + "ID", t.Id),
                new XElement(Ns + "Name", t.Name),
                new XElement(Ns + "Manual", 0),
                new XElement(Ns + "OutlineLevel", t.Level + 1),
                new XElement(Ns + "Start", D(t.Start, t.IsMilestone ? 17 : 8)),
                new XElement(Ns + "Finish", D(t.Finish, 17)),
                new XElement(Ns + "Duration", $"PT{t.WorkDays * 8}H0M0S"),
                new XElement(Ns + "DurationFormat", 7),
                new XElement(Ns + "Milestone", t.IsMilestone ? 1 : 0),
                new XElement(Ns + "Summary", t.IsSummary ? 1 : 0),
                new XElement(Ns + "PercentComplete", (int)Math.Round(t.PercentComplete)),
                new XElement(Ns + "Notes", t.Notes),
                t.Predecessors.Select(l => new XElement(Ns + "PredecessorLink",
                    new XElement(Ns + "PredecessorUID", l.PredecessorId),
                    new XElement(Ns + "Type", l.Type == LinkType.SS ? 3 : 1),
                    new XElement(Ns + "LinkLag", l.Lag * 4800),
                    new XElement(Ns + "LagFormat", 7))),
                t.BaselineFinish is { } bf && t.BaselineStart is { } bs
                    ? new XElement(Ns + "Baseline", new XElement(Ns + "Number", 0), new XElement(Ns + "Start", D(bs, 8)), new XElement(Ns + "Finish", D(bf, 17)))
                    : null))),
            new XElement(Ns + "Resources", p.ResourceNames.Select((r, i) => new XElement(Ns + "Resource",
                new XElement(Ns + "UID", i + 1), new XElement(Ns + "ID", i + 1), new XElement(Ns + "Name", r), new XElement(Ns + "Type", 1)))),
            new XElement(Ns + "Assignments", p.Leaves.SelectMany(t => t.Resources.Select(r => (t, r))).Select((a, i) => new XElement(Ns + "Assignment",
                new XElement(Ns + "UID", i + 1),
                new XElement(Ns + "TaskUID", a.t.Id),
                new XElement(Ns + "ResourceUID", Array.FindIndex(p.ResourceNames, n => n.Equals(a.r, StringComparison.CurrentCultureIgnoreCase)) + 1),
                new XElement(Ns + "Units", 1)))));
        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), x).Save(path);
    }
}
