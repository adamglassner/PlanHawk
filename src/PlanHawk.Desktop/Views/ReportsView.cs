using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>
/// Reports: a project dashboard with progress, phases, work by person, a burndown chart, milestones, tasks that are
/// behind, the critical path and (once a baseline is set) how the plan has moved. Copy it as a picture or print it.
/// </summary>
public sealed class ReportsView : UserControl
{
    public Project Project { get; private set; } = PageParts.Current;
    private readonly StackPanel _report = new();

    public ReportsView()
    {
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) { Project = PageParts.Current; Build(); }

    /// <summary>Work days still to do if everything goes to plan, at each working day of the project.</summary>
    public static double PlannedRemaining(Project p, int day) =>
        p.Leaves.Where(t => t.Duration > 0).Sum(t => t.Duration - Math.Clamp(day - t.StartIndex, 0, t.Duration));

    /// <summary>Work days still to do, from the % complete people entered.</summary>
    public static double ActualRemaining(Project p) =>
        p.Leaves.Where(t => t.Duration > 0).Sum(t => t.Duration * (1 - t.PercentComplete / 100.0));

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Report, "Reports", $"How {Project.Name} is going, at a glance.",
            Ui.Btn(Ic.Clipboard, "Copy as picture", () => PageParts.CopyPicture(_report, "report")),
            Ui.Btn(Ic.Download, "Save as PNG", () => PageParts.SavePicture(_report, Project.Name + " report")),
            Ui.Btn(Ic.Print, "Print", Print, "PrimaryButton")));
        root.Children.Add(PageParts.ProjectChips(Project, p => { Project = p; Build(); }, "ReportsProject"));

        _report.Children.Clear();
        if (_report.Parent is Panel old) old.Children.Remove(_report);
        var p = Project;
        var leaves = p.Leaves;
        int done = leaves.Count(t => t.State == TaskState.Complete);
        int late = leaves.Count(t => t.State == TaskState.Late);
        int critical = leaves.Count(t => t.IsCritical && t.State != TaskState.Complete);
        var summary = p.Tasks.FirstOrDefault(t => t.BaselineFinish != null) is null ? null : p.Tasks.Where(t => t.FinishVariance != null).Max(t => t.FinishVariance);
        string? finishNote = summary is { } v ? v > 0 ? $"{Ui.Count(v, "day")} later than the baseline" : v < 0 ? $"{Ui.Count(-v, "day")} ahead of the baseline" : "On the baseline" : null;
        _report.Children.Add(PageParts.KpiRow(
            PageParts.Kpi("Complete", $"{p.PercentComplete:0}%", "Brush.Accent", $"{done} of {Ui.Count(leaves.Length, "task")} done"),
            PageParts.Kpi("Behind", late.ToString(), late > 0 ? "Brush.Warn" : "Brush.Positive", late > 0 ? "Less done than the dates say" : "Everything on track"),
            PageParts.Kpi("Critical", critical.ToString(), critical > 0 ? "Brush.Critical" : null, "Tasks that set the finish date"),
            PageParts.Kpi("Finish", p.FinishDate.ToString("MMM d"), summary > 0 ? "Brush.Danger" : null, finishNote ?? WorkCalendar.Long(p.FinishDate))));

        _report.Children.Add(PageParts.Pair(Phases(), People()));
        _report.Children.Add(PageParts.Pair(Burndown(), Milestones()));
        _report.Children.Add(PageParts.Pair(TaskList("Behind schedule", Ic.Warning, leaves.Where(t => t.State == TaskState.Late).OrderBy(t => t.Finish), t => $"{t.PercentComplete:0}% done", "Brush.Warn", "Nothing is behind."),
                                            TaskList("Critical path", Ic.Branch, leaves.Where(t => t.IsCritical && t.State != TaskState.Complete).OrderBy(t => t.StartIndex), t => WorkCalendar.Short(t.Finish), null, "No unfinished critical tasks.")));
        if (p.HasBaseline) _report.Children.Add(Variance());
        root.Children.Add(_report);
        Content = root;
    }

    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        try
        {
            var bmp = PageParts.Render(_report);
            double scale = Math.Min(dialog.PrintableAreaWidth / _report.ActualWidth, dialog.PrintableAreaHeight / _report.ActualHeight);
            var image = new Image { Source = bmp, Width = _report.ActualWidth * scale * 0.95, Height = _report.ActualHeight * scale * 0.95 };
            image.Measure(new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight));
            image.Arrange(new Rect(new Point(dialog.PrintableAreaWidth * 0.025, dialog.PrintableAreaHeight * 0.025), image.DesiredSize));
            dialog.PrintVisual(image, $"{Project.Name} report");
        }
        catch (Exception ex) { Toaster.Show("Couldn't print: " + ex.Message); }
    }

    private FrameworkElement Phases()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Tree, "Progress by phase"));
        var phases = Project.Tasks.Where(t => t.Level == 0).ToList();
        foreach (var t in phases.Take(10))
            sp.Children.Add(PageParts.BarRow(t.Name, t.PercentComplete, 100, $"{t.PercentComplete:0}%", t.State == TaskState.Late ? "Brush.Warn" : t.PercentComplete >= 100 ? "Brush.Positive" : "Brush.Accent"));
        if (phases.Count > 10) sp.Children.Add(Ui.Text($"and {phases.Count - 10} more", muted: true, size: 12));
        return Ui.Card(sp);
    }

    private FrameworkElement People()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.People, "Work by person"));
        var names = Project.ResourceNames;
        if (names.Length == 0) sp.Children.Add(PageParts.Empty("Nobody is assigned to tasks yet."));
        var work = names.Select(n => (Name: n, Days: Project.TasksFor(n).Sum(t => t.Duration), Over: Project.OverallocatedDays(n).Count > 0)).OrderByDescending(x => x.Days).ToList();
        double max = work.Count == 0 ? 1 : Math.Max(1, work.Max(x => x.Days));
        foreach (var (name, days, over) in work.Take(10))
            sp.Children.Add(PageParts.BarRow(name, days, max, Ui.Count(days, "day"), over ? "Brush.Danger" : "Brush.Bar"));
        if (work.Any(x => x.Over)) sp.Children.Add(Ui.Wrap("Red: overbooked at some point. Resources > Level resources can fix it.", muted: true, size: 12).Also(w => w.Margin = new Thickness(0, 6, 0, 0)));
        return Ui.Card(sp);
    }

    private FrameworkElement Burndown()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Trending, "Work remaining"));
        var canvas = new Canvas { Height = 170, ClipToBounds = true };
        var p = Project;
        canvas.SizeChanged += (_, _) =>
        {
            canvas.Children.Clear();
            double w = canvas.ActualWidth, h = canvas.Height - 22;
            int span = Math.Max(1, p.WorkDays);
            double total = Math.Max(1, PlannedRemaining(p, 0));
            double X(double day) => day / span * w;
            double Y(double remaining) => 6 + (1 - remaining / total) * (h - 6);
            var axis = new Rectangle { Width = w, Height = 1 };
            axis.SetResourceReference(Shape.FillProperty, "Brush.Border");
            Canvas.SetTop(axis, h);
            canvas.Children.Add(axis);
            var planned = new Polyline { StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round };
            planned.SetResourceReference(Shape.StrokeProperty, "Brush.Bar");
            for (int d = 0; d <= span; d++) planned.Points.Add(new Point(X(d), Y(PlannedRemaining(p, d))));
            canvas.Children.Add(planned);
            int today = Math.Clamp(p.Calendar.WorkdaysBetween(p.StartDate, DateTime.Today), 0, span);
            var line = new Rectangle { Width = 2, Height = h };
            line.SetResourceReference(Shape.FillProperty, "Brush.Today");
            line.Opacity = 0.6;
            Canvas.SetLeft(line, X(today));
            canvas.Children.Add(line);
            double actual = ActualRemaining(p);
            var dot = new Ellipse { Width = 12, Height = 12 };
            dot.SetResourceReference(Shape.FillProperty, actual > PlannedRemaining(p, today) + 0.5 ? "Brush.Warn" : "Brush.Positive");
            Canvas.SetLeft(dot, X(today) - 6);
            Canvas.SetTop(dot, Y(actual) - 6);
            canvas.Children.Add(dot);
            var start = Ui.Text(WorkCalendar.Short(p.StartDate), muted: true, size: 11);
            Canvas.SetTop(start, h + 4);
            canvas.Children.Add(start);
            var end = Ui.Text(WorkCalendar.Short(p.FinishDate), muted: true, size: 11);
            end.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(end, w - end.DesiredSize.Width);
            Canvas.SetTop(end, h + 4);
            canvas.Children.Add(end);
        };
        sp.Children.Add(canvas);
        double plannedNow = PlannedRemaining(p, Math.Clamp(p.Calendar.WorkdaysBetween(p.StartDate, DateTime.Today), 0, Math.Max(1, p.WorkDays)));
        double actualNow = ActualRemaining(p);
        sp.Children.Add(Ui.Wrap($"Line: work left if everything goes to plan. Dot: work left now ({actualNow:0} days, plan says {plannedNow:0}).", muted: true, size: 12).Also(w => w.Margin = new Thickness(0, 8, 0, 0)));
        return Ui.Card(sp);
    }

    private FrameworkElement Milestones()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Milestone, "Milestones"));
        var list = Project.Milestones.OrderBy(t => t.Finish).ToList();
        if (list.Count == 0) sp.Children.Add(PageParts.Empty("This project has no milestones."));
        foreach (var m in list.Take(8))
            sp.Children.Add(PageParts.TaskLink(m, m.State == TaskState.Complete ? "Reached" : m.State == TaskState.Late ? "Missed · " + WorkCalendar.Short(m.Finish) : WorkCalendar.Short(m.Finish),
                m.State == TaskState.Complete ? "Brush.Positive" : m.State == TaskState.Late ? "Brush.Danger" : null));
        return Ui.Card(sp);
    }

    private static FrameworkElement TaskList(string title, string glyph, IEnumerable<ProjectTask> tasks, Func<ProjectTask, string> right, string? brush, string empty)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(glyph, title));
        var list = tasks.ToList();
        if (list.Count == 0) sp.Children.Add(PageParts.Empty(empty));
        foreach (var t in list.Take(8)) sp.Children.Add(PageParts.TaskLink(t, right(t), brush));
        if (list.Count > 8) sp.Children.Add(Ui.Text($"and {list.Count - 8} more", muted: true, size: 12));
        return Ui.Card(sp);
    }

    private FrameworkElement Variance()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Target, "Plan vs. baseline"));
        var moved = Project.Tasks.Where(t => t.FinishVariance is not null and not 0).OrderByDescending(t => t.FinishVariance).ToList();
        if (moved.Count == 0) sp.Children.Add(PageParts.Empty("Every task still finishes on its baseline date."));
        foreach (var t in moved.Take(12))
        {
            int v = t.FinishVariance!.Value;
            sp.Children.Add(PageParts.TaskLink(t, $"baseline {WorkCalendar.Short(t.BaselineFinish!.Value)} → {WorkCalendar.Short(t.Finish)}  ({(v > 0 ? "+" : "")}{v}d)", v > 0 ? "Brush.Danger" : "Brush.Positive"));
        }
        return Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 0, 18));
    }
}
