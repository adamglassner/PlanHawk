using System.IO;
using System.Text.Json;
using PlanHawk.Models;

namespace PlanHawk.Services;

/// <summary>
/// Every project, saved to projects.json in the PlanHawk data folder (%AppData%\PlanHawk). Every change saves right
/// away, and the previous file is kept as projects.json.bak. The first time PlanHawk runs it creates three example
/// projects.
/// </summary>
public static class ProjectStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static List<Project> Projects { get; private set; } = [];

    /// <summary>Raised after anything in any project changes.</summary>
    public static event EventHandler? Changed;

    public static string FilePath => Path.Combine(AppSettings.Root, "projects.json");

    public static IEnumerable<ProjectTask> AllTasks => Projects.SelectMany(p => p.Tasks);
    public static IEnumerable<ProjectTask> AllLeaves => Projects.SelectMany(p => p.Leaves);

    /// <summary>Colors offered for projects (the first unused one is picked for new projects).</summary>
    public static readonly string[] Palette =
        ["#2BB59E", "#F2A93B", "#7C5CFF", "#3D8BFD", "#E5684B", "#D94F9C", "#4CAF50", "#00A3C4", "#8D6E63", "#607D8B"];

    public static void Load()
    {
        LoadTemplates();
        Projects = TryRead(FilePath) ?? TryRead(FilePath + ".bak") ?? [];
        if (Projects.Count == 0)
        {
            Projects = StarterProjects.Create();
            SaveNow();
        }
    }

    // ----- File format -----

    private sealed class StoreFile
    {
        public int Version { get; set; } = 1;
        public List<ProjectDto> Projects { get; set; } = [];
    }

    internal sealed class ProjectDto
    {
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#2BB59E";
        public string Category { get; set; } = "";
        public string Manager { get; set; } = "";
        public string Description { get; set; } = "";
        public string Start { get; set; } = "";
        public string WorkingDays { get; set; } = "1111100";
        public List<HolidayDto> Holidays { get; set; } = [];
        public List<string> ResourcePool { get; set; } = [];
        public List<TaskDto> Tasks { get; set; } = [];
    }

    internal sealed class HolidayDto
    {
        public string Start { get; set; } = "";
        public string End { get; set; } = "";
        public string Name { get; set; } = "";
    }

    internal sealed class TaskDto
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public int Duration { get; set; }
        /// <summary>Like the Predecessors column: "3, 6SS+2d".</summary>
        public string Predecessors { get; set; } = "";
        public List<string> Resources { get; set; } = [];
        public string Notes { get; set; } = "";
        public double Progress { get; set; }
        public bool OnTimeline { get; set; }
        public int LevelingDelay { get; set; }
        public string? BaselineStart { get; set; }
        public string? BaselineFinish { get; set; }
    }

    private static DateTime? ParseDate(string? text) =>
        DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : null;

    private static List<Project>? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var data = JsonSerializer.Deserialize<StoreFile>(File.ReadAllText(path));
            if (data == null) return null;
            return data.Projects.Select(FromDto).ToList();
        }
        catch
        {
            return null; // damaged file: fall back to the backup
        }
    }

    internal static Project FromDto(ProjectDto d)
    {
        var start = DateTime.TryParse(d.Start, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var s) ? s : DateTime.Today;
        var p = new Project
        {
            Name = d.Name.Length == 0 ? "Untitled project" : d.Name,
            Color = d.Color,
            Category = d.Category,
            Manager = d.Manager,
            Description = d.Description,
            StartDate = start.Date,
        };
        p.Calendar.WorkingDaysCode = d.WorkingDays;
        foreach (var h in d.Holidays)
            if (ParseDate(h.Start) is { } hs) p.Calendar.Holidays.Add(new Holiday(hs, ParseDate(h.End) is { } he && he >= hs ? he : hs, h.Name));
        p.ResourcePool.AddRange(d.ResourcePool.Where(r => r.Trim().Length > 0).Select(r => r.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase));
        int prevLevel = -1;
        foreach (var t in d.Tasks)
        {
            int level = Math.Clamp(t.Level, 0, prevLevel + 1); // no skipped outline levels
            prevLevel = level;
            p.Tasks.Add(new ProjectTask
            {
                Name = t.Name.Length == 0 ? "Untitled task" : t.Name,
                Level = level,
                Duration = Math.Clamp(t.Duration, 0, 9999),
                Predecessors = Link.ParseList(t.Predecessors, out var links) == null ? links : [],
                Resources = t.Resources.Where(r => r.Trim().Length > 0).Select(r => r.Trim()).ToArray(),
                Notes = t.Notes,
                Progress = Math.Clamp(t.Progress, 0, 100),
                OnTimeline = t.OnTimeline,
                LevelingDelay = Math.Clamp(t.LevelingDelay, 0, 5000),
                BaselineStart = ParseDate(t.BaselineStart),
                BaselineFinish = ParseDate(t.BaselineFinish),
            });
        }
        if (p.Tasks.Count == 0) p.Tasks.Add(new ProjectTask { Name = "First task", Duration = 1 });
        return p.Schedule();
    }

    internal static ProjectDto ToDto(Project p) => new()
    {
        Name = p.Name,
        Color = p.Color,
        Category = p.Category,
        Manager = p.Manager,
        Description = p.Description,
        Start = p.StartDate.ToString("yyyy-MM-dd"),
        WorkingDays = p.Calendar.WorkingDaysCode,
        Holidays = p.Calendar.Holidays.Select(h => new HolidayDto { Start = h.Start.ToString("yyyy-MM-dd"), End = h.End.ToString("yyyy-MM-dd"), Name = h.Name }).ToList(),
        ResourcePool = p.ResourcePool.ToList(),
        Tasks = p.Tasks.Select(t => new TaskDto
        {
            Name = t.Name,
            Level = t.Level,
            Duration = t.Duration,
            Predecessors = string.Join(", ", t.Predecessors.Select(l => l.Code)),
            Resources = t.Resources.ToList(),
            Notes = t.Notes,
            Progress = t.Progress,
            OnTimeline = t.OnTimeline,
            LevelingDelay = t.LevelingDelay,
            BaselineStart = t.BaselineStart?.ToString("yyyy-MM-dd"),
            BaselineFinish = t.BaselineFinish?.ToString("yyyy-MM-dd"),
        }).ToList(),
    };

    public static void SaveNow()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Root);
            string json = JsonSerializer.Serialize(new StoreFile { Projects = Projects.Select(ToDto).ToList() }, Json);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, FilePath);
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't save your projects: " + ex.Message);
        }
    }

    /// <summary>Reschedules a project after a change, saves everything and tells the views.</summary>
    public static void Commit(Project? project = null)
    {
        project?.Schedule();
        SaveNow();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Reads projects.json back from disk (self-test: proves changes were really saved).</summary>
    public static List<Project> ReadBack() => TryRead(FilePath) ?? [];

    // ----- Templates -----

    private static string TemplatesPath => Path.Combine(AppSettings.Root, "templates.json");

    /// <summary>Templates saved with "Save as template" (built-in ones come from <see cref="Template.BuiltIn"/>).</summary>
    public static List<Template> MyTemplates { get; private set; } = [];

    public static IEnumerable<Template> AllTemplates => Template.BuiltIn.Concat(MyTemplates);

    public static void LoadTemplates()
    {
        try
        {
            MyTemplates = File.Exists(TemplatesPath)
                ? (JsonSerializer.Deserialize<List<ProjectDto>>(File.ReadAllText(TemplatesPath)) ?? []).Select(d => new Template(d, false)).ToList()
                : [];
        }
        catch { MyTemplates = []; }
    }

    private static void SaveTemplates()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Root);
            File.WriteAllText(TemplatesPath, JsonSerializer.Serialize(MyTemplates.Select(t => t.Data).ToList(), Json));
        }
        catch (Exception ex) { Toaster.Show("Couldn't save the template: " + ex.Message); }
    }

    /// <summary>Saves a copy of the project (tasks, links, durations, people, calendar; no progress or baseline) as a template.</summary>
    public static Template SaveAsTemplate(Project p, string name, string description)
    {
        var data = ToDto(p);
        data.Name = name.Trim();
        data.Description = description.Trim();
        foreach (var t in data.Tasks) { t.Progress = 0; t.BaselineStart = null; t.BaselineFinish = null; t.LevelingDelay = 0; }
        MyTemplates.RemoveAll(t => t.Name.Equals(data.Name, StringComparison.CurrentCultureIgnoreCase));
        var template = new Template(data, false);
        MyTemplates.Add(template);
        SaveTemplates();
        Changed?.Invoke(null, EventArgs.Empty);
        return template;
    }

    public static void DeleteTemplate(Template t)
    {
        MyTemplates.Remove(t);
        SaveTemplates();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Reads an exported project file back (Open project → MS Project XML builds one of these).</summary>
    internal static Project ProjectFromDto(ProjectDto d) => FromDto(d);

    // ----- Undo / redo -----
    // Each step is a snapshot of every project, taken just before a change. Restoring copies the snapshot back into the
    // same Project objects (by position), so the pages showing them keep working.

    private const int MaxUndo = 60;
    private static readonly List<(string Label, string Json)> UndoStack = [];
    private static readonly List<(string Label, string Json)> RedoStack = [];

    public static bool CanUndo => UndoStack.Count > 0;
    public static bool CanRedo => RedoStack.Count > 0;

    private static string Snapshot() => JsonSerializer.Serialize(new StoreFile { Projects = Projects.Select(ToDto).ToList() });

    /// <summary>Call just before changing anything, with a short name for the change ("Indent", "Delete task").</summary>
    public static void Checkpoint(string label)
    {
        UndoStack.Add((label, Snapshot()));
        if (UndoStack.Count > MaxUndo) UndoStack.RemoveAt(0);
        RedoStack.Clear();
    }

    /// <summary>Forgets the last checkpoint (the change was cancelled).</summary>
    public static void DropCheckpoint()
    {
        if (UndoStack.Count > 0) UndoStack.RemoveAt(UndoStack.Count - 1);
    }

    /// <summary>Undoes the last change. Returns its name, or null when there's nothing to undo.</summary>
    public static string? Undo() => Step(UndoStack, RedoStack);

    public static string? Redo() => Step(RedoStack, UndoStack);

    private static string? Step(List<(string Label, string Json)> from, List<(string Label, string Json)> to)
    {
        if (from.Count == 0) return null;
        var (label, json) = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((label, Snapshot()));
        var restored = JsonSerializer.Deserialize<StoreFile>(json)!.Projects.Select(FromDto).ToList();
        for (int i = 0; i < restored.Count; i++)
        {
            if (i >= Projects.Count) { Projects.Add(restored[i]); continue; }
            var p = Projects[i];
            var r = restored[i];
            p.Name = r.Name; p.Color = r.Color; p.Category = r.Category; p.Manager = r.Manager; p.Description = r.Description; p.StartDate = r.StartDate;
            p.Calendar = r.Calendar;
            p.ResourcePool.Clear();
            p.ResourcePool.AddRange(r.ResourcePool);
            p.Tasks.Clear();
            p.Tasks.AddRange(r.Tasks);
            p.Schedule();
        }
        if (Projects.Count > restored.Count) Projects.RemoveRange(restored.Count, Projects.Count - restored.Count);
        Commit();
        return label;
    }

    // ----- Export -----

    /// <summary>Writes tasks as a CSV file that Excel and GridHawk open directly (UTF-8 with BOM).</summary>
    public static void ExportCsv(string path, IEnumerable<ProjectTask> tasks)
    {
        static string Q(string v) => v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Project,ID,Outline level,Task name,Summary,Milestone,Duration (days),Start,Finish,% complete,Predecessors,Assigned to,Status,Critical,Notes");
        foreach (var t in tasks)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                Q(t.Project.Name), t.Id.ToString(), (t.Level + 1).ToString(), Q(new string(' ', t.Level * 3) + t.Name),
                t.IsSummary ? "Yes" : "No", t.IsMilestone ? "Yes" : "No", t.WorkDays.ToString(),
                t.Start.ToString("yyyy-MM-dd"), t.Finish.ToString("yyyy-MM-dd"), t.PercentComplete.ToString("0"),
                Q(string.Join(", ", t.Predecessors.Select(l => l.Code))), Q(t.ResourceText), t.StateText,
                t.IsSummary ? "" : t.IsCritical ? "Yes" : "No", Q(t.Notes),
            }));
        }
        File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    // ----- Projects -----

    public static string NextColor() =>
        Palette.FirstOrDefault(c => !Projects.Any(p => string.Equals(p.Color, c, StringComparison.OrdinalIgnoreCase))) ?? Palette[Projects.Count % Palette.Length];

    public static Project AddProject(string name, string color, DateTime start, string category, string manager, string description, Template? template = null)
    {
        var p = template != null ? FromDto(template.Data) : new Project { Name = name, Color = color };
        p.Name = name.Trim();
        p.Color = color;
        p.StartDate = start.Date;
        p.Category = category.Trim().Length > 0 || template == null ? category.Trim() : p.Category;
        p.Manager = manager.Trim();
        p.Description = description.Trim().Length > 0 || template == null ? description.Trim() : p.Description;
        if (template == null)
        {
            p.Calendar.WorkingDaysCode = App.Settings.DefaultWorkingDays;
            p.Tasks.Add(new ProjectTask { Name = "First task", Duration = Math.Max(1, App.Settings.DefaultDuration) });
        }
        foreach (var t in p.Tasks) { t.Progress = 0; t.BaselineStart = null; t.BaselineFinish = null; t.LevelingDelay = 0; }
        p.Schedule();
        Projects.Add(p);
        Commit();
        return p;
    }

    public static void DeleteProject(Project p)
    {
        Projects.Remove(p);
        Commit();
    }
}

