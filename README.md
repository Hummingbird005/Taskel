# Taskel

Task management app with an **ASP.NET Core (.NET 10)** backend and a **React + Vite + TypeScript** frontend (Node.js).
The interface is in Romanian; code, API and documentation are in English.


![Taskel dashboard: at-a-glance counts, overdue, due today, upcoming, priority and weekly completion widgets, with the Proiecte section in the sidebar](docs/screenshots/dashboard.png)

## Screenshots

| | |
|---|---|
| **Team workload** for managers: each person in the department<br>![Team screen with totals and a table of people with open, overdue and completed counts](docs/screenshots/team.png) | **A team member's tasks**, in full, read only<br>![A team member's open and recently completed tasks, with notes](docs/screenshots/team-member.png) |
| **Team calendar**: open tasks per person and day, four weeks at a time<br>![Heat map of tasks per person and day, with the tasks of the selected day listed below](docs/screenshots/team-calendar.png) | **One person's calendar**, with their tasks on each day<br>![Four-week calendar of one person's tasks](docs/screenshots/team-calendar-person.png) |
| **New task**, in a dialog opened from **Task nou**: title, message, dates, priority and level, tags, project and milestone, who it is for, files<br>![New task dialog with an interval, priority Ridicată and level 1, the project Lansare ofertă 2027 and its milestone Materiale, an assignee from the project with a workload warning, and an attached file](docs/screenshots/new-task.png) | **Delegated tasks**: what you assigned to others<br>![Delegate view listing tasks assigned to other people](docs/screenshots/delegated.png) |
| **Tasks for a group**: every member sees them until one takes them<br>![De preluat view with two group tasks and a Preia button on each](docs/screenshots/claimable.png) | **Choosing who a task is for**, by searching names, emails and groups<br>![The assignee field with two people matching the letters typed](docs/screenshots/assign-search.png) |
| **Forwarding** a received task to someone else, with a message<br>![Forward form in the task dialog: the recipient, a message, the Revine la mine checkbox and a workload warning](docs/screenshots/forward.png) | **Forwarded tasks** stay readable, with the path they took<br>![Direcționate view showing a completed task, who has it now and its path](docs/screenshots/forwarded.png) |
| **Groups**, for managers<br>![Groups screen listing Active Directory groups and a form for a new group with members](docs/screenshots/groups.png) | **Sign in** with Keycloak, a domain or a local account<br>![Sign-in screen with a Keycloak button above the tabs for domain account and local account](docs/screenshots/signin.png) |
| **System settings**, in the administration: mail server, Active Directory and Keycloak, each with a test<br>![The mail server panel with its fields, the status line and the result of a test message](docs/screenshots/settings-email.png) | **Active Directory test**: what Taskel reads for an account, before saving<br>![The Active Directory panel with a successful test sign-in showing the name, department and groups](docs/screenshots/settings-directory.png) |
| **Administration**, a page of its own: roles, rights and departments<br>![Administrare with its own menu, open at Utilizatori: a role, the Administrator and Proiecte boxes and a department for each account](docs/screenshots/users.png) | **Reminder on opening the app**, when tasks are overdue or due today<br>![Reminder dialog listing overdue and due-today tasks](docs/screenshots/reminder.png) |
| **Task list**: titles grouped by due date, with a state mark and the key facts; a row opens the task<br>![Task list grouped under Overdue, Today, Tomorrow, Later and No due date, one task on hold with a clock](docs/screenshots/tasks.png) | **Replying** to a task from an email, at the end of its thread: send and complete, or only send<br>![Reply box addressed to a colleague, with a file attached and the send button with its arrow](docs/screenshots/reply.png) |
| **Customizable dashboard**: add, remove and reorder widgets<br>![Dashboard in customize mode with move and remove controls](docs/screenshots/customize.png) | **Întunecată**, the plain dark theme<br>![Dashboard in the dark theme](docs/screenshots/dashboard-dark.png) |
| **Mobile**<br><img src="docs/screenshots/mobile-dashboard.png" alt="Dashboard on a phone" width="48%"> <img src="docs/screenshots/mobile-tasks.png" alt="Task list on a phone" width="48%"> | **Email notifications** when a task reaches you, with a switch for each user<br>![Integrări screen with the email notification checkbox](docs/screenshots/notifications.png) |
| **Opening a task**, as a mail thread: the subject and its facts, the actions, the email it started from, and the reply<br>![Task dialog: the subject, a line of facts, the Răspunde, Distribuie, Direcționează and Pune în așteptare buttons, the client's email, the instructions and the reply box](docs/screenshots/task-detail.png) | **On hold**, with the reason it waits<br>![Task dialog on hold: the reason at the end of the thread, Redeschide and Schimbă motivul in the toolbar](docs/screenshots/task-waiting.png) |
| **Completed**, with the answer as the last message<br>![Task dialog of a completed task: the message it started from and the answer marked Finalizat](docs/screenshots/task-done.png) | **New task on a phone**, full screen<br><img src="docs/screenshots/mobile-new-task.png" alt="New task dialog on a phone, with the assignee search open" width="48%"> <img src="docs/screenshots/mobile-task.png" alt="A task opened on a phone, on hold" width="48%"> |
| **Arctic Frost** theme: frosted glass over soft pastel shapes<br>![Dashboard in the Arctic Frost theme, with translucent cards over a pale blue and lavender background](docs/screenshots/frost-dashboard.png) | **Arctic Frost**, task list<br>![Task list in the Arctic Frost theme](docs/screenshots/frost-tasks.png) |
| **Amber Glass** theme: smoked glass in a warm, lamp-lit room<br>![Dashboard in the Amber Glass theme, dark translucent cards over amber and orange light](docs/screenshots/amber-dashboard.png) | **Amber Glass**, task list<br>![Task list in the Amber Glass theme](docs/screenshots/amber-tasks.png) |
| **Soft Noapte**: the default Soft material in a warm dark brown<br>![Dashboard in the Soft Noapte theme, raised dark brown cards with coral accents](docs/screenshots/soft-dark-dashboard.png) | **Soft Noapte**, the team kanban<br>![Team kanban in the warm dark Soft Noapte theme](docs/screenshots/soft-dark-kanban.png) |
| **Inbox view**, as in a mail program: newest activity first, unread in bold, the task read beside the list, and a line where what is new starts<br>![Inbox view: the Delegate list with filters Toate, Întârziate, Necitite and De răspuns, the overdue task first, and the selected task open on the right with the Nou de la ultima vizită line](docs/screenshots/inbox.png) | **Tasks from an email** stand out in both views: an envelope instead of a person, and a blue Email chip<br>![Inbox in the Soft Noapte theme with an email task selected: an envelope avatar, the De răspuns filter, the Email and Răspuns de dat chips, and the client's email in the reading pane](docs/screenshots/inbox-email.png) |
| **The list view stays**: switch between Listă and Inbox from the header; email tasks carry a blue stripe and an "Email · sender" chip<br>![Task list in the Soft Noapte theme with an email task marked by a blue stripe and an Email · Ana Popescu chip](docs/screenshots/list-email.png) | **Inbox on a phone**: the list fills the screen and a task opens over it<br><img src="docs/screenshots/mobile-inbox.png" alt="Inbox view on a phone, one row per task with sender, subject and last message" width="48%"> |
| **Loading**: skeletons in the shape of the content<br>![Dashboard with grey placeholder cards while it loads](docs/screenshots/loading.png) | **Empty state**: what is missing and why<br>![Empty Direcționate view with an icon, a title and an explanation](docs/screenshots/empty.png) |
| **Projects**: larger pieces of work with a lead, people and groups; the sidebar lists yours<br>![Proiecte screen with two project cards, Lansare ofertă 2027 marked Faci parte and Migrare CRM, with their lead, people and dates](docs/screenshots/projects.png) | **A project's tasks**: everyone's, with the milestone chip, the report as Excel or CSV, and the Kanban switch<br>![The list of the project Lansare ofertă 2027 seen by Andrei, with milestone chips, who has each task, and the Raportul proiectului Excel and CSV links](docs/screenshots/project-tasks.png) |
| **Milestones and files** on the project page, with their progress and the shared documents<br>![Project page with the milestones Analiză și prețuri (overdue), Materiale and Lansare, each with a progress bar, and the files section below](docs/screenshots/project-milestones.png) | **The project board**, by state or by milestone; cards move between milestones by dragging<br>![Kanban board of the project grouped by milestone: Analiză și prețuri, Materiale, Lansare and Fără etapă](docs/screenshots/project-board.png) |
| **Workload by project**, for managers: progress, deadlines, people, and the projects at risk first<br>![Echipă, Proiecte tab: Migrare CRM marked În risc and Lansare ofertă 2027 marked De urmărit, with their reasons, counts, progress and next milestone](docs/screenshots/team-projects.png) | **New project**: name, description, lead, dates, people and groups from any department<br>![Proiect nou form with a name, a description, the lead, the dates and two people and a group added](docs/screenshots/project-new.png) |
| **Tablet**: the sidebar becomes a rail that opens on hover<br><img src="docs/screenshots/tablet.png" alt="Dashboard at tablet width with an icon-only sidebar" width="70%"> | **Tables on a phone** become cards<br><img src="docs/screenshots/mobile-team.png" alt="Team workload on a phone, one card per person" width="48%"> |

Screenshots use the [demo accounts and tasks](docs/DEMO-ACCOUNTS.md).

**Manuals (PDF, in Romanian):** [user](docs/manuale/1-manual-utilizator.pdf), [manager](docs/manuale/2-manual-manager.pdf),
[administrator](docs/manuale/3-manual-administrator.pdf), and the installation guides for [Linux](docs/manuale/4-ghid-instalare.pdf)
and [Windows with IIS](docs/manuale/5-ghid-instalare-windows.pdf).
Their sources are in `docs/manuale/src`; rebuild them with `node docs/manuale/build.mjs` after changing the text or the
screenshots.

**For developers:** how the code is organised and how to extend it is in [docs/DEVELOPER.md](docs/DEVELOPER.md). The last security scan (SonarQube, Semgrep, dependency audits), its findings and how to run it again are in
[docs/SECURITY-SCAN.md](docs/SECURITY-SCAN.md).

## Interface design

By default the interface uses the **Soft** theme: one warm cream material with raised cards and buttons,
pressed-in fields, pill controls, near-black text and a sparing coral accent for the active item and focus.
Colour is otherwise used only where it means something: red for overdue, amber for warnings, green for done. The
light, dark and glass themes stay one click away (see below). Text is set in Inter, bundled with the
app, on a 13/15/17/22/28 px scale and a 4 px spacing grid. The tokens are at the top of
`frontend/src/index.css`.

### Themes

The theme is chosen at the bottom of the sidebar and remembered in the browser (so it also applies to the
sign-in screen, and is separate on each device):

- **Soft** (default) and **Soft Noapte**, described below.
- **Automată** follows the system: light or dark.
- **Luminoasă** and **Întunecată** fix the light or the dark theme whatever the system says.
- **Arctic Frost** is a light glass theme in the spirit of macOS and visionOS: a pale slate background with
  three out-of-focus pastel shapes (pale blue, lavender, ice), and cards, sidebar, tables and forms as frosted
  glass — translucent white, a strong backdrop blur, a white edge with a highlight along the top and a very
  faint shadow. Text stays dark slate and primary buttons stay solid dark, so legibility never depends on what
  is behind the glass. Drawers and input fields are nearly opaque for the same reason.

- **Amber Glass** is its dark counterpart: a near-black, warm background with out-of-focus amber and orange
  light, surfaces of smoked glass with a faint light edge, warm white text, and amber for everything that acts
  or measures — primary buttons, ticks, progress bars and the busiest days in the calendar.

- **Soft**, the default, is a soft neumorphic (Soft UI) theme: one warm cream material (#EFEEEA) out of which every surface
  is moulded. Cards, buttons and the active menu item are raised by a pair of soft shadows (dark bottom right,
  light top left); fields, search, the tab bar and the kanban columns are pressed in. There are no hard borders,
  corners are large (28px on cards) and controls are pills. Coral is used sparingly: the active-item dot, icons
  on the main buttons, rings on finished tasks, bars and the overdue card. Text that has to be read in coral uses
  a darker shade, so every text colour passes WCAG AA.
- **Soft Noapte** is the same material in a warm dark brown, with a brighter coral.

In every theme, a switch in the top right corner (and on the sign-in screen) moves between the light and the dark
member of the pair: Luminoasă ↔ Întunecată, Arctic Frost ↔ Amber Glass, Soft ↔ Soft Noapte.

Where the browser cannot blur what is behind an element, and for people who ask their system for less
transparency or more contrast, the glass themes fall back to solid surfaces without the shapes.

A theme is a set of tokens under `:root[data-theme='…']` in `frontend/src/index.css`; the list offered in the
picker is in `frontend/src/lib/theme.ts`. The glass themes share their structure (the `[data-glass]` rules), so
another one needs only its tokens and whatever it wants to colour differently. The soft themes live in
`frontend/src/theme-soft.css`: tokens for raised and pressed-in shadows (`--neu-raised`, `--neu-inset`, …) and the
`[data-soft]` rules that apply them; for people who ask for more contrast they get their edges back.

### Projects and tags in the sidebar

Each active project the person is in, and each tag, is a view in the sidebar, under **Proiecte** and **Etichete**.
Closed projects are not listed there, only in **Toate proiectele**. With more than 6 projects or 8 tags a section lists
only those with the most open tasks (and the open one, if it is not among them); **Încă … proiecte** or **Încă …
etichete** shows them all, with a search field (case and diacritics ignored) past 10 projects or 12 tags. A click on a
section's heading folds it, leaving only the open project or tag (and **Toate proiectele**); the browser remembers it.
The rules are in `frontend/src/lib/sidebarLists.ts`.

### List and inbox views

Every task list can be shown in two ways, picked with the **Listă / Inbox** switch in the header and remembered
in the browser (a project's list has a third, its Kanban board: see [Board and report](#board-and-report)):

- **Listă**, the classic list: titles grouped by due date, priority or creation, with their facts on one line.
- **Inbox**, as in a mail program: the tasks sorted by their last activity, each with who it is from, when, the
  subject and the start of the last message. Tasks with something new from someone else since you last opened them
  are **unread** (bold, with a dot); opening a task reads it, and the envelope button or **U** marks it unread
  again. **Overdue tasks come first**, most overdue on top, under their own heading, then the rest by activity.
  Filters: **Toate**, **Întârziate**, **Necitite**, **De răspuns** (open email tasks waiting for your answer). On a
  wide screen the task opens beside the list, with a **Nou de la ultima vizită** line where what is new starts,
  and **↑ / ↓** move through the list and **R** goes to the reply; below 1100 px the list fills the page and a
  task opens over it.

**Tasks that came from an email** are marked in both views: in the inbox an envelope in a rounded square instead of
a person's circle and a blue **Email** chip, in the list a blue stripe and an **Email · sender** chip.

Read state is kept per user on the server (`task_reads`): a task is unread when someone else created, forwarded,
completed, put on hold or wrote on it after the user last opened it. Accounts that existed before this feature
start with everything read (`users.InboxSince`).

### States and layout

- **Loading** shows skeletons shaped like the content; buttons show a spinner and cannot be pressed twice.
- **Empty** lists say what is missing and, where it makes sense, offer the action that fills them.
- **Hover and focus**: rows, buttons and fields respond to the pointer, and everything interactive has a
  visible keyboard focus ring. Row actions appear on hover or focus, and are always visible on touch screens.
- **Responsive**: above 1024 px the sidebar is fixed; from 641 to 1024 px it is a rail of icons that opens on
  hover or keyboard focus (a drawer on touch tablets); up to 640 px it is a drawer, the new-task dialog fills the screen, tables
  become cards and touch targets are at least 44 px. The team calendar's heat map still scrolls sideways on a
  phone.
- Animations are switched off for people who ask their system to reduce motion.

Shared pieces live in `frontend/src/components/ui`: `Button`, `Banner`, `Panel`, `DataTable`, `EmptyState` and
the skeletons.

## Project layout

```
Taskel/
├── backend/                     # ASP.NET Core Web API (.NET 10)
│   ├── Taskel.slnx
│   ├── src/Taskel.Api/          # API: controllers, models, services
│   └── tests/Taskel.Api.Tests/  # xUnit integration tests
├── frontend/                    # React + Vite + TypeScript
├── integrations/outlook/        # Outlook macro: turn emails into tasks
├── deploy/keycloak/             # Development Keycloak realm (docker compose profile "keycloak")
├── offline/                     # Every NuGet and npm package, to build without the internet; IIS web.config; presentation video
├── docs/                        # Developer guide, demo accounts, Keycloak setup, screenshots
└── .github/workflows/ci.yml     # Build + test both projects
```

## Prerequisites

Without internet access, restore from the packages in `offline/` instead: see [offline/README.md](offline/README.md).

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js](https://nodejs.org/) 22+
- PostgreSQL 16+ — easiest via Docker: `docker compose up -d` (uses `docker-compose.yml`)

## Running locally

**Database**:

```bash
docker compose up -d          # PostgreSQL on localhost:5432 (user/password/db: taskel)
docker compose --profile keycloak up -d   # also a Keycloak on localhost:8080, to try single sign-on
```

The development Keycloak, its accounts and how to connect Taskel to it are in [docs/KEYCLOAK.md](docs/KEYCLOAK.md).

**Backend** (http://localhost:5000):

```bash
cd backend
dotnet run --project src/Taskel.Api
```

In Development the API applies EF Core migrations automatically on startup.

**Frontend** (http://localhost:5173) — in a second terminal:

```bash
cd frontend
npm install
npm run dev
```

The Vite dev server proxies `/api/*` to the backend, so no CORS setup is needed in development.

**Try it**: on an empty database, the API in Development adds sample accounts for every role (including an
initial administrator) and sample tasks. The emails and passwords are in
[docs/DEMO-ACCOUNTS.md](docs/DEMO-ACCOUNTS.md). They are public: the sample data is added only when
`Seed:DemoData` is true, which it is only in `appsettings.Development.json`.
For other setups, see `frontend/.env.example` and `Cors:AllowedOrigins` in `backend/src/Taskel.Api/appsettings.json`.

## API

| Method | Route                | Auth | Description                                   |
|--------|----------------------|------|-----------------------------------------------|
| GET    | `/api/health`        | –    | For monitoring: 200 `{"status":"ok"}`, or 503 with `problem`: `database` (does not answer within 5 seconds) or `migrations` (not updated for this version) |
| GET    | `/api/health/live`   | –    | 200 while the process runs, whatever the database does |
| POST   | `/api/auth/register` | –    | Create a local account and sign in: any address when registration is open, an address in `Auth__AdminEmails` only with the setup code |
| GET    | `/api/auth/options`  | –    | What the sign-in screen should offer          |
| POST   | `/api/auth/login`    | –    | Sign in with a local account                  |
| POST   | `/api/auth/login/directory` | – | Sign in with an Active Directory account   |
| POST   | `/api/auth/logout`   | –    | Sign out. For a Keycloak session, answers with the address that ends it there too |
| GET    | `/api/auth/me`       | ✓    | Current user                                  |
| GET    | `/api/auth/tokens`   | session | List your API tokens                       |
| POST   | `/api/auth/tokens`   | session | Create an API token (shown once)           |
| POST   | `/api/auth/tokens/{id}/extend` | session | Give an API token, expired or not, a whole period from now |
| DELETE | `/api/auth/tokens/{id}` | session | Revoke an API token                     |
| GET    | `/api/auth/token`    | token   | When the API token of this request expires; null if never |
| GET    | `/api/dashboard`     | ✓    | Your dashboard preferences                    |
| PUT    | `/api/dashboard`     | ✓    | Save your dashboard preferences               |
| GET    | `/api/notifications` | ✓    | Your email notification preference            |
| PUT    | `/api/notifications` | ✓    | Turn emails for received tasks on or off      |
| GET    | `/api/users?search=` | ✓    | Up to 20 people whose name or email contains the text (without `search`: every account) |
| GET    | `/api/users/{id}/workload` | ✓ | How many open tasks a user has in a period  |
| GET    | `/api/users/{id}/absence` | ✓ | Whether a user is on leave, and who gets a task given to them now |
| GET    | `/api/absence`       | ✓    | Your own leave, and whom you replace          |
| DELETE | `/api/absence/summary` | ✓  | The summary on return was read: do not show it again |
| GET    | `/api/absence/handover` | ✓ | Your open tasks, and which can go to your substitute |
| POST   | `/api/absence/handover` | ✓ | Give the chosen tasks (`taskIds`) to your substitute now |
| GET    | `/api/team/members/{id}/absence` | ✓ | The leave of someone in your department (managers) |
| PUT    | `/api/team/members/{id}/absence` | ✓ | Set or change it for them                |
| DELETE | `/api/team/members/{id}/absence` | ✓ | End it for them                          |
| PUT    | `/api/absence`       | ✓    | Set or change your leave and your substitute  |
| DELETE | `/api/absence`       | ✓    | End your leave, or give up the one to come    |
| GET    | `/api/team`          | manager | Workload of the people in a department (`projectId`: one project's tasks) |
| GET    | `/api/team/calendar` | manager | A department's dated open tasks, per person, for a period (`projectId` too) |
| GET    | `/api/team/projects` | manager | The department's projects: workload, progress, nearest due dates, people, risk (`closed=true` adds closed ones) |
| GET    | `/api/team/members/{id}/tasks` | manager | A person's tasks in the department, read only: open, and completed in the last 30 days |
| GET    | `/api/team/archive`  | manager | The department's completed tasks, 50 at a time, newest first (`person`, `before`, `search`) |
| GET    | `/api/team/archive/people` | manager | Whose work the archive holds: the department's people and those who moved |
| GET    | `/api/team/reassign` | manager | **De realocat**: open tasks held by people who moved or left |
| POST   | `/api/team/reassign` | manager | Gives waiting tasks (`taskIds`) to one person of the department (`assigneeId`), or back to their groups (`toGroup: true`), with an optional `note` |
| GET    | `/api/team/reassign/creators` | manager | Open tasks whose creator moved or left while others held them: they wait for a new creator |
| POST   | `/api/team/reassign/creator` | manager | Makes one person of the department (`creatorId`) the creator of such tasks (`taskIds`), with an optional `note` |
| GET    | `/api/team/tasks`    | manager | Every task of the department's people: open, and completed in the last 14 days |
| POST   | `/api/team/tasks/reassign` | manager | Take open tasks (`taskIds`) from whoever in the department holds them and give them to a colleague (`assigneeId`), with an optional `note` |
| PUT    | `/api/team/tasks/{taskId}/schedule` | manager | Move a team member's task to another day or level, with a reason |
| GET    | `/api/admin/users`   | admin | Accounts with their role and department      |
| PUT    | `/api/admin/users/{id}` | admin | Set an account's role and department      |
| POST   | `/api/admin/users/{id}/leave` | admin | The person left the organization: no more sign-in, tasks left to the manager |
| POST   | `/api/admin/users/{id}/reactivate` | admin | Brings back someone who left              |
| GET    | `/api/admin/groups`  | admin | Every group; `/{id}`, `/candidates`, `POST`, `PUT` and `DELETE` as for `/api/groups`, for all application groups and with anyone in them |
| GET    | `/api/admin/projects` | admin | Every project: who leads it, its period, how many people; not its tasks |
| PUT    | `/api/admin/projects/{id}/lead` | admin | Give a project another lead (`leadId`); the one until now stays a member |
| GET    | `/api/admin/reassign/departments` | admin | The departments where tasks wait in **De realocat**, how many, and whether a manager sees them |
| GET, POST | `/api/admin/reassign`, `/reassign/creators`, `/reassign/creator` | admin | The same lists and actions as under `/api/team/reassign`, for the `department` named (none: people who had no department), to anyone |
| GET    | `/api/admin/reassign/tasks/{taskId}/attachments/{fileId}` | admin | Download a file of a task, while it waits |
| GET    | `/api/attachments/limits` | ✓ | Largest file accepted and files per task     |
| POST   | `/api/tasks/{id}/attachments` | ✓ | Attach a file (multipart/form-data, part `file`) |
| GET    | `/api/tasks/{id}/attachments/{fileId}` | ✓ | Download a file; with `?view=true`, show a PDF or a picture |
| DELETE | `/api/tasks/{id}/attachments/{fileId}` | ✓ | Remove a file                        |
| GET    | `/api/team/members/{id}/tasks/{taskId}/attachments/{fileId}` | manager | Download a file of a team member's task (`?view=true` as above) |
| GET    | `/api/admin/audit` | admin | The [audit log](#audit-log), newest first: `person`, `action`, `result`, `from`, `to`, `timeZone`, `search`, `before` |
| GET    | `/api/admin/audit/options` | admin | The actions and people to filter by |
| GET    | `/api/admin/audit/export?format=xlsx\|csv` | admin | The entries that match the same filters, as a file |
| GET, PUT | `/api/admin/settings/tokens` | admin | How long API tokens work: `validMonths`, or null for never expiring |
| GET, POST | `/api/admin/backups` | admin | The backups: folder, plan, copies, last failure; POST starts one in the background (`202`) |
| GET    | `/api/admin/backups/warnings` | admin | Whether the last good backup is more than two days old, and which disks are almost full |
| PUT    | `/api/admin/backups/plan` | admin | The daily time and how many daily, weekly and monthly copies are kept |
| GET, PUT | `/api/admin/settings/audit` | admin | How long the audit log is kept: `keepMonths`, or null for never deleting |
| GET    | `/api/admin/settings/attachments` | admin | The attachment size limit              |
| PUT    | `/api/admin/settings/attachments` | admin | Change the attachment size limit       |
| GET/PUT/DELETE | `/api/admin/integrations/email` | admin | Mail server and notifications: read, save, back to the server configuration |
| POST   | `/api/admin/integrations/email/test` | admin | Send a test message, with the settings in the form, to yourself |
| GET    | `/api/admin/outgoing-emails` | admin | Notifications that wait or were given up: counts, last error, the failed ones |
| POST   | `/api/admin/outgoing-emails/retry`, `/discard` | admin | Try the given up ones again, or delete them: `ids`, or null for all |
| GET/PUT/DELETE | `/api/admin/integrations/directory` | admin | Active Directory (LDAP) settings     |
| GET    | `/api/admin/integrations/directory/sync` | admin | The sync's state: next run, limit, last 10 runs |
| POST   | `/api/admin/integrations/directory/sync` | admin | Run the sync now (`force` applies a blocked run) |
| POST   | `/api/admin/integrations/directory/test` | admin | Sign in with a domain account using the settings in the form; creates nothing |
| GET/PUT/DELETE | `/api/admin/integrations/keycloak` | admin | Keycloak settings                     |
| POST   | `/api/admin/integrations/keycloak/test` | admin | Check the realm and the client secret |
| POST   | `/api/admin/integrations/keycloak/import` | admin | Create or update accounts for the realm's users |
| GET    | `/api/auth/keycloak/login` | – | Start a Keycloak sign-in (the browser goes there and comes back) |
| GET    | `/api/auth/keycloak/callback` | – | Where Keycloak sends the browser back             |
| GET    | `/api/groups`        | ✓    | Groups a task can be given to                 |
| GET    | `/api/groups/{id}`   | manager | A group with its members                   |
| GET    | `/api/groups/candidates` | manager | People you may put in a group          |
| POST   | `/api/groups`        | manager | Create an application group                |
| PUT    | `/api/groups/{id}`   | manager | Rename a group and set its members         |
| DELETE | `/api/groups/{id}`   | manager | Delete an application group                |
| GET    | `/api/projects?status=active\|closed\|all` | ✓ | Projects you may see (see [Projects](#projects)) |
| GET    | `/api/projects/{id}` | ✓    | A project with its lead, members, groups and everyone in it (`people`) |
| GET    | `/api/projects/{id}/tasks` | ✓ | The project's tasks: all for its people; a manager's department's otherwise |
| POST   | `/api/projects`      | Proiecte role | Create a project (`name`, `description`, `leadId`, `startDate`, `endDate`, `memberIds`, `groupIds`) |
| PUT    | `/api/projects/{id}` | lead | Change a project and its people               |
| POST   | `/api/projects/{id}/close`, `/reopen` | lead | A closed project takes no new tasks; everything in it stays |
| POST   | `/api/projects/{id}/milestones` | lead | Adds a milestone `{name, dueDate}`; `PUT`/`DELETE` `/milestones/{milestoneId}` change or delete one |
| GET    | `/api/projects/{id}/export` | as the project's tasks | The project's report: `?format=xlsx` (default; tasks and milestones) or `csv` |
| GET    | `/api/projects/{id}/files` | as the project's tasks | The project's documents `{files, canAdd, maxFiles}`; `POST` adds one (multipart, part `file`), `GET`/`DELETE` `/files/{fileId}` download (`?view=true` shows a PDF or picture) or remove one |
| POST   | `/api/projects/{id}/replace` | lead | `{fromId, toId, note}`: the new person takes the other's place and their open tasks in the project |
| DELETE | `/api/projects/{id}` | lead | Delete a project                              |
| GET    | `/api/tasks`         | ✓    | List the tasks you can see: open, and completed in the last 30 days |
| GET    | `/api/tasks/archive` | ✓    | Older completed tasks, 50 at a time, newest first (`before`, `search`) |
| GET    | `/api/tasks/{id}`    | ✓    | Get a task                                    |
| POST   | `/api/tasks`         | ✓    | Create a task                                 |
| POST   | `/api/tasks/from-email` | ✓ | Create a task from an email                   |
| POST   | `/api/tasks/from-email/distribute` | ✓ | Give an email to people or groups: one task each, with instructions |
| GET    | `/api/outlook/recipients` | ✓ | People and groups an email can go to, as tab-separated lines (for the Outlook macro) |
| GET    | `/api/outlook/manifest.xml` | – | The Outlook add-in's manifest, pointing at this Taskel |
| PUT    | `/api/tasks/{id}`    | ✓    | Update a task                                 |
| PUT    | `/api/tasks/{id}/assignee` | ✓ | Assign a task to a user or a group (creator only) |
| PUT    | `/api/tasks/{id}/project` | ✓ | Put a task in a project or take it out (`projectId`, creator only) |
| POST   | `/api/tasks/{id}/forward` | ✓ | Pass a received task on to a user or a group (assignee only) |
| POST   | `/api/tasks/{id}/distribute` | ✓ | Give a copy of the task to several people or groups; the task waits for their answers |
| POST   | `/api/tasks/{id}/distributions/{copyId}/send-back` | ✓ | Reopen one answered copy, with a message |
| GET    | `/api/tasks/{id}/conversation` | ✓ | The task's conversation: distribution, answers, messages |
| POST   | `/api/tasks/{id}/messages` | ✓ | Write in the conversation (`relatedTaskId`: to one copy's exchange) |
| POST   | `/api/tasks/{id}/claim` | ✓ | Take a task that waits on one of your groups   |
| POST   | `/api/tasks/{id}/release` | ✓ | Hand a task taken from a group back to it    |
| POST   | `/api/tasks/{id}/complete` | ✓ | Complete a task, with a response (required for email tasks) |
| POST   | `/api/tasks/{id}/reply` | ✓ | Send an answer without completing the task (by email, to the distributor, or to whoever gave it) |
| PUT    | `/api/tasks/{id}/read` | ✓ | Mark a task read, as opening it does |
| DELETE | `/api/tasks/{id}/read` | ✓ | Mark a task unread until it is opened again |
| POST   | `/api/tasks/{id}/wait` | ✓ | Put a task on hold, with a required reason |
| POST   | `/api/tasks/{id}/resume` | ✓ | Take a task off hold |
| DELETE | `/api/tasks/{id}`    | ✓    | Delete a task                                 |

✓ = browser session or API token. "session" = browser session only.

### Task fields

| Field         | Type                          | Notes                                                              |
|---------------|-------------------------------|--------------------------------------------------------------------|
| `version`     | number                        | Changes with every change of the task. Send back the one you read with `PUT` |
| `title`       | string, 1–200 chars           | Required                                                           |
| `description` | string, up to 2000 chars      | Optional                                                           |
| `isCompleted` | boolean                       | Set through `PUT`                                                  |
| `startDate`   | `"YYYY-MM-DD"` or `null`      | Optional first day of the task's interval; needs a `dueDate` on or after it |
| `dueDate`     | `"YYYY-MM-DD"` or `null`      | A calendar date, no time or time zone; the last day of the interval |
| `priority`    | `"low"`, `"medium"`, `"high"` | Defaults to `"medium"`                                             |
| `tags`        | array of strings              | Up to 10 tags of up to 30 chars; trimmed, lower-cased, de-duplicated |
| `sourceEmailAddress` | string or `null`       | Read-only. Sender of the email the task came from                  |
| `completionResponse` | string or `null`       | Read-only. The response given when the task was completed          |
| `completedAt` | timestamp or `null`           | Read-only                                                          |
| `createdBy`   | `{ id, email, displayName }`  | Read-only. Who created the task                                    |
| `assignee`    | same shape, or `null`         | Read-only here; set with `assigneeId` on create or through `/assignee` |

`PUT` replaces the whole task: omitted optional fields are reset (no due date, medium priority, no tags). With the
`version` the task had when it was read, an edit of an old copy saves nothing and is answered `409`; without it, the
task is replaced whatever happened to it in the meantime.

**Changes at the same moment.** Actions on one task happen one after the other, so one member of a group takes it, and
completing it twice sends one email. A change that meets another one is answered `409` with
`"type": "changed-meanwhile"`: nothing was saved, read the task again.

The OpenAPI document is available at `/openapi/v1.json` in Development.

## Authentication

- Accounts are email + password. Passwords (8+ characters) are stored hashed with ASP.NET Core's `PasswordHasher` (PBKDF2).
- Sessions use an **HttpOnly cookie** (`taskel.auth`, `SameSite=Lax`, 14 days, sliding), so JavaScript never sees a token.
  Outside Development the cookie is `Secure` and is only sent over HTTPS.
- Every task belongs to the user who created it; users only see and change their own tasks.
- Unauthenticated requests to protected endpoints get `401`.
- Deployment notes:
  - Serve the frontend and the API from the same site (as the Vite dev proxy does). A frontend on a different site
    needs `SameSite=None` on the cookie plus its origin in `Cors:AllowedOrigins`.
  - The cookie, and the secrets saved in **Setări sistem**, are encrypted with ASP.NET Core Data Protection keys.
    They are kept in the database (table `data_protection_keys`), so they survive restarts and are shared by every
    server. Set `DataProtection__KeysPath` to keep them in a folder instead, for example a volume that is not part
    of the database backups. Losing the keys signs everyone out and makes the saved secrets unreadable: the
    settings page then asks for them again.
  - Sign-in attempts, and accounts created, are limited per client address (`Auth__LoginAttemptsPerMinute`,
    default 10). Wrong passwords for one local account are limited too, from any address
    (`Auth__FailedAttemptsPerAccount`, default 10 in 15 minutes).
- **Signing out ends the session on the server**: a copy of its cookie stops working. The account's other sessions stay.
- **An API token works with tasks only**, never in the administration, even when it belongs to an administrator.
- **Changes are accepted only from Taskel's own pages** (`CrossSiteGuard`: `Sec-Fetch-Site`, or `Origin` where the browser
  does not send it), those in `Cors:AllowedOrigins`, and programs that are not browsers.
- **A saved password or client secret stays with the server it was entered for**: with another address, it has to be
  typed again, also for a test.
- **Creating local accounts is off by default**, as their addresses are not verified; `Auth__AllowLocalRegistration=true`
  opens it to anyone (it is on in Development).
- **When Active Directory or Keycloak takes over a local account**, the password, the sessions and the API tokens from
  before stop working. A session carries the account's `SessionStamp`, so a new stamp ends all of them.
- **Security headers**: the API sends `nosniff`, a `Referrer-Policy`, a content policy that allows nothing and, outside
  Development, HSTS. The built interface carries its own content policy (`vite.config.ts`). The web server adds the
  headers for the interface's files, among them the one that keeps other sites from showing Taskel in a frame; the
  nginx and IIS configurations are in the [installation guides](docs/manuale).

### API tokens

Clients that cannot use the browser session send a personal API token instead:

```
Authorization: Bearer tsk_…
```

- Create and revoke tokens in the app under **Integrări** (Integrations; up to 10 per user). A token is shown once;
  only its SHA-256 hash is stored.
- A token gives access to its owner's tasks. It cannot list, create, extend or revoke tokens.
- **A token expires**, by default 60 months after it is created. From then on it is refused, but **Prelungește** gives
  the same token a whole period again, before or after it expires, with nothing to change in Outlook. One left expired
  for 30 days is deleted.
- An administrator sets the period under **Setări sistem → Token-uri API**: any number of months or years (up to 100
  years), or **Nu expiră niciodată**. A shorter period also shortens the tokens that have more left, counted from that
  day; a longer one, or none, applies to a token when it is extended.
- **Its owner is warned** by email 14 days before it expires and again on the last day (see
  [Email notifications](#email-notifications-for-received-tasks); not if they turned these off), and in those 14 days
  also in Taskel and in the Outlook pane.
- An expired token is answered with `401` and `"code": "token_expired"`, so that a program can tell it from one that
  was revoked; `GET /api/auth/token` tells a program when its token expires.
- Tokens made before they expired got 60 months from the day Taskel was updated.

![The warning in Taskel that a token expires in 9 days, with a link to Integrări](docs/screenshots/token-warning.png)

![Setări sistem: how long API tokens work, in months or years, or without expiry](docs/screenshots/settings-tokens.png)

## Outlook integration

Emails become tasks tagged `email`, with the subject as title and the sender, date and body as notes, in one of
two ways (setup and comparison in [integrations/outlook/README.md](integrations/outlook/README.md)):

- **Outlook add-in** (recommended): a pane next to the email, in Taskel's design, in every Outlook (Windows classic
  and new, web, Mac). It is the page `outlook.html` of the interface; Taskel serves its manifest at
  `/api/outlook/manifest.xml` (button **Descarcă manifestul** in **Integrări**), with the public address set for
  emails, otherwise the address it was downloaded from. Outlook needs Taskel on HTTPS with a trusted certificate.
- **VBA macro** in `integrations/outlook`, for classic Outlook on Windows: sends the selected emails to
  `POST /api/tasks/from-email`.

Both can set the recipients, a due date (`dueDate`) and instructions, and mark each email sent with the Outlook
category "Taskel". The add-in's manifest asks for `ReadWriteItem` for that (version 1.1; an add-in installed from
1.0 must be installed again).

Both call the API with a personal API token.

The add-in, and the macro with its optional `TaskelSendForm` window installed, ask who gets the email and for
instructions, then call `POST /api/tasks/from-email/distribute` with `recipients` (user ids, or `group:` and a
group id; at most 50) and `instructions` (up to 2000 characters):

- Each recipient gets a task of their own, created by the Outlook user, titled with the subject, with the
  instructions shown above its notes and emailed to them. A group gets one task, which a member takes.
  No recipient: the task is the Outlook user's own.
- The answer is `201` with `{ "taskIds": [ … ] }`, one id per recipient; the add-in or the macro uploads the
  attachments to each.
- When a recipient completes their task, their message is emailed to the Outlook user (not to the original
  sender), as a reply to the original email, so it lands in that conversation in Outlook. Each recipient's
  completion sends its own reply. The Outlook user answers the sender from Outlook, or completes a task of
  their own in Taskel, which replies to the sender.

## Input validation

Every request is validated before anything is stored:

- **Shape.** Bodies must be JSON objects of at most 1 MB. Unknown properties are rejected (`400`), so a
  misspelt field is an error rather than silently ignored. Enums are strings; ids are GUIDs.
- **Text.** Titles, notes, tags, token names, responses and user names reject control characters, NUL and
  unpaired UTF-16 surrogates. Notes and responses may contain line breaks and tabs; single-line fields may not.
  Text is trimmed, and blank notes are stored as none.
- **Limits.** Title 1–200 characters, notes 2000, completion response 4000, up to 10 tags of up to 30 characters
  (no commas), due dates between 2000-01-01 and 2100-12-31, passwords 8–128 characters.
- **Email addresses** must be plain `name@host.tld` addresses.
- **Emails turned into tasks** are the exception: they come from outside, so their text is cleaned (unsafe
  characters removed, long values shortened) instead of rejected. Only the overall shape and lengths are checked.

The interface applies the same rules in its forms and shows the reason in Romanian. Validation failures return
`400` with a problem-details body listing the fields.

## Priority level

Next to the priority (low, medium, high), a task can have a **priority level**, 1 to 20: its place in its day, 1
first (`priorityLevel` in the task and in create and update requests; optional, and left out of an update it is
removed).

- **Within one day, one person has one open task per level.** The person is the one the task is with (its assignee,
  or its creator while it is with nobody else); the day is its due date. Tasks without a due date, tasks waiting for
  a group and completed tasks hold no place.
- Choosing a level already taken that day **pushes the others down**: the task at that level goes one lower, and the
  one below it too if that level was taken, until a free level. If that would take a task past 20, the change is
  refused with `409` and nothing moves.
- A task that reaches someone else's day without being asked for (assigned, forwarded, taken from a group, sent
  back, its due date moved by a manager) keeps its level if there is room, and loses it otherwise.
- Lists order each day by level, then the tasks without one by priority. The level shows as a dark square before the
  title.

![A day's tasks ordered by level, 1 first, then those without a level](docs/screenshots/priority-level.png)

## Assigning tasks

A task belongs to the user who created it and can be assigned to one other user.

- Assign on create with `assigneeId`, or later with `PUT /api/tasks/{id}/assignee` and
  `{ "assigneeId": "…" }` (`null` takes the task back). `GET /api/users?search=` finds the people to choose from.
- The creator and the assignee both see the task, edit it and complete it (with the emailed reply, for
  tasks from emails). Only the creator can delete or reassign it; the assignee gets `403`.
- Other users cannot see the task at all (`404`).
- A task can also go to a group, and an assignee can pass it on: see [Groups and forwarding](#groups-and-forwarding).
- In the interface, new tasks are written in a dialog opened with **Task nou**, at the top of the dashboard
  and of every task list. The person or group is chosen by **searching**: type part of a name, an email or a
  group name (case and diacritics do not matter) and pick from the matches. Nothing is listed before typing.

The search runs on the server: `GET /api/users?search=text` returns up to 20 people whose name or email
contains the text, ignoring case and diacritics ("stefan" finds "Ștefan"), those whose name starts with it first.
The app no longer downloads every account when it opens (with 10,000 accounts that was 1.1 MB each time).
`GET /api/users` without `search` still returns every account's name and email, to any signed-in user, which suits
a team installation.

### Older completed tasks: the archive

`GET /api/tasks` returns the open tasks and those completed in the last 30 days, so the list stays small however
long the application has been used. Older completed tasks are in the archive:

- `GET /api/tasks/archive` returns `{ "tasks": [...], "next": "…" }`: up to 50 tasks the caller can reach,
  completed before the 30 days, newest first. `next` is set when there may be more; pass it back as `before`.
- `search` (up to 200 characters) keeps the tasks whose title or description contains the text, ignoring case.
- An archived task still opens with `GET /api/tasks/{id}`, so links in emails keep working.

In the app, **Finalizate** ends with **Arată task-urile finalizate mai vechi** (with a search typed:
**Caută și în task-urile finalizate mai vechi**), then **Încarcă mai multe**.

### Working on a task: open, on hold, completed

Lists show each task's **title** with a mark for its state and a line of facts (due date, high priority, who has
it, files). Clicking anywhere on the row opens the task as a **mail thread**:

- **The header**: the title as the subject, and one line with the state, due date, level, priority, tags and who
  the task is from and for.
- **The toolbar**, for the people working on the task (its creator and its assignee): **Răspunde**, **Distribuie**,
  **Direcționează**, **Pune în așteptare** (with the reason, required). On hold, **Redeschide** and **Schimbă
  motivul**; completed, **Redeschide**; a group's task, **Preia task-ul**.
- **The thread**, oldest first:
  - the email (sender, address, "către") or the message the task started from, with its files as tiles;
  - instructions, forwards with a note, the distribution, questions and answers, each as a message card;
  - what happened to the task (brought from an email, everyone answered, moved by a manager) as thin lines between
    the messages.
  Older messages fold to one line, and runs of three or more into "N mesaje mai vechi".
- **The reply**, at the end of the thread. **Către** says who it goes to:
  - the email's sender, or the colleague who brought the email;
  - whoever distributed the copy, or forwarded the task and asked for it back;
  - whoever gave the task;
  - on a distributed task, also one of the people it went to, or a **Notă pe task**.
  The green button sends and completes (**Trimite și finalizează**; **Finalizează** for a note). Its arrow offers
  **Doar trimite**: the answer goes the same way, with its files, and the task stays open
  (`POST /api/tasks/{id}/reply`, see below). Ctrl+Enter sends and completes.

The states, and how a task gets there:

| State | Reached with |
|---|---|
| **Deschis** | Creating the task; **Redeschide** from on hold or completed |
| **În așteptare** | **Pune în așteptare**. The reason is required, shown to everyone who can see the task; **Schimbă motivul** updates it |
| **Finalizat** | The green button of the reply. The text is kept as the resolution; for a task from an email it is required and is emailed as the reply |

In the lists, an open task has an empty ring, a task on hold a clock and an **În așteptare** label, and a
completed task a **green tick**. Completed titles are not struck through.

A task on hold still counts as open work: in the views, the dashboard, the reminder, the team's workload and
calendar. Completing or reopening a task takes it off hold. In the API, each task has `state` (`open`,
`waiting`, `completed`), `waitingReason` and `waitingSince`.

Members of the group a task waits on see it read-only with a **Preia task-ul** button; someone who forwarded a
task and a manager reading their people's tasks see it read-only.

### Delegate vs Direcționate

Both lists hold tasks that are with someone else now. The difference is whose they are:

| | **Delegate** (delegated) | **Direcționate** (forwarded) |
|---|---|---|
| Which tasks | Tasks **you created** and gave to someone else or to a group | Tasks **you received** from someone and passed on |
| Whose they are | Still yours: you are their creator | Not yours any more: the creator is someone else |
| What you can do | Everything: edit, reassign, take back, delete, complete | Only read them, to follow what happens |
| How they got there | Choosing a person or group when adding or editing your task | **Direcționează** on a task assigned to you |

Your own work (tasks assigned to you, and yours that nobody else has) fills the other views, the dashboard and
the reminder. Tasks waiting on one of your groups are under **De preluat** until someone takes them.

## Projects

A project groups the tasks of a larger piece of work: a name, a description, a **lead**, optional start and end
dates, and its people: members by name and groups (application, Active Directory or Keycloak groups, whose members
are in the project as long as they are in the group). It is **Activ** or **Încheiat**.

- **Who creates them.** People with the **Proiecte** role, given on the **Utilizatori** screen on top of any other
  role (`canManageProjects` on `PUT /api/admin/users/{id}`); managers have it anyway. `GET
  /api/auth/me` returns it as `canCreateProjects`.
- **Who sees them.** Everyone sees the projects they lead, created or are in; a manager also those with people of
  their department. Administrators find them all, without their tasks, in **Administrare → Proiecte**.
- **Who changes them.** The lead, whoever created them (while they keep the role): their people,
  closing and reopening, deleting. Administrators can only give a project another lead.
- **Leaving.** Someone who leaves the organization leaves their projects; a project they led waits for a new lead,
  whom an administrator chooses.

### Tasks in projects

- **Putting a task in a project.** `projectId` on `POST /api/tasks`, `POST /api/tasks/from-email` and
  `/from-email/distribute` (the Outlook add-in offers it), or `PUT /api/tasks/{id}/project` later (creator only). The
  project must be active and the creator one of its people (or whoever created the project).
- **Only its people get it.** Assigning, forwarding, distributing and a manager's reassigning or choosing a new creator
  accept only the project's people and its own groups (400 otherwise). Copies of a distributed task stay in its
  project; a distributed task, or a copy, cannot change project (409). Moving a task into a project needs whoever has it
  to be in that project.
- **Its people read all of it.** `GET /api/tasks/{id}` opens any task of a project the caller is in, read only
  (`access: viewer`). They stay out of `GET /api/tasks`, which lists the caller's own work: the project's list is
  `GET /api/projects/{id}/tasks` (open tasks and those completed in the last 30 days). Someone who leaves a project, or
  its group, no longer sees them.
- **On the task.** `project` (`id`, `name`, `status`) on every task. A deleted project leaves its tasks without one;
  a closed one takes no new tasks and keeps those it has.
- **Sidebar.** Under **Proiecte**, the active projects the user is in, with their own open tasks in each; each opens the
  project's list. The Outlook macro does not offer projects; the add-in does.

### People leaving a project

- **Taken out.** Saving a project without someone (or without the group they were in) sends the open project tasks
  they hold to their department's **De realocat** list, as after a move: they no longer see them, and the manager can
  give them only to someone in the project. The history says "care a ieșit din proiectul …". What they completed, and
  their tasks outside the project, do not change. `tasksMoved` in the answer says how many tasks.
- **Replaced.** `POST /api/projects/{id}/replace` puts the new person in the other's place (as lead, or a member by
  name) and gives them everything still open that the other held, created or left waiting in **De realocat** in the
  project. Each task gets a step in its history (`Reassigned` or `CreatorChanged`), and the new person an email.
- **Marked as taken over.** A task taken from its holder, by replacing them in the project or from **De realocat**,
  keeps who had it, when and how (`takenOver: {from, at, how}` on the task, `how` being `projectReplacement`,
  `reassigned` or, when a manager gave it to a colleague directly, `byManager`). Lists, the inbox, the project board and the task's header show **Preluat de la …**, also once it is
  done; the project report has *Preluat de la* and *Preluat pe* columns. A task only its creator changed for is not
  marked, since who works on it stays the same; the latest takeover wins.

### Workload by project

- **Echipă → Proiecte** (`GET /api/team/projects`): the active projects the department's people are in (and those the
  caller leads, created or is in), at risk first. For each: open, overdue, due in 7 days and completed tasks, progress
  (completed out of all), days to the end date, the three nearest due dates and each person's open and overdue tasks.
  Its people and its creator see the whole project; a manager who is not in it, only the tasks of their
  department (`department` says which).
- **At risk** (`Services/ProjectRisks`). *High*: the end date passed with tasks open; 3 or more tasks overdue, or a
  quarter of the open ones; or the end within 7 days with half of the tasks or more still open. *Watch*: any task
  overdue, a milestone late, or the end within 14 days with a third or more still open. Closed projects are never at
  risk.
- **Project filter.** `projectId` on `GET /api/team` and `/api/team/calendar` (404 for a project the caller cannot
  see); **Task-urile echipei** filters its list and board by project in the browser.

### Milestones

- **Steps of a project.** Whoever manages an active project adds milestones with a name and an optional due date (at
  most 50). `ProjectDetail.milestones` lists them by due date, those without one last, each with its tasks' `open`,
  `completed`, `overdue`, `progress` (0–100) and `state`: `late` (due date passed, tasks open), `done` (it has tasks
  and all are completed) or `open`. A manager who is not in the project counts only their department's tasks.
- **Tasks in a milestone.** `milestoneId` on `POST /api/tasks` and on `PUT /api/tasks/{id}/project` (`{projectId,
  milestoneId}`, creator only); it must be a milestone of the task's project (400 otherwise). Changing the project
  changes or clears it; copies of a distributed task have the milestone of the original. Deleting a milestone leaves
  its tasks in the project. `milestone` (`id`, `name`, `dueDate`) is on every task.
- **On Echipă → Proiecte.** `nextMilestone` (the first not done) and `lateMilestones`; a late milestone puts the
  project at least under watch (`milestoneLate`).

### Board and report

- **Kanban.** A project's task list has a third mode next to Listă and Inbox: its board, by state (De preluat — on a
  group, nobody took it yet —, De făcut, În așteptare, Finalizate) or by milestone (a column per milestone and Fără
  etapă). On the board by milestone, whoever created a task drags it to another milestone (`PUT
  /api/tasks/{id}/project`); a distributed copy keeps the original's.
- **Report.** `GET /api/projects/{id}/export` gives every task of the project the caller lists (completed ones of any
  age included; a manager outside the project gets their department's part): title, milestone, state, holder, group,
  creator, department, priority, start, due date, overdue, created and completed dates, tags, the answer, and who it
  was taken over from and when. `xlsx`
  adds an *Etape* sheet with each milestone's counts and progress, as numbers. The workbook is written without a
  library (`Services/Spreadsheet.cs`); every cell is text, so nothing in a task becomes a formula. CSV is UTF-8 with a
  BOM and `;` between cells, as Excel opens it in Romania, and a cell that starts like a formula gets a leading `'`.

### Project files

- **Documents of the whole project** (a brief, contracts, presentations), not of one task. Whoever lists the
  project's tasks reads them, a manager who sees it through their department included. Its people and whoever
  manages it add them; whoever added a file, or manages the project, removes it. A closed project keeps its files
  and takes no changes (409).
- Stored like task attachments (`AttachmentStore`), with the same size limit; at most 100 per project. Downloads and
  previews go through the same `AttachmentDownload` (`IStoredFile`). Deleting the project deletes its files.

### Project emails

- **Joining.** Whoever is added to a project (when it is created, edited or someone is replaced) gets an email: as its
  lead, by name, or through one of its groups, with its description, lead, period and a link (`/?project={id}`). The
  person who added them is not told.
- **The lead's week.** Every Monday from 08:00 (Romania's time) the lead of each active project started before that
  gets a summary: tasks completed in the last seven days, overdue ones, those due in the next seven days (eight of
  each, the rest counted), and the milestones that are late or due that week. A project with nothing to tell sends
  nothing. `projects.LastDigestAt` keeps it to once a week, restarts included; `ProjectDigestScheduler` checks every
  15 minutes.
- Both follow the notification settings: nothing when they are off or no mail server is configured, nothing to someone
  who turned their notifications off.

## Groups and forwarding

### Tasks for a group

A task can be given to a group instead of a person: `groupId` in place of `assigneeId`, on create or with
`PUT /api/tasks/{id}/assignee`. It is one shared task, not a copy per member.

- Until someone takes it, every member of the group sees it under **De preluat**, read only.
- A member takes it with **Preia** (`POST /api/tasks/{id}/claim`) and becomes its assignee: it moves to their
  own tasks and disappears for the other members. If two people press at once, the second is told it is gone.
- Whoever took it can hand it back to the group (`POST /api/tasks/{id}/release`).
- The creator follows it under **Delegate** and sees who took it.
- A task nobody has taken counts in nobody's workload, calendar or statistics.

There are two kinds of groups, offered together in the assignee picker:

- **Application groups** are made by managers on the **Grupuri** screen, with people from their department; each
  manages only their own. Administrators manage all of them, with anyone, in **Administrare → Grupuri**. Deleting a group returns its
  untaken tasks to the people who created them.
- **Active Directory groups** appear by themselves: at each domain sign-in Taskel reads the user's `memberOf`
  and updates their memberships. They cannot be edited in Taskel. See the limits under
  [Active Directory sign-in](#active-directory-sign-in).

### Forwarding

Someone who received a task can pass it on to another user or to a group (`POST /api/tasks/{id}/forward` with
`assigneeId` or `groupId`, an optional `note` of up to 500 characters, and `returnToMe`).

- The new assignee gets every right the previous one had, including forwarding it again.
- The person who forwarded keeps the task under **Direcționate**, read only, and sees how it ends.
- Every step is kept and returned in the task's `forwards` (from, to, note, time); the interface shows it as
  **Traseu** to everyone who can see the task.
- Only the current assignee can forward. The creator reassigns instead.
- With `returnToMe: true` (the interface's **Revine la mine după finalizare**, checked by default), the task comes
  back when the new assignee completes it: their message (required) is kept as a return step in the path, the
  task is assigned to the forwarder again (or back to the creator, unassigned, when the creator forwarded it)
  and stays open, and the forwarder is emailed. The forwarder then closes it, or forwards it again. Returns
  unwind a chain one step at a time. `PUT` with `isCompleted: true` is refused while a return is pending, and
  the creator reassigning the task cancels every pending return. Tasks expose it as `returnsTo` (who completing
  sends it to) and each forward step as `returnPending` / `isReturn`.

### Leave and substitutes

Each person sets their own leave on the **Concediu** page: the first and the last day, both included, and optionally a
substitute, any colleague with an active account. The substitute does not have to accept, but is told by email, again
if the period changes.

![The Concediu page: on leave until 10 January, new tasks go to Andrei Stan, the M-am întors button, the two days and the substitute](docs/screenshots/absence.png)

- During the leave, a task given to the person goes to the substitute at once: when it is created, assigned,
  forwarded, distributed, reassigned by a manager, or sent from Outlook. It stays with the substitute afterwards.
- The step is kept in the task's `forwards`, with `onLeave: true`. The person away finds the task under
  **Direcționate** and can read it. The substitute's email says why it came to them.
- What the person already had stays with them unless they hand it over (below), and so does what comes back to them (a forwarded task with "return to
  me", an answer to a distributed one). Tasks for a group and one's own are unchanged.
- Whoever gives the task sees beforehand where it goes, and an **în concediu** mark next to the name.
  `GET /api/users/{id}/absence?projectId=` answers the same: `until`, `goesTo`, or in `kept` why it stays.
- It stays with the person when they have no substitute (`noSubstitute`), the substitute is away too
  (`substituteAway`: it is never passed two steps), is not in the task's project (`substituteOutsideProject`), or is
  the one giving it (`youAreSubstitute`).
- If the substitute's day has no room for the task's priority level, the task loses the level.
- **M-am întors** ends the leave early. Until then a message on every page reminds the person that they are on leave.
- Days start at midnight in Romania. A leave has at most 366 days and starts within a year. Colleagues see the last day
  and the substitute. Taskel does not count leave days and has no approvals.

![Giving a task to someone on leave: the în concediu mark and the sentence saying who gets it](docs/screenshots/absence-notice.png)

**Handing over.** With a substitute chosen, the page lists the person's open tasks, to choose the ones the substitute
takes over. They move at once, even if the leave starts later, and the substitute gets one email listing them. The
person's own tasks move to **Delegate**, where they can take them back; the others to **Direcționate**. Tasks of a
project the substitute is not in, and distributed ones still waiting for answers, cannot be chosen. While the
substitute is away too, nothing can be handed over.

![Handing over open tasks: a list with checkboxes, two chosen, one that cannot go because the substitute is not in its project, and the Predă 2 task-uri button](docs/screenshots/absence-handover.png)

**On return**, a message on every page and a list on **Concediu** show what the substitute got: which tasks are open and
which completed, handed over or received meanwhile. It stays until the person presses **Am văzut** or sets another leave.

![The summary on return: two open tasks and a completed one, each with who has it and how it got there](docs/screenshots/absence-summary.png)

**Managers** see leave in the team calendar, as hatched days, with the period and the substitute on a person's own
calendar. There they can also set, change or end the leave of someone in their department, as
when they are ill. The person and the substitute are told by email, and the audit log records it. The person's open
tasks stay with them until the manager reassigns them (**Realocă task-uri**, next to the leave; see *Task-urile echipei*).

![The team calendar with one person's days on leave hatched and the în concediu mark next to their name](docs/screenshots/team-calendar-away.png)

### Distributing

The person responsible for a task (its assignee, or its creator while it is with nobody else) can **distribute**
it: **Distribuie**, in the task's toolbar. Unlike forwarding, the task stays theirs.

- `POST /api/tasks/{id}/distribute` with `recipients` (user ids, or `group:` and a group id; at most 50), an
  optional `message` (up to 2000 characters) and `dueDate` (the task's own by default). Each recipient gets a
  **copy**: a task of their own, open, created by the distributor, linked to the original (`distributedFrom`), with
  its message, its files (shared, not copied on disk) and the message as instructions. Nobody can be sent a
  second copy while their first is open, and the distributor cannot distribute to themselves.
- The task goes **on hold** ("Distribuit către …: aștept răspunsurile"). Its `distributions` list every copy: who
  has it, its state, due date and answer.
- A recipient completes their copy with a **required answer** (`answersTo` says who gets it). The answer joins the
  task's conversation and the distributor is emailed. Copies never email anyone outside Taskel.
- When **every** copy is answered, the task opens again by itself, and the distributor is told. A reason the
  user wrote by hand is never replaced or cleared.
- **Revino** (`.../distributions/{copyId}/send-back` with a `message`) reopens one answered copy; the task
  waits again.
- The distributor **closes** the task with their own message; only then does the email reply leave, by the usual
  rule (to the sender for whoever brought the email from Outlook, otherwise to that person). Closing with copies
  still open needs `closeDistributions: true` (the interface asks first): their tasks are closed, and their
  holders told.
- Reopening a copy, or deleting an open one, keeps the task's state in step. A file is removed from disk only
  when no task lists it any more.

**Conversation.** `GET /api/tasks/{id}/conversation` returns the task's messages, oldest first: distribution,
answers, sending back, closing, and notes (`POST /api/tasks/{id}/messages`). The distributor reads every
exchange; each recipient reads their own (on their copy). Notes are written by those who work on the task; the
other side of an exchange is emailed. The interface weaves the conversation into the task's thread, together with
the task's own history (created, forwarded, sent back, completed). Each answer of a distribution is a message with
its files and, while it can be sent back, a **Revino** button.

**Sending without completing.** `POST /api/tasks/{id}/reply` with `response` (required, up to 4000 characters) and
`attachmentIds` (files of the task) sends an answer and keeps the task open. It goes where completing would send
one:
- by email for a task from an email (the same reply, in the original email's thread; the intro says the task
  stays open, and only the files chosen now go with it);
- on a copy, to the distributor's task, with its files;
- to whoever forwarded the task and asked for it back, or to whoever gave it, who is emailed.
It is kept in the conversation as `replied` (with `sentTo` for an email), and later replies list it in their
history. A task that is the caller's own and did not come from an email has no one to answer (`409`).

| | |
|---|---|
| ![Distributed task as a thread: the answers of two colleagues, each with Revino, and the reply to write](docs/screenshots/distributed.png) | ![A copy: the email, the distribution message, a question sent without completing, and the answer with a file](docs/screenshots/distributed-copy.png) |

Each task in the API carries `access`, what the caller may do with it: `creator` (everything), `assignee`
(edit, complete, forward), `group` (read and take) or `viewer` (read).

## Task intervals, the workload warning and the team calendar

A task can have an **interval**: a `startDate` together with its `dueDate` says on which days it is worked on.
The start date is optional, must not be after the due date, and cannot be set without one. A task without a
start date occupies its due date alone; a task without a due date occupies no day.

**Workload warning.** Before a task is saved, the form asks how loaded the person it is for already is:
`GET /api/users/{id}/workload?from=YYYY-MM-DD&to=YYYY-MM-DD` returns `{ "count": n }`, the number of open tasks
that person is responsible for whose days overlap the period (`excludeTaskId` leaves out the task being edited).
When the count is above zero the interface shows, for example, "Maria Ionescu mai are 5 task-uri în perioada
14–16 nov.". It is a warning, not a block: the task can still be saved. Any signed-in user can ask for anyone's
count; only the number is returned, never the tasks. The period can cover at most 366 days.

**Team calendar.** In **Echipă**, the **Calendar** tab shows four weeks at a time:

- *Toată echipa* (everyone): a heat map with one row per person and one column per day. Each cell holds the
  number of open tasks occupying that day, shaded in fixed steps (1, 2, 3–4, 5+) so a number looks the same for
  every person. Selecting a cell lists that person's tasks for the day.
- One person: a calendar with their tasks named on each day.

It is drawn from `GET /api/team/calendar?from=…&to=…` (at most 92 days; managers, with the
same department rules as the workload screen), which returns each person's open tasks that have a due date and
touch the period, plus how many open tasks have no date and so cannot be placed. Completed tasks are not shown.

## Roles, departments and team workload

Every account has a **role** and, optionally, a **department**.

| Role      | Can do                                                                                  |
|-----------|-----------------------------------------------------------------------------------------|
| `user`    | Work with their own tasks and the tasks assigned to them                                |
| `manager` | The same, and **Echipă**, **Task-urile echipei** and **Grupuri**: the people who share their department |

**Administrators** have, whatever their role, a page of their own: **Administrare** (`/admin.html`), with accounts,
groups, projects, tasks to reassign, settings and the audit log. In Taskel they see and do only what their role allows:
one who is an ordinary user has no **Echipă**, and does not see other people's tasks or projects. The server enforces
it: everything an administrator can do in addition is under `/api/admin`.

| Page | What it is for |
|---|---|
| **Stare** | Whether emails leave, the last backup, the free disk space, and what needs attention |
| **Utilizatori** | Roles, the **Administrator** and **Proiecte** boxes, departments, people who left |
| **Grupuri** | Every application group, with people from any department |
| **Proiecte** | Every project, without its tasks; giving it another lead |
| **De realocat** | The waiting tasks of every department, to give to anyone |
| **Setări sistem**, **Jurnal** | See [System settings](#system-settings-administrators) and [Audit log](#audit-log) |

![Administrare, Proiecte: every project with its period, people and lead, one of them without a lead](docs/screenshots/admin-projects.png)

![Administrare, De realocat: the tasks of someone who left, two of them chosen, and the bar to give them to a colleague](docs/screenshots/admin-reassign.png)

**Team workload** (`GET /api/team`) lists each person in the department with their open tasks, overdue tasks,
tasks due today and in the next 7 days, open high-priority tasks, and tasks completed in the last 7 and 30 days,
plus department totals. A person is counted for the tasks they are responsible for: those assigned to them, and
their own that they have not handed to someone else. Pass `today=YYYY-MM-DD` so "overdue" follows the viewer's
date; a value more than a day away from the server's is ignored.

`GET /api/team/members/{id}/tasks` returns a person's tasks in the department in full, notes and replies included,
for reading: the open ones and those completed in the last 30 days.

**Which department a task belongs to.** Each task belongs to the department of the person responsible for it (its
assignee, else its creator). Once completed it stays in the department it was completed in. The team screens count by it, so the work done in a
department stays there when people move. The totals include what people who have since moved completed there.

**Moving to another department.** When a person's department changes from one to another (on the **Utilizatori**
screen, which asks first, or at a sign-in through Active Directory or Keycloak), everything they had stays behind:

- they no longer see any task they had, completed ones included, and are no longer emailed about them;
- the open tasks they held wait in the old department's **Echipă → De realocat** list, and its managers (the
  administrators, when it has none) are emailed. Administrators have the lists of every department in
  **Administrare → De realocat**;
- they leave the groups made in Taskel (directory groups follow the directory).

The manager gives the tasks to someone in the department, one or several at a time, with an optional message
(`POST /api/team/reassign`; administrators, on their page, to anyone), or puts those taken from a group back in the
group (**Înapoi în grup**). A task that was the person's own becomes the new holder's entirely: they are its creator
too, and so of the copies distributed from it. The task's history records who gave it, from whom and to whom, and
the new holder (or the group) is emailed. The task keeps a **Preluat de la …** mark with the person's name (see
[People leaving a project](#people-leaving-a-project)).

What the person created and others hold (tasks assigned to someone, given to a group, distributed copies) stays with
those people, but the answer would reach nobody: these tasks wait in the same tab, under **Au nevoie de un nou
creator**, and the manager picks someone of the department to become their creator (`POST /api/team/reassign/creator`).
The new creator gets the answer when the task is completed, the history shows a **Creator nou** step, and they are
emailed. A first department, or the same one written differently, is not a
move: the open tasks simply go with the person.

**Leaving the organization.** On the **Utilizatori** screen, **Marchează plecat** (`POST /api/admin/users/{id}/leave`)
deactivates an account: it can no longer sign in (password, Active Directory or Keycloak), its API tokens are
revoked and an open session ends at its next request. The person is no longer offered when choosing people and
is shown as "(plecat)" in tasks and history. As for a move, they lose every task they had and leave every group;
their open tasks wait in their department's **De realocat** list (only the administrators' when
they had no department), and the managers are emailed. **Reactivează** brings them back with a fresh start.

**The department's archive** (**Echipă → Arhivă**, `GET /api/team/archive`) lists everything completed in the
department, newest first, 50 at a time (`next`, passed back as `before`), also by people who have moved to another
department. `person` keeps one person's tasks, `search` looks in the title and the message. `GET /api/team/archive/people`
lists the department's people and those who completed tasks in it and moved, with the department they are in now.
Managers see their own department. The archive is kept without a time limit.

**Task-urile echipei** (`GET /api/team/tasks`) lists every task the
department's people answer for: the open ones and those completed in the last two weeks. The interface groups them
by day (overdue, each day with tasks, no due date, recently completed) with a filter by person. A manager can **move** such a task
to another day, another level within its day, or both (`PUT /api/team/tasks/{taskId}/schedule` with `dueDate` and
`priorityLevel`, each `null` for none, and a `reason`, which is required). A taken level pushes the person's other
tasks on that day down (`409` when that would go past 20). Nothing else about the task changes. The move is refused
before the task's start date (`400`) and on a completed task (`409`), and is allowed only within the manager's own
department. The person responsible is emailed ("Task replanificat") with what changed and
the reason, and the same is kept in the task's history.

A manager can also **reassign** open tasks people hold to a colleague of the department, whether or not anyone is on
leave (`POST /api/team/tasks/reassign`): one from the opened task, or several of one person's with **Realocă task-uri**,
here or on their calendar. The creator stays the same, so a task the person
created is under their **Delegate**; tasks others gave them they no longer see. The step, with the message if any, is in
the task's history, the task is marked **Preluat de la …** (`takenOver.how` is `byManager`), each of the two people gets
one email, and the audit log records it. A colleague on leave is replaced by their substitute, as everywhere. All or
nothing; refused for completed tasks, those waiting in a group or in **De realocat** (`409`), those distributed and still
waiting for answers, and those of a project the colleague is not in (`400`, with the ids under `WaitingForAnswers` and
`OutsideProject`).

![Reassigning one person's tasks: the list with two chosen, the colleague who takes them over and a message](docs/screenshots/team-reassign-person.png)

The view has two modes:
- **Listă**: the list described above.
- **Kanban**: one person's open tasks as cards, in a column per day (overdue, a week at a time, no due date). Within
  a day, the cards with a level come first, then those without one.
  - The board takes the whole width and the height left on screen: overdue and the week fit side by side with no
    sideways scrolling, and a full column scrolls by itself. Empty weekend days are narrower. "Fără termen" is a
    narrow strip on the right, with its count, until it is opened or a card is dragged.
  - Cards are white on grey columns, as on a typical board: the title, then small labels (level, the date when
    late, the interval, on hold), the priority as arrows (high and low only) and, when someone else gave the task,
    their initials. The column headers are small capitals with the date and a count.
  - Dragging a card up or down within a day changes its level; dragging it onto another day changes its due date;
    dropping it under "Fără nivel" removes its level.
  - Every move opens a dialog that asks for the reason, where the day and the level can still be adjusted.
  - The same dialog opens from each card's button, for the keyboard and for touch screens.
  - In a task opened from Task-urile echipei or Echipă, the **Termen și nivel, ca manager** box does the same.

| | |
|---|---|
| ![Kanban board of one person's tasks: overdue, the days of a week with level badges on the cards, and Fără termen](docs/screenshots/team-board.png) | ![Moving a card: the change of level shown, and the required reason](docs/screenshots/team-move-reason.png) |

It does not give the manager access to the tasks themselves: they cannot edit, complete or delete them.

A manager can only name their own department (`403` otherwise) and a manager without a department sees nobody.
Roles and departments are read from the database on every request, so a change applies at once, without
signing in again.

Where roles and departments come from:

- **Administrators** set them in the interface (`PUT /api/admin/users/{id}`). Being an administrator is apart from
  the role (`isAdmin`, the **Administrator** box): someone can be a manager and an administrator, or an ordinary user
  and an administrator. Administrators cannot take the right away from themselves.
- **The first administrator** is named in configuration: `Auth__AdminEmails__0=you@example.com` (more with
  `__1`, `__2`, …). Those accounts are always administrators, so their local account can be created only with the
  code in `Auth__SetupCode` (12 to 256 characters), also while registration is off: the sign-in screen offers
  **Creează contul de administrator** until they all exist. Remove the code afterwards.
- **Active Directory**, for domain accounts, at every sign-in: the department is read from the `department`
  attribute (when the user has one), and members of `ManagerGroupDn` / `AdminGroupDn` become managers /
  administrators, or both. Each configured group also takes away what it gives from people who are not in it, and
  leaves the other alone. What the directory
  does not speak for is left as set in Taskel.

## System settings (administrators)

Administrators set up the integrations in the interface, under **Administrare → Setări sistem**, without editing
configuration files or restarting the server:

| Panel | What it sets | Test button |
|---|---|---|
| **Server de email (SMTP)** | Server, port, user, password, sender, TLS; whether notifications are sent; the address of the interface | Sends a test message to your own address |
| **Active Directory (LDAP)** | Everything in [Active Directory sign-in](#active-directory-sign-in) | Signs in with a domain account you type and shows what Taskel would read (email, name, department, role, groups); creates nothing |
| **Keycloak** | Everything in [Keycloak sign-in](#keycloak-sign-in) | Reads the realm's discovery document and tries the client secret and the user list; a separate button imports the users |
| **Fișiere atașate** | The largest file accepted | – |

![Setări sistem: the Keycloak panel with the realm address, client, roles, the addresses to register in Keycloak and the result of an import](docs/screenshots/system-settings.png)

How the settings work:

- **Starting values** come from the server configuration (appsettings, environment variables), as documented in
  each section. Saving a panel replaces that integration's configuration as a whole, at once and for everyone.
  **Revino la configurația serverului** forgets what was saved.
- **Secrets** (the SMTP password, the Keycloak client secret) are never sent back to the browser. Left empty they
  keep the current one; **Șterge** drops the saved one, so the configured one (e.g. from an environment variable)
  applies again. They are stored encrypted with Data Protection, apart from the other values
  (table `integration_settings`).
- **Tests use the form**, not what is saved, so a change can be checked before it is saved.
- **Several servers** sharing a database pick up a change within a minute; the one that saved it, at once.
- Only administrators can read or change these settings (`403` otherwise). The tests reach the servers the form
  names, so they are rate limited like sign-ins.

## Audit log

Taskel records who did what, when and from which address, in the table `audit_log`:

| What | Recorded |
|---|---|
| Sign-in, sign-out | Local, Active Directory and Keycloak: successful, failed (wrong password, unknown account, directory not answering) and refused (deactivated account, missing Keycloak role) |
| Accounts | Creation; changes of name, email, role, department, the **Proiecte** role and the way of signing in, with both values; left and reactivated |
| Settings | Email, Active Directory, Keycloak, attachment limit, backups: which fields changed, with both values; directory syncs and Keycloak imports, with their counts; a backup started by hand |
| API tokens | Created, extended, revoked, and deleted after expiring, with the token's name, owner and expiry date. Tokens shortened by a new period are counted in the entry of the setting |
| Files | Added, downloaded, opened in Taskel and deleted, on tasks and projects, with the file's name |
| Projects | Created, changed (name, lead, dates, members, groups; of the description, only that it changed), a member replaced, closed, reopened, deleted, exported. Not their milestones |
| Groups | Created, renamed, deleted, members added and removed, also when that follows Active Directory or Keycloak |
| Tasks | Reassigned by a manager, from **De realocat** or directly (how many, from whom, to whom), given a new creator, deleted. Not opened, edited, forwarded or completed: the task's own history has those |
| The log | Exported; old entries deleted; its retention period changed |

- An entry is saved together with the change: if one cannot be written, neither is.
- **Never recorded**: passwords, tokens and other secrets (only that one was changed or removed), and the text of
  tasks and messages. For a sign-in to an unknown account the name typed is left out too, because people sometimes
  type their password there; the time and the address are kept.
- What the directory sync, or a sign-in through Active Directory or Keycloak, changes on an account is recorded as
  done by the system.
- A password mistyped on Keycloak's own page is in Keycloak's events, not here: Taskel never sees it. Attempts
  stopped by the sign-in rate limit are not recorded either.
- A deleted task is told by its creator, who held it, its project and the day it was created, never by its title, which
  is text of the task. For the same reason a task's file is told by the task's creator.
- The application never changes an entry, and deletes one only when it is older than the retention period. Someone with
  access to the database can do both.
- Behind a reverse proxy, the address is right only with forwarded headers configured (the Linux installation guide
  does it); IIS passes it by itself.

Administrators read it under **Administrare → Jurnal**:

![Jurnal: filters by person, action, result, period and text above the list of entries, with the values before and after](docs/screenshots/audit-log.png)

- **Filters** work together: a person (what they did, and what was done to their account), an action, the result, a
  period in the browser's time zone, and a text looked for in names, changed values and addresses.
- **Excel** and **CSV** export everything that matches, up to 50,000 entries. The export is itself recorded, with its
  filters.
- **How long it is kept** is set under **Setări sistem → Jurnal de audit**: 12 months at first, then any number of months
  or years (up to 100 years), or **Nu se șterg niciodată**. Older entries are deleted once a day, for good; the log
  records how many. It holds personal data, so choose the period your organization is allowed to keep.

![Setări sistem: how long the audit log is kept, in months or years, or never deleted](docs/screenshots/settings-audit.png)

## Active Directory sign-in

Users can sign in with their domain account. Taskel checks the password by binding to Active Directory over
LDAP as that user, so no service account is needed. Local (email + password) accounts keep working.

| Setting           | Environment variable                 | Notes                                                    |
|-------------------|--------------------------------------|----------------------------------------------------------|
| `Enabled`         | `ActiveDirectory__Enabled`           | `true` to turn it on                                     |
| `Host`            | `ActiveDirectory__Host`              | A domain controller, e.g. `dc1.corp.example.com`         |
| `Port`            | `ActiveDirectory__Port`              | `636` (default)                                          |
| `Security`        | `ActiveDirectory__Security`          | `Ldaps` (default), `StartTls` (port 389) or `None`       |
| `Domain`          | `ActiveDirectory__Domain`            | DNS name of the domain, e.g. `corp.example.com`          |
| `BaseDn`          | `ActiveDirectory__BaseDn`            | Where users live, e.g. `DC=corp,DC=example,DC=com`       |
| `RequiredGroupDn` | `ActiveDirectory__RequiredGroupDn`   | Optional. Only direct members of this group may sign in  |
| `DepartmentAttribute` | `ActiveDirectory__DepartmentAttribute` | Default `department`                               |
| `ManagerGroupDn`  | `ActiveDirectory__ManagerGroupDn`    | Optional. Direct members are managers in Taskel          |
| `AdminGroupDn`    | `ActiveDirectory__AdminGroupDn`      | Optional. Direct members are administrators in Taskel    |
| `SyncGroups`      | `ActiveDirectory__SyncGroups`        | Default `true`. Users' groups become groups in Taskel    |
| `GroupsBaseDn`    | `ActiveDirectory__GroupsBaseDn`      | Optional. Only groups under this container are brought in, e.g. `OU=Teams,DC=corp,DC=example,DC=com` |
| `TimeoutSeconds`  | `ActiveDirectory__TimeoutSeconds`    | Default 10                                               |
| `SyncEnabled`     | `ActiveDirectory__SyncEnabled`       | Default `false`. Runs the [periodic sync](#periodic-sync) on its own |
| `SyncUsername`    | `ActiveDirectory__SyncUsername`      | The sync's service account, e.g. `svc-taskel` (read-only is enough) |
| `SyncPassword`    | `ActiveDirectory__SyncPassword`      | Its password (better set in the interface, where it is kept encrypted) |
| `SyncIntervalHours` | `ActiveDirectory__SyncIntervalHours` | Default 6 (1–168)                                      |
| `SyncMaxChangesPercent` | `ActiveDirectory__SyncMaxChangesPercent` | Default 10: the safety limit, see below          |

All of these can also be set by an administrator in **Setări sistem → Active Directory**, which replaces the
configuration (see [System settings](#system-settings-administrators)).

Related settings in the `Auth` section: `Auth__AllowLocalRegistration` (default `false`; `true` lets anyone create
a local account), `Auth__SetupCode` (see [the first administrator](#roles-departments-and-team-workload)),
`Auth__LoginAttemptsPerMinute` (default 10 per client address; further attempts get `429`)
and `Auth__FailedAttemptsPerAccount` (default 10 wrong passwords for one local account in 15 minutes).

How it behaves:

- Users type `ion.popescu`, `CORP\ion.popescu` or `ion.popescu@corp.example.com`.
- The first sign-in creates the Taskel account from the directory entry: email (`mail`, falling back to the
  logon address), display name, and `objectGUID`, which links the account from then on. Later sign-ins follow
  changes of name or email.
- A local account with the same email is taken over by the directory account: it keeps its tasks; its local
  password, its sessions and its API tokens stop working. Directory accounts cannot sign in with the local form.
- Disabled or locked accounts, wrong passwords and empty passwords are refused (`401`). If the directory
  cannot be reached the answer is `503`.

Things to know:

- **TLS.** The domain controller's certificate must be trusted by the machine running Taskel and must match
  `Host`. Use `None` only in a lab: it sends passwords in clear text.
- **Lockout.** Failed sign-ins count against the account in Active Directory. The rate limit is per client
  address; behind a reverse proxy configure forwarded headers, or every user shares one address.
- **Groups.** `RequiredGroupDn`, `ManagerGroupDn` and `AdminGroupDn` check direct membership (`memberOf`), not
  nested groups.
- **Groups for tasks.** Taskel learns a group when one of its members signs in, and shows as members only the
  people who have signed in to Taskel. A change of membership in the directory takes effect at that person's
  next sign-in, or at the next [sync](#periodic-sync). Only direct membership
  counts, and the primary group (usually Domain Users) is not included. Without `GroupsBaseDn` every group a
  user belongs to is brought in, so set it to keep the list to the groups that make sense for tasks.
- **Leaving.** An account removed from the directory can no longer sign in. Without the sync, an open session
  lasts until its cookie expires and its tasks stay with it; the [sync](#periodic-sync) marks the person as
  having left.

### Periodic sync

Sign-in needs no service account, but then Taskel only learns about a change when the person signs in. The sync
compares every directory account Taskel has with the directory, every `SyncIntervalHours` (or on **Setări sistem →
Active Directory → Sincronizează acum**), binding with a service account (a plain domain user can read the
directory) and reading all users under `BaseDn` a page at a time:

- name, email (when free), role and groups follow the directory, as at a sign-in;
- a changed department is a [move to another department](#roles-departments-and-team-workload): the person's open tasks wait
  in the old department's **De realocat** list;
- an account deleted or disabled in the directory, or no longer in `RequiredGroupDn`, is
  [marked as having left](#roles-departments-and-team-workload) (sessions and API tokens end, the managers are emailed); one the
  sync marked comes back by itself when the directory lets it in again, at the next run or sign-in. An account an
  administrator marked by hand, and the administrators named in `Auth:AdminEmails`, are left alone;
- new directory users are not created: their account still appears at their first sign-in.

**Safety limit.** Everything is read before anything changes. If more people would move or leave than
`SyncMaxChangesPercent` of the active directory accounts (and more than 3), for example after `BaseDn` was
changed or an OU was moved, the run changes nothing and shows what it found; an administrator can then
**Aplică totuși** (`force`). A directory that cannot be read, or returns no accounts, changes nothing either.
Runs never overlap (a PostgreSQL advisory lock, also across servers), and the last 50 are kept.

![The state of the sync: last run, next run, safety limit and the runs before](docs/screenshots/directory-sync-state.png)

## Keycloak sign-in

Taskel can sign people in through [Keycloak](https://www.keycloak.org/) with OpenID Connect: the sign-in screen
shows a **Conectează-te cu …** button, Keycloak asks for the password (and any second factor it is set up for),
and the browser comes back signed in to Taskel. Local and domain accounts keep working alongside.

The step-by-step setup of the Keycloak client, and a ready-made development realm, are in
[docs/KEYCLOAK.md](docs/KEYCLOAK.md).

| Setting           | Environment variable              | Notes                                                       |
|-------------------|-----------------------------------|-------------------------------------------------------------|
| `Enabled`         | `Keycloak__Enabled`               | `true` to show the button                                   |
| `Authority`       | `Keycloak__Authority`             | The realm, e.g. `https://sso.example.com/realms/company`    |
| `ClientId`        | `Keycloak__ClientId`              | e.g. `taskel`                                               |
| `ClientSecret`    | `Keycloak__ClientSecret`          | For a confidential client (needed for the user import). Never in appsettings.json |
| `DisplayName`     | `Keycloak__DisplayName`           | Text on the button. Default `Keycloak`                      |
| `RequireHttpsMetadata` | `Keycloak__RequireHttpsMetadata` | Default `true`. `false` only for a test Keycloak on http:// |
| `RequiredRole`    | `Keycloak__RequiredRole`          | Optional. Only users with this realm or client role may sign in |
| `AdminRole`       | `Keycloak__AdminRole`             | Optional. Users with this role are administrators in Taskel, others are not |
| `ManagerRole`     | `Keycloak__ManagerRole`           | Optional. Users with this role are managers in Taskel, others are not |
| `DepartmentClaim` | `Keycloak__DepartmentClaim`       | Default `department`. The token claim (and, for the import, the user attribute) with the department |
| `SyncGroups`      | `Keycloak__SyncGroups`            | Default `false`. The user's Keycloak groups become groups in Taskel |
| `GroupsClaim`     | `Keycloak__GroupsClaim`           | Default `groups`                                            |

The same values can be set in **Setări sistem → Keycloak**, which also shows the two addresses to register on
the Keycloak client: `…/api/auth/keycloak/callback` (valid redirect URI) and the interface's home page (valid post
logout redirect URI). They are built from the interface's address set in the email panel
(`Email__Notifications__PublicUrl`), or from the address the request came to.

How it behaves:

- **Code flow with PKCE**, the code returned in the query string. Taskel keeps its own session cookie afterwards;
  Keycloak's tokens are not kept, except the ID token, to end the Keycloak session at sign-out.
- **First sign-in** creates the Taskel account (linked by Keycloak's user id, `sub`), with the email, the name and
  the department. Later sign-ins follow changes, including a changed email when Keycloak has verified it.
- **An existing local account** with the same email is taken over (it keeps its tasks; its password, sessions
  and API tokens stop working) only when Keycloak says the address is **verified**. Otherwise anyone able to set their own email in
  Keycloak could take over any local account; the sign-in is refused with a message instead. Accounts of Active
  Directory or of another Keycloak user are never taken over, and a Keycloak account is never taken over by an
  Active Directory sign-in. A new account with an address from `Auth__AdminEmails` must be verified too.
- **Roles** are read from the realm roles and from the client's roles in the access token. A configured role both
  grants and withdraws its Taskel role at every sign-in; without one, roles are set in Taskel as usual.
- **Groups**, when switched on, come from the groups claim (Keycloak's *Group Membership* mapper); `/Sales/Offers`
  becomes a Taskel group named *Offers*. As with Active Directory, members appear as they sign in.
- **Signing out** of Taskel also ends the Keycloak session (the browser passes through Keycloak and comes back),
  so the next sign-in asks for the password again.
- **Import.** **Importă utilizatorii** in the settings creates or updates an account for every enabled user of
  the realm, so tasks can be given to people before their first sign-in. It uses the client's service account,
  which needs the `view-users` role of the `realm-management` client. Roles and groups are applied at each
  person's first sign-in. Users without an email, and local accounts whose address is not verified in Keycloak,
  are skipped and listed.
- A refused sign-in comes back to the sign-in screen with the reason in Romanian (no email, address in use,
  address not verified, missing role, cancelled).

`RealDirectoryTests` run the LDAP code against a real directory when `TASKEL_TEST_AD_HOST` is set (see the
class comment for the accounts it expects); they were developed against a Samba AD domain controller and are
skipped otherwise, including in CI.

## Dashboard and reminders

The app opens on **Acasă** (Home), a dashboard built from widgets: at-a-glance counts, overdue, due today, next 7 days,
email tasks waiting for a reply, tasks delegated to others, open tasks by priority, tasks completed over the last 7 days, tags, and recently
completed.

- **Personalizează** (Customize, top right) lets each user remove, add and reorder widgets, or reset to the default layout.
  Changes are saved to the user's account as they are made (`PUT /api/dashboard`), so they follow the user
  across browsers.
- When the app is opened and there are tasks that are overdue or due today, a reminder dialog lists them, with
  shortcuts to the overdue and today views. It is shown once per visit and can be turned off under Personalizează.
- Preferences are `{ "widgets": ["stats", "overdue", …] | null, "showDueAlert": true }`. `null` means the default
  layout. Widget ids are defined by the frontend (`frontend/src/lib/dashboard.ts`); the API only checks their shape.
- "Completed, last 7 days" counts by completion time, which is recorded since the completion-reply feature; tasks
  completed before that are not counted.

## Completing email tasks with a reply

A task created from an email remembers who sent that email. Such a task can only be completed by writing a
response:

- `POST /api/tasks/{id}/complete` with `{ "response": "…" }` (up to 4000 characters). In the app, open the task,
  write the response at the bottom and press **Trimite și finalizează**.
- Taskel emails the response as a reply to the original email (`Re:` subject, `In-Reply-To` and
  `References` headers), so it shows up in the same conversation. The task's creator replies to the email's
  sender; anyone else who completes it (an assignee) replies to the creator, who brought the email into Taskel.
  Tasks expose the address as `replyTo`.
- A task that returns to whoever forwarded it (see [Forwarding](#forwarding)) sends no email on the way back;
  the reply goes out when it is finally completed.
- The task is marked as completed only after the SMTP server has accepted the reply. If sending fails
  (`502`) or email is not configured (`503`), the task stays open.
- Setting `isCompleted: true` through `PUT` is rejected for these tasks. Reopening through `PUT` is allowed;
  completing again needs a new response and sends a new reply.
- Tasks added by hand, and email tasks without a usable sender address, complete without a response.

**What the reply contains.** It is written as a mail program writes a reply, in text and HTML: the answer on top,
then what came before it, quoted newest first ("Pe 24 nov. 2026, la 11:30, Andrei Stan a scris (răspuns în
Taskel):"), down to the original email ("Pe 23 nov. 2026, la 09:12, Ana Popa <ana@…> a scris:", with the date
Outlook gave). The HTML version is in the Soft style of the interface (see below); the plain text version is the
classic quoted reply, with `>` before each quoted line.

- **To a colleague** (the person who brought the email from Outlook, when someone else answers): a first line
  saying who closed the task (or answered it, while it stays open), the answer and the files sent with answers.
  Then every message written in Taskel, each quoted with its role: instructions, forwards with a note, distribution,
  questions, answers, sending back, earlier answers by email. Then the original email.
  In HTML the first line is a pill with a green tick and a **Vezi în Taskel** link (when `PublicUrl` is set), the
  files are pills, and under **Istoricul din Taskel** each message is a small card: who, when, and its role as a
  coloured label (green for answers, blue for the original email, coral edge on the newest).
- **To the email's sender** (when the person who brought it in answers): the answer, the files attached to this
  answer only, and their own email quoted. Nothing internal (history, colleagues' answers or files) goes outside.
  In HTML it stays an ordinary reply: the files as pills and their email quoted on a cream background, with no logo,
  button or link to Taskel.

**Who it comes from.** Replies leave from Taskel's mailbox, which is the one allowed to send, under the name of the
person answering: **"Ion Popescu prin Taskel"** (or "… prin" the configured `FromName`). Their own address is set as
**Reply-To**, so when the client answers back, the email goes straight to Ion, not to Taskel.

**Files with the answer.** Whoever answers can attach files to the answer: **Atașează la răspuns**, next to the
answer field (`attachmentIds` in `complete`, files of the task). They are marked **la răspuns** in the task's files.
On a distributed copy they go, with the answer, to the distributor's task and show under the answer in the
conversation. The reply carries them, up to 20 MB in all; larger files are named in the reply and stay in Taskel.

| | |
|---|---|
| ![Answer field with a file attached to the answer](docs/screenshots/answer-files.png) | ![The reply to a colleague in a mail program: from Maria Ionescu prin Taskel, the finalizat pill with Vezi în Taskel, the answer, and under Istoricul din Taskel each earlier message as a card with its role, down to the original email](docs/screenshots/reply-history.png) |
| ![The reply to the client: from Ion Popescu prin Taskel, with Reply-To Ion, the answer, the file as a pill and the client's email quoted on a cream background](docs/screenshots/reply-client.png) | |

### Email (SMTP) configuration

Replies and notifications are sent from one mailbox, configured on the server in the `Email:Smtp` section, or by
an administrator in **Setări sistem → Server de email**, which replaces it (see
[System settings](#system-settings-administrators)):

| Setting       | Environment variable         | Notes                                                    |
|---------------|------------------------------|----------------------------------------------------------|
| `Host`        | `Email__Smtp__Host`          | e.g. `smtp.gmail.com`                                    |
| `Port`        | `Email__Smtp__Port`          | `587` (STARTTLS, default) or `465` (TLS)                 |
| `Username`    | `Email__Smtp__Username`      | Usually the full email address                           |
| `Password`    | `Email__Smtp__Password`      | For Gmail, an [app password](https://support.google.com/accounts/answer/185833), not the account password |
| `FromAddress` | `Email__Smtp__FromAddress`   | Optional; defaults to `Username`                         |
| `FromName`    | `Email__Smtp__FromName`      | Optional display name; "Taskel" when empty. Replies show "<person> prin <FromName>" |
| `RequireTls`  | `Email__Smtp__RequireTls`    | Default `true`. `false` only for a local test server without TLS |

Keep the password out of `appsettings.json`. For local development use user secrets:

```bash
cd backend/src/Taskel.Api
dotnet user-secrets init
dotnet user-secrets set "Email:Smtp:Host" "smtp.gmail.com"
dotnet user-secrets set "Email:Smtp:Username" "you@gmail.com"
dotnet user-secrets set "Email:Smtp:Password" "your-app-password"
```

Things to know:

- All users' replies are sent from this one mailbox. A recipient who answers the reply writes to that mailbox.
- Sent replies are not saved to a "Sent" folder by Taskel (Gmail keeps its own copy of mail sent through its SMTP server).
- Any signed-in user can make the server send one email per completed email task, to the address stored on that
  task. Do not expose a server with open registration and SMTP configured to the internet.

## File attachments

Tasks can carry files, whether they were made in Taskel or from an email.

- **In the interface:** pick files in the new-task dialog (**Atașează fișiere**), or, on an existing task, open
  **Fișiere** in its dialog. Uploads show their progress.
- **From Outlook:** the macro sends the files attached to each email along with it. Pictures shown inside the
  message, such as signature logos, are left out.
- **Who can do what:** everyone who can see a task can download its files, including the members of a group it
  waits on, someone who forwarded it, and the manager of the person responsible. Its creator and its assignee
  add and remove files.
- Deleting a task deletes its files.

### Viewing PDF files and pictures

PDF files and pictures (PNG, JPEG, GIF, WEBP) open in a viewer over the task, without being downloaded: click the
file's name. The viewer goes to the previous and next file (also ← →), zooms pictures (+, −, 0 to fit, or a click on
the picture), and has a download button. PDF files open in the browser's own viewer. Every other file is
downloaded when clicked, as before.

The API shows a file only when its first bytes prove it is one of those types (`?view=true`), whatever its name or
the type its uploader declared; anything else, SVG included (it can carry scripts), gets `415` and stays
download-only. Shown files are sent inline with `X-Content-Type-Options: nosniff`, `Cross-Origin-Resource-Policy:
same-origin` and a `Content-Security-Policy` that keeps them from being framed by other sites; pictures are also
sandboxed. The browser's PDF viewer does not start in a sandbox, so PDF files are not: they are shown by the
browser, never run as a page of Taskel. Large PDF files are read in parts (HTTP range requests).

| | |
|---|---|
| ![A task's files: as tiles under the message they came with, and the full list with an eye before files that can be viewed and a download button](docs/screenshots/attachments-list.png) | ![A picture in the viewer, with zoom, download, previous and next](docs/screenshots/attachment-viewer.png) |

### Limits and settings

| Setting           | Environment variable             | Notes                                                    |
|-------------------|----------------------------------|----------------------------------------------------------|
| `MaxFileSizeMb`   | `Attachments__MaxFileSizeMb`     | Default `100`. Largest file accepted, in megabytes       |
| `MaxFilesPerTask` | `Attachments__MaxFilesPerTask`   | Default `20`                                             |
| `Path`            | `Attachments__Path`              | Default `data/attachments`, under the application folder |

An administrator can change the size limit from the interface, under **Setări sistem → Fișiere atașate** (1 to
2048 MB). A value set there is stored in the database, applies at once and wins over `MaxFileSizeMb`.

Things to know:

- **Where files live.** On the server's disk, in `Path`, under generated names; the original name is kept only
  in the database. Back this folder up together with the database, and put it on a volume that survives a
  redeploy (in a container, mount it).
- **Disk use is not capped overall.** The limits are per file and per task. Any signed-in user can fill the
  disk given enough tasks, so watch free space on servers open to many people.
- **Reverse proxies have their own limit.** nginx, for example, refuses bodies over 1 MB unless
  `client_max_body_size` is raised. Set it at least as high as the limit here.
- **Downloads are never displayed.** Every file is sent as a download of unspecified type, with
  `X-Content-Type-Options: nosniff`, whatever was uploaded, so an uploaded HTML page cannot run as part of
  Taskel. Files are not scanned for viruses.
- The limit is checked while the file arrives: an oversized upload is cut off and nothing is kept. Files are
  streamed to disk, not held in memory.
- An upload is one request. A file that takes longer than the proxy's or browser's patience fails and has to
  be sent again from the start.

## Email notifications for received tasks

When a task reaches someone, Taskel emails them at their account's address. It uses the same mailbox as the
replies ([Email (SMTP) configuration](#email-smtp-configuration)); without SMTP configured nothing is sent.

An email goes out when:

- a task is created for, or reassigned to, another user: to that user;
- a task is forwarded: to the new assignee, with the forwarder's message;
- a forwarded task comes back: to the forwarder, with the resolution;
- an email is given to people from Outlook: to each of them, with the instructions;
- a task is given or forwarded to a group: to every member of the group;
- an [API token](#api-tokens) is about to expire: to its owner, 14 days before and on the last day;
- a [backup](#backups) failed, or a disk is almost full: to the administrators.

The person who did it is never emailed, and neither is anyone for a task they keep for themselves. Taking a
group task, handing it back, editing and completing are not announced.

The email, in Romanian, comes as a **card** in HTML, in the Soft style of the interface (and the same as plain
text):
- a label in the corner with the reason (Task nou, Distribuit, Mesaj nou, Rezolvat, Termen schimbat…);
- what happened ("Maria Ionescu ți-a distribuit un task");
- the task's title;
- as pills: its due date or interval (red when due today or late), priority and level, who the answer goes to for
  a distributed task, and its files;
- the message that came with it, in an inset box with the initials of who wrote it;
- a coral **Deschide în Taskel** button.

The emails are written with tables and inline styles, so mail programs keep them. Outlook for Windows does not show
the shadows and rounded corners; the card then appears flat, with a thin border, and reads the same.

The button opens the task directly: the link is `PublicUrl/?task=<id>`, and the interface opens that task when it
loads (after signing in, if needed), instead of the due-date reminder. The task's own notes are not included.

![A notification as a raised cream card: the Distribuit label, Maria Ionescu distributed a task, the title, the due date, priority, who the answer goes to and the file as pills, her message in an inset box and the coral Deschide în Taskel button](docs/screenshots/notification-card.png)

Someone chosen as a substitute gets an email with the period, and the notification of a task that reached them that way
says whose leave it is (see [Leave and substitutes](#leave-and-substitutes)).

Each user can turn the emails off under **Integrări → Notificări pe email** (`GET`/`PUT /api/notifications`).
They are on by default, including for existing accounts.

| Setting     | Environment variable                 | Notes                                                    |
|-------------|--------------------------------------|----------------------------------------------------------|
| `Enabled`   | `Email__Notifications__Enabled`      | Default `true`. `false` stops notifications for everyone |
| `PublicUrl` | `Email__Notifications__PublicUrl`    | Optional. Address of the Taskel interface; the emails' **Deschide în Taskel** button opens the task there |

Things to know:

- Notifications are sent in the background after the action has succeeded; a failure never undoes the action.
- They wait in the database (`outgoing_emails`), so a restart does not lose them. One that cannot be sent is tried
  again after 1, 5 and 15 minutes, then every hour, for 24 hours. An address the mail server refuses for good is
  given up at once and does not hold up the others. Saving the mail server's settings tries the waiting ones at once.
- Before every attempt Taskel checks that the person is still here, still wants notifications and can still open the
  task or project; otherwise the email is dropped. Turning notifications off for everyone drops all that wait.
- The email's text is deleted as soon as the mail server takes it. One that was given up stays 7 days, or until its
  task is deleted.
- Rarely, the same email can arrive twice: when the server stops right between sending it and noting that it did.
  Taskel knows that the mail server took an email, not that it reached the person.
- Administrators see them under **Setări sistem → Server de email**: how many wait, the last error, and the ones given
  up with the recipient, the date and the mail server's reason, never the subject or the text. **Reîncearcă** gives an
  email another 24 hours; **Renunță** deletes it.
- Taskel's menu shows administrators a red number next to **Administrare**, and **Stare** says why, when notifications have not left for over an hour, or were given up
  because the mail server did not work. An address refused by a working server is only in the list.
- The reply to the customer of an email task does not wait: if it cannot be sent, the task is not completed and the
  person sees why.

![The unsent notifications: how many wait and failed, the warning and the last error, and a table with each recipient, the reason and the buttons Reîncearcă and Renunță](docs/screenshots/settings-email-unsent.png)

- Local accounts' addresses are not verified. With open registration, someone could register with another
  person's address and have tasks assigned to it, making Taskel email that person. On a server reachable from
  the internet, leave registration off (the default) or set `Email__Notifications__Enabled=false`.

## Database (EF Core + PostgreSQL)

- `TaskelDbContext` lives in `backend/src/Taskel.Api/Data/`, migrations in `Data/Migrations/`.
- Connection string: `ConnectionStrings:Taskel` (Development value in `appsettings.Development.json`).
  In other environments set it via the `ConnectionStrings__Taskel` environment variable.
- Migrations run on startup in Development. Elsewhere set `Database__MigrateOnStartup=true`, or apply them explicitly.
  Some fill a new column for every task: on a database with millions of tasks that takes a minute or two (each
  command may run up to `Database__MigrationTimeoutMinutes`, 60 by default). Apply them explicitly:

```bash
cd backend
dotnet tool restore
dotnet ef migrations add <Name> -p src/Taskel.Api -o Data/Migrations   # after changing the model
dotnet ef database update -p src/Taskel.Api                             # apply to the database
```

## Backups

Taskel copies its database and uploaded files every day, checks the copy and deletes the old ones. It starts once the
server's configuration names a folder:

| Variable | What it is |
|---|---|
| `Backup__Path` | The folder for the copies, as a full path that Taskel's account can write to. Empty (the default): no copies |
| `Backup__PostgresBin` | Optional: the folder with `pg_dump` and `pg_restore`. By default the newest version installed in the usual place (`/usr/lib/postgresql/*/bin`, `C:\Program Files\PostgreSQL\*\bin`), else those on the `PATH`. They must be at least as new as the database server |

- **Put the folder on another disk or machine** (a mounted share): a copy on the same disk is lost with it.
- It can be set only on the server, not in the interface: a copy holds everything in Taskel, and a stolen
  administrator account must not be able to send it elsewhere. Copies are **not encrypted**, so restrict who can read
  the folder; on Linux Taskel creates it open only to its own account.
- Administrators choose the time (02:00 in Romania by default) and how many copies are kept (7 daily, 4 weekly, 6
  monthly) under **Setări sistem → Copii de siguranță**, see the copies there, and can start one with **Fă o copie
  acum**. No copy is deleted in its first two days.
- If the server was off at that time, the copy is made a few minutes after it starts. A failed one is tried again after an hour.
- **Administrators are warned**, by email when a copy fails (one email a day while they keep failing), and with a
  red number next to **Administrare** and a message under **Stare** when the last good copy is more than two days old. The emails follow the
  [notification settings](#email-notifications-for-received-tasks); when the database itself is down none can be sent,
  so watch `/api/health` too.
- **Disk space** is checked every hour, where the copies are and where the uploaded files are. With less than a tenth
  left and less than 20 GB, administrators see it in the same places and get an email, once a week.

Each copy is a folder, `taskel-2026-12-25_02-00-04`, which gets its name only when it is whole (until then it ends in
`.partial`):

- `database.dump`: the database, in `pg_dump`'s custom format, read back whole with `pg_restore` as a check;
- `files.txt`: the names of the files that belong to it, read as of the same moment as the database;
- `backup.json`: when it was made, the database's last migration, the sizes.

The files themselves are in the folder `files`, once each however many copies need them: Taskel never changes a file
after it was uploaded.

To restore, run on the server the script for its system, with the copy's folder:

```bash
sudo bash scripts/restore/taskel-restore.sh /mnt/backup/taskel/taskel-2026-12-25_02-00-04
```

```powershell
powershell -ExecutionPolicy Bypass -File scripts\restore\taskel-restore.ps1 D:\Backup\Taskel\taskel-2026-12-25_02-00-04
```

It checks the whole copy, asks for confirmation, and restores into a new database before it stops Taskel. Then the new
one takes the place of the current one, which is **kept** as `taskel_inainte_<date>`: if anything fails before that,
Taskel goes on with the data it had. Files that are missing from the attachments folder are copied, none is deleted.
Other names and paths are options (`--help`; `Get-Help` on Windows). Use the same version of Taskel as the copy's, or a
newer one.

Not included: the server's configuration (`taskel.env` or `web.config`) and the encryption keys when
`DataProtection__KeysPath` keeps them in a folder. Copy those separately.

![Setări sistem: the daily time, how many copies are kept, the free disk space, and the copies made](docs/screenshots/settings-backups.png)

![Administrare, Stare: the last good copy is old, and a disk is almost full](docs/screenshots/backup-warnings.png)

## Tests

The backup tests need `pg_dump`, at least as new as the database server.

Backend tests run against a real PostgreSQL database `taskel_test` (recreated on each run).
Override with the `TASKEL_TEST_CONNECTION` environment variable.

```bash
cd backend && dotnet test
cd frontend && npm run lint && npm test && npm run build
```
