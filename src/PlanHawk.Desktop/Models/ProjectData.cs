namespace PlanHawk.Models;

/// <summary>How a task depends on its predecessor (the same names Microsoft Project uses).</summary>
public enum LinkType
{
    /// <summary>Finish-to-start: the task starts after the predecessor finishes.</summary>
    FS,
    /// <summary>Start-to-start: the task starts once the predecessor has started.</summary>
    SS,
}

/// <summary>A dependency on another task in the same project. <see cref="Lag"/> is in working days.</summary>
public sealed record Link(int PredecessorId, LinkType Type = LinkType.FS, int Lag = 0)
{
    /// <summary>"3", "6SS", "3FS+15d", like Project's Predecessors column.</summary>
    public string Code => PredecessorId + (Type == LinkType.FS && Lag == 0 ? "" : Type.ToString()) + (Lag == 0 ? "" : (Lag > 0 ? "+" : "") + Lag + "d");

    /// <summary>
    /// Reads a Predecessors entry like Microsoft Project's: "3", "3, 5", "6SS", "6SS+2", "4FS+15d", "7-1d".
    /// Commas or semicolons separate links. Returns an error message, or null when it's all good.
    /// </summary>
    public static string? ParseList(string text, out Link[] links)
    {
        var list = new List<Link>();
        links = [];
        foreach (var raw in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = System.Text.RegularExpressions.Regex.Match(raw,
                @"^(\d+)\s*(FS|SS)?\s*(?:([+-])\s*(\d+)\s*(?:d|days?|wd|edays?)?)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success)
                return $"\"{raw}\" isn't a predecessor PlanHawk understands. Use a task ID like 3, or 3SS, or 3FS+2d.";
            int id = int.Parse(m.Groups[1].Value);
            var type = m.Groups[2].Value.Equals("SS", StringComparison.OrdinalIgnoreCase) ? LinkType.SS : LinkType.FS;
            int lag = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) * (m.Groups[3].Value == "-" ? -1 : 1) : 0;
            if (Math.Abs(lag) > 999) return "Lag can be at most 999 working days.";
            list.Add(new Link(id, type, lag));
        }
        links = list.ToArray();
        return null;
    }

    public string TypeName => Type switch
    {
        LinkType.SS => "Start-to-start",
        _ => "Finish-to-start",
    };
}

public enum TaskState { NotStarted, InProgress, Late, Complete }

/// <summary>One row of a project. Durations are in working days; 0 means a milestone.</summary>
public sealed class ProjectTask
{
    /// <summary>Row number (1, 2, 3…), like Microsoft Project's ID column. Renumbered when rows are added or removed.</summary>
    public int Id { get; set; }
    public required string Name { get; set; }
    /// <summary>Outline level: 0 is top level, 1 is indented once and so on.</summary>
    public int Level { get; set; }
    public int Duration { get; set; }
    public Link[] Predecessors { get; set; } = [];
    public string[] Resources { get; set; } = [];
    public string Notes { get; set; } = "";
    /// <summary>Shown on the Timeline page.</summary>
    public bool OnTimeline { get; set; }
    /// <summary>Working days resource leveling pushed this task back (0 = none).</summary>
    public int LevelingDelay { get; set; }
    /// <summary>Saved plan (Set baseline). Null until a baseline is set.</summary>
    public DateTime? BaselineStart { get; set; }
    public DateTime? BaselineFinish { get; set; }
    /// <summary>Working days the finish has slipped past the baseline (negative = early). Null without a baseline.</summary>
    public int? FinishVariance => BaselineFinish is { } b ? Project.Calendar.WorkdaysBetween(b, Finish) : null;
    /// <summary>Progress the person entered (0 to 100). Summary tasks work theirs out from the tasks under them.</summary>
    public double Progress { get; set; }

    // ----- Filled in by the scheduler -----
    public Project Project { get; internal set; } = null!;
    public ProjectTask? Parent { get; internal set; }
    public List<ProjectTask> Children { get; } = [];
    public List<(ProjectTask Task, Link Link)> Successors { get; } = [];
    /// <summary>Working-day index of the start, counted from the project start.</summary>
    public int StartIndex { get; internal set; }
    /// <summary>Working-day index just after the last day of work (equals StartIndex for milestones).</summary>
    public int EndIndex { get; internal set; }
    public int TotalSlack { get; internal set; }
    public double PercentComplete => IsSummary ? _summaryPercent : Progress;
    internal double _summaryPercent;

    /// <summary>How far along the task should be by today, from its dates (0 to 100).</summary>
    public double ExpectedPercent
    {
        get
        {
            int today = Project.Calendar.WorkdaysBetween(Project.StartDate, DateTime.Today);
            if (IsMilestone) return Math.Max(0, StartIndex - 1) < today ? 100 : 0;
            return WorkDays <= 0 ? 0 : Math.Clamp((today - StartIndex) / (double)WorkDays, 0, 1) * 100;
        }
    }

