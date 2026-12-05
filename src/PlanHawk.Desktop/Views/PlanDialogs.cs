using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Task information: name, duration, progress, predecessors, resources and notes for one task.</summary>
public sealed class TaskDialog : DialogShell
{
    private readonly ProjectTask _task;
    private readonly TextBox _name;
    private readonly TextBox? _duration;
    private readonly TextBox _progress;
    private readonly TextBox _predecessors;
    private readonly TextBox _resources;
    private readonly TextBox _notes;

    public string NameText { get; private set; } = "";
    public int Duration { get; private set; }
    public double Progress { get; private set; }
    public Link[] Links { get; private set; } = [];
    public string[] Resources { get; private set; } = [];
    public string Notes { get; private set; } = "";

    /// <param name="isNew">A row that was just inserted: no Delete button, and Cancel removes it again.</param>
    /// <param name="focusPredecessors">Opens with the Predecessors box focused (Link tasks on the Dependencies page).</param>
    public TaskDialog(ProjectTask task, bool isNew, bool focusPredecessors = false)
        : base(isNew ? (task.IsMilestone ? "New milestone" : task.IsSummary ? "New summary task" : "New task") : task.IsMilestone ? "Milestone information" : task.IsSummary ? "Summary task information" : "Task information",
               $"Task {task.Id} in {task.Project.Name}" + (task.Parent != null ? $", under \"{task.Parent.Name}\"" : ""),
               allowDelete: !isNew, isNew ? "Add" : "Save", width: 560)
    {
        _task = task;
        _name = AddField("Name", new TextBox { Text = task.Name, FontSize = 15, MaxLength = 200 }, required: true);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        if (task.IsSummary)
        {
            row.Children.Add(Field("Duration", Ui.Wrap($"{task.DurationText}, from the tasks under it", muted: true, size: 13).Also(t => t.Margin = new Thickness(0, 8, 0, 0)), null).At(0));
        }
        else
        {
            _duration = new TextBox { Text = task.Duration.ToString(), MaxLength = 4 };
            _duration.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
            row.Children.Add(Field("Duration (working days)", _duration, "0 makes it a milestone.").At(0));
        }
        _progress = new TextBox { Text = task.PercentComplete.ToString("0"), MaxLength = 3 };
        _progress.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        var progress = new StackPanel();
        progress.Children.Add(_progress);
        var quick = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (int pct in new[] { 0, 25, 50, 75, 100 })
        {
            var chip = new Button { Style = Ui.S("GhostButton"), Content = $"{pct}%", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 5, 0), FontSize = 12 };
            chip.Click += (_, _) => _progress.Text = pct.ToString();
            quick.Children.Add(chip);
        }
        progress.Children.Add(quick);
        row.Children.Add(Field(task.IsSummary ? "% complete (sets every task under it)" : "% complete", progress, null).At(2));
        Body.Children.Add(row.Also(r => r.Margin = new Thickness(0, 0, 0, 14)));

        _predecessors = AddField("Predecessors", new TextBox { Text = string.Join(", ", task.Predecessors.Select(l => l.Code)) },
            "Task IDs this one waits for, from the ID column. 3 waits for task 3 to finish; 3SS starts when 3 starts; 3FS+2d adds 2 working days.");
        var above = task.Project.Tasks.ElementAtOrDefault(task.Id - 2);
        if (above != null && above != task.Parent && !task.Predecessors.Any(l => l.PredecessorId == above.Id))
        {
            var link = new Button { Style = Ui.S("LinkButton"), Content = $"+ Wait for the task above ({above.Id}, {above.Name})", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -8, 0, 14) };
            link.Click += (_, _) =>
            {
                var text = _predecessors.Text.Trim();
                _predecessors.Text = text.Length == 0 ? above.Id.ToString() : text + ", " + above.Id;
                link.Visibility = Visibility.Collapsed;
            };
            Body.Children.Add(link);
        }

        _resources = AddField("Assigned to", new TextBox { Text = task.ResourceText, MaxLength = 400 }, "Separate names with commas.");
        var known = task.Project.ResourceNames;
        if (known.Length > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, -6, 0, 12) };
            foreach (var name in known.Take(14))
            {
                var chip = new Button { Style = Ui.S("GhostButton"), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 6), FontSize = 12, Content = "+ " + name };
                chip.Click += (_, _) =>
                {
                    var names = SplitNames(_resources.Text).ToList();
                    if (!names.Contains(name, StringComparer.CurrentCultureIgnoreCase)) names.Add(name);
                    _resources.Text = string.Join(", ", names);
                };
                wrap.Children.Add(chip);
            }
            Body.Children.Add(wrap);
        }

        _notes = AddField("Notes", new TextBox
        {
            Text = task.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 76,
            VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        Loaded += (_, _) =>
        {
            var focus = focusPredecessors ? _predecessors : _name;
            focus.Focus();
            focus.SelectAll();
        };
    }

    private static FrameworkElement Field(string label, UIElement input, string? hint)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(input);
        if (hint != null) panel.Children.Add(Ui.Wrap(hint, muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 5, 0, 0)));
        return panel;
    }

    private static IEnumerable<string> SplitNames(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase);

    protected override string? TrySave()
    {
        NameText = _name.Text.Trim();
        if (NameText.Length == 0) return "Please give the task a name.";
        if (_duration != null)
        {
            if (!int.TryParse(_duration.Text.Trim(), out int d) || d < 0 || d > 9999) return "Duration must be a whole number of working days (0 to 9999).";
            Duration = d;
        }
        else Duration = _task.Duration;
        if (!int.TryParse(_progress.Text.Trim(), out int pct) || pct < 0 || pct > 100) return "% complete must be a number from 0 to 100.";
        Progress = pct;
        if (Link.ParseList(_predecessors.Text, out var links) is { } error) return error;
        if (_task.Project.CheckLinks(_task, links) is { } linkError) return linkError;
        Links = links;
        Resources = SplitNames(_resources.Text).ToArray();
        Notes = _notes.Text.TrimEnd();
        return null;
    }
}

