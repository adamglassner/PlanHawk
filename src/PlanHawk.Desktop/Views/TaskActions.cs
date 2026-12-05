using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>
/// The editing commands behind the toolbars, menus and keyboard shortcuts on every page: they open the dialogs,
/// change the project, save, and say what happened. The views refresh themselves from <see cref="ProjectStore.Changed"/>.
/// </summary>
public static class TaskActions
{
    private static bool Automated => SelfTest.IsRunning || Screenshots.IsRunning;

    // ===== Tasks =====

    /// <summary>Inserts a task or milestone below the selected task and opens it so it can be named. Cancel takes it out again.</summary>
    public static ProjectTask? Add(Project p, ProjectTask? selected, bool milestone = false)
    {
        ProjectStore.Checkpoint(milestone ? "Insert milestone" : "Insert task");
        var task = p.InsertTask(selected, milestone ? "New milestone" : "New task", milestone ? 0 : 1);
        ProjectStore.Commit();
        if (Automated) return task;
        if (Edit(task, isNew: true)) return task.Project.Tasks.Contains(task) ? task : null;
        p.DeleteTask(task);
        ProjectStore.DropCheckpoint();
        ProjectStore.Commit();
        return null;
    }

    /// <summary>Puts a new summary task where the selected task is, with the selected task under it.</summary>
    public static ProjectTask? AddSummary(Project p, ProjectTask? selected)
    {
        ProjectStore.Checkpoint("Insert summary task");
        var summary = p.InsertSummary(selected);
        ProjectStore.Commit();
        if (Automated) return summary;
        var under = summary.Descendants.ToList();
        if (Edit(summary, isNew: true)) return summary;
        p.Edit(list =>
        {
            list.Remove(summary);
            foreach (var t in under) t.Level--;
        });
        ProjectStore.DropCheckpoint();
        ProjectStore.Commit();
        return null;
    }

    /// <summary>Task information. Returns true when something changed.</summary>
    public static bool Edit(ProjectTask task, bool isNew = false, bool focusPredecessors = false)
    {
        var d = new TaskDialog(task, isNew, focusPredecessors);
        if (d.ShowDialog() != true) return false;
        if (d.DeleteRequested) return Delete(task, confirm: false);
        if (!isNew) ProjectStore.Checkpoint("Edit task");
        task.Project.UpdateTask(task, d.NameText, d.Duration, d.Progress, d.Links, d.Resources, d.Notes);
        ProjectStore.Commit();
        return true;
    }

    public static bool Delete(ProjectTask task, bool confirm = true)
    {
        var p = task.Project;
        int rows = task.Descendants.Count() + 1;
        if (p.Tasks.Count <= rows)
        {
            Toaster.Show("A project needs at least one task. Add another before deleting this one.");
            return false;
        }
        if (confirm && task.IsSummary && !Automated &&
            new ConfirmDialog("Delete summary task?", $"\"{task.Name}\" and the {rows - 1} task{(rows == 2 ? "" : "s")} under it will be deleted, along with their links.", "Delete").ShowDialog() != true)
            return false;
        string name = task.Name;
        ProjectStore.Checkpoint("Delete task");
        p.DeleteTask(task);
        ProjectStore.Commit();
        Toaster.Show(rows == 1 ? $"Deleted \"{name}\"." : $"Deleted \"{name}\" and {rows - 1} task{(rows == 2 ? "" : "s")} under it.");
        return true;
    }

    public static bool Indent(ProjectTask task) => Run(task, "Indent", t => t.Project.Indent(t));
    public static bool Outdent(ProjectTask task) => Run(task, "Outdent", t => t.Project.Outdent(t));
    public static bool MoveUp(ProjectTask task) => Run(task, "Move up", t => t.Project.MoveUp(t));
    public static bool MoveDown(ProjectTask task) => Run(task, "Move down", t => t.Project.MoveDown(t));

    /// <summary>Checkpoint, change, report: undoes the checkpoint again when the change was refused.</summary>
    private static bool Run(ProjectTask task, string label, Func<ProjectTask, string?> change)
    {
        ProjectStore.Checkpoint(label);
        string? error = change(task);
        if (error != null) ProjectStore.DropCheckpoint();
        return Report(task.Project, error);
    }

    public static ProjectTask Duplicate(ProjectTask task)
    {
        ProjectStore.Checkpoint("Duplicate");
        var copy = task.Project.Duplicate(task);
        ProjectStore.Commit();
        return copy;
    }

