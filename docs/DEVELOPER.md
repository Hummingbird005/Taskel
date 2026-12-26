# Taskel for developers

How the code is organised, how a request travels through it, and where to make the common kinds of
change. For what Taskel does and how to configure it, see the [README](../README.md); for sample accounts, see
[DEMO-ACCOUNTS.md](DEMO-ACCOUNTS.md).

## The pieces

```
Browser ──► React app (frontend/)
              │  fetch /api/…  (cookie session)
              ▼
Outlook ──► ASP.NET Core API (backend/src/Taskel.Api) ──► PostgreSQL (EF Core)
 macro        │  Bearer tsk_… (API token)                ├─► disk: attachment files
              │                                          ├─► SMTP: replies, notifications
              │                                          ├─► Active Directory (LDAP sign-in)
              │                                          └─► Keycloak (OpenID Connect sign-in, user import)
```

- **Backend**: one ASP.NET Core 10 project with controllers, EF Core 10 on PostgreSQL. No separate service
  layer for most features: controllers read and write through the `DbContext` or `ITaskRepository`.
- **Frontend**: React 19 + TypeScript, built with Vite. No router and no state library: one `Workspace`
  component holds the signed-in state and switches views.
- **Outlook macro**: `integrations/outlook/TaskelOutlook.bas`, VBA that calls the same API with a personal
  API token, and `TaskelSendForm.txt`, the code of an optional UserForm that asks who gets the emails. VBA cannot
  import a form without its binary `.frx`, so the user creates an empty form and pastes the code; its controls
  are built at run time, and the macro opens it late bound (`VBA.UserForms.Add`), falling back to the old
  behaviour when it is missing. Both files stay ASCII: Romanian text is written as `\uXXXX` and decoded by `U()`.

## Running and testing

See *Running locally* in the README. In short: `docker compose up -d`, then `dotnet run --project
src/Taskel.Api` in `backend/` and `npm run dev` in `frontend/`. In Development the API migrates the
database and adds the [demo data](DEMO-ACCOUNTS.md) on an empty database.

- `cd backend && dotnet test`: integration tests against a real PostgreSQL database `taskel_test`, which
  they drop and recreate. Set `TASKEL_TEST_CONNECTION` to point elsewhere.
- `cd frontend && npm run lint && npm test && npm run build`: oxlint, the unit tests and the TypeScript build. The
  tests (Vitest, `*.test.ts` next to what they test) cover the logic in `src/lib` and `src/api`: what is sent to the
  server, what the user is told, how the lists and the thread are put together. `src/testing/tasks.ts` has sample tasks
  and a stand-in for the server. Components have no tests: check them in a browser. `npx vitest` runs them again on
  every change.
- CI (`.github/workflows/ci.yml`) runs both on every push and pull request.
- CI also checks for vulnerable packages: `dotnet list package --vulnerable` for NuGet, and
  `node scripts/audit.mjs` in `frontend/` for npm (fails on high or critical advisories). The script lists the
  temporary exceptions, for advisories with no fixed release that do not reach the served application, and says
  when one is no longer needed. Remove an exception as soon as a fix exists.

## Backend

### Layout (`backend/src/Taskel.Api`)

| Folder | What is in it |
|---|---|
| `Program.cs` | All wiring: options, services, authentication, rate limiting, CORS, migrations and demo data on startup |
| `Controllers/` | One controller per area. `CurrentUser` reads the caller's account and role from the database on each request |
| `Models/` | EF entities (`TaskItem`, `User`, `Group`, `Project`, `ProjectMilestone`, `TaskForward`, `TaskAttachment`, `ProjectFile`, …) and the request/response records next to them |
| `Data/` | `TaskelDbContext` (table and column mapping), `Migrations/`, and `DemoData` |
| `Services/` | `ITaskRepository` / `EfTaskRepository` (which tasks a user can reach), `EmailTaskFactory` (email → task), `TaskInbox` (read state and last activity for the inbox view), `ProjectReport` and `Spreadsheet` (the project report as Excel or CSV) |
| `Auth/` | The API token authentication handler; `SessionClaims` and `AccountStatus`, which decide whether a session is still valid (`User.SessionStamp`: a new value ends every session; `EndedSession`: one signed out of); `SignInGuard`, the limit on wrong passwords per account; `TokenLifetime`, how long tokens work, with the daily deletion of expired ones |
| `Audit/` | The audit log: `AuditEntry` (a row), `AuditTrail` (writes them, reached as `db.Audit`), `SettingsDiff` (which settings changed), `AuditText` (its words in Romanian), `AuditRetention` (how long it is kept) and `AuditCleaner` (deletes older entries daily) |
| `Backups/` | The daily copies: `BackupPlan` (when, and which are kept), `BackupFolder` (what is on disk), `PostgresTools` (runs `pg_dump` and `pg_restore`), `BackupService` (makes one, under a database lock) `BackupWorker` (when due or asked for), `DiskReader` (free space) and `BackupNotifier` (emails to administrators). The restore scripts are in `scripts/restore/`; `BackupTests` runs the Linux one. The list is read from the folder, not from the database, which a restore takes back in time |
| `Directory/` | Active Directory sign-in over LDAP and the mapping of directory accounts, roles and groups |
| `Keycloak/` | Keycloak sign-in: the OpenID Connect handler's setup and events, reading the tokens, linking accounts, the admin API client for the test and the import, the sign-out address |
| `Integrations/` | The integration settings an administrator saves (`IntegrationSettings`), what Active Directory and Keycloak accounts share (`ExternalAccounts`: roles and groups), and the public address of the interface |
| `Email/` | SMTP sending, `NotificationQueue` (notifications wait in the table `outgoing_emails`), `NotificationSender` (sends, retries and gives up on them) and `NotificationWorker`, which runs it, the reply (`ReplyComposer`) and notification (`TaskNotifier.Compose`) builders, `ProjectNotifier` (the project emails) with its weekly scheduler, `TokenNotifier` (tokens about to expire) with its hourly one, and `SoftMail`, the shared inline styles of their HTML |
| `Attachments/` | Storing files on disk, the size limit, download headers, and `PreviewType`: which files may be shown rather than downloaded, recognised from their first bytes |
| `Validation/` | Attributes shared by request records (`SafeText`, `StrictEmail`, `DueDateRange`) |