/// <summary>New project / Project information: name, color, start date, category, manager and description.</summary>
public sealed class ProjectDialog : DialogShell
{
    private readonly TextBox _name;
    private readonly TextBox _start;
    private readonly TextBox _category;
    private readonly TextBox _manager;
    private readonly TextBox _description;
    private readonly TextBlock _startNote;
    private readonly Project? _project;
    private readonly Template? _template;
    /// <summary>The calendar the start date is checked against.</summary>
    private ProjectCalendar Cal => _project?.Calendar ?? new ProjectCalendar { }.Also(c => c.WorkingDaysCode = App.Settings.DefaultWorkingDays);

    public string NameText { get; private set; } = "";
    public string ColorHex { get; private set; }
    public DateTime StartDate { get; private set; }
    public string Category { get; private set; } = "";
    public string Manager { get; private set; } = "";
    public string Description { get; private set; } = "";

    public ProjectDialog(Project? project, Template? template = null)
        : base(project == null ? "New project" : "Project information",
               template != null ? $"From the \"{template.Name}\" template ({template.TaskCount} tasks)." : project == null ? "It starts with one task; add more on the Gantt chart." : $"{project.Tasks.Count} tasks, {WorkCalendar.Short(project.StartDate)} to {WorkCalendar.Short(project.FinishDate)}",
               allowDelete: project != null && ProjectStore.Projects.Count > 1, project == null ? "Create project" : "Save", width: 540)
    {
        _project = project;
        _template = template;
        ColorHex = project?.Color ?? (template != null && !ProjectStore.Projects.Any(p => p.Color == template.Color) ? template.Color : ProjectStore.NextColor());
        _name = AddField("Name", new TextBox { Text = project?.Name ?? (template is { IsBuiltIn: false } ? template.Name : ""), FontSize = 15, MaxLength = 120 }, required: true);

        var colors = new WrapPanel();
        foreach (var hex in ProjectStore.Palette.Concat(project != null && !ProjectStore.Palette.Contains(project.Color, StringComparer.OrdinalIgnoreCase) ? new[] { project.Color } : Array.Empty<string>()))
        {
            var swatch = new RadioButton
            {
                GroupName = "color" + GetHashCode(), Width = 34, Height = 34, Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
                IsChecked = string.Equals(hex, ColorHex, StringComparison.OrdinalIgnoreCase), ToolTip = hex, FocusVisualStyle = null,
                Template = SwatchTemplate(), Background = Ui.Hex(hex),
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, "Color " + hex);
            swatch.Checked += (_, _) => ColorHex = hex;
            colors.Children.Add(swatch);
        }
        AddField("Color", colors);

        var start = project?.StartDate ?? WorkCalendar.NextWorkday(DateTime.Today);
        _start = new TextBox { Text = start.ToString("M/d/yyyy", CultureInfo.InvariantCulture), MaxLength = 20 };
        var startPanel = new StackPanel();
        startPanel.Children.Add(_start);
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var (label, date) in new[]
                 {
                     ("Today", DateTime.Today),
                     ("Next Monday", WorkCalendar.MondayOf(DateTime.Today).AddDays(7)),
                     ("First of next month", new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1)),
                 })
        {
            var chip = new Button { Style = Ui.S("GhostButton"), Content = label, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
            chip.Click += (_, _) => _start.Text = date.ToString("M/d/yyyy", CultureInfo.InvariantCulture);
            chips.Children.Add(chip);
        }
        startPanel.Children.Add(chips);
        _startNote = Ui.Wrap("", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 6, 0, 0));
        startPanel.Children.Add(_startNote);
        _start.TextChanged += (_, _) => UpdateStartNote();
        AddField("Start date", startPanel);
        UpdateStartNote();

        var row = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        _category = new TextBox { Text = project?.Category ?? template?.Category ?? "", MaxLength = 60 };
        _manager = new TextBox { Text = project?.Manager ?? "", MaxLength = 60 };
        row.Children.Add(Labeled("Category", _category).At(0));
        row.Children.Add(Labeled("Manager", _manager).At(2));
        Body.Children.Add(row);

        _description = AddField("Description", new TextBox
        {
            Text = project?.Description ?? template?.Description ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 66,
            VerticalContentAlignment = VerticalAlignment.Top, MaxLength = 600,
        });
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    private static FrameworkElement Labeled(string label, UIElement input)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(input);
        return panel;
    }

    private static bool TryDate(string text, out DateTime date) =>
        DateTime.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out date) ||
        DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private void UpdateStartNote()
    {
        if (!TryDate(_start.Text, out var d)) { _startNote.Text = "Type a date like 12/7/2026."; return; }
        var work = Cal.NextWorkday(d);
        _startNote.Text = work == d.Date ? WorkCalendar.Long(d) : $"{WorkCalendar.Long(d)} is a weekend, so work starts {WorkCalendar.Long(work)}.";
    }

    private static ControlTemplate SwatchTemplate()
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var ring = new FrameworkElementFactory(typeof(Border), "ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(3));
        ring.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        ring.SetValue(Border.PaddingProperty, new Thickness(3));
        var dot = new FrameworkElementFactory(typeof(Border));
        dot.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        dot.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        ring.AppendChild(dot);
        t.VisualTree = ring;
        var check = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Brush.Text"), "ring"));
        t.Triggers.Add(check);
        return t;
    }

    protected override string? TrySave()
    {
        NameText = _name.Text.Trim();
        if (NameText.Length == 0) return "Please give the project a name.";
        if (ProjectStore.Projects.Any(p => p != _project && p.Name.Equals(NameText, StringComparison.CurrentCultureIgnoreCase)))
            return "There's already a project with that name.";
        if (!TryDate(_start.Text, out var d) || d.Year < 1990 || d.Year > 2200) return "Please type a start date like 12/7/2026.";
        StartDate = Cal.NextWorkday(d);
        Category = _category.Text.Trim();
        Manager = _manager.Text.Trim();
        Description = _description.Text.Trim();
        return null;
    }
}

