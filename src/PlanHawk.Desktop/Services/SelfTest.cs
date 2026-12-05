using System.IO;
using System.Windows;
using System.Windows.Threading;
using PlanHawk.Models;
using PlanHawk.Services;
using PlanHawk.Views;

namespace PlanHawk.Services;

/// <summary>
/// <c>PlanHawk.exe --self-test &lt;file&gt;</c>: opens every page in light and dark mode and every starter project and task, then adds, edits, links, indents, saves and deletes tasks and projects in a temporary folder; writes PASS/FAIL lines to the file and exits with the number of failures. Used by CI.
/// </summary>
public static class SelfTest
{
    public static string? OutputFile { get; set; }
    public static bool IsRunning => OutputFile != null;

    private static readonly List<string> Lines = [];
    private static int _failures;

    public static void RecordUnhandled(Exception ex) => Fail("unhandled", ex);

    private static void Pass(string what) => Lines.Add($"PASS  {what}");

    private static void Fail(string what, Exception ex)
    {
        _failures++;
        Lines.Add($"FAIL  {what}: {ex.GetType().Name}: {ex.Message}");
    }

    private static async Task Check(string what, Func<Task> action)
    {
        try { await action(); Pass(what); }
        catch (Exception ex) { Fail(what, ex); }
    }

    public static Task Idle() => Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    public static async Task<int> RunAsync(MainWindow window)
    {
        Lines.Add($"PlanHawk {App.VersionText} self-test, {DateTime.Now:yyyy-MM-dd h:mm tt}");
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            foreach (var module in ModuleCatalog.All)
            {
                await Check($"{mode}: {module.Title}", async () =>
                {
                    window.GoTo(module.Key, force: true);
                    await Idle();
                    if (window.CurrentPage == null) throw new InvalidOperationException("no page shown");
                });
            }
            foreach (var project in ProjectStore.Projects)
            {
                await Check($"{mode}: Gantt chart for {project.Name}", async () =>
                {
                    window.OpenProject(project, "gantt");
                    await Idle();
                    var view = window.CurrentPage as GanttView ?? throw new InvalidOperationException("Gantt chart not shown");
                    if (view.Project != project) throw new InvalidOperationException("wrong project");
                    foreach (var task in project.Tasks) { view.Select(task); if (view.Selected != task) throw new InvalidOperationException($"could not select {task.Name}"); }
                    await Idle();
                    foreach (var summary in project.Tasks.Where(t => t.IsSummary))
                    {
                        int before = view.VisibleTasks.Count;
                        view.ToggleCollapse(summary);
                        if (view.VisibleTasks.Count != before - summary.Descendants.Count()) throw new InvalidOperationException($"collapsing {summary.Name} hid the wrong rows");
                        view.ToggleCollapse(summary);
                        if (view.VisibleTasks.Count != before) throw new InvalidOperationException($"expanding {summary.Name} didn't bring its rows back");
                    }
                    foreach (var scale in Enum.GetValues<TimeScale>()) { view.SetScale(scale); await Idle(); }
                    view.ToggleCritical();
                    await Idle();
                    if (!project.Leaves.Any(t => t.IsCritical)) throw new InvalidOperationException("no critical path");
                    view.ToggleCritical();
                    view.ScrollToToday();
                });
                await Check($"{mode}: schedule for {project.Name} follows its dependencies", () =>
                {
                    foreach (var (from, to, link) in project.Links)
                    {
                        int need = (link.Type == LinkType.SS ? from.StartIndex : from.EndIndex) + link.Lag;
                        if (to.StartIndex < need) throw new InvalidOperationException($"{to.Name} starts before {from.Name} allows");
                    }
                    foreach (var t in project.Tasks)
                        if (t.Project.Calendar.IsWorkday(t.Start) == false || t.Finish < t.Start) throw new InvalidOperationException($"bad dates on {t.Name}");
                    return Task.CompletedTask;
                });
                await Check($"{mode}: Dependencies for {project.Name}", async () =>
                {
                    window.OpenProject(project, "dependencies");
                    await Idle();
                    var view = window.CurrentPage as NetworkView ?? throw new InvalidOperationException("Dependencies page not shown");
                    if (view.NodeCount != project.Leaves.Length) throw new InvalidOperationException($"{view.NodeCount} boxes for {project.Leaves.Length} tasks");
                    foreach (var task in project.Leaves) view.Select(task);
                    view.ToggleCritical();
                    view.Select(null);
                    await Idle();
                });
            }
            await Check($"{mode}: Tasks filters", async () =>
            {
                window.GoTo("tasks", force: true);
                await Idle();
                var view = window.CurrentPage as TasksView ?? throw new InvalidOperationException("Tasks page not shown");
                if (view.RowCount != ProjectStore.AllLeaves.Count()) throw new InvalidOperationException($"{view.RowCount} rows, expected {ProjectStore.AllLeaves.Count()}");
                foreach (var p in ProjectStore.Projects)
                {
                    view.SetProjectFilter(p);
                    if (view.RowCount != p.Leaves.Length) throw new InvalidOperationException($"filter {p.Name}: {view.RowCount} rows");
                }
                view.SetProjectFilter(null);
                foreach (var state in Enum.GetValues<TaskState>()) view.SetStateFilter(state);
                view.SetStateFilter(null);
                await Idle();
            });
            await Check($"{mode}: open a task from Tasks", async () =>
            {
                var task = ProjectStore.Projects[1].Leaves[3];
                window.OpenTask(task);
                await Idle();
                if ((window.CurrentPage as GanttView)?.Selected != task) throw new InvalidOperationException("task not selected on the Gantt chart");
            });
            await Check($"{mode}: toast", async () => { Toaster.Soon("Self-test"); await Idle(); });
        }
        await EditingTests(window);
        Lines.Add(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
        try { File.WriteAllLines(OutputFile!, Lines); } catch { /* nothing else we can do */ }
        return _failures;
    }