### A request, start to finish

Take `POST /api/tasks` (create a task):

1. **Authentication** (`Program.cs`). A policy scheme picks the cookie handler, or the API token handler when
   the request has `Authorization: Bearer …`. Both produce a principal whose `NameIdentifier` claim is the
   user id; `User.GetUserId()` reads it.
2. **Binding and validation**. The body binds to `CreateTaskRequest` (`Models/TaskItem.cs`). JSON options in
   `Program.cs` refuse unknown properties and numbers for enums. Data annotations and
   `IValidatableObject.Validate` run; any error becomes a `400` with a problem-details body before the action
   runs.
3. **The action** (`TasksController.Create`) resolves who the task goes to, saves it through
   `ITaskRepository`, and queues a notification email (`TaskNotifier`) when someone else receives it.
4. **The response** is a `TaskResponse`, which includes the caller's `access` to the task.

`TasksController` has the lists and what the creator does with a task (create, edit, assign, delete);
`TaskStepsController` has the steps of the work on it (forward, claim, release, reply, wait, resume, complete), at the
same `/api/tasks` addresses. What both need is in `TaskControllerBase`.

### Changes at the same moment

- `[Atomic]` on an action runs it in one transaction: all of its changes and notifications are kept, or none.
  `[Atomic(Task = "id")]` also makes it wait for any other action on that task, or on the tasks distributed together
  with it (`Data/TaskLocks.cs`). An action that changes several tasks calls `db.LockTasksAsync(ids)` before reading them.
- `TaskItem.Version` is PostgreSQL's `xmin`: a save of a task that changed since it was read throws, whatever path it
  came on, and `ChangedMeanwhileFilter` answers `409` with the type `changed-meanwhile`.
- `PriorityLevels` waits until nobody else is giving that person's tasks their levels, so it needs a transaction.
- Before something that cannot be undone, like the reply to a customer, `db.ReserveAsync(task)` keeps the task as it is
  until the transaction ends, also from bulk updates.
- `SaveChangesAsync` begins a transaction by itself when a save moves someone to another department.

### Who can do what with a task

This is the rule most features depend on, so it lives in two places only:

- `EfTaskRepository.VisibleIds(userId)` / `VisibleTo(userId)`: the tasks a user can reach at all. Their own,
  assigned to them, waiting on one of their groups, or passed on by them earlier. Anything else is a `404`,
  never a `403`, so the API does not reveal that a task exists. It is written as a `UNION` of four lookups,
  each served by an index, not as one `WHERE` with `OR` and `EXISTS`: with a million tasks the `OR` made
  PostgreSQL read the whole table (seconds per list), the union takes milliseconds.
- `TaskControllerBase.AccessOf(task, userId, groups)`: what they may do with a task they can reach.

| `TaskAccess` | Who | May |
|---|---|---|
| `Creator` | The person who made it | Everything: edit, complete, assign to anyone or any group, delete |
| `Assignee` | The person it is assigned to now | Edit, complete, forward, hand back to its group |
| `Group` | A member of the group it waits on | Read it and take it (`claim`) |
| `Viewer` | Someone who forwarded it earlier | Read it |

Managers read their department's tasks through `TeamController` and move them between people through
`ReassignmentController`. Both do their own department check (shared in `DepartmentController`; the queries they have
in common are in `Services/TeamTasks.cs`) and return the tasks as `Viewer`. Their own tasks follow the table above
like anyone else's.

**Delegated vs forwarded**, as the interface lists them:

- **Delegate** (delegated): `Creator` tasks given to someone else or to a group. The creator still owns them
  and keeps every right.
- **Direcționate** (forwarded): `Viewer` tasks, which the user received and passed on with
  `POST /api/tasks/{id}/forward`. They are no longer the user's; each step is kept as a `TaskForward` row and
  shown as the task's path.

**Leave.** `User.AwayFrom`/`AwayUntil`/`SubstituteId` hold one leave per person. `Services/Absences.cs` decides:
`OutcomeAsync` says who gets a task or why it stays, `RedirectAsync` moves it and adds a `TaskForward` with `OnLeave`
and `GivenById`. **Every new path that gives a task to a person must call `RedirectAsync`** after setting the assignee
and before saving, then pass the person it returns to `TaskNotifier.TaskReceivedAsync`, so that the email says why.
Returns (`ReturnAsync`, `SendBackAsync`) do not call it on purpose.
`Services/AbsenceEditor.cs` sets and ends a leave for both `AbsenceController` and a manager (`TeamController`), hands
tasks over, and builds the summary on return: the `OnLeave` steps since `User.AwaySetAt`, which is set with a new leave
and cleared when the summary is read. A handover is an `OnLeave` step whose `GivenById` is its sender
(`TaskForward.HandedOver`); the API returns `onLeave` and `handedOver` as two separate marks. `UserSummary.AwayUntil` carries the mark. The
Outlook macro's list has the sentence in a fifth field, as older macros read the address from the fourth. In the
interface, `components/Away.tsx` has the mark (`AwayMark`) and the warning (`AwayNotice`).

**Distributing.** `Services/Distributions.cs` holds the rules, called from `DistributionsController` and from
`TaskStepsController.Complete` and `TasksController.Update`/`Delete`: creating the copies, recording answers, sending back, closing open
copies, and `SyncAsync`, which keeps the distributed task on hold (reason starting with `WaitingPrefix`) while any
copy is open and opens it when none is. A reason written by hand is left alone. Completing a copy (by its
assignee: an answer; by its creator: a close) goes through `CopyCompletedAsync`. Whatever gives a copy to someone else,
`SaveChangesAsync` also names them in the reason the distributed task waits for (`RenameAsync`).

