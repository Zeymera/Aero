using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain;
using Aero.Shared.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Aero.Fids.Application.Audit;

public sealed class AuditLogService(IFidsDbContext db) : IAuditLogService
{
    private static readonly string[] _actions = ["Added", "Modified", "Deleted"];
    private static readonly string[] _schemaOrder = ["identity", "metadata", "ops"];
    // The relational schema of a table; Application does not reference the relational package, so it reads the annotation.
    private const string _schemaAnnotation = "Relational:Schema";
    private static readonly MethodInfo _set = typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!;

    private DbContext Context => db as DbContext
        ?? throw new InvalidOperationException("The FIDS context is not an EF Core DbContext.");

    private sealed record Table(AuditTableInfo Info, Type LogType, IEntityType Entity);

    // The model lists the audit tables: every entity type that is an AuditLogBase. The audited table is the one named
    // like it without "Audit" (UserAudit audits User), which gives the schema and the key fields.
    private List<Table> Model()
    {
        var model = Context.Model;
        var tables = new List<Table>();
        foreach (var log in model.GetEntityTypes().Where(t => typeof(AuditLogBase).IsAssignableFrom(t.ClrType)))
        {
            var entityName = log.ClrType.Name.EndsWith("Audit", StringComparison.Ordinal) ? log.ClrType.Name[..^"Audit".Length] : log.ClrType.Name;
            var entity = model.GetEntityTypes().FirstOrDefault(t => t.ClrType.Name == entityName && !typeof(AuditLogBase).IsAssignableFrom(t.ClrType));
            if (entity is null)
                continue;
            var keys = entity.FindPrimaryKey()?.Properties.Select(p => p.Name).ToList() ?? [];
            tables.Add(new Table(
                new AuditTableInfo(log.ClrType.Name, DisplayName(entityName), entity.FindAnnotation(_schemaAnnotation)?.Value as string ?? "public", keys), log.ClrType, entity));
        }
        return [.. tables
            .OrderBy(t => Array.IndexOf(_schemaOrder, t.Info.Schema) is var i and >= 0 ? i : _schemaOrder.Length)
            .ThenBy(t => t.Info.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    public IReadOnlyList<AuditTableInfo> Tables() => [.. Model().Select(t => t.Info)];

    public async Task<AuditLogPage> SearchAsync(AuditLogQuery query, string tenantTimeZoneId, CancellationToken ct)
    {
        var table = Model().FirstOrDefault(t => string.Equals(t.Info.Name, query.Table, StringComparison.Ordinal))
            ?? throw new FidsValidationException($"'{query.Table}' is not an audit table.");

        var pageSize = query.PageSize <= 0 ? AuditLogQuery.DefaultPageSize : Math.Min(query.PageSize, AuditLogQuery.MaxPageSize);
        var page = Math.Max(query.Page, 0);

        var logs = (IQueryable<AuditLogBase>)_set.MakeGenericMethod(table.LogType).Invoke(Context, null)!;
        var rows = logs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.RecordKey))
        {
            var key = KeyJson(table, query.RecordKey.Trim());
            rows = rows.Where(l => l.PrimaryKey == key);
        }
        if (!string.IsNullOrWhiteSpace(query.User))
        {
            var user = query.User.Trim().ToLower();
            rows = rows.Where(l => l.CreatedBy.ToLower().Contains(user));
        }
        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var action = _actions.FirstOrDefault(a => string.Equals(a, query.Action.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new FidsValidationException($"The action is one of {string.Join(", ", _actions)}.");
            rows = rows.Where(l => l.Action == action);
        }
        if (query.From is { } from)
        {
            var start = TenantLocalTime.StartOfDayUtc(from, tenantTimeZoneId).UtcDateTime;
            rows = rows.Where(l => l.Timestamp >= start);
        }
        if (query.To is { } to)
        {
            var end = TenantLocalTime.StartOfDayUtc(to.AddDays(1), tenantTimeZoneId).UtcDateTime;
            rows = rows.Where(l => l.Timestamp < end);
        }

        var total = await rows.CountAsync(ct);
        var found = await rows
            .OrderByDescending(l => l.Timestamp).ThenByDescending(l => l.Id)
            .Skip(page * pageSize).Take(pageSize)
            .ToListAsync(ct);

        return new AuditLogPage(total, page, pageSize, [.. found.Select(Read)]);
    }

    // A JSON object is the key as it is. A plain value is the one field of a one-field key, as a number when the field is one.
    private static string KeyJson(Table table, string text)
    {
        if (text.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    return doc.RootElement.GetRawText();
            }
            catch (JsonException)
            {
            }
            throw new FidsValidationException("The record key is not valid JSON.");
        }

        var keys = table.Entity.FindPrimaryKey()?.Properties ?? [];
        if (keys.Count != 1)
        {
            var names = string.Join(", ", keys.Select(p => p.Name));
            throw new FidsValidationException($"The key of this table has {keys.Count} fields ({names}): give it as JSON, such as {{\"{keys.FirstOrDefault()?.Name ?? "Id"}\": ...}}.");
        }

        var key = keys[0];
        var type = Nullable.GetUnderlyingType(key.ClrType) ?? key.ClrType;
        object value = text;
        if (type == typeof(string))
        {
        }
        else if (type == typeof(int) || type == typeof(long) || type == typeof(short))
        {
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                throw new FidsValidationException($"The record key {key.Name} is a number.");
            value = number;
        }
        else if (type == typeof(Guid))
        {
            if (!Guid.TryParse(text, out var guid))
                throw new FidsValidationException($"The record key {key.Name} is a GUID.");
            value = guid;
        }
        return JsonSerializer.Serialize(new Dictionary<string, object> { [key.Name] = value });
    }

    private static AuditLogRow Read(AuditLogBase row)
    {
        var changes = new List<AuditFieldChange>();
        var values = new List<AuditFieldValue>();
        try
        {
            using var doc = JsonDocument.Parse(row.Snapshot);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in doc.RootElement.EnumerateObject())
                {
                    if (row.Action == "Modified" && field.Value is { ValueKind: JsonValueKind.Object } pair
                        && pair.TryGetProperty("old", out var oldValue) && pair.TryGetProperty("new", out var newValue))
                        changes.Add(new AuditFieldChange(field.Name, Text(oldValue), Text(newValue)));
                    else
                        values.Add(new AuditFieldValue(field.Name, Text(field.Value)));
                }
            }
        }
        catch (JsonException)
        {
            values.Add(new AuditFieldValue("Snapshot", row.Snapshot));
        }

        var stamp = DateTime.SpecifyKind(row.Timestamp, DateTimeKind.Utc);
        return new AuditLogRow(row.Id, row.Action, new DateTimeOffset(stamp), row.CreatedBy, row.PrimaryKey, changes, values);
    }

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText(),
    };

    // DisplayClientGroup -> Display client group.
    private static string DisplayName(string entityName)
    {
        var words = System.Text.RegularExpressions.Regex.Replace(entityName, "(?<=[a-z0-9])(?=[A-Z])", " ").Split(' ');
        for (var i = 0; i < words.Length; i++)
            words[i] = words[i] == "Fids" ? "FIDS" : i == 0 ? words[i] : words[i].ToLowerInvariant();
        return string.Join(' ', words);
    }
}