    public bool IsSummary => Children.Count > 0;
    public bool IsMilestone => Duration == 0 && !IsSummary;
    public bool IsCritical => !IsSummary && TotalSlack <= 0;
    public int WorkDays => EndIndex - StartIndex;
    /// <summary>Milestones sit at the end of the working day before their index, like in Microsoft Project.</summary>
    public DateTime Start => IsMilestone && StartIndex > 0 ? Project.DateOf(StartIndex - 1) : Project.DateOf(StartIndex);
    public DateTime Finish => IsMilestone ? Start : Project.DateOf(EndIndex - 1);
    public string PredecessorText => string.Join(",", Predecessors.Select(p => p.Code));
    public string ResourceText => string.Join(", ", Resources);
    public string DurationText => IsMilestone ? "0 days" : WorkDays == 1 ? "1 day" : $"{WorkDays} days";

    public TaskState State
    {
        get
        {
            if (PercentComplete >= 100) return TaskState.Complete;
            if (IsMilestone) return Finish < DateTime.Today ? TaskState.Late : TaskState.NotStarted;
            // Behind: past its finish date, or clearly less done than its dates say it should be.
            if (Finish < DateTime.Today) return TaskState.Late;
            double expected = ExpectedPercent;
            if (expected >= 20 && PercentComplete < expected * 0.75 && expected - PercentComplete >= 10) return TaskState.Late;
            return PercentComplete > 0 ? TaskState.InProgress : TaskState.NotStarted;
        }
    }

    public string StateText => State switch
    {
        TaskState.Complete => "Complete",
        TaskState.InProgress => "In progress",
        TaskState.Late => "Behind",
        _ => "Not started",
    };

    /// <summary>"Planning › Write the spec"</summary>
    public string Path => Parent == null ? Name : $"{Parent.Name} › {Name}";

    public IEnumerable<ProjectTask> Descendants => Children.SelectMany(c => c.Descendants.Prepend(c));
}

