using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>
/// Timeline: a clean one-picture summary of the project. Pick which tasks and milestones appear; copy it as a
/// picture or save it as a PNG for emails, WriteHawk documents and SlideHawk slides.
/// </summary>
public sealed class TimelineView : UserControl
{
    public Project Project { get; private set; } = PageParts.Current;
    /// <summary>What the timeline shows: tasks marked "on timeline", or milestones and top-level tasks when none are.</summary>
    public List<ProjectTask> Shown { get; private set; } = [];
    public bool UsingDefault { get; private set; }

    private readonly Border _picture = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(28, 24, 28, 24), Margin = new Thickness(0, 0, 0, 18) };
    private readonly Canvas _canvas = new() { ClipToBounds = false };

    public TimelineView()
    {
        _picture.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        _picture.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        _picture.BorderThickness = new Thickness(1);
        _canvas.SizeChanged += (_, e) => { if (e.WidthChanged) Draw(); };
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) { Project = PageParts.Current; Build(); }

    private void Build()
    {
        Shown = Project.Tasks.Where(t => t.OnTimeline).ToList();
        UsingDefault = Shown.Count == 0;
        if (UsingDefault) Shown = Project.Tasks.Where(t => t.IsMilestone || t.Level == 0).ToList();

        if (_canvas.Parent is Panel oldInside) oldInside.Children.Remove(_canvas);
        if (_picture.Parent is Panel oldRoot) oldRoot.Children.Remove(_picture);
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Timeline, "Timeline", "A one-picture summary of the project to share with others.",
            Ui.Btn(Ic.Clipboard, "Copy as picture", () => PageParts.CopyPicture(_picture, "timeline")),
            Ui.Btn(Ic.Download, "Save as PNG", () => PageParts.SavePicture(_picture, Project.Name + " timeline"), "PrimaryButton")));
        root.Children.Add(PageParts.ProjectChips(Project, p => { Project = p; Build(); }, "TimelineProject"));

        var inside = new StackPanel();
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        title.Children.Add(Ui.Text($"{WorkCalendar.Short(Project.StartDate)} – {WorkCalendar.Short(Project.FinishDate)}  ·  {Project.PercentComplete:0}% complete", muted: true, size: 12.5).Also(t => { t.VerticalAlignment = VerticalAlignment.Bottom; DockPanel.SetDock(t, Dock.Right); }));
        title.Children.Add(Ui.Dot(Project.Color, 12).Also(d => { d.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(d, Dock.Left); }));
        title.Children.Add(Ui.Text(Project.Name, size: 18, weight: FontWeights.Bold).Also(t => t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont")));
        inside.Children.Add(title);
        inside.Children.Add(_canvas);
        _picture.Child = inside;
        root.Children.Add(_picture);

        root.Children.Add(Picker());
        Content = root;
        Draw();
    }

    private const double StripH = 30, BarH = 26, Lane = 40;

    private void Draw()
    {
        _canvas.Children.Clear();
        double w = _canvas.ActualWidth;
        if (w <= 0) { _canvas.Height = 200; return; }
        var start = Project.StartDate;
        var finish = Project.FinishDate.AddDays(1);
        double days = Math.Max(1, (finish - start).TotalDays);
        double X(DateTime d) => Math.Clamp((d - start).TotalDays / days, 0, 1) * w;

        // Milestones above the strip, alternating between two label rows; bars below in lanes.
        var milestones = Shown.Where(t => t.IsMilestone).OrderBy(t => t.Finish).ToList();
        var bars = Shown.Where(t => !t.IsMilestone).OrderBy(t => t.StartIndex).ThenBy(t => t.Id).ToList();
        double top = milestones.Count == 0 ? 0 : 82;

        // Strip with months
        var strip = new Border { Width = w, Height = StripH, CornerRadius = new CornerRadius(StripH / 2) };
        strip.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        Place(strip, 0, top);
        for (var m = new DateTime(start.Year, start.Month, 1).AddMonths(1); m < finish; m = m.AddMonths(1))
        {
            double x = X(m);
            var tick = new Rectangle { Width = 1, Height = StripH - 10 };
            tick.SetResourceReference(Shape.FillProperty, "Brush.Accent");
            tick.Opacity = 0.4;
            Place(tick, x, top + 5);
            if (x + 40 < w) Place(Ui.Text(m.ToString(m.Month == 1 ? "MMM yyyy" : "MMM"), size: 11.5, weight: FontWeights.SemiBold, brushKey: "Brush.Accent"), x + 6, top + 7);
        }
        Place(Ui.Text(start.ToString("MMM d"), size: 11.5, weight: FontWeights.SemiBold, brushKey: "Brush.Accent"), 12, top + 7);
        if (DateTime.Today >= start && DateTime.Today < finish)
        {
            var today = new Rectangle { Width = 2, Height = StripH + 12 };
            today.SetResourceReference(Shape.FillProperty, "Brush.Today");
            Place(today, X(DateTime.Today), top - 6);
        }

        // Milestones
        for (int i = 0; i < milestones.Count; i++)
        {
            var m = milestones[i];
            double x = X(m.Finish.AddDays(1));
            double labelY = i % 2 == 0 ? 0 : 36;
            var line = new Rectangle { Width = 1, Height = top - labelY - 30 };
            line.SetResourceReference(Shape.FillProperty, "Brush.Border");
            Place(line, x, labelY + 30);
            var diamond = new Rectangle { Width = 14, Height = 14, RadiusX = 2, RadiusY = 2, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(45) };
            diamond.SetResourceReference(Shape.FillProperty, "Brush.Milestone");
            Place(diamond, x - 7, top + StripH / 2 - 7);
            var label = new StackPanel();
            label.Children.Add(Ui.Text(m.Name, size: 12.5, weight: FontWeights.SemiBold));
            label.Children.Add(Ui.Text(m.Finish.ToString("ddd, MMM d"), muted: true, size: 11.5));
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Place(label, Math.Clamp(x - label.DesiredSize.Width / 2, 0, Math.Max(0, w - label.DesiredSize.Width)), labelY);
        }

        // Bars in lanes (a lane takes the next bar that starts after the previous one's label ends)
        var laneEnds = new List<double>();
        double barsTop = top + StripH + 16;
        foreach (var t in bars)
        {
            double x0 = X(t.Start), x1 = Math.Max(x0 + 6, X(t.Finish.AddDays(1)));
            var text = Ui.Text(t.Name, size: 12.5, weight: FontWeights.SemiBold);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            bool inside = text.DesiredSize.Width + 20 <= x1 - x0;
            double end = inside ? x1 : x1 + 8 + text.DesiredSize.Width;
            int lane = laneEnds.FindIndex(e => e + 8 <= x0);
            if (lane < 0) { lane = laneEnds.Count; laneEnds.Add(end); } else laneEnds[lane] = end;
            double y = barsTop + lane * Lane;
            var bar = new Border { Width = x1 - x0, Height = BarH, CornerRadius = new CornerRadius(8), ToolTip = $"{t.Name}\n{WorkCalendar.Short(t.Start)} – {WorkCalendar.Short(t.Finish)} · {t.PercentComplete:0}% complete" };
            if (t.IsSummary || t.Level == 0) bar.Background = Ui.Hex(Project.Color);
            else bar.SetResourceReference(Border.BackgroundProperty, "Brush.Bar");
            Place(bar, x0, y);
            if (inside)
            {
                text.Foreground = Brushes.White;
                Place(text, x0 + 10, y + 5);
            }
            else Place(text, x1 + 8, y + 5);
        }
        _canvas.Height = barsTop + Math.Max(1, laneEnds.Count) * Lane;
        if (bars.Count == 0) _canvas.Height = top + StripH + 10;
    }

    private void Place(UIElement e, double x, double y)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        _canvas.Children.Add(e);
    }

    private FrameworkElement Picker()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Check, "On the timeline"));
        sp.Children.Add(Ui.Wrap(UsingDefault
            ? "Nothing is picked yet, so the timeline shows the milestones and top-level tasks. Tick the tasks you want instead."
            : "Tick the tasks and milestones to show. Bars are tasks; diamonds above the line are milestones.", muted: true, size: 12.5).Also(w => w.Margin = new Thickness(0, 0, 0, 10)));
        foreach (var t in Project.Tasks)
        {
            bool on = Shown.Contains(t);
            var b = new Button { Style = Ui.S("BaseButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(-10, 0, -10, 0) };
            var row = new DockPanel { Margin = new Thickness(t.Level * 20, 0, 0, 0) };
            row.Children.Add(Ui.Icon(on ? Ic.Checked : Ic.Unchecked, 16, on ? "Brush.Accent" : "Brush.TextMuted", filled: on).Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Text(t.IsMilestone ? "Milestone · " + WorkCalendar.Short(t.Finish) : $"{WorkCalendar.Short(t.Start)} – {WorkCalendar.Short(t.Finish)}", muted: true, size: 12).Also(x => DockPanel.SetDock(x, Dock.Right)));
            row.Children.Add(Ui.Text(t.Name, size: 13, weight: t.IsSummary ? FontWeights.SemiBold : FontWeights.Normal));
            b.Content = row;
            b.Click += (_, _) => Toggle(t);
            System.Windows.Automation.AutomationProperties.SetName(b, (on ? "Remove " : "Add ") + t.Name);
            sp.Children.Add(b);
        }
        return Ui.Card(sp);
    }

    /// <summary>Adds or removes a task. The first pick replaces the automatic choice with the tasks you pick.</summary>
    public void Toggle(ProjectTask t)
    {
        if (UsingDefault)
        {
            ProjectStore.Checkpoint("Choose timeline tasks");
            foreach (var s in Shown) s.OnTimeline = s != t;
            if (!Shown.Contains(t)) t.OnTimeline = true;
            ProjectStore.Commit();
            return;
        }
        TaskActions.SetOnTimeline(t, !t.OnTimeline);
    }
}
