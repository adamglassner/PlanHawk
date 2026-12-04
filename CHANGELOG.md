# Changelog

## 0.3.0 (2026-12-03)

- **Undo and redo.** Ctrl+Z and Ctrl+Y (or the arrows on the Gantt chart toolbar) undo and redo any change: adding, editing, deleting, indenting, linking, progress, and creating or deleting projects. The last 60 changes are kept until PlanHawk closes.
- **Search tasks.** The search box on the Gantt chart highlights tasks whose name, people or notes match and jumps to the first one; Enter goes to the next match (Shift+Enter back), Esc clears. The Tasks page has its own search that filters the table. Ctrl+F and the sidebar search box open search.
- **Move tasks up and down.** Alt+Shift+Up/Down (or the right-click menu) moves a task, with its subtasks, past the task above or below it in the same group. Links follow.
- **Duplicate tasks.** Ctrl+D (or the toolbar or right-click menu) copies a task and everything under it just below. Links inside the copied group point at the copies.
- **Export to Excel.** Export on the Tasks page saves the tasks shown as a CSV file that Excel and GridHawk open directly; Export to Excel (CSV) in the Gantt chart's project menu saves the whole project with its outline.
- Right-click a task on the Gantt chart for a menu with all the task commands and their shortcuts.

## 0.2.0 (2026-12-03)

The first real features: projects are saved and tasks can be edited.

- **Projects are saved.** Everything saves automatically to `%AppData%\PlanHawk\projects.json` (the previous version is kept as `projects.json.bak`). The three example projects are created the first time PlanHawk runs. New project, Project information (name, color, start date, category, manager, description) and Delete project are in the project menu on the Gantt chart, on Home and in the sidebar.
- **Add and edit tasks.** The Task button (or Insert, Ctrl+N or New task) adds a task below the selected one; the milestone and summary buttons insert those. Double-click a task, press Enter or use Task information to change its name, duration, % complete, predecessors, assigned people and notes. Delete removes a task (a summary takes its subtasks with it, after asking).
- **Indent and outdent.** Build summary tasks by indenting tasks under the one above (Alt+Shift+Right) and bring them back out (Alt+Shift+Left), just like in Microsoft Project.
- **Link and unlink tasks.** Link the selected task to the one above it, type predecessors the way Project does (3, 3SS, 3FS+2d), or use Link tasks on the Dependencies page. Unlink removes a task's links. PlanHawk refuses links that would make a loop or tie a task to its own summary task. IDs renumber as rows are added and removed, and links follow.
- **Mark progress.** 0%, 25%, 50%, 75% and 100% buttons on the Gantt chart toolbar, or type any % in Task information. Setting a summary task sets every task under it. "Behind" now compares your progress with the task's dates.
- Dialogs in the Hawkline style (the same as NoteHawk's).

## 0.1.1 (2026-11-25)

Polish for smaller screens.

- Gantt chart: the hint under the chart wraps instead of running off the edges; task details use shorter dates and a compact edit button.
- Dependencies: the diagram starts at the top left, scrolls to the selected task, and the color key floats over the diagram instead of crowding the toolbar.
- Home: shorter card titles and a two-line greeting.
- Tasks: the table drops the Project column (tasks are already grouped by project), so names have more room.

## 0.1.0 (2026-11-25)

First preview: the PlanHawk shell in Bytehawk's Hawkline style.

- Hawkline sidebar: New task, search, Home, Gantt chart, Tasks, Dependencies, Timeline, Board, Calendar, Resources, Reports, Templates, a project list, light/dark mode and Settings.
- Gantt chart: task sheet and timeline side by side with summary bars, milestones, progress, dependency arrows, a today line and the critical path. Collapse summaries, zoom (days, weeks, months) and see each task's predecessors and successors.
- Tasks: every task in every project, with project and status filters.
- Dependencies: a network diagram of each project with every link listed.
- Home: project cards, upcoming milestones, this week's work, tasks that are behind and a timeline of all projects.
- Three sample projects, scheduled from their dependencies. Editing, saving and opening Microsoft Project files are marked coming soon.
