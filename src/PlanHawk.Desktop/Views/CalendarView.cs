using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>
/// Calendar: the project's tasks on a month calendar, plus its working time. Click a day to make it a day off (or a
/// working day again); choose the working weekdays and add holidays on the right. Every change reschedules the project.
/// </summary>
public sealed class CalendarView : UserControl
{
    public Project Project { get; private set; } = PageParts.Current;
    public DateTime Month { get; private set; }

    private readonly TextBox _from = new() { MaxLength = 12 };
    private readonly TextBox _to = new() { MaxLength = 12 };
    private readonly TextBox _name = new() { MaxLength = 60 };

    public CalendarView()
    {
        var today = DateTime.Today;
        var focus = today >= Project.StartDate && today <= Project.FinishDate ? today : Project.StartDate;
        Month = new DateTime(focus.Year, focus.Month, 1);
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) { Project = PageParts.Current; Build(); }

    public void ShowMonth(DateTime month)
    {
        Month = new DateTime(month.Year, month.Month, 1);
        Build();
    }

    /// <summary>Tasks with work on that day (and milestones on it).</summary>
    public List<ProjectTask> TasksOn(DateTime day) =>
        Project.Leaves.Where(t => t.IsMilestone ? t.Finish == day.Date : t.Start <= day.Date && t.Finish >= day.Date && Project.Calendar.IsWorkday(day)).ToList();

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Calendar, "Calendar", $"{Project.Name}'s tasks by day. Click a day to make it a day off, or a working day again."));
        root.Children.Add(PageParts.ProjectChips(Project, p =>
        {
            Project = p;
            Month = new DateTime(p.StartDate.Year, p.StartDate.Month, 1);
            Build();
        }, "CalendarProject"));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        grid.Children.Add(MonthCard().At(0));
        grid.Children.Add(SidePanel().At(2));
        root.Children.Add(grid);
        Content = root;
    }

    private FrameworkElement MonthCard()
    {
        var sp = new StackPanel();
        var nav = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Ui.IconButton(Ic.ChevronLeft, "Previous month", () => ShowMonth(Month.AddMonths(-1))));
        buttons.Children.Add(Ui.Btn(Ic.Today, "Today", () => ShowMonth(DateTime.Today)).Also(b => b.Margin = new Thickness(6, 0, 6, 0)));
        buttons.Children.Add(Ui.IconButton(Ic.ChevronRight, "Next month", () => ShowMonth(Month.AddMonths(1))));
        DockPanel.SetDock(buttons, Dock.Right);
        nav.Children.Add(buttons);
        nav.Children.Add(Ui.Text(Month.ToString("MMMM yyyy"), size: 20, weight: FontWeights.Bold).Also(t => t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont")));
        sp.Children.Add(nav);

        var cells = new Grid();
        for (int c = 0; c < 7; c++) cells.ColumnDefinitions.Add(new ColumnDefinition());
        cells.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < 7; c++)
        {
            var h = Ui.Text(ProjectCalendar.DayNames[c][..3].ToUpperInvariant(), muted: !Project.Calendar.WorkingDays[c], size: 11, weight: FontWeights.SemiBold);
            h.Margin = new Thickness(8, 0, 0, 8);
            cells.Children.Add(h.At(c, 0));
        }
        var first = Month.AddDays(-ProjectCalendar.DayIndex(Month));
        for (int r = 0; r < 6; r++)
        {
            cells.RowDefinitions.Add(new RowDefinition { Height = new GridLength(112) });
            for (int c = 0; c < 7; c++) cells.Children.Add(DayCell(first.AddDays(r * 7 + c)).At(c, r + 1));
        }
        sp.Children.Add(cells);
        return Ui.Card(sp);
    }

    private FrameworkElement DayCell(DateTime day)
    {
        bool inMonth = day.Month == Month.Month;
        bool working = Project.Calendar.IsWorkday(day);
        var holiday = Project.Calendar.HolidayOn(day);
        var cell = new Border { BorderThickness = new Thickness(day.Date == DateTime.Today ? 2 : 1), Margin = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 4, 6, 4), Cursor = Cursors.Hand, ClipToBounds = true };
        cell.SetResourceReference(Border.BorderBrushProperty, day.Date == DateTime.Today ? "Brush.Today" : "Brush.GridLine");
        cell.SetResourceReference(Border.BackgroundProperty, working ? "Brush.Surface" : "Brush.Weekend");
        if (!inMonth) cell.Opacity = 0.45;

        var sp = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(Ui.Text(day.Day.ToString(), muted: !working, size: 12.5, weight: day.Date == DateTime.Today ? FontWeights.Bold : FontWeights.SemiBold).Also(t => DockPanel.SetDock(t, Dock.Left)));
        if (holiday != null) head.Children.Add(Ui.Text(holiday.Name, size: 10.5, brushKey: "Brush.Warn").Also(t => { t.Margin = new Thickness(6, 1, 0, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; }));
        sp.Children.Add(head);
        var tasks = TasksOn(day);
        foreach (var t in tasks.Take(3)) sp.Children.Add(TaskChip(t));
        if (tasks.Count > 3) sp.Children.Add(Ui.Text($"+{tasks.Count - 3} more", muted: true, size: 10.5).Also(x => x.ToolTip = string.Join("\n", tasks.Skip(3).Select(k => k.Name))));
        cell.Child = sp;
        cell.ToolTip = (holiday != null ? $"{holiday.Name}. Click to make it a working day." : working ? "Click to make it a day off." : "Not a working day.") + (tasks.Count > 0 ? "\n" + string.Join("\n", tasks.Select(k => k.Name)) : "");
        cell.MouseLeftButtonUp += (_, e) => { TaskActions.ToggleDayOff(Project, day); e.Handled = true; };
        System.Windows.Automation.AutomationProperties.SetName(cell, day.ToString("D"));
        return cell;
    }

    private FrameworkElement TaskChip(ProjectTask t)
    {
        var chip = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 3, 0, 0) };
        chip.SetResourceReference(Border.BackgroundProperty, t.IsMilestone ? "Brush.Marker" : t.State == TaskState.Late ? "Brush.Marker" : "Brush.AccentSoft");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (t.IsMilestone) row.Children.Add(Ui.Icon(Ic.Milestone, 9, "Brush.Milestone", filled: true).Also(i => i.Margin = new Thickness(0, 0, 4, 0)));
        row.Children.Add(Ui.Text(t.Name, size: 11).Also(x => x.TextTrimming = TextTrimming.CharacterEllipsis));
        chip.Child = row;
        chip.MouseLeftButtonUp += (_, e) => { MainWindow.Instance?.OpenTask(t); e.Handled = true; };
        return chip;
    }

    private FrameworkElement SidePanel()
    {
        var sp = new StackPanel();
        // Working days
        var work = new StackPanel();
        work.Children.Add(Ui.CardHeader(Ic.Clock, "Working days"));
        work.Children.Add(Ui.Wrap("Tasks only take up these days. Changing them reschedules the project.", muted: true, size: 12.5).Also(w => w.Margin = new Thickness(0, 0, 0, 10)));
        var days = new WrapPanel();
        for (int i = 0; i < 7; i++)
        {
            int d = i;
            bool on = Project.Calendar.WorkingDays[d];
            var b = new Button { Style = Ui.S(on ? "PrimaryButton" : "GhostButton"), Content = ProjectCalendar.DayNames[d][..3], Width = 52, Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 0, 6, 6), ToolTip = ProjectCalendar.DayNames[d] + (on ? " is a working day" : " is a day off") };
            b.Click += (_, _) =>
            {
                var next = (bool[])Project.Calendar.WorkingDays.Clone();
                next[d] = !next[d];
                TaskActions.SetWorkingDays(Project, next);
            };
            System.Windows.Automation.AutomationProperties.SetName(b, ProjectCalendar.DayNames[d]);
            days.Children.Add(b);
        }
        work.Children.Add(days);
        sp.Children.Add(Ui.Card(work).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // Days off
        var off = new StackPanel();
        off.Children.Add(Ui.CardHeader(Ic.Flag, "Holidays and days off"));
        if (Project.Calendar.Holidays.Count == 0) off.Children.Add(PageParts.Empty("None yet. Click a day on the calendar, or add one below."));
        foreach (var h in Project.Calendar.Holidays)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(Ui.IconButton(Ic.Dismiss, "Remove", () => TaskActions.RemoveHoliday(Project, h)).Also(b => DockPanel.SetDock(b, Dock.Right)));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text(h.Name, size: 13, weight: FontWeights.SemiBold));
            texts.Children.Add(Ui.Text(h.When, muted: true, size: 12));
            row.Children.Add(texts);
            off.Children.Add(row);
        }
        off.Children.Add(Ui.Separator(vertical: false).Also(s => s.Margin = new Thickness(0, 12, 0, 12)));
        off.Children.Add(Ui.Text("Add a day off", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 8)));
        off.Children.Add(Labeled("Name", _name, "Thanksgiving"));
        var dates = new Grid();
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        dates.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        dates.ColumnDefinitions.Add(new ColumnDefinition());
        dates.Children.Add(Labeled("From", _from, "12/24/2026").At(0));
        dates.Children.Add(Labeled("To (optional)", _to, "12/26/2026").At(2));
        off.Children.Add(dates);
        off.Children.Add(Ui.Btn(Ic.Add, "Add day off", AddFromForm, "PrimaryButton").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 4, 0, 0); }));
        sp.Children.Add(Ui.Card(off));
        return sp;
    }

    private static FrameworkElement Labeled(string label, TextBox box, string example)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        sp.Children.Add(Ui.Text(label, muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 0, 0, 4)));
        if (box.Parent is Panel old) old.Children.Remove(box); // the boxes keep their text between rebuilds
        box.ToolTip = "For example " + example;
        sp.Children.Add(box);
        return sp;
    }

    private static bool TryDate(string text, out DateTime d) =>
        DateTime.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out d) ||
        DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private void AddFromForm()
    {
        if (!TryDate(_from.Text, out var from)) { Toaster.Show("Type the first day off, like 12/24/2026."); return; }
        var to = from;
        if (_to.Text.Trim().Length > 0 && !TryDate(_to.Text, out to)) { Toaster.Show("Type the last day off, like 12/26/2026, or leave it empty."); return; }
        if (to < from) (from, to) = (to, from);
        if ((to - from).TotalDays > 366) { Toaster.Show("A day off can be at most a year long."); return; }
        string name = _name.Text.Trim().Length == 0 ? "Day off" : _name.Text.Trim();
        TaskActions.AddHoliday(Project, new Holiday(from.Date, to.Date, name));
        Toaster.Show($"Added {name}.");
    }
}
