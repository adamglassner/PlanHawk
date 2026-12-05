using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using PlanHawk.Models;
using PlanHawk.Services;

namespace PlanHawk.Views;

/// <summary>Settings: appearance, Gantt chart defaults, defaults for new projects, and your data (folder, backup, import).</summary>
public sealed class SettingsView : UserControl
{
    private static AppSettings S => App.Settings;

    public SettingsView()
    {
        App.ThemeChanged += OnTheme;
        Unloaded += (_, _) => App.ThemeChanged -= OnTheme;
        Build();
    }

    private void OnTheme(object? sender, EventArgs e) => Build();

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(PageParts.Header(Ic.Settings, "Settings", "Appearance, defaults for new projects and your data."));

        var look = new StackPanel();
        look.Children.Add(Ui.CardHeader(Ic.Sun, "Appearance"));
        look.Children.Add(Choices([AppTheme.System, AppTheme.Light, AppTheme.Dark], ["Match Windows", "Light", "Dark"], S.Theme, App.SetThemePreference, "SettingsTheme"));

        var gantt = new StackPanel();
        gantt.Children.Add(Ui.CardHeader(Ic.Gantt, "Gantt chart"));
        gantt.Children.Add(Small("Timescale when it opens"));
        gantt.Children.Add(Choices(["Days", "Weeks", "Months"], ["Days", "Weeks", "Months"], S.DefaultScale, v => { S.DefaultScale = v; S.Save(); }, "SettingsScale"));
        gantt.Children.Add(Small("Critical path").Also(t => t.Margin = new Thickness(0, 12, 0, 6)));
        gantt.Children.Add(Choices(["off", "on"], ["Hidden at first", "Shown at first"], S.ShowCriticalPath ? "on" : "off", v => { S.ShowCriticalPath = v == "on"; S.Save(); }, "SettingsCritical"));
        root.Children.Add(PageParts.Pair(Ui.Card(look), Ui.Card(gantt)));

        var newProjects = new StackPanel();
        newProjects.Children.Add(Ui.CardHeader(Ic.Briefcase, "New projects"));
        newProjects.Children.Add(Small("Working days"));
        var days = new WrapPanel();
        var code = S.DefaultWorkingDays.Length == 7 ? S.DefaultWorkingDays.ToCharArray() : "1111100".ToCharArray();
        for (int i = 0; i < 7; i++)
        {
            int d = i;
            bool on = code[d] == '1';
            var b = new Button { Style = Ui.S(on ? "PrimaryButton" : "GhostButton"), Content = ProjectCalendar.DayNames[d][..3], Width = 52, Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) =>
            {
                code[d] = code[d] == '1' ? '0' : '1';
                if (!code.Contains('1')) { Toaster.Show("At least one day has to be a working day."); return; }
                S.DefaultWorkingDays = new string(code);
                S.Save();
                Build();
            };
            System.Windows.Automation.AutomationProperties.SetName(b, ProjectCalendar.DayNames[d]);
            days.Children.Add(b);
        }
        newProjects.Children.Add(days);
        newProjects.Children.Add(Small("Length of a new task (working days)").Also(t => t.Margin = new Thickness(0, 10, 0, 6)));
        var duration = new TextBox { Text = S.DefaultDuration.ToString(), Width = 90, HorizontalAlignment = HorizontalAlignment.Left, MaxLength = 3 };
        duration.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        duration.TextChanged += (_, _) => { if (int.TryParse(duration.Text, out int v) && v is >= 1 and <= 999) { S.DefaultDuration = v; S.Save(); } };
        newProjects.Children.Add(duration);
        newProjects.Children.Add(Ui.Wrap("Each project's own working days and holidays are on the Calendar page.", muted: true, size: 12).Also(w => w.Margin = new Thickness(0, 10, 0, 0)));

        var data = new StackPanel();
        data.Children.Add(Ui.CardHeader(Ic.Folder, "Your data"));
        data.Children.Add(Ui.Wrap("Projects save automatically to:", muted: true, size: 12.5));
        data.Children.Add(Ui.Text(ProjectStore.FilePath, size: 12.5).Also(t => { t.Margin = new Thickness(0, 4, 0, 12); t.TextTrimming = TextTrimming.CharacterEllipsis; t.ToolTip = ProjectStore.FilePath; }));
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Btn(Ic.FolderOpen, "Open folder", OpenFolder).Also(b => b.Margin = new Thickness(0, 0, 8, 8)));
        buttons.Children.Add(Ui.Btn(Ic.Save, "Back up now", Backup).Also(b => b.Margin = new Thickness(0, 0, 8, 8)));
        buttons.Children.Add(Ui.Btn(Ic.Import, "Open a Microsoft Project file", () => TaskActions.OpenProjectFile()).Also(b => b.Margin = new Thickness(0, 0, 8, 8)));
        data.Children.Add(buttons);
        root.Children.Add(PageParts.Pair(Ui.Card(newProjects), Ui.Card(data)));

        var about = new StackPanel();
        about.Children.Add(Ui.CardHeader(Ic.Info, "About"));
        var version = typeof(App).Assembly.GetName().Version;
        about.Children.Add(Ui.Text($"PlanHawk {version?.ToString(3)}", size: 14, weight: FontWeights.SemiBold));
        about.Children.Add(Ui.Wrap("A free project planner from Bytehawk Studio: tasks, Gantt charts, dependencies, calendars, resources and reports.  © 2026 Bytehawk Studio", muted: true, size: 12.5).Also(w => w.Margin = new Thickness(0, 4, 0, 0)));
        root.Children.Add(Ui.Card(about));
        Content = root;
    }

    private static TextBlock Small(string text) => Ui.Text(text, muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 0, 0, 6));

    private static WrapPanel Choices(string[] values, string[] labels, string current, Action<string> pick, string group)
    {
        var wrap = new WrapPanel();
        for (int i = 0; i < values.Length; i++)
        {
            string v = values[i];
            var rb = new RadioButton { Style = Ui.S("ChipRadio"), Content = labels[i], GroupName = group, IsChecked = v == current, Margin = new Thickness(0, 0, 6, 6) };
            rb.Checked += (_, _) => pick(v);
            wrap.Children.Add(rb);
        }
        return wrap;
    }

    private static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppSettings.Root}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Toaster.Show("Couldn't open the folder: " + ex.Message); }
    }

    private static void Backup()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Back up projects", FileName = $"PlanHawk backup {DateTime.Now:yyyy-MM-dd}.json", Filter = "PlanHawk backup (*.json)|*.json", DefaultExt = ".json" };
        if (dialog.ShowDialog(MainWindow.Instance) != true) return;
        try
        {
            ProjectStore.SaveNow();
            File.Copy(ProjectStore.FilePath, dialog.FileName, overwrite: true);
            Toaster.Show($"Backed up to {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't back up: " + ex.Message); }
    }
}
