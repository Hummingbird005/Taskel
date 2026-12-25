# Plan: next changes

Agreed with the product owner on 2026-11-19 and 2026-11-23. Each part is a separate pull request, in this order.
Decisions taken along the way are recorded here so they are not asked again.

## PR 1 · Outlook: mark sent emails, a "To" field, a due date (done: #27)

- **Mark in Outlook.** An email sent to Taskel gets the Outlook category **"Taskel"** (a coloured label, shown in
  the list and usable as a filter). Outlook allows no custom icon.
  - Macro: creates the category once if it is missing, adds it to the email only after its task was created,
    saves the email. An email that cannot be changed (a read-only shared mailbox) keeps its task, unmarked.
  - Add-in: needs the `ReadWriteItem` permission, so the manifest must be installed again. It cannot create the
    category without a much broader permission; when the category is missing the pane says how to add it.
- **"To" field in the macro window**, as in an email: type a name, pick from up to six suggestions, names are
  added as `Andrei Stan; Ofertare; `. Backspace at the end removes the last name. Every name must match a person or
  a group before sending. The add-in already works this way (chips).
- **Due date** in both: the macro has a date field (dd.mm.yyyy) with *Azi · Mâine · Vineri · +1 săpt.*; the
  add-in a date picker with the same shortcuts. The API already accepts `dueDate`.

## PR 2 · View PDF files and pictures without downloading them (done: #28)

- PDF, PNG, JPEG, GIF and WEBP open in a viewer over the task (previous/next, zoom for pictures, download).
- The API serves them inline only for those types, decided from the file's content, not from the type the
  uploader declared. SVG and everything else stay download-only. PDF uses the browser's own viewer: no new package.

## PR 3 · Distribute, conversation, sending back, reply on closing (done: #29)

- **Distribuie**, next to the state buttons on an open task of yours. **Direcționează** stays as it is
  (it hands the task over; distributing keeps you responsible).
- Each chosen person gets a task of their own, **open**, linked to yours (`ParentTaskId`), with the email, its
  files (shared, not copied) and your message, and optionally a due date. Your task goes **on hold**
  ("Distribuit către …: aștept răspunsurile").
- They complete with a required answer, which joins your task's conversation; you are emailed for each.
  Their tasks never email anyone outside.
- When **all** have answered, your task opens again by itself.
- **Revino**: send one person's task back with a message; it reopens, and yours goes on hold again.
- You close your task with your message; only then the **reply goes to the email**: to its sender if you brought
  the email from Outlook, otherwise to the colleague who did. Closing before everyone answered asks for
  confirmation and closes the remaining tasks as "closed by …".
- **Conversation**: a new table of messages per task (original email, instructions, distribution, answers,
  sending back, closing). The distributor sees all of it; each recipient sees the email and their own exchange.
- **Larger task window** (about 1000px, two columns: details on the left, the conversation with a reply box on the
  right); one column on phones.

## PR 3b · The reply carries the history; files with the answer (#30)

Asked on 2026-11-23, after PR 3.

- The reply to the person who brought the email from Outlook is formatted like a mail thread (HTML and text): the
  answer, the files sent with answers, the history in Taskel, and the original email quoted. A reply to the email's
  sender carries no internal history or colleagues' files.
- Whoever answers can attach files to the answer; on a copy they reach the distributor's task and the conversation,
  and they go with the email reply (up to 20 MB; larger ones are named and stay in Taskel).

## PR 4 · Managers: their team's tasks and due dates (done: #31)

- New view **Task-urile echipei** for managers: every task of the people in their department (administrators:
  any department), grouped by day, with a filter by person.
- A manager can **change the due date** of those tasks, from that view and from **Echipă**. Nothing else becomes
  editable. The person responsible is emailed, and the change is kept in the task's history.

## PR 5 · Priority level 1–20 (done: #32)

- An optional **level** (1 = first) next to the existing priority (low / medium / high).
- **Within one day, one person cannot have two tasks with the same level**: the rule applies per person
  responsible and per due date.
- Choosing a level already taken that day **pushes the others down** (the one at 1 goes to 2, and so on); if that
  would go past 20, the change is refused.
- Lists order each day by level (1, 2, 3, …), then tasks without a level, by priority as today. Existing tasks
  need no level.

## PR 6 · Kanban board for managers, with a required reason (done: #33)

