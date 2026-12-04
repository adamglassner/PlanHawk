# Changelog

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
