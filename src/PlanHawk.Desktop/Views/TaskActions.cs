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

    public static Project? NewProject()
    {
        var d = new ProjectDialog(null);
        if (d.ShowDialog() != true) return null;
        ProjectStore.Checkpoint("New project");
        var p = ProjectStore.AddProject(d.NameText, d.ColorHex, d.StartDate, d.Category, d.Manager, d.Description);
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
}