**The email reply.** `Email/ReplyComposer.cs` writes it, in text and HTML: the answer, then, only for a reply to a
colleague, the history (task fields, forwards and the conversation), then the original email (the task's
description) quoted. `TaskStepsController.SendCompletionReplyAsync` picks the files: every `WithAnswer` file for a
colleague, only those attached now for the email's sender, up to `MaxReplyAttachmentBytes`.
`SmtpEmailSender.BuildMessage` sends `multipart/alternative` with the files when there is HTML or a file. People's
text is always HTML-encoded.

**How the emails look.** The HTML of the reply and of the notification is in the Soft style of the interface,
built from `Email/SoftMail.cs`: colours, shadows, `Pill()`, `Logo()`, `Initials()`. Mail programs drop `<style>`
blocks and classes, so everything is a table with inline styles; Outlook for Windows ignores shadows and rounded
corners, and a thin border keeps cards and pills readable there. A reply to a colleague gets the
**Vezi în Taskel** link (`TaskNotifier.LinkTo`, from `PublicUrl`) and the history as cards with role labels; a reply
to the email's sender never mentions Taskel (a test checks it). The plain text versions are the classic `>` quotes.
To see a change, call `ReplyComposer.Compose` or `TaskNotifier.Compose` from a throwaway test, write the HTML to a
file and open it in a browser.

**The inbox.** `Services/TaskInbox.cs` computes, for each task a user can see, its last activity (creation, a
forward or return, completion or waiting by its holder, a message) and whether it is unread: marked unread by hand,
or with activity by someone else after the user last opened it (`task_reads.ReadAt`, or `users.InboxSince` when
never opened). `GetAll` and `Get` add it to each `TaskResponse` as `inbox`; `PUT` / `DELETE /api/tasks/{id}/read`
mark it read or unread, with an upsert.

**A task's department.** `TaskItem.Department` is the department of the person responsible for the task (assignee,
else creator). `Data/TaskDepartments.cs` sets it in `TaskelDbContext.SaveChangesAsync`, for every task added or
whose assignee, creator or completion changes, so no action has to remember it; a task completed before the save is
left alone. When a user's department changes from one to another, `Data/DepartmentMoves.cs` runs after the save:
the open tasks they hold get `ReassignFromId` (the **De realocat** list, partial index), every task they could reach
gets a row in `task_revocations` (subtracted with `EXCEPT` in `EfTaskRepository.VisibleIds`, and skipped by
`TaskNotifier`), and they leave app groups; `DepartmentMoveNotifier` emails the old department's managers. Before
each save, `DepartmentMoves.Prepare` takes a task given to someone, or completed, off the list, and a task given to
a person (or a group they are in) lifts their revocation. A first department, or a case-only change, is not a move:
the open tasks follow the person.