    /// <summary>Ctrl+Z.</summary>
    public static void Undo()
    {
        string? what = ProjectStore.Undo();
        Toaster.Show(what == null ? "Nothing to undo." : $"Undid: {what}.");
    }

    /// <summary>Ctrl+Y.</summary>
    public static void Redo()
    {
        string? what = ProjectStore.Redo();
        Toaster.Show(what == null ? "Nothing to redo." : $"Redid: {what}.");
    }

    /// <summary>Asks where to save, then writes the tasks as a CSV file for Excel or GridHawk.</summary>
    public static void ExportCsv(IEnumerable<ProjectTask> tasks, string suggestedName)
    {
        var list = tasks.ToList();
        if (list.Count == 0) { Toaster.Show("There are no tasks to export."); return; }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export tasks", FileName = string.Concat(suggestedName.Split(System.IO.Path.GetInvalidFileNameChars())) + ".csv",
            Filter = "CSV for Excel or GridHawk (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true,
        };
        if (dialog.ShowDialog(MainWindow.Instance) != true) return;
        try
        {
            ProjectStore.ExportCsv(dialog.FileName, list);
            Toaster.Show($"Exported {Ui.Count(list.Count, "task")} to {System.IO.Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't export: " + ex.Message);
        }
    }

    private static bool Report(Project p, string? error)
    {
        if (error != null) { Toaster.Show(error); return false; }
        ProjectStore.Commit();
        if (p.LastDroppedLinks > 0)
            Toaster.Show(p.LastDroppedLinks == 1 ? "Removed 1 link: a task can't wait for its own summary task." : $"Removed {p.LastDroppedLinks} links: a task can't wait for its own summary task.");
        return true;
    }

    public static bool LinkToAbove(ProjectTask task)
    {
        var p = task.Project;
        var above = p.Tasks.ElementAtOrDefault(task.Id - 2);
        ProjectStore.Checkpoint("Link tasks");
        if (p.LinkToAbove(task) is { } error) { ProjectStore.DropCheckpoint(); Toaster.Show(error); return false; }
        ProjectStore.Commit();
        Toaster.Show($"\"{task.Name}\" now waits for \"{above?.Name}\".");
        return true;
    }

    public static bool Unlink(ProjectTask task)
    {
        ProjectStore.Checkpoint("Unlink");
        int n = task.Project.Unlink(task);
        if (n == 0) { ProjectStore.DropCheckpoint(); Toaster.Show($"\"{task.Name}\" has no links."); return false; }
        ProjectStore.Commit();
        Toaster.Show(n == 1 ? $"Removed 1 link from \"{task.Name}\"." : $"Removed {n} links from \"{task.Name}\".");
        return true;
    }

    public static void SetProgress(ProjectTask task, double percent)
    {
        ProjectStore.Checkpoint($"Mark {percent:0}% complete");
        task.Project.SetProgress(task, percent);
        ProjectStore.Commit();
    }

    // ===== Projects =====

    public static Project? NewProject(Template? template = null)
    {
        var d = new ProjectDialog(null, template);
        if (d.ShowDialog() != true) return null;
        ProjectStore.Checkpoint("New project");
        var p = ProjectStore.AddProject(d.NameText, d.ColorHex, d.StartDate, d.Category, d.Manager, d.Description, template);
        MainWindow.Instance?.OpenProject(p, "gantt");
        Toaster.Show($"Created \"{p.Name}\". Add tasks with the Task button or the Insert key.");
        return p;
    }

    public static bool EditProject(Project p)
    {
        var d = new ProjectDialog(p);
        if (d.ShowDialog() != true) return false;
        if (d.DeleteRequested) return DeleteProject(p, confirm: false);
        ProjectStore.Checkpoint("Edit project");
        p.Name = d.NameText;
        p.Color = d.ColorHex;
        p.StartDate = d.StartDate;
        p.Category = d.Category;
        p.Manager = d.Manager;
        p.Description = d.Description;
        ProjectStore.Commit(p);
        return true;
    }

    public static bool DeleteProject(Project p, bool confirm = true)
    {
        if (ProjectStore.Projects.Count <= 1)
        {
            Toaster.Show("This is your only project. Create another one before deleting it.");
            return false;
        }
        if (confirm && !Automated &&
            new ConfirmDialog("Delete project?", $"\"{p.Name}\" and its {p.Tasks.Count} tasks will be deleted. You can undo this with Ctrl+Z until you close PlanHawk.", "Delete project").ShowDialog() != true)
            return false;
        ProjectStore.Checkpoint("Delete project");
        ProjectStore.DeleteProject(p);
        Toaster.Show($"Deleted \"{p.Name}\".");
        return true;
    }

    // ===== Templates =====

    public static Template? SaveAsTemplate(Project p)
    {
        var d = new TextPromptDialog("Save as template", $"Keeps {p.Name}'s tasks, links, durations, people and calendar (not progress).",
            "Template name", p.Name, "Save template", secondLabel: "Description", secondValue: p.Description);
        if (d.ShowDialog() != true) return null;
        var t = ProjectStore.SaveAsTemplate(p, d.Value, d.SecondValue);
        Toaster.Show($"Saved \"{t.Name}\" to Templates.");
        return t;
    }

    public static void DeleteTemplate(Template t)
    {
        if (new ConfirmDialog("Delete template?", $"\"{t.Name}\" will be removed from your templates. Projects made from it stay as they are.", "Delete").ShowDialog() != true) return;
        ProjectStore.DeleteTemplate(t);
        Toaster.Show($"Deleted the \"{t.Name}\" template.");
    }

    // ===== Microsoft Project files =====

    /// <summary>Opens a Microsoft Project XML file as a new project.</summary>
    public static Project? OpenProjectFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open a Microsoft Project file",
            Filter = "Microsoft Project XML (*.xml)|*.xml|Microsoft Project (*.mpp)|*.mpp|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(MainWindow.Instance) != true) return null;
        return ImportFile(dialog.FileName);
    }

    public static Project? ImportFile(string path)
    {
        if (path.EndsWith(".mpp", StringComparison.OrdinalIgnoreCase))
        {
            new ConfirmDialog("Save it as XML first", "PlanHawk can't read .mpp files directly: it's Microsoft's own closed format. In Microsoft Project, choose File > Save As and pick \"XML Format (*.xml)\", then open that file here.", "OK").ShowDialog();
            return null;
        }
        try
        {
            var result = MsProjectXml.Import(path);
            ProjectStore.Checkpoint("Open project file");
            ProjectStore.Projects.Add(result.Project);
            ProjectStore.Commit();
            MainWindow.Instance?.OpenProject(result.Project, "gantt");
            string note = result.ConvertedLinks > 0 ? $" {Ui.Count(result.ConvertedLinks, "finish-to-finish or start-to-finish link")} became finish-to-start." : "";
            Toaster.Show($"Opened \"{result.Project.Name}\" ({Ui.Count(result.Project.Tasks.Count, "task")}).{note}");
            return result.Project;
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't open that file: " + ex.Message);
            return null;
        }
    }

    public static void ExportProjectXml(Project p)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save for Microsoft Project", FileName = string.Concat(p.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + ".xml",
            Filter = "Microsoft Project XML (*.xml)|*.xml", DefaultExt = ".xml", AddExtension = true,
        };
        if (dialog.ShowDialog(MainWindow.Instance) != true) return;
        try
        {
            MsProjectXml.Export(p, dialog.FileName);
            Toaster.Show($"Saved {System.IO.Path.GetFileName(dialog.FileName)}. Open it in Microsoft Project with File > Open.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't save: " + ex.Message); }
    }

    // ===== Baselines, leveling =====

    public static void SetBaseline(Project p)
    {
        if (p.HasBaseline && !Automated &&
            new ConfirmDialog("Replace the baseline?", $"{p.Name} already has a baseline. Saving a new one replaces it with today's plan.", "Replace").ShowDialog() != true)
            return;
        ProjectStore.Checkpoint("Set baseline");
        p.SetBaseline();
        ProjectStore.Commit(p);
        Toaster.Show("Baseline saved. The Gantt chart now shows the plan as thin gray bars, and Reports shows the variance.");
    }

    public static void ClearBaseline(Project p)
    {
        if (!p.HasBaseline) { Toaster.Show("This project has no baseline."); return; }
        ProjectStore.Checkpoint("Clear baseline");
        p.ClearBaseline();
        ProjectStore.Commit(p);
        Toaster.Show("Baseline cleared.");
    }

    public static void LevelResources(Project p)
    {
        ProjectStore.Checkpoint("Level resources");
        int moved = p.LevelResources();
        ProjectStore.Commit(p);
        Toaster.Show(moved == 0 ? "Nobody is overbooked, so nothing moved." : $"Leveled: {Ui.Count(moved, "task")} moved later so nobody has two at once. Undo with Ctrl+Z.");
    }

    public static void ClearLeveling(Project p)
    {
        ProjectStore.Checkpoint("Clear leveling");
        int n = p.ClearLeveling();
        ProjectStore.Commit(p);
        Toaster.Show(n == 0 ? "Nothing was leveled." : $"{Ui.Count(n, "task")} moved back to their earliest dates.");
    }

    // ===== Calendar =====

    public static void SetWorkingDays(Project p, bool[] days)
    {
        if (!days.Any(d => d)) { Toaster.Show("At least one day has to be a working day."); return; }
        ProjectStore.Checkpoint("Change working days");
        p.Calendar.SetWorkingDays(days);
        ProjectStore.Commit(p);
    }

    public static void AddHoliday(Project p, Holiday h)
    {
        ProjectStore.Checkpoint("Add day off");
        p.Calendar.Holidays.Add(h);
        p.Calendar.Holidays.Sort((a, b) => a.Start.CompareTo(b.Start));
        ProjectStore.Commit(p);
    }

    public static void RemoveHoliday(Project p, Holiday h)
    {
        ProjectStore.Checkpoint("Remove day off");
        p.Calendar.Holidays.Remove(h);
        ProjectStore.Commit(p);
    }

    /// <summary>Click a day on the Calendar page: working day ↔ day off.</summary>
    public static void ToggleDayOff(Project p, DateTime day)
    {
        if (p.Calendar.HolidayOn(day) is { } h)
        {
            ProjectStore.Checkpoint("Make it a working day");
            p.Calendar.Holidays.Remove(h);
            // A range keeps its other days.
            if (h.Start.Date < day.Date) p.Calendar.Holidays.Add(h with { End = day.Date.AddDays(-1) });
            if (h.End.Date > day.Date) p.Calendar.Holidays.Add(h with { Start = day.Date.AddDays(1) });
        }
        else if (p.Calendar.IsWorkingWeekday(day))
        {
            ProjectStore.Checkpoint("Day off");
            p.Calendar.Holidays.Add(new Holiday(day.Date, day.Date, "Day off"));
        }
        else
        {
            Toaster.Show($"{day:dddd}s aren't working days in this project. Change that under Working days.");
            return;
        }
        p.Calendar.Holidays.Sort((a, b) => a.Start.CompareTo(b.Start));
        ProjectStore.Commit(p);
    }

    // ===== Resources =====

    public static void AddResource(Project p)
    {
        var d = new TextPromptDialog("Add person", $"Add someone (or something, like equipment) to {p.Name}.", "Name", "", "Add",
            v => p.ResourceNames.Contains(v, StringComparer.CurrentCultureIgnoreCase) ? $"{v} is already in this project." : v.Contains(',') ? "Names can't contain commas." : null);
        if (d.ShowDialog() != true) return;
        ProjectStore.Checkpoint("Add person");
        p.ResourcePool.Add(d.Value);
        ProjectStore.Commit(p);
    }

    public static void RenameResource(Project p, string name)
    {
        var d = new TextPromptDialog("Rename", $"Renames {name} on every task in {p.Name}.", "Name", name, "Rename",
            v => !v.Equals(name, StringComparison.CurrentCultureIgnoreCase) && p.ResourceNames.Contains(v, StringComparer.CurrentCultureIgnoreCase) ? $"{v} is already in this project." : v.Contains(',') ? "Names can't contain commas." : null);
        if (d.ShowDialog() != true || d.Value == name) return;
        ProjectStore.Checkpoint("Rename person");
        p.RenameResource(name, d.Value);
        ProjectStore.Commit(p);
    }

    public static void RemoveResource(Project p, string name)
    {
        int n = p.TasksFor(name).Count();
        if (n > 0 && !Automated && new ConfirmDialog($"Remove {name}?", $"{name} will be taken off {Ui.Count(n, "task")} in {p.Name}.", "Remove").ShowDialog() != true) return;
        ProjectStore.Checkpoint("Remove person");
        p.RemoveResource(name);
        ProjectStore.Commit(p);
    }

    // ===== Timeline =====

    public static void SetOnTimeline(ProjectTask t, bool on)
    {
        ProjectStore.Checkpoint(on ? "Add to timeline" : "Remove from timeline");
        t.OnTimeline = on;
        ProjectStore.Commit();
    }
}
