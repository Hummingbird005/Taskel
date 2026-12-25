using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Backups;

/// <summary>Values kept as JSON in the settings table.</summary>
internal static class SavedSettings
{
    private static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Null when it was never saved, or cannot be read.</summary>
    public static async Task<T?> ReadSettingAsync<T>(this TaskelDbContext db, string key, CancellationToken ct) where T : class
    {
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, ct);
        try
        {
            return saved is null ? null : JsonSerializer.Deserialize<T>(saved.Value, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Written by the next <c>SaveChangesAsync</c>.</summary>
    public static async Task WriteSettingAsync<T>(this TaskelDbContext db, string key, T value, CancellationToken ct)
    {
        var text = JsonSerializer.Serialize(value, Json);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (saved is null) db.Settings.Add(new AppSetting { Key = key, Value = text });
        else saved.Value = text;
    }
}
