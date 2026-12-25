namespace Taskel.Api.Backups;

/// <summary>
/// Makes the daily copy when it is due, also after the server was off at that time, and those asked for by hand. Looks
/// every hour, and after a copy, how much disk space is left.
/// </summary>
public sealed class BackupWorker(IServiceScopeFactory scopes, ILogger<BackupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
    /// <summary>How long after a failure the daily copy is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    private static readonly TimeSpan DisksEvery = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _asked = new(0, 1);
    private int _busy;
    private DateTime _lastAt = DateTime.MinValue;
    private DateTime _disksAt = DateTime.MinValue;

    /// <summary>A copy is being made by this server, or is about to be.</summary>
    public bool IsRunning => Volatile.Read(ref _busy) == 1;

    /// <summary>Asks for a copy now. False when one is being made already.</summary>
    public bool Ask()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;
        _asked.Release();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var wait = FirstAfter; ; wait = CheckEvery)
        {
            var asked = await _asked.WaitAsync(wait, stoppingToken);
            await CopyAsync(asked, stoppingToken);
            await CheckDisksAsync(stoppingToken);
        }
    }

    /// <summary>Makes a copy, if one was asked for or is due.</summary>
    private async Task CopyAsync(bool asked, CancellationToken ct)
    {
        var mine = asked;
        try
        {
            using var scope = scopes.CreateScope();
            var backups = scope.ServiceProvider.GetRequiredService<BackupService>();
            if (!asked)
            {
                if (!await IsDueAsync(backups, DateTime.UtcNow, ct)) return;
                // Not mine when one was asked for by hand in the meantime: that one is next.
                mine = Interlocked.CompareExchange(ref _busy, 1, 0) == 0;
                if (!mine) return;
            }
            if (await backups.RunAsync(asked, ct) is not { } copy) return;
            _lastAt = copy.At;
            logger.LogInformation("Backup {Name} was made: {Bytes} bytes of database, {Files} files", copy.Name, copy.DatabaseBytes, copy.Files);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The backup could not be made");
        }
        finally
        {
            if (mine)
            {
                Volatile.Write(ref _busy, 0);
                _disksAt = DateTime.MinValue;
            }
        }
    }

    private async Task CheckDisksAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow < _disksAt + DisksEvery) return;
        _disksAt = DateTime.UtcNow;
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BackupService>().CheckDisksAsync(DateTime.UtcNow, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The disk space could not be checked");
        }
    }

    /// <summary>Whether the latest daily copy was not made yet, and did not fail just now.</summary>
    public async Task<bool> IsDueAsync(BackupService backups, DateTime utcNow, CancellationToken ct)
    {
        if (backups.Folder is null) return false;
        var due = (await backups.GetPlanAsync(ct)).PreviousRun(utcNow);
        if (_lastAt >= due) return false;
        if (await backups.LastFailureAsync(ct) is { } failure && failure.At > utcNow - RetryAfter) return false;
        // Null: the folder does not answer. Trying then tells the administrators why.
        var newest = (await backups.ListAsync(ct))?.FirstOrDefault();
        if (newest is null) return true;
        await backups.RememberGoodAsync(newest.At, ct);
        if (newest.At < due) return true;
        _lastAt = newest.At;
        return false;
    }
}