Open tasks the person created and someone else holds (assigned, in a group's pool, distributed copies) get
`OrphanedSince` and `OrphanedDepartment` (the department they left; null for the administrators), with a partial
index: the second list of **De realocat**. `WaitingTasksController.ChooseCreator` changes `UserId`, which clears both, adds a
`CreatorChanged` message and lifts the new creator's revocation. `Reassign` with `toGroup` keeps `GroupId` and clears
`AssigneeId`; given to a person, a task the leaver owned changes `UserId` too, and so do its distributed copies.
`Prepare` treats a new `UserId` as a hand-over (it lifts that person's revocation and clears `OrphanedSince`).

**Roles.** `User.Role` is what someone does in their department (user or manager) and `User.IsAdmin` whether they have
the administration, so one account can be both. `AuthOptions.IsAdmin` says it for an administrator, marked or named in
`Auth:AdminEmails`, and only `[AdminOnly]` controllers, under `/api/admin`, ask: `CurrentUser.GetAsync` returns the
work role alone, so in Taskel an administrator is a user or a manager like any other. Keep it so: a right only
administrators have belongs to a controller of theirs. `AdminGroupsController` and `AdminReassignmentController` inherit
the managers' controllers (`GroupsController`, `WaitingTasksController`) and act as `UserRole.Admin`, which is never
stored; `AdminProjectsController` has the list of projects and the change of lead. `AdminRightsTests` covers it. The API sends `role` and `isAdmin`, and refuses `"admin"` as a role. Active Directory and Keycloak
set the two apart (`ExternalAccounts.ApplyRoles`).

**Projects.** `Models/Project.cs`: `projects`, `project_members` (people), `project_groups` (groups, whose members
belong while they are in the group). `ProjectRoles.CanCreate` is the **Proiecte** role: `User.CanManageProjects`, or a
manager. `ProjectsController.Visible` is the one place that decides who sees a project
(lead, creator, member by name or through a group; managers by their department's people);
`CanManage` who changes it. `DepartmentMoves.LeaveAsync` removes the person from `project_members` and clears
`LeadId` where they led. These rules live in `Services/ProjectPeople`, which the tasks use too: `CannotJoinAsync` (a
task may go into the project), `CannotReceiveAsync` (a person or group may get its task), `TaskScopeAsync` (who lists
its tasks) and `ProjectsOf` (the projects a user is in, a union of three indexed lookups). `tasks.ProjectId` (partial
index) is checked in both task controllers, `DistributionsController` and `ReassignmentController`. `EfTaskRepository.VisibleTo`
(one task) adds the tasks of the user's projects; `VisibleIds` (the lists) does not, so a project's tasks of other
people appear only in its own list (`GET /api/projects/{id}/tasks`). In the frontend, `Workspace` merges that list
with the user's own tasks (kept up to date) for the `{ kind: 'project' }` view; `lib/projectPeople.useProject` loads a
project's people for the pickers (`TargetPicker people`).

**People leaving a project.** `Data/ProjectMoves`: `PeopleAsync` is the project's people now (by id), compared before
and after `ProjectsController.Update`; whoever is no longer in it goes through `LeaveAsync`, which marks the open
project tasks they hold `ReassignFromId` (so they appear in the department's **De realocat**, the same list as after a
move) and adds `task_revocations`. `ReassignmentController.WhyGone` words the history step: still in the task's department, the
person "a ieșit din proiectul …". `ProjectsController.Replace` moves the person's place and their open project tasks
(held, created, or waiting with `ReassignFromId`) to the new one in a single save, then revokes them from the old one.
It, `ReassignmentController.Reassign` and `ReassignmentController.ReassignHeld` call `TaskResponse.MarkTakenOver`, which sets `tasks.TakenOverFromId`,
`TakenOverAt` and `TakenOverHow` on the tasks whose holder changed; they are never cleared, so the mark
(`TaskResponse.TakenOver`, drawn by `lib/takeover.ts`, hidden when the task is back with that person) stays on done
tasks and in the report. Queries that answer with tasks include `TakenOverFrom`.

**A manager's reassignment** (`ReassignmentController.ReassignHeld`) moves tasks somebody still holds, so it changes only
`AssigneeId`: no revocations, no new creator. The tasks are saved one by one in a transaction, because
`PriorityLevels` reads the levels of the day from the database, and tasks of several people may share one.
`ReassignNotifier` writes one email per person; a single received task keeps the detailed one of `TaskNotifier`.

**Workload by project.** `TeamController.GetProjects` loads the projects the department's people are in (plus the
caller's own), then their tasks in one query, and computes the figures in memory: a project's people and creator
get the whole project, a manager otherwise their department's tasks (`ProjectWorkload.Department`).
`Services/ProjectRisks.Assess` is the risk rule, a pure function covered by a theory test; keep the manual's wording
in step with it. `projectId` on `Get` and `GetCalendar` filters through `InProject`. In the frontend, `Team` loads
the projects once per department for the **Proiecte** tab (`TeamProjects`) and the project filter.

**Milestones.** `project_milestones` (cascade with the project); `tasks.MilestoneId` (partial index, `SET NULL` when the
milestone goes). `TasksController.CheckMilestoneAsync` keeps a task's milestone inside its project; `SetProject` takes
both and also sets the milestone of a distributed task's copies. `MilestoneProgress.From` decides the state and
`MilestoneProgress.Ordered` the order, used by `ProjectsController.MilestonesAsync` (the project page) and
`TeamController.GetProjects`. In the frontend the milestones come with the project (`useProject`), so the task form
offers them once a project is chosen.

**Board and report.** `ProjectBoard` draws a project's tasks (the list's own, already filtered by the search) in the
team board's `.board-*` styles, by state or by milestone; `Workspace` switches to it with the third view-mode button,
only in a project's view. `TasksController.ExportProject` reads the tasks through `ProjectPeople.TaskScopeAsync` like
the list, then `ProjectReport` turns them into sheets and `Spreadsheet` into an `.xlsx` (a zip of SpreadsheetML parts,
inline strings only, numbers where a sheet asks for them) or a CSV.

**Project files.** `project_files` (cascade with the project; `UploadedById` set null). The endpoints live in
`AttachmentsController` next to the task ones and share its streamed upload (`ReceiveAsync`); `ProjectAccessAsync`
decides reading (`ProjectPeople.TaskScopeAsync`), adding and removing. `TaskAttachment` and `ProjectFile` both implement
`IStoredFile`, which is all `AttachmentDownload` needs. `ProjectsController.Delete` removes the files from disk after the
rows. In the frontend `ProjectFiles` is a section of the project page; `uploadFile` in `api/attachments.ts` is the one
XMLHttpRequest upload with progress.

**Sending notifications.** A notifier writes a `Notice` (who, the message, the task or project it is about) with
`NotificationQueue.AddAsync`, after the action is saved, in the context's transaction if it has one. Give the task or
project: `NotificationSender` drops the email if the person can no longer open it. A warning about a token carries its id
and is dropped once the token is extended, which clears `ApiToken.WarnedDays`, or revoked. A row is leased while it is sent, so
several servers can share the table. `EmailFailure` tells a problem of the server from one of the message: three
server failures in a row pause the queue (`ServerPause`) for 1, 5, then 15 minutes. Tests that need another time call
`SendNextAsync` with it, on a factory without the worker (`EmailQueueTests`). `StatusAsync` is what administrators see
(`OutgoingEmailsState`, `ServerState`, and `lib/serverProblems.ts` for the count in the menu): `BlockedByServer` separates a mail server that does not work,
which warns them, from one bad address, which does not.

**Project emails.** `Email/ProjectNotifier` composes both emails in the Soft card (`Frame`). `JoinedAsync` gets the ids
that are new in the project (`ProjectMoves.PeopleAsync` before and after, in `ProjectsController` Create, Update and
Replace). `SendWeeklyAsync(utcNow)` is driven by `ProjectDigestScheduler` and takes the time as an argument, so tests
call it directly; `WeekStart` is Monday 08:00 in Europe/Bucharest. The frontend opens `?project=<id>` like `?task=`
(`projectFromLink` in `Workspace`), reading the project's name afterwards.

**Leaving.** `User.LeftAt` marks someone who left (`AdminController.Leave`, then `DepartmentMoves.LeaveAsync`, which
shares the move's steps, leaves every group and deletes the API tokens). Sign-in checks it (local, AD, Keycloak);
open sessions and API tokens go through `Auth/AccountStatus` on every request (cookie `OnValidatePrincipal`, the
token handler), which keeps each answer 30 seconds and is cleared by the admin actions. `UserSummary.From` appends
"(plecat)"; people search, team members, group candidates and new assignments leave them out. Waiting tasks of
people without a department have `Department` null: administrators list them with `GET /api/admin/reassign`, without `department`. `SaveChanges` (synchronous) refuses to save tasks or users, since the lookup is async.
`TeamController` filters by it (`HeldIn`), comparing with `Like.Lower` on both sides so PostgreSQL uses the
`lower("Department")` partial indexes (one for open tasks, one for completed tasks newest first, created in the
`AddTaskDepartment` migration, which also fills the column from each responsible person's department).

**Listing fast.** `GetAllAsync` returns the open tasks and those completed since `TasksController.RecentDays`
(30) ago; `GetArchiveAsync` pages the older completed ones (`ArchivePageSize`, 50, newest first, optional `ILIKE`
search with `EscapeLike`). Both first select the ids, then call `DetailsOfAsync(ids)`, which loads the tasks with
their people and groups and then forwards, attachments and copies in separate queries by `= ANY(ids)`. Do not add
collection `Include`s to these lists: EF splits them into queries joined back to the visibility union, and
PostgreSQL then scans the tasks table for each. The archive cursor is inclusive (a few ticks added, because
PostgreSQL keeps microseconds and .NET ticks); the client drops the duplicate by id. In the interface,
`Workspace` keeps the loaded archive apart and works on `tasks ∪ archive`; opening an archived task moves it
into `tasks`, and a link to a task in neither is loaded with `tasksApi.get`.

**Returns.** A forward made with `returnToMe` has `ReturnPending`. `TaskItem.PendingReturn()` is the latest such
step not yet answered; when the assignee completes, `TaskStepsController.Complete` hands the task back to that step's
sender instead (`ReturnAsync`): it adds a step with `IsReturn` and the message as its note, clears the pending
flag and notifies with `TaskNotificationReason.Returned`. Nested forwards unwind one step per completion.

**Who a completion reply goes to**: `TaskItem.ReplyAddressFor(access)`: the email's sender when the creator
completes, the creator's own address otherwise (an assignee's answer goes to whoever brought the email in).
`TaskResponse` carries it as `replyTo`, and `returnsTo` when completing sends the task back instead.

### Data model

- `users`: local and directory accounts. Local accounts have a password hash; directory accounts have a
  `DirectoryId` (the objectGUID) and no password.
- `tasks`: `UserId` is the creator and never changes. `IsCompleted`, and `WaitingReason` / `WaitingSince`
  while on hold, give the task's state (`TaskItem.State`). `AssigneeId` and `GroupId` say who has it: neither (the
  creator), a user, a group (waiting to be taken), or both (taken from a group, and can be handed back).
- `groups`, `group_members`: application groups, and Active Directory groups recorded at sign-in.
- `task_forwards`: each time a task was passed on (`ReturnPending` when its sender wants it back), and each
  return (`IsReturn`, with the resolution as the note).
- `tasks.ParentTaskId`: for a distributed copy, the task it came from (set to null if that task is deleted).
- `task_messages`: a task's conversation. Distribution messages live on the distributed task (`TaskId`), with the
  copy they concern in `RelatedTaskId`; a copy's conversation is the messages where `RelatedTaskId` is the copy.
- `task_attachments`: file metadata; the content is on disk under a generated name. Copies list the same stored
  files as the task they came from: delete a file from disk only when no row names it (`IsFileSharedAsync`).
  `WithAnswer` marks files sent with an answer; `AnswerMessageId` links those that came with a copy's answer to
  that message, on the copy and on the distributor's task.
- `projects`, `project_members`, `project_groups`, `project_milestones`, `project_files`: projects, their people,
  groups, milestones and shared documents (see **Projects** above). `tasks.ProjectId` and `tasks.MilestoneId` link a
  task to them.
- `api_tokens`: hashed personal tokens for the Outlook macro and other clients.
- `app_settings`: single values an administrator changes from the interface (the attachment size limit).
- `integration_settings`: one row per integration (`email`, `directory`, `keycloak`) saved in **Setări sistem**:
  the settings as JSON, and the secret apart, encrypted with Data Protection.
- `audit_log`: who did what (`AuditEntry`). No foreign keys: names are copied, so an entry outlives the account.
- `data_protection_keys`: the Data Protection key ring (session cookies, those secrets).
- `task_reads`: per user and task (`UserId`, `TaskId`), when the user last opened it (`ReadAt`) and whether they
  marked it unread (`MarkedUnread`). `users.InboxSince` is when the inbox starts counting for an account, so old
  tasks are not all unread on the first visit.
- `users.KeycloakSubject`: Keycloak's id for the account (`sub`). An account is local, directory
  (`DirectoryId`) or Keycloak, never two at once; `User.IsExternal` tells the last two from a local one.

### Integration settings

The mail server, Active Directory and Keycloak are configured in `appsettings` / environment variables, and an
administrator can replace that configuration from the interface. `Integrations/IntegrationSettings` holds the
result in memory, because the sign-in handlers read it synchronously:

- `IntegrationDefaults` wraps the configured options; `IntegrationSettings.Smtp`, `.Notifications`,
  `.Directory` and `.Keycloak` are what is in effect (saved row, else configuration).
- Saving goes through `SaveEmailAsync` / `SaveDirectoryAsync` / `SaveKeycloakAsync`, which reload at once.
  `IntegrationSettingsRefresher` reloads every minute for the other servers. Whoever needs a value reads it
  from `IntegrationSettings` at the moment of use, never from `IOptions<…>`.
- A secret in a request means: null keeps the one in effect, empty drops the saved one, anything else replaces
  it (`ResolveSecret`). Responses never contain secrets, only whether one is saved or configured.
- The Keycloak OpenID Connect handler caches its options. `KeycloakOidcSetup` builds them from the current
  settings, and `ReloadAsync` drops the cache when the Keycloak settings change.

**The directory sync.** `Directory/DirectorySync` reads every account through `IDirectorySource` (the LDAP
implementation binds with `SyncUsername` and pages with `SimplePagedResultsControl`), plans the moves and
departures, checks the safety limit (`DirectorySync.Limit`), then applies: field changes in one save (so the
moves run through `DepartmentMoves` as at sign-in), group memberships in one save, departures through
`Auth/AccountLifecycle` (shared with the admin's **Marchează plecat**; `User.LeftByDirectory` marks those the
sync may bring back). Each run is a `directory_sync_runs` row. `DirectorySyncScheduler` checks every minute
whether a run is due; `pg_try_advisory_lock` keeps runs from overlapping.

The admin endpoints are three small controllers (`EmailSettingsController`, `DirectorySettingsController`,
`KeycloakSettingsController`) on `IntegrationSettingsControllerBase`, which carries the route prefix, the
`[AdminOnly]` filter and the status every response includes.

### Keycloak sign-in, step by step

1. The button links to `GET /api/auth/keycloak/login`, which challenges the `Keycloak` scheme.
2. `KeycloakOidcEvents.RedirectToIdentityProvider` sets the callback from the public address and sends the
   browser to Keycloak (code flow, PKCE, `response_mode=query`).
3. Back on `/api/auth/keycloak/callback`, the handler redeems the code and validates the ID token.
   `TokenValidated` reads the account (`KeycloakClaims.Read`: ID token claims, roles from the access token),
   lets `KeycloakAccounts.SignInAsync` create or link it, then replaces the principal with Taskel's own (user id,
   email, `taskel:provider=Keycloak`) and keeps the ID token in the cookie's properties.
4. The cookie handler signs in; the browser goes to the interface. A refusal redirects to
   `/?loginError=<code>`, which `AuthForm` turns into a Romanian sentence.
5. `POST /api/auth/logout` on such a session answers with Keycloak's end-session address (`KeycloakLogout`),
   and the frontend goes there.

Tests drive this whole flow against `FakeKeycloak`, an `HttpMessageHandler` that serves discovery, signing keys,
the token endpoint and the admin user list (`IntegrationSettingsTests`, on a database of their own).

### Adding a migration

```bash
cd backend
dotnet tool restore
dotnet ef migrations add <Name> --project src/Taskel.Api -o Data/Migrations
```

Check the generated `Up` method, especially default values for new non-nullable columns on tables that already
have rows. The API applies migrations at startup in Development; elsewhere, set
`Database:MigrateOnStartup=true` or apply them as part of deployment.
`/api/health` answers 503 with `"problem":"migrations"` while they are not applied (`DatabaseHealth`).

### Recording something in the audit log

Entries are saved by the same `SaveChangesAsync` as the change they record, so both are kept or neither.

- **Accounts, API tokens, groups, projects and deleted tasks** need nothing: `AuditTrail.PrepareAsync` finds their changes in every save. A new field of
  `User` that matters (not a personal preference) gets a `Compare` line in `AuditTrail.OfAccount`. Do not change them
  with `ExecuteUpdate` / `ExecuteDelete`, which it cannot see (a token's `LastUsedAt` is not recorded on purpose); where a bulk write is needed, record it in the same
  transaction, as `DepartmentMoves.RecordedAsync` does.
- **Files** are recorded with `AuditTrail.AddFile`; every download goes through `AttachmentDownload.SendAsync`, which does it.
- **Integration settings** need nothing for a new property. A new *secret* must be added to `SettingsDiff.Secrets` and
  saved apart, like the others.
- **Anything else**: add a constant to `AuditActions` and call `db.Audit.Add(...)` before the save.
- **Words**: `AuditText` names every action, reason and field in Romanian, for both the Jurnal page and its export (the
  API sends the words, so the frontend keeps no list). `AuditPageTests` fails for an action or a setting without one.
- Code that brings accounts in step with a provider sets `db.Audit.Following`, so the changes are the system's.
- Never pass a secret, text a person typed in a sign-in form, or the text of a task or message. `AuditTests` signs in,
  saves every kind of settings and creates tokens, then looks for the secrets in the whole table.

### Adding an endpoint

1. Add the request and response records next to the entity in `Models/`, with validation attributes on the
   constructor parameters (`[property: …]` does not validate records). Use `SafeText` on free text.
2. Add the action to the controller of that area. Load tasks through `ITaskRepository.GetAsync` so the
   visibility rule applies, then check `AccessOf` for what the action needs. When it changes a task, mark it
   `[Atomic(Task = "id")]`.
3. Return `Problem(statusCode: …, title: …)` for refusals; the frontend shows `title`.
4. Add integration tests in `backend/tests/Taskel.Api.Tests`. Use `factory.CreateUserAsync()` for a signed-in
   client and the `ApiJson` helpers (`PostApiAsync`, `GetApiAsync`, …) so enums travel as strings. Join the
   shared collection with `[Collection(ApiCollection.Name)]`: all those tests share one API and one database,
   so make every test create its own users and data.
5. Document the route in the README's API table.

### Tests

- `TaskelApiFactory` starts the API in memory against `taskel_test`, with Active Directory replaced by
  `FakeDirectory` and SMTP by `FakeEmailSender`, and attachments in a temporary folder.
- `RealDirectoryTests` run only when `TASKEL_TEST_AD_HOST` names a real directory (they were written against a
  Samba AD domain controller); the sync's need `TASKEL_TEST_AD_SYNC_USER` / `TASKEL_TEST_AD_SYNC_PASSWORD`.
- `DirectorySyncTests` use a database of their own, `taskel_test_sync`, since a run looks at every directory
  account; `FakeDirectory` also plays the directory the sync reads (`Remove`, `SetState`, `Empty`).
- `DemoDataTests` use a database of their own, `taskel_test_demo`, so the seeded accounts do not mix with the
  other tests.

## Frontend

### Layout (`frontend/src`)

| Path | What is in it |
|---|---|
| `main.tsx`, `App.tsx` | Entry point; `App` checks the session and shows the sign-in screen or `Workspace` |
| `api/` | One module per API area. `client.ts` has `request()`, which sends the cookie and turns errors into `ApiError` with the server's message. Types here mirror the backend's responses |
| `components/Workspace.tsx` | The signed-in app: loads tasks, people, groups and settings, holds the current view, and owns every change to the task list |
| `components/` | Screens and pieces: `TaskRow`, `TaskForm`, `NewTaskDialog`, `TargetPicker`, `Team`, `Groups`, `Projects` (the list, a project's page and form), `ProjectBoard`, `ProjectFiles`, … |
| `components/ui/` | Shared building blocks: `Button`, `Banner`, `Panel`, `DataTable`, `EmptyState`, skeletons |
| `components/PageView.tsx` | The views that are pages rather than task lists: Concediu, Integrări, Echipă, Grupuri, Proiecte |
| `admin/` | **Administrare**, for administrators: a page of its own (`admin.html`, set up in `vite.config.ts`) with its own menu, `AdminWorkspace`, and the sections Stare, Utilizatori, Grupuri, Proiecte, De realocat, Setări sistem and Jurnal, named in the address after `#`. It shares the session (`lib/useSession.ts`), `components/ui` and the styles with Taskel; Grupuri and De realocat are Taskel's own `Groups` and `TeamReassign`, with the administrators' API (`allGroupsApi`, `adminReassignApi`). `lib/adminLinks.ts` has its address and sends older links there; `lib/serverProblems.ts` says what needs an administrator, which Taskel's menu counts next to the link |
| `admin/settings/` | **Setări sistem**: one panel per integration, the shared fields (`SettingsFields`) and the form hook (`useSettingsForm`) |
| `lib/taskActions.ts` | Every change to a task from the workspace: the API call, the list update and the Romanian refusal |
| `lib/settingsValidation.ts` | Checks for the settings forms (server names, addresses, identifiers) |
| `lib/taskViews.ts` | Which tasks each view lists, their grouping, titles and empty messages |
| `lib/sidebarLists.ts` | Which projects and tags the sidebar lists (the busiest 6 projects or 8 tags, all, or those matching the search) and whether each section is folded; `Sidebar.tsx`'s `NavSection` draws both |
| `components/InboxView.tsx` | The inbox mode of a list: filters, the overdue section, rows and keyboard shortcuts |
| `lib/inbox.ts` | The inbox's rules: the remembered view mode, unread, last activity, filters, sorting, snippet and sender |
| `lib/validation.ts` | Form checks that mirror the API's rules, with Romanian messages |
| `lib/theme.ts` | The theme list and how a theme is applied and remembered |
| `index.css` | All styles: tokens first, then components, then the themes |
| `theme-soft.css` | The Soft and Soft Noapte themes: their tokens and the `[data-soft]` rules (raised and inset surfaces, pills) |
| `outlook/` | The Outlook add-in's pane, a second page (`outlook.html`, set up in `vite.config.ts`): `office.ts` reads the open email through Office.js (typed by hand), `api.ts` calls the API with the user's API token, `OutlookPane.tsx` is the interface and `outlook.css` its own styles. It shares only `Icon` with the application |

### State and data flow

`Workspace` loads everything once, then keeps `tasks` in state. Every change goes through a function in
`lib/taskActions.ts` (`addTask`, `claimTask`, and the `taskActions(context, task)` given to the dialog) that calls
the API and replaces the changed task with the server's answer; the `context` carries the workspace's setters. Views are computed from `tasks` with `lib/taskViews.ts`; nothing else caches tasks. An edit
sends the `version` the task had when its form was opened; refused because someone else changed the task, the task is
read again and what was typed stays in the form. The list reloads
when the window regains focus, to pick up tasks added from Outlook.

Which list a task appears in follows its `access`:

- *Own work* (Toate task-urile, Azi, …): `access === 'assignee'`, or `creator` with nobody else on it.
- **Delegate**: `creator`, given to someone else or to a group.
- **De preluat**: `group`.
- **Direcționate**: `viewer`.

### Lists and the task dialog

A list renders each task as a `TaskRow`: a state mark (`StateMark`), the title and a line of facts. The title is
a button whose `::after` covers the row, so the whole row opens the task while staying one keyboard stop.

Opening a task sets `openId` in `Workspace`, which renders `TaskDetail` for the task with that id, looked up in
`tasks` on every render so the dialog always shows the latest version. `TaskDetail` gets a `TaskActions` object
from `taskActions(context, task)`: each action calls the API, replaces the task in `tasks` with the answer and
resolves to a Romanian error message or null. Without `actions` the dialog is read only, which is how forwarded
tasks and a manager's view of their people's tasks are shown.

The dialog is a mail thread. `buildThread` (`lib/thread.ts`) turns the task and its conversation
(`GET /api/tasks/{id}/conversation`) into messages and events, oldest first; `TaskThread` draws them, folding older
messages (`foldedKeys`). `ReplyBox` writes the answer at the end: `replyTargets` (`lib/replyTargets.ts`) says who it
goes to, and its split button completes the task (`complete`) or only sends (`POST /api/tasks/{id}/reply`), or
writes a message (`POST /api/tasks/{id}/messages`). The toolbar holds Răspunde, Distribuie, Direcționează and
Pune în așteptare (`WaitForm`, the reason required). The server's rule for states is in `TaskItem.State` and the
`wait`, `resume`, `complete` and `reply` actions of `TaskStepsController`.

**List or inbox.** The header's **Listă / Inbox** switch sets `viewMode` in `Workspace`, remembered in
`localStorage` (`taskel.taskView`). In inbox mode `InboxView` renders the same tasks newest activity first, overdue
ones first under **Întârziate**, with the filters Toate, Întârziate, Necitite and De răspuns (`matchesFilter` in
`lib/inbox.ts`). On wide screens (`(min-width: 1101px)`) the chosen task opens beside the list as `TaskDetail` with
`inline`; narrower, it opens as the usual dialog. Opening a task marks it read (`markRead`) and passes `newSince`, the
previous read time, so `TaskThread` draws the **Nou de la ultima vizită** line. Tasks from an email are marked in
both modes (`emailOrigin`): an envelope avatar and an Email chip in the inbox, a blue stripe and chip in the list.

### Adding a task, in the interface

The **Task nou** button in the header opens `NewTaskDialog`, a native `<dialog>` around `TaskForm`. On submit,
`addTask` creates the task, then uploads the picked files one by one. The same `TaskForm` edits a task from its
dialog (the pencil button).

Who a task goes to is chosen with `TargetPicker`: a search box (an ARIA combobox). People are searched on the server as
the user types (`lib/people.ts`: `GET /api/users?search=`, after a short pause; a search whose shorter prefix already
returned fewer than 20 people is filtered from that answer instead). Groups come from `GET /api/groups` and are
matched in the browser. Case and diacritics do not matter. It lists nothing until something is typed and shows at
most eight matches. `lib/people.ts` also keeps every person seen (search results, the people on loaded tasks), so a
chosen id can be named; `Workspace` adds the people of its tasks. The Outlook pane searches the same way.

On the server, `users."SearchText"` is a stored generated column: the name, `chr(1)` and the email, lower-cased
and with diacritics replaced (`Like.Accented` / `Like.Plain`). `UsersController` matches it with `LIKE '%text%'`,
so a search over 10,000 accounts takes a few milliseconds without computing anything per row. Its value is a user id, a group id with the
`group:` prefix, or empty for "Eu".

### Styles and themes

`index.css` defines every colour, size and space as a custom property on `:root`; components use only those
tokens. A theme is one more set of the same tokens:

- `:root[data-theme='dark']` (and the system dark setting when no theme is chosen),
- `:root[data-theme='frost']` and `:root[data-theme='amber']`, the glass themes. Their shared structure
  (translucent surfaces, blur, background shapes) is in the rules keyed on `[data-glass]`, which read their
  colours from tokens such as `--glass`, `--glass-field` and `--blob-1`.
- `:root[data-theme='soft']` (the default, `DEFAULT_THEME`) and `:root[data-theme='soft-dark']`, in
  `theme-soft.css`. One material with raised and inset surfaces: the rules keyed on `[data-soft]` use the
  `--neu-raised*` and `--neu-inset*` shadows, the `--neu-radius-*` corners, `--neu-pill` and `--coral`.

`--menu-bg` and `--menu-shadow` colour everything that pops up: the native options of a `<select>`, the
search suggestions, the split-button menus, autofilled fields. `--dialog-shadow` and `--dialog-backdrop` lift
every modal dialog and dim the page behind it. `--on-danger` is the ink on a solid danger fill (the late chips,
the late counts); it defaults to the page colour, the far end of every theme. `--amber-mark` is the solid amber
of Amber Glass marks (the active rail, the selected tab, checkboxes). `color-scheme` is set per theme so date
pickers and scrollbars follow light or dark.

Text must keep WCAG AA contrast in every theme: 4.5:1 for normal text (secondary text and chips included) and
3:1 for large text, measured on the surface it sits on. Show a weaker element with the secondary colour
(`--muted`), not with `opacity`, which takes the text below the line.

To add a theme: add its id and label to `THEMES` in `lib/theme.ts` (and to `GLASS_THEMES` or `SOFT_THEMES` if
it shares one of those structures), add it to the list in the inline script in `index.html`, and define its
tokens in `index.css`. Check it on the dashboard, a task list and the inbox (with a task open beside it), the
new-task dialog with the search open, the team calendar and the users screen, and on a phone.

### Conventions

- Text in the interface is Romanian; code, comments, API messages and documentation are English.
- On the server, today is `Absences.Today()`, the day in Romania: in UTC it is still yesterday for the first hours
  after midnight.
- Forms use `noValidate` and check with `lib/validation.ts` (or `lib/settingsValidation.ts`), so the messages are
  in Romanian; the API checks again.
- Status messages use `<output>`, errors `role="alert"`; groups of buttons a `<fieldset>` with a hidden legend.
- Keep functions small enough for SonarQube's cognitive complexity limit (15): pull pure helpers out of
  components, prefer `if`/`switch` in a helper to nested ternaries, and split long JSX into components.
- Anything clickable is a `<button>` or a link, with a visible label or an `aria-label`. Keyboard focus is
  always visible.
- No new runtime dependency without a reason that outweighs its weight; the app has three (React, React DOM,
  the Inter font).

## Outlook add-in

The pane (`frontend/src/outlook`) is built with the interface and served next to it, so it calls `/api` on its own
origin. It authenticates with an API token kept in `localStorage`, never the session cookie: in Outlook on the web
the pane is a cross-site frame, where the `SameSite=Lax` cookie is not sent. The manifest is generated by
`Integrations/OutlookManifest.cs` for the public address; raise `OutlookManifest.Version` when it changes, and
keep `AddInId`, or Outlook sees a different add-in. Icons are in `frontend/public/outlook`.

Office.js is not available outside Outlook. To check the pane in a browser, serve a stand-in for
`https://appsforoffice.microsoft.com/lib/1/hosted/office.js` that defines `window.Office` with `onReady`,
`context.mailbox.item` (subject, from, body.getAsync, attachments, getAttachmentContentAsync,
getAllInternetHeadersAsync) and `addHandlerAsync`; with Playwright, `context.route` does this. Outside Outlook the
page says what it is and stops.

## Outlook macro

`integrations/outlook/TaskelOutlook.bas` is plain ASCII with CRLF line endings, because the VBA editor imports
`.bas` files in the system code page (`.gitattributes` keeps git from changing the endings). It posts each
selected email to `POST /api/tasks/from-email`, then uploads its attachments to
`POST /api/tasks/{id}/attachments`. It cannot be run in CI; test changes in classic Outlook for Windows.