- A level stays optional: tasks without one come after those with one, in each day.
- **Task-urile echipei → Kanban**: the manager picks one person and sees their open tasks as cards, in a column per
  day. Dragging a card up or down changes its level; onto another day, its due date.
- **Every such move needs a reason**: it stays in the task's history with what changed, and the person is emailed the
  details. The same applies to moving a task from its details (the former "move the due date").

## PR 7 · The task as a mail thread (done: #34)

- The task dialog reads like a modern mail app instead of a chat:
  - the subject with a line of facts;
  - a toolbar (Răspunde, Distribuie, Direcționează, Pune în așteptare / Redeschide);
  - one thread with the original email as a mail, messages as cards, events as thin lines, older messages folded;
  - the reply at the end.
- The "Deschis" state button is gone: on hold or completed, **Redeschide** reopens.
- **Doar trimite**: an answer sent without completing the task (`POST /api/tasks/{id}/reply`), by email, to the
  distributor, or to whoever gave the task.

## PR 8 · Emails like a mail program (done: #35)

- Replies are written as a mail program writes them: the answer on top, then the earlier messages quoted newest
  first ("Pe …, X a scris:"), down to the original email, with the date Outlook gave.
- They leave from Taskel's mailbox under the name of the person answering ("Ion Popescu prin Taskel"), with that
  person as Reply-To.
- Notifications are an HTML card with a **Deschide în Taskel** button that opens the task (`?task=<id>`).
- The inbox-like task list (step 2 of the proposal) followed in PR 10.

## PR 9 · Soft themes (done: #39)

- **Soft** and **Soft Noapte**: a soft neumorphic design (warm cream / warm dark brown, raised and pressed-in
  surfaces, pill controls, sparing coral), in `frontend/src/theme-soft.css`; Soft is the default for a browser that has not picked a theme, the
  existing themes stay.
- A light/dark switch in the top right corner of the app and of the sign-in screen, kept in sync with the picker.
- Microsoft.Bcl.Cryptography pinned to 10.0.16 (advisory on 10.0.2).

## PR 10 · Inbox view (done: #41)

- Step 2 of the proposal, next to the list rather than instead of it: a **Listă / Inbox** switch in the header,
  remembered in the browser.
- Read state per user (`task_reads`, `users.InboxSince`); task lists return each task's last activity and whether it
  is unread; `PUT` / `DELETE /api/tasks/{id}/read`.
- The inbox: newest activity first, unread in bold with a dot, filters Toate / Necitite / Cu răspuns de dat (later Întârziate / De răspuns), the task
  read beside the list on wide screens, **Nou de la ultima vizită** in the thread, ↑ ↓ U R shortcuts.
- Email tasks are marked in both views (envelope avatar and Email chip; blue stripe and "Email · sender" chip).

## PR 11 · Overdue first in the inbox (done: #42)

- The inbox starts with the overdue tasks, most overdue first, under an **Întârziate** heading, then **Recente**.
- An **Întârziate** filter with a red count; **Cu răspuns de dat** is now **De răspuns**, so four filters fit.
- Screenshots of Delegate, De preluat, Direcționate and the empty state retaken with the Listă / Inbox switch.

## PR 12 · Emails in the Soft style (done: #43)

- Step 3's emails restyled to match the default Soft theme, same texts: the notification as a raised cream card with
  a reason label, facts as pills, the message in an inset box and a coral button.
- The reply to a colleague: a "finalizat" pill with a **Vezi în Taskel** link, and the history as small cards with
  role labels. The reply to the client stays an ordinary reply (file pills, quote on cream, nothing about Taskel).
- Plain text versions unchanged; README screenshots of the three emails retaken.

## PR 13 · Fast task list (done: #45)

- A stress test (10,000 users, a year of 5,000 tasks a day) showed the task list taking 2–6 s and failing past
  4 actions a second; every other endpoint answered in 10–100 ms.
- Visibility as a union of indexed lookups; collections loaded by id instead of split queries.
- The list holds open tasks and those completed in the last 30 days; older ones in an archive loaded on demand
  (`GET /api/tasks/archive`, paged, with search), at the end of **Finalizate**.
- EF Core command logging at Warning in `appsettings.json`.
- Rerun with 10,000 tasks a day (3.65 million tasks): the list in ~20 ms, no failures at 80 actions a second.

## PR 14 · People searched on the server (done: #46)

