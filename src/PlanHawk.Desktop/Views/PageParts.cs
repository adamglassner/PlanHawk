using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Pieces shared by the scrolling pages: the title header, the project picker, KPI tiles and picture export.</summary>
public static class PageParts
{
    /// <summary>The project the Board, Timeline, Calendar, Resources and Reports pages show.</summary>
    public static Project Current
    {
        get
        {
            var p = MainWindow.Instance?.CurrentProject;
            return p != null && ProjectStore.Projects.Contains(p) ? p : ProjectStore.Projects[0];
        }
    }

    public static FrameworkElement Header(string glyph, string title, string subtitle, params FrameworkElement[] buttons)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons) { b.Margin = new Thickness(8, 0, 0, 0); right.Children.Add(b); }
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(glyph, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = title, Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = subtitle, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(titles);
        return header;
    }

    /// <summary>One chip per project; picking one makes it the current project everywhere.</summary>
    public static FrameworkElement ProjectChips(Project current, Action<Project> picked, string group)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        foreach (var p in ProjectStore.Projects)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Dot(p.Color, 9).Also(d => d.Margin = new Thickness(0, 0, 8, 0)));
            content.Children.Add(new TextBlock { Text = p.Name, VerticalAlignment = VerticalAlignment.Center });
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = content, GroupName = group, IsChecked = p == current };
            System.Windows.Automation.AutomationProperties.SetName(rb, p.Name);
            var target = p;
            rb.Checked += (_, _) =>
            {
                if (target == Current) return;
                MainWindow.Instance?.SetCurrentProject(target);
                picked(target);
            };
            wrap.Children.Add(rb);
        }
        return wrap;
    }

    public static FrameworkElement Kpi(string label, string value, string? brush = null, string? note = null)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, Style = Ui.S("Muted"), FontSize = 13 });
        var number = new TextBlock { Text = value, Style = Ui.S("BigNumber") };
        if (brush != null) number.SetResourceReference(TextBlock.ForegroundProperty, brush);
        sp.Children.Add(number);
        if (note != null) sp.Children.Add(Ui.Text(note, muted: true, size: 12));
        return Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 14, 0));
    }

    public static System.Windows.Controls.Primitives.UniformGrid KpiRow(params FrameworkElement[] tiles)
    {
        var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -14, 18) };
        foreach (var t in tiles) row.Children.Add(t);
        return row;
    }

    /// <summary>Two cards side by side.</summary>
    public static Grid Pair(UIElement left, UIElement right, double gap = 18)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(left.At(0));
        g.Children.Add(right.At(2));
        return g;
    }

    public static RenderTargetBitmap Render(FrameworkElement e)
    {
        double scale = VisualTreeHelper.GetDpi(e).DpiScaleX;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = (Brush)e.FindResource("Brush.Bg");
            dc.DrawRectangle(bg, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            dc.DrawRectangle(new VisualBrush(e), null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        }
        bmp.Render(visual);
        return bmp;
    }

    public static void CopyPicture(FrameworkElement e, string what)
    {
        try
        {
            Clipboard.SetImage(Render(e));
            Toaster.Show($"Copied the {what} as a picture. Paste it into an email, WriteHawk or SlideHawk.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't copy: " + ex.Message); }
    }

    public static void SavePicture(FrameworkElement e, string suggestedName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save as picture", FileName = string.Concat(suggestedName.Split(Path.GetInvalidFileNameChars())) + ".png", Filter = "PNG picture (*.png)|*.png", DefaultExt = ".png" };
        if (dialog.ShowDialog(MainWindow.Instance) != true) return;
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Render(e)));
            using var file = File.Create(dialog.FileName);
            encoder.Save(file);
            Toaster.Show($"Saved {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't save: " + ex.Message); }
    }

    /// <summary>A small horizontal bar (value out of max) with a label and number.</summary>
    public static FrameworkElement BarRow(string label, double value, double max, string valueText, string brush = "Brush.Accent", string? dot = null)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (dot != null) name.Children.Add(Ui.Dot(dot, 8).Also(d => d.Margin = new Thickness(0, 0, 8, 0)));
        name.Children.Add(Ui.Text(label, size: 13).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
        g.Children.Add(name.At(0));
        var track = new Grid { Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        var back = new Border { CornerRadius = new CornerRadius(5) };
        back.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
        track.Children.Add(back);
        var fill = new Border { CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
        fill.SetResourceReference(Border.BackgroundProperty, brush);
        track.Children.Add(fill);
        track.SizeChanged += (_, _) => fill.Width = max <= 0 ? 0 : track.ActualWidth * Math.Clamp(value / max, 0, 1);
        g.Children.Add(track.At(1));
        g.Children.Add(Ui.Text(valueText, size: 12.5, weight: FontWeights.SemiBold).Also(t => t.HorizontalAlignment = HorizontalAlignment.Right).At(2));
        return g;
    }

    /// <summary>A clickable task row for lists in cards (opens it on the Gantt chart).</summary>
    public static Button TaskLink(ProjectTask t, string right, string? rightBrush = null)
    {
        var b = new Button { Style = Ui.S("BaseButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(-10, 0, -10, 0), ToolTip = "Open on the Gantt chart" };
        var row = new DockPanel();
        row.Children.Add(Ui.Icon(t.IsMilestone ? Ic.Milestone : Ic.Task, 14, t.IsMilestone ? "Brush.Milestone" : "Brush.TextMuted", filled: t.IsMilestone).Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
        row.Children.Add(Ui.Text(right, muted: rightBrush == null, size: 12, brushKey: rightBrush).Also(x => { x.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); }));
        row.Children.Add(Ui.Text(t.Name, size: 13));
        b.Content = row;
        b.Click += (_, _) => MainWindow.Instance?.OpenTask(t);
        System.Windows.Automation.AutomationProperties.SetName(b, t.Name);
        return b;
    }

    public static FrameworkElement Empty(string text) => Ui.Wrap(text, muted: true, size: 13).Also(t => t.Margin = new Thickness(0, 6, 0, 6));
}