/// <summary>"Are you sure?" for deleting things. Red badge, red confirm button text.</summary>
public sealed class ConfirmDialog : DialogShell
{
    public ConfirmDialog(string title, string message, string confirmText)
        : base(title, "", allowDelete: false, confirmText, width: 460)
    {
        UseDangerTone();
        Body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) });
    }

    protected override string? TrySave() => null;
}

/// <summary>A one-line question ("Name the template", "Rename person").</summary>
public sealed class TextPromptDialog : DialogShell
{
    private readonly TextBox _box;
    private readonly TextBox? _second;
    private readonly Func<string, string?>? _validate;
    public string Value { get; private set; } = "";
    public string SecondValue { get; private set; } = "";

    public TextPromptDialog(string title, string subtitle, string label, string value, string okText,
        Func<string, string?>? validate = null, string? secondLabel = null, string secondValue = "")
        : base(title, subtitle, allowDelete: false, okText, width: 480)
    {
        _validate = validate;
        _box = AddField(label, new TextBox { Text = value, FontSize = 15, MaxLength = 200 }, required: true);
        if (secondLabel != null)
            _second = AddField(secondLabel, new TextBox { Text = secondValue, MaxLength = 400, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 60, VerticalContentAlignment = VerticalAlignment.Top });
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    protected override string? TrySave()
    {
        Value = _box.Text.Trim();
        SecondValue = _second?.Text.Trim() ?? "";
        if (Value.Length == 0) return "Please type a name.";
        return _validate?.Invoke(Value);
    }
}