- `GET /api/users?search=` returns up to 20 people, ignoring case and diacritics, over a stored `SearchText`
  column; the app and the Outlook pane search as the user types instead of loading every account (1.1 MB with
  10,000 accounts) when they open.
- Stress test on the same machine, 80 actions a second, a year of 10,000 tasks a day: with the full list the
  server fell behind (task list p95 8 s); with the search it kept up (p95 0.9 s, nothing dropped).

## Moves between departments and leaving (PRs 15–19)

What a manager needs when someone moves to another department or leaves the organization:

- Each task belongs to the department of the person responsible for it; completed, it stays there. Each manager
  sees only their own department: the archive of what was done in it, also by people who have since left it.
- Someone who moves loses access at once to everything they had in the old department, open or completed, and
  starts afresh in the new one. Someone who leaves gets the same, and their account is switched off.
- Their open tasks go to the old department's manager(s) (administrators when there is none) in a **De realocat**
  queue: each task, or all at once, goes to someone else, back to its group, or to a new creator for tasks the person
  created and gave out, distributed, or expects back. Each step is kept in the task's history.
- Active Directory is read periodically with a read-only service account: a changed department moves the person,
  a disabled or missing account makes them leave. A run that would make more than a set share of people leave stops
  and warns the administrator instead.
- The archive is kept without a time limit for now.

## PR 15 · Task department and department archive (done: #47)

- `tasks.Department`, kept by the database context on every save, filled for existing tasks by the migration, with
  partial indexes on `lower("Department")`.
- Team screens count by it: the totals keep what people who moved completed in the department; a person's tasks are
  those they hold in the manager's department (open, and completed in the last 30 days).
- **Echipă → Arhivă**: the department's completed tasks, 50 at a time, with search and a filter by person, including
  people who moved (shown with the department they are in now). `GET /api/team/archive`, `/api/team/archive/people`.
- Until PR 16, open tasks follow a person who changes department (PR 16 replaces this).

## PR 16 · Moving to another department (done: #48)

- Done in the database context, so every path that changes a department (Utilizatori, AD and Keycloak sign-in) goes
  through it: `task_revocations` withdraws access to every task the person had, completed ones included, and their
  notifications; they leave app groups; their open tasks get `ReassignFromId` and stay in the old department.
- **Echipă → De realocat** (with a count on the tab and a notice on Încărcare): grouped by person, chosen one by one or
  all at once, given to someone in the department with an optional message. `GET`/`POST /api/team/reassign`.
- Email to the old department's managers (administrators when it has none), linking to `/?view=reassign`; email to
  the new holder; a **Realocat** step in the task's history. The Utilizatori screen asks before a move.
- A first department or a case-only change is not a move.

## PR 17 · Leaving the organization (done: #49)

- `users.LeftAt`; **Marchează plecat** / **Reactivează** on Utilizatori (`/api/admin/users/{id}/leave`, `/reactivate`).
- Sign-in refused on every path with its own message; open sessions and API tokens stop at the next request; tokens
  deleted. AD and Keycloak sign-in leave the account untouched.
- Hidden from people search, team members, group candidates and new assignments; "(plecat)" after the name.
- Everything they had stays behind, as for a move; open tasks go to the department's De realocat list, or to the
  administrators' list when they had no department (shown under Echipă). Email to the managers.
- Also fixes the workload count of PR 16 for assigned tasks with a due date.

## PR 18 · Periodic Active Directory sync (done: #50)

- A service account that reads the directory (password kept encrypted), a run every N hours and
  **Sincronizează acum**; all users under the Base DN read a page at a time.
- Name, email, role, groups and department follow the directory; moves and departures found go through PRs 16
  and 17. Deleted, disabled or out-of-group accounts leave; those the sync deactivated come back by themselves.
- The safety limit: above it nothing changes and the run shows what it found, with **Aplică totuși**.
- The state on the settings screen: last run, next run, the limit, the last 10 runs.
- Checked against a Samba AD domain controller (1,200 accounts, three pages).

## PR 19 · Reassigning: back to the group and a new creator (done: #51)

- **Înapoi în grup**: tasks the person had taken from a group go back to the group's pool (`toGroup` on
  `POST /api/team/reassign`), and the group's members are told.
- A task that was the leaver's own, given to someone, becomes theirs entirely: they are its creator too, and so of
  the copies distributed from it.
