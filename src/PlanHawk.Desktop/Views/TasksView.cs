using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Every task in every sample project as a table, with project and status filters that work.
/// Clicking a task opens it on the Gantt chart. Adding and editing tasks is coming soon.</summary>
public sealed class TasksView : UserControl
{
    public Project? ProjectFilter { get; private set; }
    public TaskState? StateFilter { get; private set; }
    public int RowCount { get; private set; }
    public string SearchText { get; private set; } = "";

    private readonly TextBox _search = new() { Padding = new Thickness(32, 7, 10, 7), MinWidth = 260 };

    public void FocusSearch() { _search.Focus(); _search.SelectAll(); }

    public void SetSearch(string text)
    {
        if (_search.Text != text) _search.Text = text; // TextChanged refreshes
        else { SearchText = text.Trim(); Refresh(); }
    }

    /// <summary>The tasks the table shows right now (Export uses these).</summary>
    public List<ProjectTask> ShownTasks { get; private set; } = [];

    private readonly UniformGrid _kpis = new() { Rows = 1, Margin = new Thickness(0, 0, -14, 18) };
    private readonly StackPanel _rows = new();
    private readonly Dictionary<object, RadioButton> _chips = [];

    private static readonly (string Title, double Width)[] Columns =
    [
        ("Task", -2.2), ("Start", 88), ("Finish", 88), ("Duration", 80), ("Progress", 140), ("Assigned to", -1.2), ("Status", 112),
    ];

    public TasksView()
    {
        var root = new StackPanel();
        root.Children.Add(Header());
        root.Children.Add(_kpis);
        root.Children.Add(Filters());

        var table = new StackPanel();
        table.Children.Add(TableHeader());
        table.Children.Add(_rows);
        root.Children.Add(new Border { Style = Ui.S("Card"), Padding = new Thickness(0, 0, 0, 6), ClipToBounds = true, Child = table });
        Content = root;
        Refresh();
    }

    public void SetProjectFilter(Project? project)
    {
        ProjectFilter = project;
        if (_chips.TryGetValue((object?)project ?? "all-projects", out var rb)) rb.IsChecked = true;
        Refresh();
    }

    public void SetStateFilter(TaskState? state)
    {
        StateFilter = state;
        if (_chips.TryGetValue((object?)state ?? "all-states", out var rb)) rb.IsChecked = true;
        Refresh();
    }

