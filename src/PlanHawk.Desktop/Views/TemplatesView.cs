using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Templates: start a project from a ready-made plan, or save one of yours to reuse.</summary>
public sealed class TemplatesView : UserControl
{
    public TemplatesView()
    {
        ProjectStore.Changed += OnChanged;
        Unloaded += (_, _) => ProjectStore.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) => Build();

    private void Build()
    {
        var current = PageParts.Current;
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Template, "Templates", "Start a project from a ready-made plan, or save one of yours to reuse.",
            Ui.Btn(Ic.Save, $"Save \"{current.Name}\" as a template", () => TaskActions.SaveAsTemplate(PageParts.Current), "PrimaryButton")));

        root.Children.Add(Ui.Text("BUILT IN", muted: true, size: 11.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(2, 0, 0, 10)));
        root.Children.Add(CardGrid(PlanHawk.Services.Template.BuiltIn));
        root.Children.Add(Ui.Text("MY TEMPLATES", muted: true, size: 11.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(2, 8, 0, 10)));
        if (ProjectStore.MyTemplates.Count == 0)
            root.Children.Add(Ui.Card(PageParts.Empty("None yet. Open a project's menu on the Gantt chart and choose \"Save as template\", or use the button above.")));
        else root.Children.Add(CardGrid(ProjectStore.MyTemplates));
        Content = root;
    }

    private static UniformGrid CardGrid(IEnumerable<Template> templates)
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -14, 10) };
        foreach (var t in templates) grid.Children.Add(Card(t));
        return grid;
    }

    private static FrameworkElement Card(Template t)
    {
        var sp = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(Ui.Dot(t.Color, 9).Also(d => { d.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(d, Dock.Left); }));
        top.Children.Add(Ui.Text($"{Ui.Count(t.TaskCount, "task")} · about {Ui.Count(t.WorkDays, "working day")}", muted: true, size: 11.5).Also(x => DockPanel.SetDock(x, Dock.Right)));
        top.Children.Add(Ui.Text(t.Category, muted: true, size: 11.5));
        sp.Children.Add(top);
        sp.Children.Add(Ui.Text(t.Name, size: 16, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Wrap(t.Description, muted: true, size: 12.5, lineHeight: 18).Also(w => { w.Margin = new Thickness(0, 4, 0, 10); w.Height = 36; w.TextTrimming = TextTrimming.CharacterEllipsis; }));
        var outline = new StackPanel { Height = 96, ClipToBounds = true };
        foreach (var (level, name, duration) in t.Outline.Take(6))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(level * 14, 1, 0, 1) };
            row.Children.Add(Ui.Icon(duration == 0 && level > 0 ? Ic.Milestone : level == 0 ? Ic.Tree : Ic.Task, 11, duration == 0 && level > 0 ? "Brush.Milestone" : "Brush.TextMuted").Also(i => i.Margin = new Thickness(0, 0, 6, 0)));
            row.Children.Add(Ui.Text(name, size: 12, weight: level == 0 ? FontWeights.SemiBold : FontWeights.Normal));
            outline.Children.Add(row);
        }
        sp.Children.Add(outline);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(Ui.Btn(Ic.Add, "Use template", () => TaskActions.NewProject(t), "PrimaryButton"));
        if (!t.IsBuiltIn) buttons.Children.Add(Ui.Btn(Ic.Delete, "Delete", () => TaskActions.DeleteTemplate(t)).Also(b => b.Margin = new Thickness(8, 0, 0, 0)));
        sp.Children.Add(buttons);
        return Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 14, 14));
    }
}