/// <summary>A project: an ordered task list on a Monday-to-Friday calendar.</summary>
public sealed class Project
{
    public required string Name { get; set; }
    public required string Color { get; set; }
    public string Category { get; set; } = "";
    public string Manager { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>First working day (always a weekday).</summary>
    public DateTime StartDate { get; set; }
    public List<ProjectTask> Tasks { get; init; } = [];
    /// <summary>Working days and holidays for this project.</summary>
    public ProjectCalendar Calendar { get; set; } = new();
    /// <summary>People and things added on the Resources page, even before they're assigned to anything.</summary>
    public List<string> ResourcePool { get; init; } = [];
    public bool HasBaseline => Tasks.Any(t => t.BaselineFinish != null);

    public DateTime FinishDate => Tasks.Count == 0 ? StartDate : Tasks.Max(t => t.Finish);
    public ProjectTask[] Leaves => Tasks.Where(t => !t.IsSummary).ToArray();
    public ProjectTask[] Milestones => Tasks.Where(t => t.IsMilestone).ToArray();
    public double PercentComplete { get; private set; }
    public int WorkDays => Tasks.Count == 0 ? 0 : Tasks.Max(t => t.EndIndex);
    public int LateCount => Leaves.Count(t => t.State == TaskState.Late);
    public IEnumerable<(ProjectTask From, ProjectTask To, Link Link)> Links =>
        from t in Tasks from l in t.Predecessors let p = FindOrNull(l.PredecessorId) where p != null select (p, t, l);

    public ProjectTask Find(int id) => Tasks.First(t => t.Id == id);
    public ProjectTask? FindOrNull(int id) => id >= 1 && id <= Tasks.Count && Tasks[id - 1].Id == id ? Tasks[id - 1] : Tasks.FirstOrDefault(t => t.Id == id);

    /// <summary>Every resource name used in the project, for suggestions.</summary>
    public string[] ResourceNames => ResourcePool.Concat(Tasks.SelectMany(t => t.Resources)).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(r => r).ToArray();

    // ===== Resources =====

    public IEnumerable<ProjectTask> TasksFor(string resource) =>
        Leaves.Where(t => t.Resources.Contains(resource, StringComparer.CurrentCultureIgnoreCase));

    /// <summary>Working-day indexes where the resource has more than one task at once.</summary>
    public List<int> OverallocatedDays(string resource)
    {
        var count = new Dictionary<int, int>();
        foreach (var t in TasksFor(resource).Where(t => t.Duration > 0))
            for (int d = t.StartIndex; d < t.EndIndex; d++) count[d] = count.GetValueOrDefault(d) + 1;
        return count.Where(kv => kv.Value > 1).Select(kv => kv.Key).OrderBy(d => d).ToList();
    }

    public void RenameResource(string oldName, string newName)
    {
        foreach (var t in Tasks)
            t.Resources = t.Resources.Select(r => r.Equals(oldName, StringComparison.CurrentCultureIgnoreCase) ? newName : r)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        int i = ResourcePool.FindIndex(r => r.Equals(oldName, StringComparison.CurrentCultureIgnoreCase));
        if (i >= 0) ResourcePool[i] = newName;
        else if (!ResourcePool.Contains(newName, StringComparer.CurrentCultureIgnoreCase)) ResourcePool.Add(newName);
    }

    public void RemoveResource(string name)
    {
        foreach (var t in Tasks)
            t.Resources = t.Resources.Where(r => !r.Equals(name, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        ResourcePool.RemoveAll(r => r.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        Schedule();
    }

    /// <summary>
    /// Resource leveling: pushes tasks back, one clash at a time, until nobody has two tasks on the same day. The task
    /// with more slack (or the later one) waits. Links are kept. Returns how many tasks moved.
    /// </summary>
    public int LevelResources()
    {
        foreach (var t in Tasks) t.LevelingDelay = 0;
        Schedule();
        for (int guard = 0; guard < 2000; guard++)
        {
            ProjectTask? a = null, b = null;
            int firstDay = int.MaxValue;
            var leaves = Leaves.Where(t => t.Duration > 0 && t.Resources.Length > 0).ToList();
            for (int i = 0; i < leaves.Count; i++)
                for (int j = i + 1; j < leaves.Count; j++)
                {
                    var x = leaves[i];
                    var y = leaves[j];
                    if (x.StartIndex >= y.EndIndex || y.StartIndex >= x.EndIndex) continue;
                    if (!x.Resources.Intersect(y.Resources, StringComparer.CurrentCultureIgnoreCase).Any()) continue;
                    int day = Math.Max(x.StartIndex, y.StartIndex);
                    if (day < firstDay) { firstDay = day; a = x; b = y; }
                }
            if (a == null || b == null) break;
            // The one that can wait (more slack, then starts later, then lower in the list) moves after the other.
            var wait = (a.TotalSlack, a.StartIndex, a.Id).CompareTo((b.TotalSlack, b.StartIndex, b.Id)) > 0 ? a : b;
            var keep = wait == a ? b : a;
            wait.LevelingDelay += Math.Max(1, keep.EndIndex - wait.StartIndex);
            Schedule();
        }
        return Tasks.Count(t => t.LevelingDelay > 0);
    }

    public int ClearLeveling()
    {
        int n = Tasks.Count(t => t.LevelingDelay > 0);
        foreach (var t in Tasks) t.LevelingDelay = 0;
        Schedule();
        return n;
    }

    // ===== Baselines =====

    public void SetBaseline()
    {
        foreach (var t in Tasks) { t.BaselineStart = t.Start; t.BaselineFinish = t.Finish; }
    }

    public void ClearBaseline()
    {
        foreach (var t in Tasks) { t.BaselineStart = null; t.BaselineFinish = null; }
    }

    /// <summary>
    /// Changes the task list (insert, delete, move, indent…) and keeps every link pointing at the same task even though
    /// the ID numbers change. Links to deleted tasks are dropped. Reschedules afterwards.
    /// </summary>
    public void Edit(Action<List<ProjectTask>> change)
    {
        var refs = Tasks.ToDictionary(t => t, t => t.Predecessors
            .Select(l => (Task: FindOrNull(l.PredecessorId), l.Type, l.Lag)).Where(x => x.Task != null).ToList());
        change(Tasks);
        for (int i = 0; i < Tasks.Count; i++) Tasks[i].Id = i + 1;
        var alive = Tasks.ToHashSet();
        foreach (var t in Tasks)
            if (refs.TryGetValue(t, out var links))
                t.Predecessors = links.Where(x => alive.Contains(x.Task!)).Select(x => new Link(x.Task!.Id, x.Type, x.Lag)).ToArray();
        Schedule();
        // A task can't wait for its own summary task or the tasks inside it (indenting can make that happen).
        int dropped = 0;
        foreach (var t in Tasks)
        {
            var keep = t.Predecessors.Where(l => Find(l.PredecessorId) is var p && !t.Descendants.Contains(p) && !IsAncestor(p, t)).ToArray();
            dropped += t.Predecessors.Length - keep.Length;
            t.Predecessors = keep;
        }
        if (dropped > 0) Schedule();
        LastDroppedLinks = dropped;
    }

    /// <summary>How many links the last <see cref="Edit"/> had to remove (shown in a message).</summary>
    public int LastDroppedLinks { get; private set; }

    private static bool IsAncestor(ProjectTask a, ProjectTask t)
    {
        for (var x = t.Parent; x != null; x = x.Parent) if (x == a) return true;
        return false;
    }

    private int IndexOf(ProjectTask t) => Tasks.IndexOf(t);

    /// <summary>The task and every task indented under it, in order.</summary>
    private List<ProjectTask> Subtree(ProjectTask t) => [t, .. t.Descendants];

    // ===== Editing (used by the toolbar, dialogs and keyboard; the self-test calls these directly) =====

    /// <summary>Where a new task goes: below the selected task (as the first subtask when a summary is selected), or at the end.</summary>
    public (int Index, int Level) InsertPosition(ProjectTask? selected)
    {
        if (selected == null || !Tasks.Contains(selected)) return (Tasks.Count, 0);
        int i = IndexOf(selected);
        return selected.IsSummary ? (i + 1, selected.Level + 1) : (i + 1, selected.Level);
    }

    public ProjectTask InsertTask(ProjectTask? selected, string name, int duration)
    {
        var (index, level) = InsertPosition(selected);
        var task = new ProjectTask { Name = name, Duration = duration, Level = level };
        Edit(list => list.Insert(index, task));
        return task;
    }

    /// <summary>Microsoft Project's "Insert summary task": a new summary goes where the task was, with the task (and its subtasks) under it.</summary>
    public ProjectTask InsertSummary(ProjectTask? selected, string name = "New summary task")
    {
        if (selected == null || !Tasks.Contains(selected))
            return InsertTask(null, name, 1);
        var moving = Subtree(selected);
        var summary = new ProjectTask { Name = name, Duration = 1, Level = selected.Level };
        Edit(list =>
        {
            list.Insert(list.IndexOf(selected), summary);
            foreach (var t in moving) t.Level++;
        });
        return summary;
    }

    public void UpdateTask(ProjectTask t, string name, int duration, double progress, Link[] links, string[] resources, string notes)
    {
        t.Name = name;
        if (!t.IsSummary) t.Duration = duration;
        t.Predecessors = links;
        t.Resources = resources;
        t.Notes = notes;
        Schedule();
        SetProgress(t, progress);
    }

    /// <summary>Deletes the task and everything indented under it. Returns how many rows went.</summary>
    public int DeleteTask(ProjectTask t)
    {
        var gone = Subtree(t).ToHashSet();
        Edit(list => list.RemoveAll(gone.Contains));
        return gone.Count;
    }

    /// <summary>Indents the task (and its subtasks) one level, so the task above becomes its summary. Returns why not, or null.</summary>
    public string? Indent(ProjectTask t)
    {
        int i = IndexOf(t);
        if (i <= 0) return "The first task can't be indented: there's nothing above it to go under.";
        if (Tasks[i - 1].Level < t.Level) return $"\"{t.Name}\" is already indented as far as it can go.";
        var moving = Subtree(t);
        Edit(_ => { foreach (var x in moving) x.Level++; });
        return null;
    }

    /// <summary>Outdents the task (and its subtasks) one level. Tasks below it at its old level become its subtasks, like in Project.</summary>
    public string? Outdent(ProjectTask t)
    {
        if (t.Level == 0) return $"\"{t.Name}\" is already at the top level.";
        var moving = Subtree(t);
        Edit(_ => { foreach (var x in moving) x.Level--; });
        return null;
    }

    /// <summary>Links the task to the one above it (finish-to-start). Returns why not, or null.</summary>
    public string? LinkToAbove(ProjectTask t)
    {
        int i = IndexOf(t);
        if (i <= 0) return "There's no task above this one to link to.";
        var above = Tasks[i - 1];
        if (t.Predecessors.Any(l => l.PredecessorId == above.Id)) return $"\"{t.Name}\" already waits for \"{above.Name}\".";
        var links = t.Predecessors.Append(new Link(above.Id)).ToArray();
        if (CheckLinks(t, links) is { } error) return error;
        t.Predecessors = links;
        Schedule();
        return null;
    }

    /// <summary>Removes every link to and from the task. Returns how many links went.</summary>
    public int Unlink(ProjectTask t)
    {
        int count = t.Predecessors.Length;
        t.Predecessors = [];
        foreach (var other in Tasks)
        {
            var keep = other.Predecessors.Where(l => l.PredecessorId != t.Id).ToArray();
            count += other.Predecessors.Length - keep.Length;
            other.Predecessors = keep;
        }
        Schedule();
        return count;
    }

    /// <summary>Moves the task (with its subtasks) above the previous task at its level, inside the same summary. Returns why not, or null.</summary>
    public string? MoveUp(ProjectTask t)
    {
        int i = IndexOf(t);
        int j = i - 1;
        while (j >= 0 && Tasks[j].Level > t.Level) j--;
        if (j < 0 || Tasks[j].Level < t.Level) return $"\"{t.Name}\" is already at the top of its group.";
        var moving = Subtree(t);
        var target = Tasks[j];
        Edit(list =>
        {
            list.RemoveRange(i, moving.Count);
            list.InsertRange(list.IndexOf(target), moving);
        });
        return null;
    }

    /// <summary>Moves the task (with its subtasks) below the next task at its level, inside the same summary. Returns why not, or null.</summary>
    public string? MoveDown(ProjectTask t)
    {
        int i = IndexOf(t);
        var moving = Subtree(t);
        int j = i + moving.Count;
        if (j >= Tasks.Count || Tasks[j].Level < t.Level) return $"\"{t.Name}\" is already at the bottom of its group.";
        var next = Subtree(Tasks[j]);
        Edit(list =>
        {
            list.RemoveRange(i, moving.Count);
            list.InsertRange(list.IndexOf(next[^1]) + 1, moving);
        });
        return null;
    }

    /// <summary>
    /// Copies the task (and its subtasks) just below it. Links inside the copied group point at the copies; links to
    /// tasks outside it are kept. Returns the copy.
    /// </summary>
    public ProjectTask Duplicate(ProjectTask t)
    {
        var originals = Subtree(t);
        var copies = originals.Select(o => new ProjectTask
        {
            Name = o == t ? o.Name + " (copy)" : o.Name, Level = o.Level, Duration = o.Duration,
            Resources = o.Resources.ToArray(), Notes = o.Notes, Progress = o.Progress,
        }).ToList();
        int at = IndexOf(t) + originals.Count;
        Edit(list => list.InsertRange(at, copies));
        var map = originals.Zip(copies).ToDictionary(x => x.First, x => x.Second);
        for (int k = 0; k < originals.Count; k++)
            copies[k].Predecessors = originals[k].Predecessors
                .Select(l => Find(l.PredecessorId) is var p && map.TryGetValue(p, out var c) ? l with { PredecessorId = c.Id } : l).ToArray();
        Schedule();
        return copies[0];
    }

    /// <summary>Sets % complete. On a summary task it sets every task under it; milestones are either done or not.</summary>
    public void SetProgress(ProjectTask t, double percent)
    {
        percent = Math.Clamp(Math.Round(percent), 0, 100);
        foreach (var x in t.IsSummary ? t.Descendants.Where(d => !d.IsSummary) : new[] { t })
            x.Progress = x.IsMilestone ? (percent > 0 ? 100 : 0) : percent;
        Schedule();
    }

    /// <summary>The leaf tasks a task stands for (itself, or everything under a summary).</summary>
    private static IEnumerable<ProjectTask> LeavesOf(ProjectTask t) => t.IsSummary ? t.Descendants.Where(d => !d.IsSummary) : new[] { t };

    /// <summary>
    /// Why <paramref name="links"/> can't be the predecessors of <paramref name="task"/>, or null when they can.
    /// Catches unknown IDs, linking to itself or its own summary/subtasks, and loops (A waits for B waits for A).
    /// </summary>
    public string? CheckLinks(ProjectTask task, IReadOnlyList<Link> links)
    {
        foreach (var l in links)
        {
            var p = FindOrNull(l.PredecessorId);
            if (p == null) return $"There's no task {l.PredecessorId} in this project.";
            if (p == task) return "A task can't depend on itself.";
            for (var a = task.Parent; a != null; a = a.Parent)
                if (a == p) return $"\"{task.Name}\" is inside \"{p.Name}\", so it can't wait for it.";
            if (task.Descendants.Contains(p)) return $"\"{p.Name}\" is inside \"{task.Name}\", so it can't be its predecessor.";
            if (links.Count(x => x.PredecessorId == l.PredecessorId) > 1) return $"Task {l.PredecessorId} is listed twice.";
        }
        // Loop check on the leaf tasks, with the new links in place of the old ones.
        var edges = new Dictionary<ProjectTask, List<ProjectTask>>();
        void Add(ProjectTask from, ProjectTask to)
        {
            foreach (var a in LeavesOf(from))
            {
                if (!edges.TryGetValue(a, out var list)) edges[a] = list = [];
                list.AddRange(LeavesOf(to));
            }
        }
        foreach (var t in Tasks)
            foreach (var l in t == task ? links : t.Predecessors)
                if (FindOrNull(l.PredecessorId) is { } p) Add(p, t);
        // Summary predecessors hold back every task under the summary.
        var state = new Dictionary<ProjectTask, int>();
        bool Loops(ProjectTask n)
        {
            if (state.TryGetValue(n, out int s)) return s == 1;
            state[n] = 1;
            foreach (var next in edges.GetValueOrDefault(n) ?? new List<ProjectTask>()) if (Loops(next)) return true;
            state[n] = 2;
            return false;
        }
        foreach (var n in edges.Keys) if (Loops(n)) return "That would make a loop: these tasks would end up waiting for each other.";
        return null;
    }

    private readonly List<DateTime> _dates = [];
    private DateTime _datesFrom;

    /// <summary>The date of a working-day index (0 = the project start). Cached; the cache resets on Schedule().</summary>
    public DateTime DateOf(int workdayIndex)
    {
        if (workdayIndex < 0) return Calendar.AddWorkdays(StartDate, workdayIndex);
        if (_dates.Count == 0 || _datesFrom != StartDate) { _dates.Clear(); _datesFrom = StartDate; _dates.Add(Calendar.NextWorkday(StartDate)); }
        while (_dates.Count <= workdayIndex) _dates.Add(Calendar.AddWorkdays(_dates[^1], 1));
        return _dates[workdayIndex];
    }

    /// <summary>Works out outline, dates, critical path and progress. Called after every change.</summary>
    public Project Schedule()
    {
        _dates.Clear();
        StartDate = Calendar.NextWorkday(StartDate);
        // Outline: a task is the parent of the indented tasks under it.
        foreach (var t in Tasks) { t.Parent = null; t.Children.Clear(); t.Successors.Clear(); }
        var stack = new Stack<ProjectTask>();
        for (int i = 0; i < Tasks.Count; i++)
        {
            var t = Tasks[i];
            t.Id = i + 1;
            t.Project = this;
            while (stack.Count > 0 && stack.Peek().Level >= t.Level) stack.Pop();
            if (stack.Count > 0) { t.Parent = stack.Peek(); t.Parent.Children.Add(t); }
            stack.Push(t);
        }
        foreach (var t in Tasks)
        {
            t.Predecessors = t.Predecessors.Where(l => FindOrNull(l.PredecessorId) is { } p && p != t).ToArray();
            foreach (var l in t.Predecessors) Find(l.PredecessorId).Successors.Add((t, l));
        }

        var leaves = Leaves;
        if (leaves.Length == 0) { PercentComplete = 0; return this; }
        // Forward pass (repeat until nothing moves, so the order of the list doesn't matter).
        for (int pass = 0; pass < leaves.Length + 1; pass++)
        {
            bool moved = false;
            foreach (var t in leaves)
            {
                int start = 0;
                foreach (var l in AllLinks(t))
                {
                    var p = Find(l.PredecessorId);
                    start = Math.Max(start, (l.Type == LinkType.SS ? p.StartIndex : p.EndIndex) + l.Lag);
                }
                start += t.LevelingDelay;
                if (start != t.StartIndex || t.EndIndex != start + t.Duration) moved = true;
                t.StartIndex = start;
                t.EndIndex = start + t.Duration;
            }
            UpdateSummaries();
            if (!moved) break;
        }

        // Backward pass for total slack (critical path = no slack).
        int end = leaves.Max(t => t.EndIndex);
        var lateStart = leaves.ToDictionary(t => t, t => end - t.Duration);
        for (int pass = 0; pass < leaves.Length + 1; pass++)
        {
            bool moved = false;
            foreach (var t in Enumerable.Reverse(leaves))
            {
                int lateEnd = end;
                // Links from this task, and from the summary tasks it sits in, hold it back.
                for (var x = t; x != null; x = x.Parent)
                    foreach (var (succ, l) in SuccessorLeaves(x))
                        if (lateStart.TryGetValue(succ, out int ls))
                            lateEnd = Math.Min(lateEnd, l.Type == LinkType.SS ? ls - l.Lag + t.Duration : ls - l.Lag);
                if (lateStart[t] != lateEnd - t.Duration) { lateStart[t] = lateEnd - t.Duration; moved = true; }
            }
            if (!moved) break;
        }
        foreach (var t in leaves) t.TotalSlack = lateStart[t] - t.StartIndex;

        foreach (var t in leaves) t.Progress = Math.Clamp(Math.Round(t.Progress), 0, 100);
        foreach (var s in Tasks.Where(t => t.IsSummary))
            s._summaryPercent = Weighted(s.Descendants.Where(d => !d.IsSummary));
        PercentComplete = Weighted(leaves);
        return this;
    }

    private static double Weighted(IEnumerable<ProjectTask> tasks)
    {
        var list = tasks.Where(t => t.Duration > 0).ToList();
        if (list.Count == 0) { var all = tasks.ToList(); return all.Count == 0 ? 0 : Math.Round(all.Average(t => t.PercentComplete)); }
        double days = list.Sum(t => t.Duration);
        return days == 0 ? 0 : Math.Round(list.Sum(t => t.PercentComplete * t.Duration) / days);
    }

    /// <summary>A task's own links plus its summary tasks' links (a summary's predecessor holds back everything under it).</summary>
    private static IEnumerable<Link> AllLinks(ProjectTask t)
    {
        for (var x = t; x != null; x = x.Parent)
            foreach (var l in x.Predecessors) yield return l;
    }

    private IEnumerable<(ProjectTask, Link)> SuccessorLeaves(ProjectTask t)
    {
        foreach (var (s, l) in t.Successors)
        {
            if (!s.IsSummary) yield return (s, l);
            else foreach (var d in s.Descendants.Where(d => !d.IsSummary)) yield return (d, l);
        }
    }

    private void UpdateSummaries()
    {
        foreach (var s in Tasks.Where(t => t.IsSummary).Reverse())
        {
            s.StartIndex = s.Children.Min(c => c.StartIndex);
            s.EndIndex = s.Children.Max(c => c.EndIndex);
        }
    }
}

/// <summary>A day or range of days off (holiday, vacation, shutdown).</summary>
public sealed record Holiday(DateTime Start, DateTime End, string Name)
{
    public bool Contains(DateTime d) => d.Date >= Start.Date && d.Date <= End.Date;
    public string When => Start.Date == End.Date ? Start.ToString("ddd, MMM d, yyyy") : $"{Start:MMM d} – {End:MMM d, yyyy}";
}

/// <summary>A project's working time: which weekdays are worked, and holidays.</summary>
public sealed class ProjectCalendar
{
    /// <summary>Monday first. At least one day is always a working day.</summary>
    public bool[] WorkingDays { get; private set; } = [true, true, true, true, true, false, false];
    public List<Holiday> Holidays { get; init; } = [];

    public static readonly string[] DayNames = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    /// <summary>"1111100" (Monday to Sunday).</summary>
    public string WorkingDaysCode
    {
        get => string.Concat(WorkingDays.Select(w => w ? '1' : '0'));
        set => SetWorkingDays(value.Length == 7 ? value.Select(c => c == '1').ToArray() : [true, true, true, true, true, false, false]);
    }

    public void SetWorkingDays(bool[] days)
    {
        WorkingDays = days.Length == 7 && days.Any(d => d) ? days.ToArray() : [true, true, true, true, true, false, false];
    }

    public static int DayIndex(DateTime d) => ((int)d.DayOfWeek + 6) % 7;

    public bool IsWorkingWeekday(DateTime d) => WorkingDays[DayIndex(d)];

    public Holiday? HolidayOn(DateTime d) => Holidays.FirstOrDefault(h => h.Contains(d));

    public bool IsWorkday(DateTime d) => WorkingDays[DayIndex(d)] && !Holidays.Any(h => h.Contains(d));

    public DateTime NextWorkday(DateTime d)
    {
        d = d.Date;
        for (int i = 0; i < 3660 && !IsWorkday(d); i++) d = d.AddDays(1);
        return d;
    }

    public DateTime AddWorkdays(DateTime start, int days)
    {
        var d = NextWorkday(start);
        int step = days < 0 ? -1 : 1;
        for (int i = 0; i < Math.Abs(days); i++)
        {
            int guard = 0;
            do d = d.AddDays(step); while (!IsWorkday(d) && ++guard < 3660);
        }
        return d;
    }

    /// <summary>Working days from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    public int WorkdaysBetween(DateTime from, DateTime to)
    {
        from = from.Date; to = to.Date;
        int sign = 1;
        if (to < from) { (from, to) = (to, from); sign = -1; }
        int n = 0;
        for (var d = from; d < to; d = d.AddDays(1)) if (IsWorkday(d)) n++;
        return n * sign;
    }

    public ProjectCalendar Clone() => new ProjectCalendar { Holidays = Holidays.ToList() }.Also(c => c.SetWorkingDays(WorkingDays));

    private ProjectCalendar Also(Action<ProjectCalendar> a) { a(this); return this; }
}

/// <summary>Monday-to-Friday dates and date formats (each project's own calendar is <see cref="ProjectCalendar"/>).</summary>
public static class WorkCalendar
{
    public static bool IsWorkday(DateTime d) => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public static DateTime NextWorkday(DateTime d)
    {
        d = d.Date;
        while (!IsWorkday(d)) d = d.AddDays(1);
        return d;
    }

    public static DateTime AddWorkdays(DateTime start, int days)
    {
        var d = NextWorkday(start);
        int step = days < 0 ? -1 : 1;
        for (int i = 0; i < Math.Abs(days); i++)
        {
            do d = d.AddDays(step); while (!IsWorkday(d));
        }
        return d;
    }

    /// <summary>Number of working days from <paramref name="from"/> up to (not including) <paramref name="to"/>.</summary>
    public static int WorkdaysBetween(DateTime from, DateTime to)
    {
        from = from.Date; to = to.Date;
        int sign = 1;
        if (to < from) { (from, to) = (to, from); sign = -1; }
        int n = 0;
        for (var d = from; d < to; d = d.AddDays(1)) if (IsWorkday(d)) n++;
        return n * sign;
    }

    public static DateTime MondayOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>"Mon 12/1", the way Project shows dates in the task sheet.</summary>
    public static string Short(DateTime d) => d.ToString("ddd M/d");
    public static string Long(DateTime d) => d.ToString("dddd, MMMM d, yyyy");
    /// <summary>"Mon, Nov 23, 2026"</summary>
    public static string Medium(DateTime d) => d.ToString("ddd, MMM d, yyyy");
}

/// <summary>
/// The three example projects PlanHawk creates the very first time it runs, so there's something to look at.
/// Dates are relative to the day they're created; after that they're ordinary saved projects.
/// </summary>
public static class StarterProjects
{
    private static readonly HashSet<string> BehindNames = [];

    private static ProjectTask T(int id, string name, int level, int days, string preds = "", string res = "", bool behind = false, string notes = "") => new ProjectTask
    {
        Id = id, Name = name, Level = level, Duration = days, Predecessors = ParseLinks(preds),
        Resources = res.Length == 0 ? [] : res.Split(',', StringSplitOptions.TrimEntries), Notes = notes,
    }.Also(t => { if (behind) BehindNames.Add(name); });

    private static ProjectTask Also(this ProjectTask t, Action<ProjectTask> a) { a(t); return t; }

    private static ProjectTask S(int id, string name, int level = 0, string preds = "") => T(id, name, level, 0, preds);

    public static Link[] ParseLinks(string text) => Link.ParseList(text, out var links) is { } error ? throw new FormatException(error) : links;

    private static DateTime WeeksAgo(int weeks) => WorkCalendar.MondayOf(DateTime.Today).AddDays(-7 * weeks);

    /// <summary>Builds fresh copies of the starter projects, with progress filled in up to today.</summary>
    public static List<Project> Create() =>
    [
        new Project
        {
            Name = "PlanHawk 1.0", Color = "#2BB59E", Category = "Bytehawk Studio", Manager = "Maya Chen",
            Description = "From the shell to the first full release: task sheet, Gantt chart, dependencies and saving projects.",
            StartDate = WeeksAgo(5),
            Tasks =
            [
                S(1, "Planning"),
                T(2, "Gather the feature list", 1, 3, "", "Maya Chen", notes: "Everything Microsoft Project does that people actually use."),
                T(3, "Write the spec", 1, 5, "2", "Maya Chen, Leo Park"),
                T(4, "Spec signed off", 1, 0, "3"),
                S(5, "Design"),
                T(6, "Hawkline mockups", 1, 6, "4", "Priya Shah"),
                T(7, "Icon and branding", 1, 3, "6SS+2", "Priya Shah"),
                T(8, "Design review", 1, 0, "6, 7"),
                S(9, "Build"),
                T(10, "Shell and sidebar", 1, 5, "8", "Leo Park"),
                T(11, "Gantt chart", 1, 10, "10", "Leo Park", behind: true, notes: "Zoom, timescale, bars, milestones, today line."),
                T(12, "Task sheet", 1, 8, "10SS+3", "Sam Ortiz"),
                T(13, "Dependencies and scheduling", 1, 9, "11SS+4, 12", "Leo Park, Sam Ortiz", notes: "Finish-to-start, start-to-start, lag, critical path."),
                T(14, "Save and open projects", 1, 7, "12", "Sam Ortiz"),
                T(15, "Feature complete", 1, 0, "13, 14"),
                S(16, "Test and release"),
                T(17, "Self-test and screenshots", 1, 4, "15", "Sam Ortiz"),
                T(18, "Beta on the family PCs", 1, 5, "17", "Maya Chen"),
                T(19, "Fix beta bugs", 1, 4, "18", "Leo Park, Sam Ortiz"),
                T(20, "Installer and launcher entry", 1, 2, "15", "Leo Park"),
                T(21, "PlanHawk 1.0 released", 1, 0, "19, 20"),
            ],
        }.Schedule().Seed(),
        new Project
        {
            Name = "Kitchen remodel", Color = "#F2A93B", Category = "Home", Manager = "Contractor",
            Description = "New cabinets, countertops and backsplash, with plumbing and electrical updated along the way.",
            StartDate = WeeksAgo(2),
            Tasks =
            [
                S(1, "Prep"),
                T(2, "Finalize the layout", 1, 2, "", "Family, Contractor"),
                T(3, "Order cabinets", 1, 1, "2", "Family"),
                T(4, "Cabinets delivered", 1, 0, "3FS+15", notes: "About three weeks after ordering."),
                T(5, "Demolition", 1, 3, "2FS+5", "Contractor"),
                S(6, "Rough-in"),
                T(7, "Plumbing rough-in", 1, 3, "5", "Plumber"),
                T(8, "Electrical rough-in", 1, 3, "5SS+1, 5", "Electrician", behind: true),
                T(9, "City inspection passed", 1, 0, "7, 8", "City inspector"),
                S(10, "Finish"),
                T(11, "Drywall and paint", 1, 5, "9", "Contractor"),
                T(12, "Install cabinets", 1, 3, "4, 11", "Contractor"),
                T(13, "Countertop template", 1, 1, "12", "Countertop shop"),
                T(14, "Countertops installed", 1, 1, "13FS+7", "Countertop shop"),
                T(15, "Backsplash tile", 1, 2, "14", "Contractor"),
                T(16, "Hook up appliances", 1, 1, "14", "Plumber, Electrician"),
                T(17, "Kitchen done!", 1, 0, "15, 16"),
            ],
        }.Schedule().Seed(),
        new Project
        {
            Name = "Family reunion", Color = "#7C5CFF", Category = "Personal", Manager = "Family",
            Description = "A big family get-together: date, venue, invitations, food, games and a photo slideshow.",
            StartDate = WeeksAgo(1),
            Tasks =
            [
                T(1, "Pick a date", 0, 3, "", "Family"),
                T(2, "Date chosen", 0, 0, "1"),
                T(3, "Book the venue", 0, 2, "2", "Family"),
                T(4, "Send invitations", 0, 2, "3", "Family"),
                T(5, "RSVPs due", 0, 0, "4FS+15"),
                T(6, "Plan the menu", 0, 3, "2FS+3", "Family"),
                T(7, "Order food", 0, 1, "5, 6", "Family"),
                T(8, "Games and activities", 0, 4, "4", "Family"),
                T(9, "Photo slideshow", 0, 5, "4SS+5", "Family"),
                T(10, "Reunion day", 0, 0, "7, 8, 9FS+3"),
            ],
        }.Schedule().Seed(),
    ];

    /// <summary>Progress as if work had gone to plan, with a couple of tasks behind so the views have something to show.</summary>
    private static Project Seed(this Project p)
    {
        foreach (var t in p.Leaves)
        {
            double expected = t.ExpectedPercent;
            if (BehindNames.Contains(t.Name) && !t.IsMilestone) expected = expected >= 100 ? 60 : expected * 0.5;
            t.Progress = Math.Round(expected / 5) * 5;
        }
        return p.Schedule();
    }
}