/// <summary>A project to start from: built-in ones ship with PlanHawk, the rest were saved with "Save as template".</summary>
public sealed class Template
{
    internal ProjectStore.ProjectDto Data { get; }
    public bool IsBuiltIn { get; }
    public string Name => Data.Name;
    public string Description => Data.Description;
    public string Category => Data.Category;
    public string Color => Data.Color;
    public int TaskCount => Data.Tasks.Count;
    public int WorkDays => ProjectStore.ProjectFromDto(Data).WorkDays;
    public IEnumerable<(int Level, string Name, int Duration)> Outline => Data.Tasks.Select(t => (t.Level, t.Name, t.Duration));

    internal Template(ProjectStore.ProjectDto data, bool builtIn) { Data = data; IsBuiltIn = builtIn; }

    /// <summary>Rows are "level|name|days|predecessors|people"; level is how far the row is indented.</summary>
    private static Template Make(string name, string category, string color, string description, params string[] rows) => new(new ProjectStore.ProjectDto
    {
        Name = name, Category = category, Color = color, Description = description,
        Tasks = rows.Select(r => r.Split('|')).Select(c => new ProjectStore.TaskDto
        {
            Level = int.Parse(c[0]), Name = c[1], Duration = int.Parse(c[2]),
            Predecessors = c.Length > 3 ? c[3] : "", Resources = c.Length > 4 && c[4].Length > 0 ? c[4].Split(',').Select(x => x.Trim()).ToList() : [],
            OnTimeline = int.Parse(c[2]) == 0 || int.Parse(c[0]) == 0,
        }).ToList(),
    }, true);

