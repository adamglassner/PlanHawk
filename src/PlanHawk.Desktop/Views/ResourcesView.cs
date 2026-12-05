using System.Windows;
using System.Windows.Controls;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>
/// Resources: the people and equipment on a project, how much work each has, a week-by-week usage strip that shows
/// when anyone is overbooked, and leveling to fix it. Add, rename and remove people here.
/// </summary>
public sealed class ResourcesView : UserControl
{
    public Project Project { get; private set; } = PageParts.Current;
    public string[] Names { get; private set; } = [];

    public ResourcesView()
    {
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) { Project = PageParts.Current; Build(); }

    private void Build()
    {
        Names = Project.ResourceNames;
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Resources, "Resources", $"The people and equipment on {Project.Name}, and how busy they are.",
            Ui.Btn(Ic.Sync, "Level resources", () => TaskActions.LevelResources(Project), tooltip: "Move tasks later so nobody has two at once"),
            Ui.Btn(Ic.History, "Clear leveling", () => TaskActions.ClearLeveling(Project), tooltip: "Put leveled tasks back on their earliest dates"),
            Ui.Btn(Ic.PersonAdd, "Add person", () => TaskActions.AddResource(Project), "PrimaryButton")));
        root.Children.Add(PageParts.ProjectChips(Project, p => { Project = p; Build(); }, "ResourcesProject"));

        int over = Names.Count(n => Project.OverallocatedDays(n).Count > 0);
        int unassigned = Project.Leaves.Count(t => !t.IsMilestone && t.Resources.Length == 0);
        int leveled = Project.Tasks.Count(t => t.LevelingDelay > 0);
        root.Children.Add(PageParts.KpiRow(
            PageParts.Kpi("People", Names.Length.ToString()),
            PageParts.Kpi("Overbooked", over.ToString(), over > 0 ? "Brush.Danger" : "Brush.Positive", over > 0 ? "Level resources can fix it" : "Nobody has two tasks at once"),
            PageParts.Kpi("Tasks with nobody", unassigned.ToString(), unassigned > 0 ? "Brush.Warn" : null),
            PageParts.Kpi("Leveled tasks", leveled.ToString(), null, leveled > 0 ? "Moved later by leveling" : null)));

        var table = new StackPanel();
        table.Children.Add(Ui.CardHeader(Ic.People, "Who's doing what"));
        if (Names.Length == 0) table.Children.Add(PageParts.Empty("Nobody yet. Add a person, or type names in a task's \"Assigned to\" box."));
        var weeks = WeekStarts();
        if (Names.Length > 0)
        {
            var head = Row();
            head.Children.Add(ColLabel("NAME").At(0));
            head.Children.Add(ColLabel("TASKS").At(1));
            head.Children.Add(ColLabel("WORK").At(2));
            head.Children.Add(ColLabel($"BUSY BY WEEK, FROM {weeks[0]:MMM d}").At(3));
            table.Children.Add(head);
        }
        foreach (var name in Names)
        {
            var tasks = Project.TasksFor(name).ToList();
            var overDays = Project.OverallocatedDays(name);
            var row = Row();
            row.Margin = new Thickness(0, 4, 0, 4);
            var who = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(Ui.Icon(overDays.Count > 0 ? Ic.Warning : Ic.Person, 15, overDays.Count > 0 ? "Brush.Danger" : "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 9, 0)));
            who.Children.Add(Ui.Text(name, size: 13.5, weight: FontWeights.SemiBold));
            if (overDays.Count > 0) who.ToolTip = $"Overbooked on {Ui.Count(overDays.Count, "day")}, starting {WorkCalendar.Short(Project.DateOf(overDays[0]))}";
            row.Children.Add(who.At(0));
            row.Children.Add(Ui.Text(tasks.Count.ToString(), size: 13).Also(t => t.VerticalAlignment = VerticalAlignment.Center).At(1));
            row.Children.Add(Ui.Text(Ui.Count(tasks.Sum(t => t.Duration), "day"), size: 13).Also(t => t.VerticalAlignment = VerticalAlignment.Center).At(2));
            row.Children.Add(Usage(name, weeks).At(3));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(Ui.IconButton(Ic.Wrench, "Rename", () => TaskActions.RenameResource(Project, name)));
            actions.Children.Add(Ui.IconButton(Ic.Delete, "Remove from the project", () => TaskActions.RemoveResource(Project, name), "Brush.Danger"));
            row.Children.Add(actions.At(4));
            table.Children.Add(row);
            if (tasks.Count > 0)
                table.Children.Add(Ui.Wrap(string.Join("  ·  ", tasks.Select(t => t.Name)), muted: true, size: 12).Also(w => w.Margin = new Thickness(24, 0, 0, 8)));
        }
        root.Children.Add(Ui.Card(table));

        var legend = new WrapPanel { Margin = new Thickness(4, 10, 0, 0) };
        foreach (var (brush, text) in new[] { ("Brush.Track", "Free"), ("Brush.Bar", "Busy"), ("Brush.Danger", "Overbooked (two or more tasks at once)") })
        {
            var sw = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
            sw.SetResourceReference(Border.BackgroundProperty, brush);
            legend.Children.Add(sw);
            legend.Children.Add(Ui.Text(text, muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 0, 16, 0)));
        }
        root.Children.Add(legend);
        Content = root;
    }

    private static Grid Row()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        return g;
    }

    private static TextBlock ColLabel(string text) => Ui.Text(text, muted: true, size: 11, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 6));

    private List<DateTime> WeekStarts()
    {
        var list = new List<DateTime>();
        for (var w = WorkCalendar.MondayOf(Project.StartDate); w <= Project.FinishDate && list.Count < 40; w = w.AddDays(7)) list.Add(w);
        return list.Count == 0 ? [WorkCalendar.MondayOf(Project.StartDate)] : list;
    }

    /// <summary>Most tasks the person has at once in that week (0 free, 1 busy, 2+ overbooked).</summary>
    public int Load(string name, DateTime weekStart)
    {
        int most = 0;
        var tasks = Project.TasksFor(name).Where(t => t.Duration > 0).ToList();
        for (var d = weekStart; d < weekStart.AddDays(7); d = d.AddDays(1))
        {
            if (!Project.Calendar.IsWorkday(d)) continue;
            most = Math.Max(most, tasks.Count(t => t.Start <= d && t.Finish >= d));
        }
        return most;
    }

    private FrameworkElement Usage(string name, List<DateTime> weeks)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var w in weeks)
        {
            int load = Load(name, w);
            var cell = new Border { Width = 16, Height = 18, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 2, 0), ToolTip = $"Week of {w:MMM d}: " + (load == 0 ? "free" : load == 1 ? "busy" : $"{load} tasks at once") };
            cell.SetResourceReference(Border.BackgroundProperty, load == 0 ? "Brush.Track" : load == 1 ? "Brush.Bar" : "Brush.Danger");
            strip.Children.Add(cell);
        }
        return strip;
    }
}