    private static void Expect(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    /// <summary>The 0.2.0 features: projects, adding/editing/deleting tasks, indent/outdent, links, progress and saving.</summary>
    private static async Task EditingTests(MainWindow window)
    {
        App.ApplyTheme(AppTheme.Light);
        Project p = null!;
        GanttView view = null!;
        ProjectTask a = null!, b = null!, c = null!;

        await Check("starter projects were created and saved", () =>
        {
            Expect(ProjectStore.Projects.Count == 3, $"{ProjectStore.Projects.Count} projects");
            Expect(File.Exists(ProjectStore.FilePath), "projects.json missing");
            Expect(ProjectStore.ReadBack().Count == 3, "saved file doesn't have the starter projects");
            return Task.CompletedTask;
        });

        await Check("predecessor text is read like Microsoft Project's", () =>
        {
            Expect(Link.ParseList("3, 6ss+2, 4FS+15d; 7-1d", out var links) == null, "valid list rejected");
            Expect(links.Length == 4 && links[1] == new Link(6, LinkType.SS, 2) && links[2] == new Link(4, LinkType.FS, 15) && links[3] == new Link(7, LinkType.FS, -1), "parsed wrong");
            Expect(Link.ParseList("three", out _) != null, "nonsense accepted");
            Expect(Link.ParseList("", out var none) == null && none.Length == 0, "empty not accepted");
            return Task.CompletedTask;
        });

        await Check("new project", async () =>
        {
            int before = ProjectStore.Projects.Count;
            p = ProjectStore.AddProject("Self-test project", ProjectStore.NextColor(), WorkCalendar.MondayOf(DateTime.Today), "Test", "Tester", "Made by the self-test");
            Expect(ProjectStore.Projects.Count == before + 1, "not added");
            Expect(p.Tasks.Count == 1 && p.Tasks[0].Name == "First task", "should start with one task");
            window.OpenProject(p, "gantt");
            await Idle();
            view = window.CurrentPage as GanttView ?? throw new InvalidOperationException("Gantt chart not shown");
            Expect(view.Project == p, "wrong project on the Gantt chart");
        });

        await Check("add tasks and edit them", async () =>
        {
            a = p.Tasks[0];
            p.UpdateTask(a, "Plan", 3, 0, [], ["Sam"], "First things first");
            view.Select(a);
            b = view.AddTask() ?? throw new InvalidOperationException("no task added");
            p.UpdateTask(b, "Build", 5, 0, [], ["Sam", "Lee"], "");
            c = view.AddTask() ?? throw new InvalidOperationException("no task added");
            p.UpdateTask(c, "Ship it", 0, 0, [], [], "");
            ProjectStore.Commit(p);
            await Idle();
            Expect(string.Join(",", p.Tasks.Select(t => t.Name)) == "Plan,Build,Ship it", "wrong order: " + string.Join(",", p.Tasks.Select(t => t.Name)));
            Expect(p.Tasks.Select(t => t.Id).SequenceEqual([1, 2, 3]), "IDs not renumbered");
            Expect(c.IsMilestone && view.VisibleTasks.Count == 3, "milestone or rows wrong");
            Expect(view.Selected == c, "new task not selected");
        });

        await Check("link to the task above, and loops are refused", async () =>
        {
            view.Select(b);
            view.LinkSelected();
            view.Select(c);
            view.LinkSelected();
            await Idle();
            Expect(b.Predecessors.Single().PredecessorId == a.Id && c.Predecessors.Single().PredecessorId == b.Id, "links not added");
            Expect(b.StartIndex == a.EndIndex && c.StartIndex == b.EndIndex, "not rescheduled");
            Expect(p.CheckLinks(a, [new Link(c.Id)]) != null, "loop allowed");
            Expect(p.CheckLinks(a, [new Link(a.Id)]) != null, "self link allowed");
            Expect(p.CheckLinks(a, [new Link(99)]) != null, "missing task allowed");
            Expect(p.LinkToAbove(c) != null, "duplicate link allowed");
        });

        await Check("progress", async () =>
        {
            view.Select(a);
            view.SetSelectedProgress(100);
            view.Select(b);
            view.SetSelectedProgress(50);
            await Idle();
            Expect(a.PercentComplete == 100 && a.State == TaskState.Complete, "a not complete");
            Expect(b.PercentComplete == 50, "b not 50%");
            Expect(p.PercentComplete == Math.Round((100 * 3 + 50 * 5) / 8.0), $"project % is {p.PercentComplete}");
        });

        await Check("indent and outdent (summary tasks)", async () =>
        {
            view.Select(b);
            view.IndentSelected();
            await Idle();
            Expect(a.IsSummary && b.Parent == a, "Build should be under Plan");
            Expect(p.LastDroppedLinks == 1 && b.Predecessors.Length == 0, "link to its own summary should be dropped");
            Expect(a.PercentComplete == 50, "summary progress should come from its tasks");
            view.Select(c);
            view.IndentSelected();
            Expect(c.Parent == a, "Ship it should be under Plan");
            view.SetSelectedProgress(0);
            view.Select(a);
            view.SetSelectedProgress(100);
            Expect(b.Progress == 100 && c.Progress == 100, "summary progress should set its tasks");
            view.Select(c);
            view.OutdentSelected();
            Expect(c.Level == 0 && c.Parent == null, "outdent failed");
            view.Select(a);
            view.ToggleCollapse(a);
            Expect(view.VisibleTasks.Count == 2, "collapse after indent");
            view.ToggleCollapse(a);
            Expect(p.Indent(p.Tasks[0]) != null, "first task indented");
            await Idle();
        });

        await Check("insert milestone and summary task", async () =>
        {
            view.Select(c);
            var m = view.AddTask(milestone: true) ?? throw new InvalidOperationException("no milestone");
            Expect(m.IsMilestone && m.Id == 4, "milestone wrong");
            view.Select(c);
            var s = view.AddSummary() ?? throw new InvalidOperationException("no summary");
            Expect(s.IsSummary && c.Parent == s && s.Id == 3, "summary should sit where Ship it was, with Ship it under it");
            Expect(c.Predecessors.Single().PredecessorId == b.Id, "link should follow the renumbering");
            await Idle();
        });

        await Check("unlink", () =>
        {
            Expect(p.Unlink(c) == 1 && c.Predecessors.Length == 0, "unlink failed");
            p.UpdateTask(c, c.Name, c.Duration, 0, [new Link(b.Id, LinkType.SS, 2)], [], "");
            Expect(c.StartIndex == b.StartIndex + 2, "SS+2 not scheduled");
            ProjectStore.Commit(p);
            return Task.CompletedTask;
        });

        await Check("saved to disk and read back", () =>
        {
            var back = ProjectStore.ReadBack().FirstOrDefault(x => x.Name == "Self-test project") ?? throw new InvalidOperationException("project not saved");
            Expect(string.Join("|", back.Tasks.Select(t => $"{t.Name}:{t.Level}:{t.Duration}:{t.PredecessorText}:{t.Progress}:{t.ResourceText}")) ==
                   string.Join("|", p.Tasks.Select(t => $"{t.Name}:{t.Level}:{t.Duration}:{t.PredecessorText}:{t.Progress}:{t.ResourceText}")), "saved tasks differ");
            Expect(back.Tasks[0].Notes == "First things first" && back.StartDate == p.StartDate && back.Color == p.Color, "project details differ");
            return Task.CompletedTask;
        });

        await Check("delete a task keeps the other links right", async () =>
        {
            view.Select(b);
            view.DeleteSelected();
            await Idle();
            Expect(!p.Tasks.Contains(b) && p.Tasks.Select(t => t.Id).SequenceEqual(Enumerable.Range(1, p.Tasks.Count)), "not deleted or not renumbered");
            Expect(c.Predecessors.Length == 0, "link to a deleted task should go");
            int rows = p.Tasks.Count;
            var summary = p.Tasks.First(t => t.IsSummary && t != a);
            int under = summary.Descendants.Count();
            Expect(TaskActions.Delete(summary), "summary not deleted");
            Expect(p.Tasks.Count == rows - under - 1, "summary's tasks should go with it");
            while (p.Tasks.Count > 1) p.DeleteTask(p.Tasks[^1]);
            Expect(!TaskActions.Delete(p.Tasks[0]), "deleted the last task");
        });

        await Check("dialogs open and close", async () =>
        {
            var task = ProjectStore.Projects[0].Find(13);
            foreach (var d in new DialogShell[] { new TaskDialog(task, isNew: false), new TaskDialog(ProjectStore.Projects[0].Find(9), isNew: false), new ProjectDialog(ProjectStore.Projects[0]), new ProjectDialog(null), new ConfirmDialog("Delete project?", "Sure?", "Delete") })
            {
                d.Show();
                await Idle();
                d.Close();
            }
        });

        await Check("edit and delete a project", async () =>
        {
            p.Name = "Renamed by the self-test";
            ProjectStore.Commit(p);
            Expect(ProjectStore.ReadBack().Any(x => x.Name == "Renamed by the self-test"), "rename not saved");
            Expect(TaskActions.DeleteProject(p), "not deleted");
            await Idle();
            Expect(!ProjectStore.Projects.Contains(p) && !ProjectStore.ReadBack().Any(x => x.Name == "Renamed by the self-test"), "still there");
            Expect(window.CurrentProject != p && window.CurrentPage is GanttView g && g.Project == ProjectStore.Projects[0], "main window kept the deleted project");
        });

        // ----- 0.3.0: undo/redo, move, duplicate, search, export -----
        Project q = null!;
        GanttView gv = null!;
        await Check("move tasks up and down (with their subtasks)", async () =>
        {
            q = ProjectStore.AddProject("Self-test 2", ProjectStore.NextColor(), WorkCalendar.MondayOf(DateTime.Today), "", "", "");
            var first = q.Tasks[0];
            var x = q.InsertTask(first, "X", 2);
            var y = q.InsertTask(x, "Y", 3);
            var z = q.InsertTask(y, "Z", 1);
            Expect(q.Indent(z) == null, "indent Z");            // First, X, Y > Z
            q.UpdateTask(z, "Z", 1, 0, [new Link(x.Id)], [], "");
            ProjectStore.Commit(q);
            window.OpenProject(q, "gantt");
            await Idle();
            gv = (GanttView)window.CurrentPage!;
            gv.Select(y);
            gv.MoveSelectedUp();                                 // First, Y > Z, X
            Expect(string.Join(",", q.Tasks.Select(t => t.Name)) == "First task,Y,Z,X", "move up: " + string.Join(",", q.Tasks.Select(t => t.Name)));
            Expect(z.Parent == y && z.Predecessors.Single().PredecessorId == x.Id && x.Id == 4, "subtask or link didn't follow");
            gv.Select(y);
            gv.MoveSelectedDown();                               // First, X, Y > Z
            Expect(string.Join(",", q.Tasks.Select(t => t.Name)) == "First task,X,Y,Z", "move down: " + string.Join(",", q.Tasks.Select(t => t.Name)));
            Expect(q.MoveDown(y) != null && q.MoveUp(q.Tasks[0]) != null && q.MoveUp(z) != null, "moves past the edge allowed");
        });

        await Check("duplicate keeps links inside the copy", async () =>
        {
            var y = q.Tasks.First(t => t.Name == "Y");
            var x = q.Tasks.First(t => t.Name == "X");
            var z = q.Tasks.First(t => t.Name == "Z");
            // Inside Y: Z2 waits for Z, so the copy's Z2 should wait for the copied Z.
            var z2 = q.InsertTask(z, "Z2", 1);
            q.UpdateTask(z2, "Z2", 1, 0, [new Link(z.Id)], [], "");
            gv.Select(y);
            gv.DuplicateSelected();
            await Idle();
            var copy = gv.Selected!;
            Expect(copy.Name == "Y (copy)" && copy.Children.Count == 2 && copy.Id == y.Id + 3, "copy wrong");
            var cz = copy.Children[0];
            var cz2 = copy.Children[1];
            Expect(cz.Predecessors.Single().PredecessorId == x.Id, "link to a task outside the copy should stay");
            Expect(cz2.Predecessors.Single().PredecessorId == cz.Id, "link inside the copy should point at the copy");
        });

        await Check("undo and redo", async () =>
        {
            string Names() => string.Join(",", q.Tasks.Select(t => t.Name + ":" + t.Level));
            ProjectStore.Commit(q);
            string before = Names();
            int count = q.Tasks.Count;
            var x = q.Tasks.First(t => t.Name == "X");
            gv.Select(x);
            gv.DeleteSelected();
            Expect(q.Tasks.Count == count - 1, "not deleted");
            TaskActions.Undo();
            await Idle();
            Expect(Names() == before, "undo didn't bring it back: " + Names());
            Expect(window.CurrentPage is GanttView g && g.Project == q, "page lost the project");
            TaskActions.Redo();
            Expect(q.Tasks.Count == count - 1, "redo didn't delete again");
            TaskActions.Undo();
            var y = q.Tasks.First(t => t.Name == "Y");
            TaskActions.Outdent(y);   // refused (already top level) -> nothing to undo for it
            TaskActions.Indent(y);
            Expect(y.Level == 1, "indent");
            TaskActions.Undo();
            Expect(Names() == before, "undo indent: " + Names());
            Expect(ProjectStore.ReadBack().First(p => p.Name == "Self-test 2").Tasks.Count == count, "undo not saved");
        });

        await Check("search tasks", async () =>
        {
            gv.Search("z");
            await Idle();
            Expect(gv.Matches.Count == 4 && gv.Selected == gv.Matches[0], $"{gv.Matches.Count} matches for z");
            gv.NextMatch();
            Expect(gv.Selected == gv.Matches[1], "next match");
            gv.NextMatch(-1);
            Expect(gv.Selected == gv.Matches[0], "previous match");
            gv.Search("nothing like this");
            Expect(gv.Matches.Count == 0, "no matches expected");
            gv.Search("");
            window.GoTo("tasks", force: true);
            await Idle();
            var tv = (TasksView)window.CurrentPage!;
            tv.SetSearch("Maya");
            Expect(tv.RowCount > 0 && tv.ShownTasks.All(t => t.ResourceText.Contains("Maya")), "Tasks search");
            tv.SetSearch("");
            Expect(tv.RowCount == ProjectStore.AllLeaves.Count(), "search not cleared");
        });

        await Check("export to CSV", () =>
        {
            string path = Path.Combine(AppSettings.Root, "export-test.csv");
            ProjectStore.ExportCsv(path, ProjectStore.Projects[0].Tasks);
            var lines = File.ReadAllLines(path);
            Expect(lines.Length == ProjectStore.Projects[0].Tasks.Count + 1, $"{lines.Length} lines");
            Expect(lines[0].StartsWith("\uFEFFProject,ID") || lines[0].StartsWith("Project,ID"), "header");
            Expect(lines[13].Contains("\"11SS+4d, 12\""), "predecessors column: " + lines[13]);
            return Task.CompletedTask;
        });

        await Check("delete the second test project", () =>
        {
            Expect(TaskActions.DeleteProject(q), "not deleted");
            return Task.CompletedTask;
        });

        // ----- 0.4.0: every former "coming soon" feature -----
        Project cal = null!;
        await Check("calendar: holidays and working days move the schedule", async () =>
        {
            var monday = WorkCalendar.MondayOf(DateTime.Today).AddDays(7);
            cal = ProjectStore.AddProject("Self-test calendar", ProjectStore.NextColor(), monday, "", "", "");
            var a1 = cal.Tasks[0];
            cal.UpdateTask(a1, "Five days", 5, 0, [], ["Pat"], "");
            var a2 = cal.InsertTask(a1, "Next", 2);
            cal.UpdateTask(a2, "Next", 2, 0, [new Link(a1.Id)], ["Pat"], "");
            ProjectStore.Commit(cal);
            Expect(a1.Finish == monday.AddDays(4) && a2.Start == monday.AddDays(7), "Mon-Fri schedule wrong");
            TaskActions.ToggleDayOff(cal, monday.AddDays(2));                    // Wednesday off
            Expect(a1.Finish == monday.AddDays(7), $"holiday ignored: finish {a1.Finish:d}");
            Expect(cal.Calendar.Holidays.Count == 1 && !cal.Calendar.IsWorkday(monday.AddDays(2)), "holiday not added");
            TaskActions.ToggleDayOff(cal, monday.AddDays(2));                    // back to working
            Expect(cal.Calendar.Holidays.Count == 0 && a1.Finish == monday.AddDays(4), "working day not restored");
            TaskActions.SetWorkingDays(cal, [true, true, true, true, true, true, false]);   // Saturdays too
            Expect(a2.Start == monday.AddDays(5), $"Saturday not used: {a2.Start:d}");
            TaskActions.AddHoliday(cal, new Holiday(monday.AddDays(14), monday.AddDays(18), "Week off"));
            var back = ProjectStore.ReadBack().First(x => x.Name == "Self-test calendar");
            Expect(back.Calendar.WorkingDaysCode == "1111110" && back.Calendar.Holidays.Single().Name == "Week off", "calendar not saved");
            TaskActions.Undo();
            Expect(cal.Calendar.Holidays.Count == 0, "undo holiday");
            TaskActions.SetWorkingDays(cal, [true, true, true, true, true, false, false]);
            window.SetCurrentProject(cal);
            window.GoTo("calendar", force: true);
            await Idle();
            var cv = (CalendarView)window.CurrentPage!;
            cv.ShowMonth(monday);
            Expect(cv.TasksOn(monday).Contains(cal.Tasks[0]), "task not on its day");
            await Idle();
        });

        await Check("baselines", async () =>
        {
            var a1 = cal.Tasks[0];
            Expect(!cal.HasBaseline, "no baseline yet");
            TaskActions.SetBaseline(cal);
            Expect(cal.HasBaseline && a1.BaselineFinish == a1.Finish && a1.FinishVariance == 0, "baseline not set");
            cal.UpdateTask(a1, a1.Name, 7, 0, [], a1.Resources, "");
            ProjectStore.Commit(cal);
            Expect(a1.FinishVariance == 2 && cal.Tasks[1].FinishVariance == 2, $"variance {a1.FinishVariance}");
            Expect(ProjectStore.ReadBack().First(x => x.Name == "Self-test calendar").Tasks[0].BaselineFinish == a1.BaselineFinish, "baseline not saved");
            window.OpenProject(cal, "gantt");
            await Idle();
            TaskActions.ClearBaseline(cal);
            Expect(!cal.HasBaseline, "baseline not cleared");
        });

        await Check("resources: pool, rename, remove, overbooking and leveling", async () =>
        {
            var a1 = cal.Tasks[0];
            var a3 = cal.InsertTask(cal.Tasks[^1], "Parallel", 3);
            cal.UpdateTask(a3, "Parallel", 3, 0, [], ["Pat"], "");
            ProjectStore.Commit(cal);
            Expect(cal.OverallocatedDays("Pat").Count == 3, $"overbooked days {cal.OverallocatedDays("Pat").Count}");
            TaskActions.LevelResources(cal);
            Expect(cal.OverallocatedDays("Pat").Count == 0 && cal.Tasks.Any(t => t.LevelingDelay > 0), "leveling didn't fix it");
            Expect(cal.Tasks[1].Start > a1.Start, "links broken by leveling");
            TaskActions.ClearLeveling(cal);
            Expect(cal.Tasks.All(t => t.LevelingDelay == 0) && cal.OverallocatedDays("Pat").Count == 3, "clear leveling");
            cal.ResourcePool.Add("Projector");
            cal.RenameResource("Pat", "Patricia");
            Expect(cal.ResourceNames.SequenceEqual(["Patricia", "Projector"]) && a1.Resources.Single() == "Patricia", "rename");
            TaskActions.RemoveResource(cal, "Projector");
            Expect(cal.ResourceNames.SequenceEqual(["Patricia"]), "remove");
            window.GoTo("resources", force: true);
            await Idle();
            var rv = (ResourcesView)window.CurrentPage!;
            Expect(rv.Names.Length == 1 && rv.Load("Patricia", WorkCalendar.MondayOf(cal.StartDate)) == 2, "usage strip");
        });

        await Check("board: dragging between columns sets progress", async () =>
        {
            window.GoTo("board", force: true);
            await Idle();
            var bv = (BoardView)window.CurrentPage!;
            Expect(bv.Project == cal && bv.Columns[0].Count == cal.Leaves.Length, "all should start in Not started");
            var t = cal.Leaves[0];
            bv.MoveTo(t, 1);
            Expect(t.PercentComplete == 50 && BoardView.ColumnOf(t) == 1, "In progress");
            bv = (BoardView)window.CurrentPage!;
            bv.MoveTo(t, 2);
            Expect(t.PercentComplete == 100, "Done");
            bv = (BoardView)window.CurrentPage!;
            bv.MoveTo(t, 0);
            Expect(t.PercentComplete == 0, "back to Not started");
            await Idle();
        });

        await Check("timeline", async () =>
        {
            window.GoTo("timeline", force: true);
            await Idle();
            var tv = (TimelineView)window.CurrentPage!;
            Expect(tv.UsingDefault && tv.Shown.Count == cal.Tasks.Count, "default picks top-level tasks");
            var t = cal.Tasks[0];
            tv.Toggle(t);
            tv = (TimelineView)window.CurrentPage!;
            Expect(!tv.UsingDefault && !tv.Shown.Contains(t) && tv.Shown.Count == cal.Tasks.Count - 1, "toggle off");
            tv.Toggle(t);
            Expect(t.OnTimeline, "toggle on");
            await Idle();
        });

        await Check("reports", async () =>
        {
            window.GoTo("reports", force: true);
            await Idle();
            Expect(ReportsView.PlannedRemaining(cal, 0) == cal.Leaves.Sum(t => t.Duration), "burndown start");
            Expect(ReportsView.PlannedRemaining(cal, cal.WorkDays) == 0, "burndown end");
            Expect(ReportsView.ActualRemaining(cal) == cal.Leaves.Sum(t => t.Duration), "nothing done yet");
        });

        await Check("templates", async () =>
        {
            var tpl = Template.BuiltIn.First(t => t.Name == "Software release");
            var p2 = ProjectStore.AddProject("From template", ProjectStore.NextColor(), DateTime.Today, "", "", "", tpl);
            Expect(p2.Tasks.Count == tpl.TaskCount && p2.Tasks.All(t => t.Progress == 0) && p2.Tasks.Last().Predecessors.Length == 2, "template project wrong");
            Expect(p2.Category == "Work", "template category");
            int before = ProjectStore.MyTemplates.Count;
            var mine = ProjectStore.SaveAsTemplate(cal, "My self-test template", "test");
            Expect(ProjectStore.MyTemplates.Count == before + 1 && File.Exists(Path.Combine(AppSettings.Root, "templates.json")), "template not saved");
            Expect(mine.TaskCount == cal.Tasks.Count, "template tasks");
            ProjectStore.LoadTemplates();
            Expect(ProjectStore.MyTemplates.Any(t => t.Name == "My self-test template"), "template not read back");
            window.GoTo("templates", force: true);
            await Idle();
            ProjectStore.DeleteTemplate(ProjectStore.MyTemplates.First(t => t.Name == "My self-test template"));
            Expect(ProjectStore.MyTemplates.Count == before, "template not deleted");
            ProjectStore.DeleteProject(p2);
        });

        await Check("Microsoft Project XML round trip", () =>
        {
            var src = ProjectStore.Projects[0];
            string path = Path.Combine(AppSettings.Root, "roundtrip.xml");
            MsProjectXml.Export(src, path);
            var r = MsProjectXml.Import(path);
            string Sig(Project p) => string.Join("|", p.Tasks.Select(t => $"{t.Name}:{t.Level}:{t.Duration}:{t.PredecessorText}:{t.Progress}:{t.ResourceText}"));
            Expect(Sig(r.Project) == Sig(src), "tasks differ after export and import");
            Expect(r.Project.Name == src.Name && r.Project.StartDate == src.StartDate && r.Project.FinishDate == src.FinishDate, "project dates differ");
            Expect(r.ConvertedLinks == 0 && r.SkippedLinks == 0, "links lost");
            return Task.CompletedTask;
        });

        await Check("tasks: group and sort", async () =>
        {
            window.GoTo("tasks", force: true);
            await Idle();
            var tv = (TasksView)window.CurrentPage!;
            int rows = tv.RowCount;
            foreach (var g in Enum.GetValues<TasksView.Grouping>()) { tv.SetGrouping(g); await Idle(); }
            tv.SetGrouping(TasksView.Grouping.Status);
            Expect(tv.RowCount == rows, "status grouping lost rows");
            foreach (var o in Enum.GetValues<TasksView.Sorting>()) tv.SetSorting(o);
            tv.SetSorting(TasksView.Sorting.Finish);
            Expect(tv.ShownTasks.Zip(tv.ShownTasks.Skip(1)).All(x => x.First.Finish <= x.Second.Finish), "not sorted by finish");
            tv.SetGrouping(TasksView.Grouping.Project);
            tv.SetSorting(TasksView.Sorting.Outline);
        });

        await Check("dependencies: layout options", async () =>
        {
            window.OpenProject(ProjectStore.Projects[0], "dependencies");
            await Idle();
            var nv = (NetworkView)window.CurrentPage!;
            nv.SetLayout(true, false);
            nv.SetLayout(true, true);
            nv.SetLayout(false, true);
            nv.SetLayout(false, false);
            Expect(nv.NodeCount == ProjectStore.Projects[0].Leaves.Length, "nodes");
            await Idle();
        });

        await Check("delete the calendar test project", () =>
        {
            Expect(TaskActions.DeleteProject(cal), "not deleted");
            return Task.CompletedTask;
        });

        await Check("pages still work after editing", async () =>
        {
            foreach (var module in ModuleCatalog.All)
            {
                window.GoTo(module.Key, force: true);
                await Idle();
            }
        });
    }
}
