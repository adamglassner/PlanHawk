<p align="center"><img src="assets/planhawk-256.png" width="128" alt="PlanHawk icon"></p>

# PlanHawk

A free project planner for Windows from **Bytehawk Studio**, part of the Hawk suite. It does the same job as Microsoft Project: a task list with outline levels, a Gantt chart, dependencies between tasks and a critical path. It uses Bytehawk's Hawkline look (the same left sidebar as Guardrail EHS, WillowWallet and NoteHawk).

> **Early preview (0.4.0):** every page works: Gantt chart, Tasks, Dependencies, Board, Timeline, Calendar, Resources, Reports, Templates and Settings, plus baselines, leveling and Microsoft Project XML files.

## What works

- **Projects:** saved automatically to `%AppData%\PlanHawk\projects.json` (with a `.bak` of the previous save). Create, edit and delete projects; three example projects are made on first run.
- **Gantt chart:** task sheet (ID, indicators, name, duration, start, finish, predecessors) next to the timeline, with summary bars, milestones, progress, resource names, dependency arrows, weekends, a today line and the critical path. Zoom days/weeks/months, collapse summaries, arrow keys to move.
- **Editing:** add tasks, milestones and summary tasks; Task information for name, duration, % complete, predecessors, people and notes; indent/outdent; link to the task above or type predecessors (3, 3SS, 3FS+2d); unlink; 0–100% progress buttons; delete.
- **Tasks:** every task from every project with progress and status, filtered by project, status and search, and exported to Excel (CSV).
- **Undo/redo, search, move up/down, duplicate** and a right-click menu on the Gantt chart.
- **Dependencies:** a network diagram of each project; select a task to see and edit what it waits for.
- **Board, Timeline, Calendar, Resources, Reports, Templates, Settings:** kanban board, shareable timeline picture, per-project working days and holidays, people with overbooking and leveling, dashboards with burndown and baseline variance, built-in and saved templates.
- **Microsoft Project XML:** open and save `.xml` files from Project (File > Save As > XML).
- **Home:** project cards with mini Gantt charts, milestones, work due this week, tasks that are behind and a timeline of all projects.
- The scheduler: Monday-to-Friday calendar, finish-to-start and start-to-start links with lag, summary tasks and total slack.

### Shortcuts

| Key | Does |
|---|---|
| Insert / Ctrl+N | New task below the selected one |
| Enter or double-click | Task information |
| Delete | Delete the selected task |
| Alt+Shift+Right / Left | Indent / outdent |
| Alt+Shift+Up / Down | Move the task up / down |
| Ctrl+D | Duplicate the task |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Ctrl+F | Search tasks |
| Up / Down | Move between tasks |
| Left / Right | Collapse / expand a summary task |

## Planned

- Edit right in the task sheet and drag bars on the chart
- Finish-to-finish and start-to-finish links, constraints and deadlines
- Costs and budgets, more than one baseline, earned value
- Week and day views on the Calendar page, swimlanes on the Board
- PlanHawk Server (self-hosted) for sharing projects with a team

## Run it

- **Installer:** `PlanHawk-<version>-Setup.exe` from Releases (or through the Bytehawk Studio Launcher).
- **From source:** install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then double-click `run.bat`.
- **Build the exe, zip and installer:** `.\build.ps1` (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Project layout

| Path | What |
|---|---|
| `src/PlanHawk.Desktop` | WPF (.NET 8) app |
| `src/PlanHawk.Desktop/Models/ProjectData.cs` | tasks, links, editing, the scheduler (dates, critical path, progress) and the example projects |
| `src/PlanHawk.Desktop/Services/ProjectStore.cs` | saving and loading projects |
| `src/PlanHawk.Desktop/Views/TaskActions.cs`, `PlanDialogs.cs` | editing commands and dialogs |
| `src/PlanHawk.Desktop/Models/ModuleCatalog.cs` | every sidebar section and its planned features |
| `src/PlanHawk.Desktop/Views/GanttView.cs` | the Gantt chart |
| `src/PlanHawk.Desktop/Views/NetworkView.cs` | the Dependencies network diagram |
| `tools/make_icon.py` | draws the app icon |
| `tools/make_icon_font.py` | builds the icon font from Fluent UI System Icons (MIT) |
| `installer/PlanHawk.iss` | Inno Setup installer |

Releasing: bump `<Version>` in the .csproj and push to `main`; CI builds, self-tests, test-installs and publishes the GitHub Release.

© 2026 Bytehawk Studio. MIT License.