    public static readonly Template[] BuiltIn =
    [
        Make("Blank project", "General", "#2BB59E", "One task to start from.", "0|First task|1"),
        Make("Software release", "Work", "#3D8BFD", "Plan, design, build, test and ship a release.",
            "0|Plan|0", "1|Gather requirements|3||Product", "1|Write the spec|4|2|Product", "1|Spec approved|0|3",
            "0|Design|0", "1|Mockups|5|4|Design", "1|Design review|0|6",
            "0|Build|0", "1|Core features|10|7|Developers", "1|Polish and fixes|5|9|Developers", "1|Feature complete|0|10",
            "0|Test and ship|0", "1|Testing|5|11|QA", "1|Release notes|2|11SS+2|Product", "1|Release|0|13, 14"),
        Make("Home renovation", "Home", "#F2A93B", "Design, permits, demolition, rough-in, inspection and finishing.",
            "0|Planning|0", "1|Design and budget|5||Family", "1|Hire a contractor|5|2|Family", "1|Permits approved|0|3FS+10",
            "0|Work|0", "1|Demolition|3|4|Contractor", "1|Plumbing and electrical|5|6|Plumber, Electrician", "1|Inspection|0|7",
            "1|Drywall and paint|5|8|Contractor", "1|Flooring|3|9|Contractor", "1|Fixtures and trim|3|10|Contractor", "1|Done!|0|11"),
        Make("Event", "Personal", "#7C5CFF", "Date, venue, invitations, food and the big day.",
            "0|Pick a date|2", "0|Book the venue|3|1", "0|Send invitations|2|2", "0|RSVPs due|0|3FS+10", "0|Plan the menu|3|2",
            "0|Order food and supplies|2|4, 5", "0|Decorations|2|6", "0|Event day|0|6, 7"),
        Make("Office move", "Work", "#00A3C4", "Find a space, plan the move, set up IT and move in.",
            "0|Find the new space|10", "0|Sign the lease|0|1", "0|Plan the layout|5|2", "0|Order furniture|2|3",
            "0|Network and phones|5|3|IT", "0|Pack up|3|4FS+10, 5", "0|Moving day|1|6|Movers", "0|Set up desks and PCs|2|7|IT", "0|Open for business|0|8"),
    ];
}
