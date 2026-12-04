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

    private sealed class ProjectDto
    {
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#2BB59E";
        public string Category { get; set; } = "";
        public string Manager { get; set; } = "";
        public string Description { get; set; } = "";
        public string Start { get; set; } = "";
        public List<TaskDto> Tasks { get; set; } = [];
    }

    private sealed class TaskDto
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public int Duration { get; set; }
        /// <summary>Like the Predecessors column: "3, 6SS+2d".</summary>
        public string Predecessors { get; set; } = "";
        public List<string> Resources { get; set; } = [];
        public string Notes { get; set; } = "";
        public double Progress { get; set; }
    }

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

    private static Project FromDto(ProjectDto d)
    {
        var start = DateTime.TryParse(d.Start, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var s) ? s : DateTime.Today;
        var p = new Project
        {
            Name = d.Name.Length == 0 ? "Untitled project" : d.Name,
            Color = d.Color,
            Category = d.Category,
            Manager = d.Manager,
            Description = d.Description,
            StartDate = WorkCalendar.NextWorkday(start),
        };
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
            });
        }
        return p.Schedule();
    }

    private static ProjectDto ToDto(Project p) => new()
    {
        Name = p.Name,
        Color = p.Color,
        Category = p.Category,
        Manager = p.Manager,
        Description = p.Description,
        Start = p.StartDate.ToString("yyyy-MM-dd"),
        Tasks = p.Tasks.Select(t => new TaskDto
        {
            Name = t.Name,
            Level = t.Level,
            Duration = t.Duration,
            Predecessors = string.Join(", ", t.Predecessors.Select(l => l.Code)),
            Resources = t.Resources.ToList(),
            Notes = t.Notes,
            Progress = t.Progress,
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

    // ----- Projects -----

    public static string NextColor() =>
        Palette.FirstOrDefault(c => !Projects.Any(p => string.Equals(p.Color, c, StringComparison.OrdinalIgnoreCase))) ?? Palette[Projects.Count % Palette.Length];

    public static Project AddProject(string name, string color, DateTime start, string category, string manager, string description)
    {
        var p = new Project
        {
            Name = name.Trim(), Color = color, StartDate = WorkCalendar.NextWorkday(start),
            Category = category.Trim(), Manager = manager.Trim(), Description = description.Trim(),
        };
        p.Tasks.Add(new ProjectTask { Name = "First task", Duration = 1 });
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
