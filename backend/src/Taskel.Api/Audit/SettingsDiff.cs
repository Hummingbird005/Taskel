using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Taskel.Api.Audit;

/// <summary>The differences between two versions of an integration's settings, for the audit log.</summary>
public static partial class SettingsDiff
{
    /// <summary>Never compared here, whatever they hold: secrets are recorded apart, without their value.</summary>
    private static readonly HashSet<string> Secrets =
        new(["password", "syncPassword", "clientSecret"], StringComparer.OrdinalIgnoreCase);

    // Without the computed properties, which only repeat the others.
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>The settings that differ, named by their path, e.g. <c>smtp.host</c>.</summary>
    public static List<AuditChange> Between<T>(T from, T to)
    {
        var before = Flatten(from);
        var after = Flatten(to);
        return after.Keys.Union(before.Keys)
            .Select(field => new AuditChange(field, before.GetValueOrDefault(field), after.GetValueOrDefault(field)))
            .Where(change => change.From != change.To)
            .Select(change => change with { From = WithoutUserInfo(change.From), To = WithoutUserInfo(change.To) })
            .ToList();
    }

    /// <summary>The names under which the settings can appear in the log.</summary>
    public static IReadOnlyCollection<string> Fields<T>(T settings) => Flatten(settings).Keys;

    private static Dictionary<string, string?> Flatten<T>(T value)
    {
        var values = new Dictionary<string, string?>();
        void Visit(string path, JsonNode? node)
        {
            if (node is not JsonObject fields)
            {
                // An empty value and a missing one mean the same in these settings.
                var text = node?.ToString();
                values[path] = string.IsNullOrEmpty(text) ? null : text;
                return;
            }
            foreach (var (name, child) in fields)
            {
                if (!Secrets.Contains(name)) Visit(path.Length == 0 ? name : $"{path}.{name}", child);
            }
        }
        Visit("", JsonSerializer.SerializeToNode(value, Json));
        return values;
    }

    /// <summary>An address may carry a name and a password: <c>https://name:password@host</c>.</summary>
    private static string? WithoutUserInfo(string? value) => value is null ? null : UserInfo().Replace(value, "://***@");

    [GeneratedRegex(@"://[^/\s]*@")]
    private static partial Regex UserInfo();
}