- Tasks the person created and others hold (assigned, given to a group, distributed copies) get `OrphanedSince` and
  wait in a second list, **Au nevoie de un nou creator**; the manager picks someone of the department, who gets the
  answer on completion. `GET /api/team/reassign/creators`, `POST /api/team/reassign/creator`. The migration fills it
  for moves made before.
- A **Creator nou** step in the task's history; email to the new creator; the managers' email and the tab count
  include these tasks.
- Checked on the 10,000-user stress database (3.6 million tasks): moving someone with 19 open tasks takes 0.3 s;
  the Echipă count and both lists answer in 40–150 ms once warm; giving 11 tasks a new creator takes 0.5 s.

## Projects (PRs 20–27)

Tasks stay as they are; a task can also belong to a project, and then goes only to the project's people and groups.

- A project has a name, a description, a lead, optional start and end dates, and members: people and groups
  (application, Active Directory or Keycloak groups). It is **Activ** or **Încheiat**: a closed project takes no new
  tasks and keeps everything done in it.
- Creating projects is a role of its own, **Proiecte**, given on top of the others on the Utilizatori screen;
  managers and administrators have it by default.
- Members see every task of their projects, read only unless the task is theirs. The lead sees them all; each
  manager still sees their own department's people, now also by project.
- Someone removed from a project, or who leaves the organization, leaves their open project tasks in **De
  realocat**; **Înlocuiește membrul** hands all their project tasks to a new member at once.
- Departments, the archive and the directory sync stay as they are: a task's department is still that of the person
  responsible for it.

## PR 20 · Projects and the Proiecte role (done: #53)

- `projects`, `project_members`, `project_groups`; `users.CanManageProjects` (**Proiecte** on Utilizatori, implied for
  managers and administrators).
- **Proiecte** screen: the projects the person is in, leads or (managers) has department people in; administrators
  see all. A new project, editing, members, closing and reopening, deleting while it has no tasks.
- Leaving the organization takes the person out of their projects.

## PR 21 · Tasks in projects (done: #54)

- `tasks.ProjectId`; the project chosen when creating or editing a task, from email and in Outlook too.
- Assigning, distributing, forwarding and reassigning a project task offer and accept only its members and groups.
- Members see all the project's tasks (read only); a project label on the task; a filter by project in the lists;
  **Proiecte** in the sidebar, with each project's open tasks of the person (idea h).

## PR 22 · Members leaving a project, replacing a member, closing (done: #55)

- Removing a member: their open project tasks go to **De realocat**. **Înlocuiește membrul**: everything they held
  and created in the project goes to the new member, with a step in each task's history.
- A closed project refuses new tasks; its open tasks stay where they are (done already in PR 21).

## PR 23 · Workload by project for managers (done: #56)

- **Echipă → Proiecte**: per project, open, overdue and completed tasks, progress, upcoming due dates, the load of
  each person of the department in it; a project's tasks by person.
- A **Proiect** filter on Încărcare, Calendar and Panou. The lead sees the whole project, across departments.
- **At risk** (idea b): overdue tasks, or the end date close with much still open.

## PR 24 · Milestones (idea a) (done: #57)

- Steps of a project with due dates; tasks linked to a milestone; progress by milestone.

## PR 25 · Project board and export (ideas d, g) (done: #58)

- A Kanban board of a project, like the team's; the project report as Excel and CSV.

## PR 26 · Project files (idea e) (done: #59)

- Documents shared by the whole project, not attached to a task; the same storage and limits as task attachments.

## PR 27 · Project emails (idea f) (done: #60)

- An email when someone is added to a project; a weekly summary for the lead: done, overdue, coming up.

## Audit log

Who did what, to what, when and from where. Decisions: entries are kept 12 months, which an administrator can change to
any number of months or years, or to never deleting them;
only administrators see the log; opening a task is not recorded. Passwords, tokens, other secrets and the text of
tasks and messages never reach it.

### PR 28 · The base (done: #71)

- Table `audit_log`, written in the same save as the change it records: sign-ins (successful, failed, refused) and
  sign-outs, accounts, settings, directory syncs and Keycloak imports, API tokens.

### PR 29 · The Jurnal page (done: #72)

- For administrators: filters by person, action and period, search, the values before and after; export as Excel and
  CSV, itself recorded.

### PR 30 · The rest, and the clean-up (done: #73)

- Files (added, downloaded, opened, deleted), project exports, projects, groups, reassignments, deleted tasks.
- Entries older than the retention period are deleted once a day; the deletion is itself recorded.
- A deleted task is told by its creator, holder, project and date, never by its title: a title is text of the task.

