using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Taskel.Api.Audit;
using Taskel.Api.Email;
using Taskel.Api.Integrations;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Data;

public class TaskelDbContext(DbContextOptions<TaskelDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<User> Users => Set<User>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<EndedSession> EndedSessions => Set<EndedSession>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    public DbSet<ProjectGroup> ProjectGroups => Set<ProjectGroup>();
    public DbSet<ProjectMilestone> ProjectMilestones => Set<ProjectMilestone>();
    public DbSet<TaskForward> TaskForwards => Set<TaskForward>();
    public DbSet<TaskMessage> TaskMessages => Set<TaskMessage>();
    public DbSet<TaskRead> TaskReads => Set<TaskRead>();
    public DbSet<TaskRevocation> TaskRevocations => Set<TaskRevocation>();
    public DbSet<TaskAttachment> Attachments => Set<TaskAttachment>();
    public DbSet<ProjectFile> ProjectFiles => Set<ProjectFile>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<IntegrationSetting> IntegrationSettings => Set<IntegrationSetting>();
    public DbSet<DirectorySyncRun> DirectorySyncRuns => Set<DirectorySyncRun>();
    /// <summary>The audit log. Written through <see cref="Audit"/>; its rows are never changed.</summary>
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    /// <summary>Notifications waiting to be sent. Written through <see cref="NotificationQueue"/>.</summary>
    public DbSet<OutgoingEmail> OutgoingEmails => Set<OutgoingEmail>();
    /// <summary>The keys that protect sign-in cookies and the stored integration secrets (ASP.NET Core Data Protection).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Records in the audit log, with the next save.</summary>
    public AuditTrail Audit => field ??= new AuditTrail(this, ApplicationServices);

    // Only Data Protection saves synchronously (its keys); tasks and users always go through SaveChangesAsync.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        if (TaskDepartments.HasWork(this))
            throw new NotSupportedException("Save tasks and users with SaveChangesAsync: their departments are looked up first.");
        if (Audit.HasWork())
            throw new NotSupportedException("Save what the audit log records with SaveChangesAsync.");
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var moved = await TaskDepartments.StampAsync(this, cancellationToken);
        var given = DepartmentMoves.Prepare(this);
        var renamed = Distributions.WithCopiesChangingHands(this);
        var recorded = await Audit.PrepareAsync(cancellationToken);
        int saved;
        // These are more than one save: all of it is kept, or none.
        await using var transaction = (given.Count > 0 || moved.Count > 0 || renamed.Count > 0) && Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch
        {
            Audit.Drop(recorded);
            throw;
        }
        if (renamed.Count > 0)
        {
            await Distributions.RenameAsync(this, renamed, cancellationToken);
            await SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        if (given.Count > 0) await DepartmentMoves.RestoreAsync(this, given, cancellationToken);
        List<DepartmentMove> moves = moved.Count > 0 ? await DepartmentMoves.ApplyAsync(this, moved, cancellationToken) : [];
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        if (moves.Count > 0)
        {
            if (ApplicationServices?.GetService(typeof(DepartmentMoveNotifier)) is DepartmentMoveNotifier notifier)
                await notifier.MovedAsync(this, moves, cancellationToken);
        }
        return saved;
    }

    /// <summary>The application's services, when the context comes from them (not in tools such as migrations).</summary>
    private IServiceProvider? ApplicationServices =>
        this.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDbFunction(typeof(Like).GetMethod(nameof(Like.Lower))!).HasName("lower").IsBuiltIn();

        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("users");
            user.HasKey(u => u.Id);
            user.Property(u => u.Email).HasMaxLength(254).IsRequired();
            user.Property(u => u.PasswordHash).IsRequired();
            user.HasIndex(u => u.Email).IsUnique();
            user.Property(u => u.DisplayName).HasMaxLength(256);
            // Name, then a separator nobody types, then the email: a search cannot match across the two, and a
            // name that starts with the text is found with "LIKE 'text%'".
            user.Property(u => u.SearchText).HasComputedColumnSql(
                $"lower(translate(coalesce(\"DisplayName\", \"Email\") || chr(1) || \"Email\", '{Like.Accented}', '{Like.Plain}'))",
                stored: true);
            user.Property(u => u.DirectoryId).HasMaxLength(64);
            user.HasIndex(u => u.DirectoryId).IsUnique();
            user.Property(u => u.KeycloakSubject).HasMaxLength(255);
            user.HasIndex(u => u.KeycloakSubject).IsUnique();
            user.Ignore(u => u.IsExternal);
            user.Property(u => u.Department).HasMaxLength(User.MaxDepartmentLength);
            user.HasIndex(u => u.Department);
            user.Property(u => u.DashboardWidgets).HasColumnType("text[]");
            user.Property(u => u.ShowDueAlert).HasDefaultValue(true);
            user.Property(u => u.EmailNotifications).HasDefaultValue(true);
            user.Property(u => u.InboxSince).HasDefaultValueSql("now()");
            user.HasOne(u => u.Substitute).WithMany().HasForeignKey(u => u.SubstituteId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Group>(group =>
        {
            group.ToTable("groups");
            group.HasKey(g => g.Id);
            group.Property(g => g.Name).HasMaxLength(Group.MaxNameLength).IsRequired();
            group.Property(g => g.DirectoryDn).HasMaxLength(1024);
            group.HasIndex(g => g.DirectoryDn).IsUnique();
            group.HasOne<User>().WithMany().HasForeignKey(g => g.CreatedById).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Project>(project =>
        {
            project.ToTable("projects");
            project.HasKey(p => p.Id);
            project.Property(p => p.Name).HasMaxLength(Project.MaxNameLength).IsRequired();
            project.Property(p => p.Description).HasMaxLength(Project.MaxDescriptionLength);
            project.HasIndex(p => p.Status);
            project.HasOne(p => p.Lead).WithMany().HasForeignKey(p => p.LeadId).OnDelete(DeleteBehavior.SetNull);
            project.HasOne(p => p.CreatedBy).WithMany().HasForeignKey(p => p.CreatedById).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ProjectMilestone>(milestone =>
        {
            milestone.ToTable("project_milestones");
            milestone.HasKey(m => m.Id);
            milestone.Property(m => m.Name).HasMaxLength(ProjectMilestone.MaxNameLength).IsRequired();
            milestone.HasIndex(m => m.ProjectId);
            milestone.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectFile>(file =>
        {
            file.ToTable("project_files");
            file.HasKey(f => f.Id);
            file.Property(f => f.Id).ValueGeneratedNever();
            file.Property(f => f.FileName).HasMaxLength(255).IsRequired();
            file.Property(f => f.ContentType).HasMaxLength(100).IsRequired();
            file.Property(f => f.StoredName).HasMaxLength(32).IsRequired();
            file.HasIndex(f => f.ProjectId);
            file.HasOne<Project>().WithMany().HasForeignKey(f => f.ProjectId).OnDelete(DeleteBehavior.Cascade);
            file.HasOne(f => f.UploadedBy).WithMany().HasForeignKey(f => f.UploadedById).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ProjectMember>(member =>
        {
            member.ToTable("project_members");
            member.HasKey(m => new { m.ProjectId, m.UserId });
            member.HasIndex(m => m.UserId);
            member.HasOne<Project>().WithMany(p => p.Members).HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);
            member.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectGroup>(group =>
        {
            group.ToTable("project_groups");
            group.HasKey(g => new { g.ProjectId, g.GroupId });
            group.HasIndex(g => g.GroupId);
            group.HasOne<Project>().WithMany(p => p.Groups).HasForeignKey(g => g.ProjectId).OnDelete(DeleteBehavior.Cascade);
            group.HasOne(g => g.Group).WithMany().HasForeignKey(g => g.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GroupMember>(member =>
        {
            member.ToTable("group_members");
            member.HasKey(m => new { m.GroupId, m.UserId });
            member.HasOne<Group>().WithMany(g => g.Members).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
            member.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
            member.HasIndex(m => m.UserId);
        });

        modelBuilder.Entity<TaskForward>(forward =>
        {
            forward.ToTable("task_forwards");
            forward.HasKey(f => f.Id);
            // The id is set in code; a forward added to a loaded task must be seen as new.
            forward.Property(f => f.Id).ValueGeneratedNever();
            // A return carries the resolution, which can be as long as a completion response.
            forward.Property(f => f.Note).HasMaxLength(4000);
            forward.HasOne<TaskItem>().WithMany(t => t.Forwards).HasForeignKey(f => f.TaskId).OnDelete(DeleteBehavior.Cascade);
            forward.HasOne(f => f.From).WithMany().HasForeignKey(f => f.FromUserId).OnDelete(DeleteBehavior.Cascade);
            forward.HasOne(f => f.ToUser).WithMany().HasForeignKey(f => f.ToUserId).OnDelete(DeleteBehavior.SetNull);
            forward.HasOne(f => f.ToGroup).WithMany().HasForeignKey(f => f.ToGroupId).OnDelete(DeleteBehavior.SetNull);
            forward.HasOne<User>().WithMany().HasForeignKey(f => f.GivenById).OnDelete(DeleteBehavior.SetNull);
            forward.HasIndex(f => f.FromUserId);
        });

        modelBuilder.Entity<TaskRead>(read =>
        {
            read.ToTable("task_reads");
            read.HasKey(r => new { r.UserId, r.TaskId });
            read.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            read.HasOne<TaskItem>().WithMany().HasForeignKey(r => r.TaskId).OnDelete(DeleteBehavior.Cascade);
            read.HasIndex(r => r.TaskId);
        });

        modelBuilder.Entity<ApiToken>(token =>
        {
            token.ToTable("api_tokens");
            token.HasKey(t => t.Id);
            token.Property(t => t.Name).HasMaxLength(50).IsRequired();
            token.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            token.HasIndex(t => t.TokenHash).IsUnique();
            token.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EndedSession>(session =>
        {
            session.ToTable("ended_sessions");
            session.HasKey(s => s.Id);
            session.Property(s => s.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<TaskAttachment>(attachment =>
        {
            attachment.ToTable("task_attachments");
            attachment.HasKey(a => a.Id);
            attachment.Property(a => a.Id).ValueGeneratedNever();
            attachment.Property(a => a.FileName).HasMaxLength(255).IsRequired();
            attachment.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
            attachment.Property(a => a.StoredName).HasMaxLength(32).IsRequired();
            attachment.HasOne<TaskItem>().WithMany(t => t.Attachments).HasForeignKey(a => a.TaskId).OnDelete(DeleteBehavior.Cascade);
            attachment.HasOne(a => a.UploadedBy).WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.SetNull);
            attachment.HasOne<TaskMessage>().WithMany().HasForeignKey(a => a.AnswerMessageId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<IntegrationSetting>(setting =>
        {
            setting.ToTable("integration_settings");
            setting.HasKey(s => s.Kind);
            setting.Property(s => s.Kind).HasMaxLength(32);
            setting.Property(s => s.Settings).IsRequired();
            setting.HasOne<User>().WithMany().HasForeignKey(s => s.UpdatedById).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DataProtectionKey>(key => key.ToTable("data_protection_keys"));

        modelBuilder.Entity<DirectorySyncRun>(run =>
        {
            run.ToTable("directory_sync_runs");
            run.HasKey(r => r.Id);
            run.HasIndex(r => r.StartedAt);
            run.Property(r => r.Message).HasMaxLength(1000);
            run.HasOne<User>().WithMany().HasForeignKey(r => r.StartedById).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.ToTable("audit_log");
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Actor).HasConversion<string>().HasMaxLength(20);
            entry.Property(e => e.ActorName).HasMaxLength(AuditEntry.MaxNameLength);
            entry.Property(e => e.Action).HasMaxLength(50).IsRequired();
            entry.Property(e => e.Result).HasConversion<string>().HasMaxLength(20);
            entry.Property(e => e.Reason).HasMaxLength(50);
            entry.Property(e => e.Via).HasMaxLength(20);
            entry.Property(e => e.TargetType).HasMaxLength(20);
            entry.Property(e => e.TargetName).HasMaxLength(AuditEntry.MaxNameLength);
            entry.Property(e => e.Changes).HasColumnType("jsonb");
            entry.Property(e => e.IpAddress).HasMaxLength(64);
            // As for people, a separator nobody types keeps a search from matching across two values.
            entry.Property(e => e.SearchText).HasComputedColumnSql(
                "lower(translate(coalesce(\"ActorName\", '') || chr(1) || coalesce(\"TargetName\", '') || chr(1) || coalesce(\"IpAddress\", '')"
                + " || chr(1) || coalesce(jsonb_path_query_array(\"Changes\", '$[*].from')::text, '')"
                + " || chr(1) || coalesce(jsonb_path_query_array(\"Changes\", '$[*].to')::text, '')"
                + $", '{Like.Accented}', '{Like.Plain}'))",
                stored: true);
            // No foreign keys: an entry outlives the account it names. The log is read by time, for a person or an action.
            entry.HasIndex(e => e.At);
            entry.HasIndex(e => new { e.ActorId, e.At });
            entry.HasIndex(e => new { e.TargetId, e.At });
            entry.HasIndex(e => new { e.Action, e.At });
        });

        modelBuilder.Entity<OutgoingEmail>(email =>
        {
            email.ToTable("outgoing_emails");
            email.HasKey(e => e.Id);
            email.Property(e => e.LastError).HasMaxLength(OutgoingEmail.MaxErrorLength);
            // No foreign keys: an email being sent must not hold up the deletion of its task.
            email.HasIndex(e => new { e.NextAttemptAt, e.Id }).HasFilter("\"FailedAt\" IS NULL");
        });

        modelBuilder.Entity<AppSetting>(setting =>
        {
            setting.ToTable("app_settings");
            setting.HasKey(s => s.Key);
            setting.Property(s => s.Key).HasMaxLength(100);
            setting.Property(s => s.Value).HasMaxLength(1000).IsRequired();
        });

        modelBuilder.Entity<TaskItem>(task =>
        {
            task.Property(t => t.WaitingReason).HasMaxLength(1000);
            task.Ignore(t => t.State);
            task.ToTable("tasks");
            task.HasKey(t => t.Id);
            // PostgreSQL's own row version (xmin): no column is added.
            task.Property(t => t.Version).IsRowVersion();
            task.Property(t => t.Title).HasMaxLength(200).IsRequired();
            task.Property(t => t.Department).HasMaxLength(User.MaxDepartmentLength);
            task.HasOne(t => t.ReassignFrom).WithMany().HasForeignKey(t => t.ReassignFromId).OnDelete(DeleteBehavior.SetNull);
            task.HasOne(t => t.TakenOverFrom).WithMany().HasForeignKey(t => t.TakenOverFromId).OnDelete(DeleteBehavior.SetNull);
            // Only the few tasks waiting to be reassigned: the list of a department, and those of one person.
            task.HasIndex(t => t.ReassignFromId).HasFilter("\"ReassignFromId\" IS NOT NULL");
            task.Property(t => t.OrphanedDepartment).HasMaxLength(User.MaxDepartmentLength);
            // Only the few tasks waiting for a new creator.
            task.HasIndex(t => t.OrphanedSince).HasFilter("\"OrphanedSince\" IS NOT NULL");
            task.Property(t => t.Description).HasMaxLength(2000);
            task.Property(t => t.Priority).HasDefaultValue(TaskPriority.Medium).HasSentinel((TaskPriority)(-1));
            task.Property(t => t.Tags).HasColumnType("text[]").HasDefaultValueSql("'{}'");
            task.Property(t => t.CreatedAt).IsRequired();
            task.Property(t => t.SourceEmailAddress).HasMaxLength(320);
            task.Property(t => t.SourceEmailSubject).HasMaxLength(500);
            task.Property(t => t.SourceEmailMessageId).HasMaxLength(998);
            task.Property(t => t.CompletionResponse).HasMaxLength(4000);
            task.Property(t => t.Instructions).HasMaxLength(2000);
            task.Ignore(t => t.RequiresCompletionReply);
            task.HasOne(t => t.Owner).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            task.HasOne(t => t.Assignee).WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.SetNull);
            task.HasIndex(t => t.AssigneeId);
            task.HasOne(t => t.Group).WithMany().HasForeignKey(t => t.GroupId).OnDelete(DeleteBehavior.SetNull);
            task.HasIndex(t => t.GroupId);
            task.HasOne(t => t.Project).WithMany().HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.SetNull);
            task.HasIndex(t => t.ProjectId).HasFilter("\"ProjectId\" IS NOT NULL");
            task.HasOne(t => t.Milestone).WithMany().HasForeignKey(t => t.MilestoneId).OnDelete(DeleteBehavior.SetNull);
            task.HasIndex(t => t.MilestoneId).HasFilter("\"MilestoneId\" IS NOT NULL");
            task.HasIndex(t => new { t.UserId, t.CreatedAt });
            // A distributed copy outlives the task it came from; it just stops being linked to it.
            task.HasOne(t => t.ParentTask).WithMany(t => t.Distributions).HasForeignKey(t => t.ParentTaskId)
                .OnDelete(DeleteBehavior.SetNull);
            task.HasIndex(t => t.ParentTaskId);
        });

        modelBuilder.Entity<TaskRevocation>(revocation =>
        {
            revocation.ToTable("task_revocations");
            revocation.HasKey(r => new { r.UserId, r.TaskId });
            revocation.HasOne<User>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            revocation.HasOne<TaskItem>().WithMany().HasForeignKey(r => r.TaskId).OnDelete(DeleteBehavior.Cascade);
            revocation.HasIndex(r => r.TaskId);
        });

        modelBuilder.Entity<TaskMessage>(message =>
        {
            message.ToTable("task_messages");
            message.HasKey(m => m.Id);
            message.Property(m => m.Text).HasMaxLength(4000);
            message.Property(m => m.SentTo).HasMaxLength(320);
            message.HasOne<TaskItem>().WithMany().HasForeignKey(m => m.TaskId).OnDelete(DeleteBehavior.Cascade);
            message.HasOne(m => m.RelatedTask).WithMany().HasForeignKey(m => m.RelatedTaskId).OnDelete(DeleteBehavior.SetNull);
            message.HasOne(m => m.Author).WithMany().HasForeignKey(m => m.AuthorId).OnDelete(DeleteBehavior.SetNull);
            message.HasIndex(m => new { m.TaskId, m.At });
            message.HasIndex(m => m.RelatedTaskId);
        });
    }
}