    private static FrameworkElement Header()
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var group = Ui.Btn(Ic.Table, "Group and sort", () => { }, tooltip: "Group the table by project, status or person, and choose the order");
        group.Click += (_, _) => (MainWindow.Instance?.CurrentPage as TasksView)?.ShowGroupMenu(group);
        buttons.Children.Add(group.Also(b => b.Margin = new Thickness(0, 0, 8, 0)));
        buttons.Children.Add(Ui.Btn(Ic.Export, "Export", () => (MainWindow.Instance?.CurrentPage as TasksView)?.Export(), tooltip: "Save the tasks shown below as a CSV file for Excel or GridHawk").Also(b => b.Margin = new Thickness(0, 0, 8, 0)));
        buttons.Children.Add(Ui.Btn(Ic.Add, "New task", () => MainWindow.Instance?.NewTask(), "PrimaryButton", "Add a task to the current project"));
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);

        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Task, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(new TextBlock { Text = "Tasks", Style = Ui.S("PageTitle") });
                titles.Children.Add(titleRow);
        titles.Children.Add(new TextBlock { Text = "Every task in every project. Click one to see it on the Gantt chart.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        return header;
    }

    public enum Grouping { Project, Status, Person, None }
    public enum Sorting { Outline, Start, Finish, Name, Progress }
    public Grouping GroupBy { get; private set; } = Grouping.Project;
    public Sorting SortBy { get; private set; } = Sorting.Outline;

    public void SetGrouping(Grouping g) { GroupBy = g; Refresh(); }
    public void SetSorting(Sorting s) { SortBy = s; Refresh(); }

    public void ShowGroupMenu(UIElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, bool on, Action click)
        {
            var item = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
        foreach (var g in Enum.GetValues<Grouping>())
            Item(g == Grouping.None ? "No groups" : "Group by " + g.ToString().ToLowerInvariant(), GroupBy == g, () => SetGrouping(g));
        menu.Items.Add(new Separator());
        foreach (var o in Enum.GetValues<Sorting>())
            Item(o switch { Sorting.Outline => "Sort by ID (outline)", Sorting.Progress => "Sort by % complete", _ => "Sort by " + o.ToString().ToLowerInvariant() + (o is Sorting.Start or Sorting.Finish ? " date" : "") }, SortBy == o, () => SetSorting(o));
        menu.IsOpen = true;
    }

    private IEnumerable<ProjectTask> Sort(IEnumerable<ProjectTask> tasks) => SortBy switch
    {
        Sorting.Start => tasks.OrderBy(t => t.Start).ThenBy(t => t.Finish),
        Sorting.Finish => tasks.OrderBy(t => t.Finish).ThenBy(t => t.Start),
        Sorting.Name => tasks.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase),
        Sorting.Progress => tasks.OrderByDescending(t => t.PercentComplete).ThenBy(t => t.Finish),
        _ => tasks.OrderBy(t => ProjectStore.Projects.IndexOf(t.Project)).ThenBy(t => t.Id),
    };

    public void Export() =>
        TaskActions.ExportCsv(ShownTasks, ProjectFilter == null ? "PlanHawk tasks" : ProjectFilter.Name + " tasks");

    private FrameworkElement SearchField()
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        grid.Children.Add(_search);
        var hint = Ui.Text("Search tasks, people and notes…", muted: true);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(33, 0, 0, 0);
        grid.Children.Add(hint);
        grid.Children.Add(Ui.Icon(Ic.Search, 15, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(11, 0, 0, 0); i.IsHitTestVisible = false; }));
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search tasks");
        _search.TextChanged += (_, _) =>
        {
            hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            SearchText = _search.Text.Trim();
            Refresh();
        };
        _search.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { _search.Clear(); e.Handled = true; } };
        return grid;
    }

    private FrameworkElement Filters()
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        sp.Children.Add(SearchField());
        var projects = new WrapPanel();
        projects.Children.Add(Chip("all-projects", "All projects", null, "TasksProject", true, () => SetProjectFilter(null)));
        foreach (var p in ProjectStore.Projects)
            projects.Children.Add(Chip(p, p.Name, p.Color, "TasksProject", false, () => SetProjectFilter(p)));
        sp.Children.Add(projects);

        var states = new WrapPanel();
        states.Children.Add(Chip("all-states", "Any status", null, "TasksState", true, () => SetStateFilter(null)));
        foreach (var s in new[] { TaskState.NotStarted, TaskState.InProgress, TaskState.Late, TaskState.Complete })
        {
            string label = s switch { TaskState.NotStarted => "Not started", TaskState.InProgress => "In progress", TaskState.Late => "Behind", _ => "Complete" };
            states.Children.Add(Chip(s, label, null, "TasksState", false, () => SetStateFilter(s)));
        }
        sp.Children.Add(states);
        return sp;
    }

    private RadioButton Chip(object key, string text, string? color, string group, bool isChecked, Action onChecked)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (color != null) content.Children.Add(Ui.Dot(color, 9).Also(d => d.Margin = new Thickness(0, 0, 8, 0)));
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = content, GroupName = group + GetHashCode(), IsChecked = isChecked };
        rb.Checked += (_, _) => { if (!_refreshing) onChecked(); };
        System.Windows.Automation.AutomationProperties.SetName(rb, text);
        _chips[key] = rb;
        return rb;
    }

    private bool _refreshing;

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            List<Project> projects = ProjectFilter == null ? ProjectStore.Projects : [ProjectFilter];
            var all = projects.SelectMany(p => p.Leaves).ToList();
            BuildKpis(all);

            _rows.Children.Clear();
            RowCount = 0;
            ShownTasks = [];
            var shown = Sort(all.Where(t => (StateFilter == null || t.State == StateFilter) && Matches(t))).ToList();
            ShownTasks.AddRange(shown);
            IEnumerable<(FrameworkElement? Header, List<ProjectTask> Tasks)> groups = GroupBy switch
            {
                Grouping.Project => projects.Select(p => ((FrameworkElement?)GroupRow(p, shown.Count(t => t.Project == p)), shown.Where(t => t.Project == p).ToList())),
                Grouping.Status => new[] { TaskState.Late, TaskState.InProgress, TaskState.NotStarted, TaskState.Complete }
                    .Select(st => ((FrameworkElement?)Heading(StateName(st), StateBrush(st), shown.Count(t => t.State == st)), shown.Where(t => t.State == st).ToList())),
                Grouping.Person => shown.SelectMany(t => t.Resources).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(r => r)
                    .Select(r => ((FrameworkElement?)Heading(r, null, shown.Count(t => t.Resources.Contains(r, StringComparer.CurrentCultureIgnoreCase))), shown.Where(t => t.Resources.Contains(r, StringComparer.CurrentCultureIgnoreCase)).ToList()))
                    .Append(((FrameworkElement?)Heading("Nobody assigned", null, shown.Count(t => t.Resources.Length == 0)), shown.Where(t => t.Resources.Length == 0).ToList())),
                _ => [((FrameworkElement?)null, shown)],
            };
            foreach (var (header, tasks) in groups)
            {
                if (tasks.Count == 0) continue;
                if (header != null) _rows.Children.Add(header);
                foreach (var t in tasks) { _rows.Children.Add(TaskRow(t)); RowCount++; }
            }
            if (RowCount == 0)
            {
                var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 40) };
                empty.Children.Add(Ui.Icon(Ic.CheckCircle, 26, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
                empty.Children.Add(Ui.Text("No tasks match these filters", size: 15, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 8, 0, 0); }));
                _rows.Children.Add(empty);
            }
        }
        finally { _refreshing = false; }
    }

    private bool Matches(ProjectTask t) => SearchText.Length == 0 ||
        t.Name.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ||
        t.ResourceText.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ||
        t.Notes.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ||
        (t.Parent?.Name.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase) ?? false);

    private void BuildKpis(List<ProjectTask> tasks)
    {
        _kpis.Children.Clear();
        var soon = DateTime.Today.AddDays(30);
        Kpi("Tasks", tasks.Count(t => !t.IsMilestone).ToString(), null);
        Kpi("In progress", tasks.Count(t => t.State == TaskState.InProgress).ToString(), "Brush.Accent");
        Kpi("Behind", tasks.Count(t => t.State == TaskState.Late).ToString(), "Brush.Warn");
        Kpi("Complete", tasks.Count(t => t.State == TaskState.Complete && !t.IsMilestone).ToString(), "Brush.Positive");
        Kpi("Milestones in 30 days", tasks.Count(t => t.IsMilestone && t.Finish >= DateTime.Today && t.Finish <= soon).ToString(), "Brush.Milestone");
    }

    private void Kpi(string label, string value, string? brush)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Style = Ui.S("Muted"), FontSize = 13 });
        var number = new TextBlock { Text = value, Style = Ui.S("BigNumber") };
        if (brush != null) number.SetResourceReference(TextBlock.ForegroundProperty, brush);
        sp.Children.Add(number);
        _kpis.Children.Add(Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
    }

    private static Grid ColumnGrid()
    {
        var g = new Grid();
        foreach (var (_, w) in Columns)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : new GridLength(w) });
        return g;
    }

    private static FrameworkElement TableHeader()
    {
        var border = new Border { CornerRadius = new CornerRadius(14, 14, 0, 0) };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        var g = ColumnGrid();
        for (int i = 0; i < Columns.Length; i++)
        {
            var t = Ui.Text(Columns[i].Title.ToUpperInvariant(), muted: true, size: 11, weight: FontWeights.SemiBold);
            t.Margin = new Thickness(i == 0 ? 20 : 8, 12, 8, 12);
            g.Children.Add(t.At(i));
        }
        border.Child = g;
        return border;
    }

    private static string StateName(TaskState s) => s switch { TaskState.Late => "Behind", TaskState.InProgress => "In progress", TaskState.NotStarted => "Not started", _ => "Complete" };
    private static string StateBrush(TaskState s) => s switch { TaskState.Late => "Brush.Warn", TaskState.InProgress => "Brush.Accent", TaskState.NotStarted => "Brush.TextMuted", _ => "Brush.Positive" };

    private static FrameworkElement Heading(string title, string? brush, int count)
    {
        var row = new DockPanel { Margin = new Thickness(20, 16, 20, 6) };
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 10, 0) };
        dot.SetResourceReference(Border.BackgroundProperty, brush ?? "Brush.Accent");
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(Ui.Text($"{title}  ({count})", size: 14, weight: FontWeights.SemiBold));
        return row;
    }

    private static FrameworkElement GroupRow(Project p, int count)
    {
        var row = new DockPanel { Margin = new Thickness(20, 16, 20, 6) };
        var right = Ui.Text($"{p.PercentComplete:0}% complete · finishes {WorkCalendar.Short(p.FinishDate)}", muted: true, size: 12);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(Ui.Dot(p.Color, 10).Also(d => { d.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(d, Dock.Left); }));
        row.Children.Add(Ui.Text($"{p.Name}  ({count})", size: 14, weight: FontWeights.SemiBold));
        return row;
    }

    private static FrameworkElement TaskRow(ProjectTask t)
    {
        var g = ColumnGrid();
        var name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(Ui.Icon(t.IsMilestone ? Ic.Milestone : t.State == TaskState.Complete ? Ic.Checked : Ic.Unchecked, 15,
            t.IsMilestone ? "Brush.Milestone" : t.State == TaskState.Complete ? "Brush.Positive" : "Brush.TextMuted", filled: t.IsMilestone).Also(i => i.Margin = new Thickness(0, 0, 10, 0)));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(t.Name, size: 13.5, weight: t.IsCritical ? FontWeights.SemiBold : FontWeights.Normal));
        if (t.Parent != null) texts.Children.Add(Ui.Text(t.Parent.Name, muted: true, size: 11.5));
        name.Children.Add(texts);
        g.Children.Add(name.At(0));

        g.Children.Add(Cell(WorkCalendar.Short(t.Start)).At(1));
        g.Children.Add(Cell(WorkCalendar.Short(t.Finish)).At(2));
        g.Children.Add(Cell(t.DurationText).At(3));

        if (t.IsMilestone) g.Children.Add(Cell("Milestone", muted: true).At(4));
        else
        {
            var progress = new DockPanel { Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            progress.Children.Add(Ui.Text($"{t.PercentComplete:0}%", size: 12).Also(x => { x.Width = 36; x.TextAlignment = TextAlignment.Right; DockPanel.SetDock(x, Dock.Right); }));
            progress.Children.Add(GanttView.Progress(t.PercentComplete).Also(p => p.Margin = new Thickness(0, 0, 4, 0)));
            g.Children.Add(progress.At(4));
        }

        g.Children.Add(Cell(t.Resources.Length == 0 ? "—" : t.ResourceText, muted: t.Resources.Length == 0).At(5));
        g.Children.Add(GanttView.StatePill(t).Also(p => { p.Margin = new Thickness(8, 0, 8, 0); p.VerticalAlignment = VerticalAlignment.Center; }).At(6));

        var b = new Button { Style = Ui.S("RowButton"), Content = g, MinHeight = 52, Padding = new Thickness(0, 6, 0, 6), ToolTip = "Open on the Gantt chart" };
        b.Click += (_, _) => MainWindow.Instance?.OpenTask(t);
        System.Windows.Automation.AutomationProperties.SetName(b, t.Name);
        return b;
    }

    private static TextBlock Cell(string text, bool muted = false) => Ui.Text(text, muted, size: 12.5).Also(t => t.Margin = new Thickness(8, 0, 8, 0));
}