## Notifications that are not lost

Decisions: a notification is retried for 24 hours, then given up; a given-up one is kept 7 days. The reply to the
customer of an email task stays immediate, so nobody thinks it left when it did not.

### PR 31 · They wait in the database (done: #74)

- Survive a restart, retried after 1, 5, 15 minutes, then hourly; a refused address is given up at once.
- Checked again before sending: the person is here, wants notifications and can open the task or project.
- The text is deleted once sent.

### PR 32 · The administrator sees them (done: #75)

- **Setări sistem → Server de email**: how many wait, how many failed, the last error; the failed ones with recipient,
  date and reason, never subject or text, with **Reîncearcă** and **Renunță**.
- Administrators are warned in the application when emails have not left for over an hour.

## Health check

### PR 33 · It checks the database (done: #76)

- `/api/health` answers 503 when the database does not answer or lacks migrations; `/api/health/live` only tells that the
  process runs. Neither gives details to an anonymous caller.

## API tokens that expire

Decisions: 60 months by default, one period for everyone, set by an administrator in months or years, or never. A token
is not extended by being used: a stolen one would then never expire.

### PR 34 · They expire and can be extended (done: #77)

- **Prelungește** in **Integrări** gives the same token a whole period, also up to 30 days after it expired; then it is
  deleted. Existing tokens get the whole period from the update.
- A shorter period shortens the existing tokens. All of it is in the audit log.

### PR 35 · People are told in time (done: #78)

- An email 14 days and one day before, through the queue of notifications; a warning in Taskel and in the Outlook pane.
- Once expired, the pane and the macro say so, and where to extend it. The pane keeps the token, as it works again once
  extended.

## Automatic backups

Decisions: every day at 02:00, with 7 daily, 4 weekly and 6 monthly copies kept, all changeable by an administrator. The
folder is chosen only in the server's configuration. Not included: restoring or downloading from the interface, the
server's configuration, encryption.

### PR 36 · The copies (done: #79)

- The database with `pg_dump` and the files, each once; checked by reading them back. Made after the start if the
  server was off.
- **Setări sistem → Copii de siguranță**: time, how many are kept, the list, the last failure, **Fă o copie acum**.

### PR 37 · Warnings and restoring (done: #80)

- An email to administrators when a copy fails (at most one a day), a message in the application when the last good one is older than two
  days, a warning when the disk is almost full.
- Restore scripts for Linux and Windows, which keep the database they replace.

## Leave and substitutes

Decisions: the substitute is any colleague with an active account and does not have to accept. When the substitute is
away too, or not in the task's project, the task stays with the person and whoever gives it is told. Tasks for groups are
unchanged. Not included: counting leave days, approvals, importing leave from another program, access for the
substitute to the person's other tasks.

### PR 38 · The leave and the redirection (done: #81)

- The **Concediu** page: period, substitute, ending it early. New tasks go to the substitute, from every place that
  gives one, Outlook included; the history and the email say why.
- A warning before giving a task, and the **în concediu** mark next to the name.

### PR 39 · Handover and the team (done: #82)

- Choosing open tasks to hand over when setting the leave; a summary on return.
- The manager sees who is away in the team calendar and can set the leave of someone in the department.

### PR 40 · Reassigning by the manager (done: #83)

- A manager gives open tasks of someone in the department to a colleague, whether or not anyone is on leave: from the
  opened task, or several at once from the team's tasks or the person's calendar. Both people are told by email.

## A separate administration

Decisions: an administrator who also works in Taskel sees there what any user or manager sees; the administration is a
page of its own. Administrators read only the tasks that wait to be reassigned.

### PR 41 · The interface (done: #90)

- `/admin.html`, with its own menu: **Stare**, **Utilizatori**, **Setări sistem**, **Jurnal**.

### PR 42 · Administrator apart from the role (done: #91)

- The **Administrator** box, on top of the role user or manager; also from Active Directory and Keycloak.

### PR 43 · The rights (done: #92)

- In Taskel only the role counts, on the server too. New pages: **Grupuri**, **Proiecte** (with changing the lead) and
  **De realocat** (every department).

### PR 44 · Manuals, installation guides and screenshots

## For every PR

API tests, a browser check, READMEs, manuals (PDF) and screenshots updated. The VBA code cannot run here: its
requests are checked with an emulator and the layout with a mock-up; it must be tried in Outlook.
