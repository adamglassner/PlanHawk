using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Board: the project's tasks as cards in Not started / In progress / Done. Drag a card to another column to
/// update its progress. Double-click a card to open it on the Gantt chart.</summary>
public sealed class BoardView : UserControl
{
    public static readonly string[] ColumnNames = ["Not started", "In progress", "Done"];

    public Project Project { get; private set; } = PageParts.Current;
    public IReadOnlyList<ProjectTask>[] Columns { get; private set; } = [];

    private Point _dragStart;

    public BoardView()
    {
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) { Project = PageParts.Current; Build(); }

    public static int ColumnOf(ProjectTask t) => t.PercentComplete >= 100 ? 2 : t.PercentComplete > 0 ? 1 : 0;

    /// <summary>Moves a card: Not started = 0%, In progress = 50% (or keeps its current %), Done = 100%.</summary>
    public void MoveTo(ProjectTask t, int column)
    {
        if (ColumnOf(t) == column) return;
        if (t.IsMilestone && column == 1) { Toaster.Show("A milestone is either reached or not. Drop it on Done instead."); return; }
        TaskActions.SetProgress(t, column switch { 0 => 0, 2 => 100, _ => 50 });
    }

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Board, "Board", $"{Project.Name}'s tasks as cards. Drag a card to another column to update its progress.",
            Ui.Btn(Ic.Add, "New task", () => MainWindow.Instance?.NewTask(), "PrimaryButton")));
        root.Children.Add(PageParts.ProjectChips(Project, p => { Project = p; Build(); }, "BoardProject"));

        var leaves = Project.Leaves;
        Columns = Enumerable.Range(0, 3).Select(c => (IReadOnlyList<ProjectTask>)leaves.Where(t => ColumnOf(t) == c).OrderBy(t => t.StartIndex).ThenBy(t => t.Id).ToList()).ToArray();

        var grid = new Grid();
        for (int c = 0; c < 3; c++)
        {
            if (c > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(Column(c).At(c * 2));
        }
        root.Children.Add(grid);
        Content = root;
    }

    private FrameworkElement Column(int c)
    {
        var tasks = Columns[c];
        var border = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(12, 14, 12, 6), AllowDrop = true, MinHeight = 300, VerticalAlignment = VerticalAlignment.Top };
        border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(4, 0, 4, 12) };
        var count = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 1), Child = Ui.Text(tasks.Count.ToString(), size: 12, weight: FontWeights.SemiBold) };
        count.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        DockPanel.SetDock(count, Dock.Right);
        head.Children.Add(count);
        string brush = c switch { 0 => "Brush.TextMuted", 1 => "Brush.Accent", _ => "Brush.Positive" };
        head.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 9, 0) }.Also(d => { d.SetResourceReference(Border.BackgroundProperty, brush); DockPanel.SetDock(d, Dock.Left); }));
        head.Children.Add(Ui.Text(ColumnNames[c], size: 14.5, weight: FontWeights.SemiBold));
        sp.Children.Add(head);
        foreach (var t in tasks) sp.Children.Add(Card(t));
        if (tasks.Count == 0) sp.Children.Add(Ui.Wrap(c == 2 ? "Drop finished tasks here." : "Nothing here.", muted: true, size: 12.5).Also(w => w.Margin = new Thickness(6, 4, 6, 10)));
        border.Child = sp;

        border.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(ProjectTask)) ? DragDropEffects.Move : DragDropEffects.None;
            border.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
            e.Handled = true;
        };
        border.DragLeave += (_, _) => border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        border.Drop += (_, e) =>
        {
            border.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
            if (e.Data.GetData(typeof(ProjectTask)) is ProjectTask t) MoveTo(t, c);
        };
        System.Windows.Automation.AutomationProperties.SetName(border, ColumnNames[c]);
        return border;
    }

    private FrameworkElement Card(ProjectTask t)
    {
        var sp = new StackPanel();
        var top = new DockPanel();
        if (t.State == TaskState.Late) top.Children.Add(Ui.Icon(Ic.Warning, 13, "Brush.Warn").Also(i => { i.ToolTip = "Behind schedule"; DockPanel.SetDock(i, Dock.Right); }));
        if (t.IsMilestone) top.Children.Add(Ui.Icon(Ic.Milestone, 13, "Brush.Milestone", filled: true).Also(i => { i.Margin = new Thickness(0, 0, 7, 0); DockPanel.SetDock(i, Dock.Left); }));
        top.Children.Add(Ui.Text(t.Name, size: 13.5, weight: FontWeights.SemiBold).Also(x => x.TextWrapping = TextWrapping.Wrap));
        sp.Children.Add(top);
        if (t.Parent != null) sp.Children.Add(Ui.Text(t.Parent.Name, muted: true, size: 11.5).Also(x => x.Margin = new Thickness(0, 2, 0, 0)));
        sp.Children.Add(Ui.Text(t.IsMilestone ? WorkCalendar.Short(t.Finish) : $"{WorkCalendar.Short(t.Start)} → {WorkCalendar.Short(t.Finish)} · {t.DurationText}", muted: true, size: 12).Also(x => x.Margin = new Thickness(0, 8, 0, 0)));
        if (!t.IsMilestone && t.PercentComplete is > 0 and < 100)
        {
            var progress = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            progress.Children.Add(Ui.Text($"{t.PercentComplete:0}%", size: 11.5).Also(x => { x.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); }));
            progress.Children.Add(GanttView.Progress(t.PercentComplete, height: 5));
            sp.Children.Add(progress);
        }
        if (t.Resources.Length > 0)
        {
            var people = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var r in t.Resources) people.Children.Add(Ui.Chip(r, Ic.Person).Also(chip => chip.Margin = new Thickness(0, 0, 6, 4)));
            sp.Children.Add(people);
        }
        var card = new Border { Style = Ui.S("Card"), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 10), Child = sp, Cursor = Cursors.Hand, ToolTip = "Drag to another column. Double-click to open it on the Gantt chart." };
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragStart = e.GetPosition(this);
            if (e.ClickCount == 2) { MainWindow.Instance?.OpenTask(t); e.Handled = true; }
        };
        card.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var d = e.GetPosition(this) - _dragStart;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            card.Opacity = 0.5;
            DragDrop.DoDragDrop(card, new DataObject(typeof(ProjectTask), t), DragDropEffects.Move);
            card.Opacity = 1;
        };
        card.MouseRightButtonUp += (_, e) =>
        {
            var menu = new ContextMenu { PlacementTarget = card };
            for (int c = 0; c < 3; c++)
            {
                int target = c;
                if (target != ColumnOf(t)) GanttView.AddMenu(menu, "Move to " + ColumnNames[c], () => MoveTo(t, target));
            }
            menu.Items.Add(new Separator());
            GanttView.AddMenu(menu, "Task information…", () => TaskActions.Edit(t));
            GanttView.AddMenu(menu, "Show on the Gantt chart", () => MainWindow.Instance?.OpenTask(t));
            menu.IsOpen = true;
            e.Handled = true;
        };
        System.Windows.Automation.AutomationProperties.SetName(card, t.Name);
        return card;
    }
}
