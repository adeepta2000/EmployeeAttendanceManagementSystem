using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Attendance.Application.Common.Interfaces;
using Attendance.Domain.Auditing;
using Attendance.Domain.Common;
using Attendance.Domain.Identity;
using Attendance.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Attendance.Infrastructure.Persistence.Auditing;

/// <summary>
/// The automatic audit trail (FR-12.1): on every save, one <see cref="AuditLog"/> per created, changed or deleted
/// business entity, with the changed values before and after, diffed from the change tracker. The entries are added
/// to the same save, so they commit or roll back with the change: no handler has to remember.
/// </summary>
/// <remarks>
/// <para>Runs before <c>AuditableEntityInterceptor</c>, so the entries it adds get their audit columns stamped; a soft
/// delete is therefore still a Deleted entry here and is recorded as <c>Delete</c>.</para>
/// <para>Internal IDs never reach the log: the record is named by its PublicId (or a natural key, or the PublicId of
/// the aggregate it belongs to), and a foreign key is written as the PublicId of the row it points at. Secrets and
/// personal values follow <see cref="AuditPolicy"/>.</para>
/// <para>A handler that records a named action itself through <c>AuditTrail</c> (a period's Lock or Unlock)
/// replaces the generic entry for that record in the same save.</para>
/// <para>Set-based writes that bypass the change tracker (the roster's bulk SQL, <c>ExecuteUpdate</c>) aren't seen
/// here; each such path says how it is recorded.</para>
/// </remarks>
public sealed class AuditTrailInterceptor(ICurrentUser currentUser, IRequestContext request, TimeProvider timeProvider)
    : SaveChangesInterceptor
{
    public const string CreateAction = "Create";
    public const string UpdateAction = "Update";
    public const string DeleteAction = "Delete";
    public const string RestoreAction = "Restore";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly MethodInfo LoadTypedKeysMethod =
        typeof(AuditTrailInterceptor).GetMethod(nameof(LoadTypedKeysAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, AuditKeyKind> KeyKinds = new();

    // The entries this interceptor added to a save that hasn't succeeded yet: detached again if it fails, so a retry
    // doesn't record the same change twice.
    private readonly List<AuditLog> _pending = [];

    private string? _actorName;
    private string? _actorNameFor;

    /// <summary>The audit trail looks keys up while saving, so saves must be asynchronous (as the coding conventions require).</summary>
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        throw new NotSupportedException("Save with SaveChangesAsync: the audit trail can't record a synchronous save.");

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            await CaptureAsync(context, cancellationToken);
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        _pending.Clear();
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        _pending.Clear();
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Forget(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(eventData.Context);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => Forget(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Forget(eventData.Context);
        return Task.CompletedTask;
    }

    private void Forget(DbContext? context)
    {
        if (context is not null)
        {
            foreach (var entry in _pending)
            {
                var tracked = context.Entry(entry);
                if (tracked.State == EntityState.Added)
                {
                    tracked.State = EntityState.Detached;
                }
            }
        }

        _pending.Clear();
    }

    private async Task CaptureAsync(DbContext context, CancellationToken cancellationToken)
    {
        // Entries left from a failed save that wasn't reported (shouldn't happen, but never record a change twice).
        Forget(context);

        context.ChangeTracker.DetectChanges();
        var entries = context.ChangeTracker.Entries().ToList();

        var drafts = new List<Draft>();
        foreach (var entry in entries)
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && AuditPolicy.IsAudited(entry.Metadata.ClrType)
                && Draft.From(entry) is { } draft)
            {
                drafts.Add(draft);
            }
        }

        if (drafts.Count == 0)
        {
            return;
        }

        var keys = new KeyIndex(entries);
        foreach (var draft in drafts)
        {
            draft.RequestKeys(keys);
        }

        foreach (var (principal, ids) in keys.Missing())
        {
            keys.AddLoaded(principal, await LoadKeysAsync(context, principal, ids, cancellationToken));
        }

        var userId = currentUser.UserId ?? AuditableEntityInterceptor.SystemActor;
        var userName = await FindActorNameAsync(context, cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Records a handler already audited by name in this save (AuditTrail) aren't recorded twice.
        var named = entries
            .Where(e => e.State == EntityState.Added && e.Entity is AuditLog)
            .Select(e => (AuditLog)e.Entity)
            .Select(a => (a.EntityName, a.EntityId))
            .ToHashSet();

        foreach (var draft in drafts)
        {
            var entityId = draft.EntityId(keys);
            if (named.Contains((draft.EntityName, entityId)))
            {
                continue;
            }

            var entry = AuditLog.Record(
                draft.EntityName,
                entityId,
                draft.Action,
                Serialize(draft.Old, keys),
                Serialize(draft.New, keys),
                userId,
                userName,
                request.IpAddress,
                request.CorrelationId,
                now);
            context.Add(entry);
            _pending.Add(entry);
        }
    }

    private async Task<string?> FindActorNameAsync(DbContext context, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        if (userId is null || !Guid.TryParse(userId, out var publicId))
        {
            return null;
        }

        if (_actorNameFor == userId)
        {
            return _actorName;
        }

        _actorName = await context.Set<User>().AsNoTracking()
            .Where(u => u.PublicId == publicId)
            .Select(u => u.Email)
            .SingleOrDefaultAsync(cancellationToken);
        _actorNameFor = userId;
        return _actorName;
    }

    private static string? Serialize(Dictionary<IProperty, object?>? values, KeyIndex keys)
    {
        if (values is null)
        {
            return null;
        }

        var written = new Dictionary<string, object?>(values.Count);
        foreach (var (property, value) in values)
        {
            if (Draft.ForeignKeyPrincipal(property) is { } principal)
            {
                // A foreign key is written as the public key of the row it points at, or left out if that has none.
                if (KeyKindOf(principal) == AuditKeyKind.None)
                {
                    continue;
                }

                written[property.Name] = value is null ? null : keys.Find(principal, Convert.ToInt64(value, CultureInfo.InvariantCulture));
                continue;
            }

            written[property.Name] = AuditPolicy.Protect(property.Name, value);
        }

        return JsonSerializer.Serialize(written, Json);
    }

    private static AuditKeyKind KeyKindOf(IEntityType entityType) => KeyKinds.GetOrAdd(entityType.ClrType, type =>
        typeof(IHasPublicId).IsAssignableFrom(type) ? AuditKeyKind.PublicId
        : entityType.FindProperty("Code") is { ClrType: var code } && code == typeof(string) && entityType.FindProperty(nameof(BaseEntity.Id)) is not null ? AuditKeyKind.Code
        : AuditKeyKind.None);

    private static Task<Dictionary<long, string>> LoadKeysAsync(
        DbContext context, IEntityType principal, long[] ids, CancellationToken cancellationToken)
    {
        var kind = KeyKindOf(principal);
        var keyType = kind == AuditKeyKind.PublicId ? typeof(Guid) : typeof(string);
        var propertyName = kind == AuditKeyKind.PublicId ? nameof(IHasPublicId.PublicId) : "Code";
        var load = LoadTypedKeysMethod.MakeGenericMethod(principal.ClrType, keyType);
        return (Task<Dictionary<long, string>>)load.Invoke(null, [context, ids, propertyName, cancellationToken])!;
    }

    // Removed rows too: an entry can name a soft-deleted row.
    private static async Task<Dictionary<long, string>> LoadTypedKeysAsync<TEntity, TKey>(
        DbContext context, long[] ids, string propertyName, CancellationToken cancellationToken)
        where TEntity : class
    {
        var query = context.Set<TEntity>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => EF.Parameter(ids).Contains(EF.Property<long>(e, nameof(BaseEntity.Id))))
            .Select(e => new { Id = EF.Property<long>(e, nameof(BaseEntity.Id)), Key = EF.Property<TKey>(e, propertyName) });

        var rows = await query.ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => Convert.ToString(r.Key, CultureInfo.InvariantCulture) ?? string.Empty);
    }

    private enum AuditKeyKind
    {
        None,
        PublicId,
        Code,
    }

    /// <summary>Public keys by (entity type, internal ID): from the change tracker first, then loaded in one query per type.</summary>
    private sealed class KeyIndex
    {
        private readonly Dictionary<(Type Type, long Id), string> _keys = [];
        private readonly Dictionary<Type, (IEntityType Principal, HashSet<long> Ids)> _missing = [];

        public KeyIndex(IEnumerable<EntityEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (KeyKindOf(entry.Metadata) is var kind and not AuditKeyKind.None
                    && entry.Metadata.FindProperty(nameof(BaseEntity.Id)) is not null)
                {
                    // CurrentValue is the temporary key of an added row, which its dependants' foreign keys hold too.
                    var id = Convert.ToInt64(entry.Property(nameof(BaseEntity.Id)).CurrentValue, CultureInfo.InvariantCulture);
                    var key = kind == AuditKeyKind.PublicId
                        ? ((IHasPublicId)entry.Entity).PublicId.ToString()
                        : entry.Property("Code").CurrentValue as string;
                    if (key is not null)
                    {
                        _keys[(entry.Metadata.ClrType, id)] = key;
                    }
                }
            }
        }

        public void Request(IEntityType principal, long id)
        {
            if (KeyKindOf(principal) == AuditKeyKind.None || _keys.ContainsKey((principal.ClrType, id)))
            {
                return;
            }

            if (!_missing.TryGetValue(principal.ClrType, out var missing))
            {
                missing = (principal, []);
                _missing[principal.ClrType] = missing;
            }

            missing.Ids.Add(id);
        }

        public IEnumerable<(IEntityType Principal, long[] Ids)> Missing() =>
            _missing.Values.Select(m => (m.Principal, m.Ids.ToArray())).ToList();

        public void AddLoaded(IEntityType principal, Dictionary<long, string> loaded)
        {
            foreach (var (id, key) in loaded)
            {
                _keys[(principal.ClrType, id)] = key;
            }
        }

        public string? Find(IEntityType principal, long id) => _keys.GetValueOrDefault((principal.ClrType, id));
    }

    /// <summary>One entity's change, with raw values until the keys are known.</summary>
    private sealed class Draft
    {
        private readonly EntityEntry _entry;
        private readonly IForeignKey? _owner;

        private Draft(EntityEntry entry, string action, Dictionary<IProperty, object?>? old, Dictionary<IProperty, object?>? @new)
        {
            _entry = entry;
            Action = action;
            Old = old;
            New = @new;
            EntityName = entry.Metadata.ClrType.Name;
            _owner = entry.Entity is IHasPublicId || AuditPolicy.NaturalKey(entry.Entity) is not null ? null : FindOwner(entry.Metadata);
        }

        public string EntityName { get; }

        public string Action { get; }

        public Dictionary<IProperty, object?>? Old { get; }

        public Dictionary<IProperty, object?>? New { get; }

        public static Draft? From(EntityEntry entry)
        {
            var properties = entry.Properties.Where(p => !AuditPolicy.IsIgnored(p.Metadata.Name)).ToList();
            switch (entry.State)
            {
                case EntityState.Added:
                    return new Draft(entry, CreateAction, null, properties
                        .Where(p => p.CurrentValue is not null)
                        .ToDictionary(p => p.Metadata, p => p.CurrentValue));

                case EntityState.Deleted:
                    return new Draft(entry, DeleteAction, properties.ToDictionary(p => p.Metadata, p => p.OriginalValue), null);

                default:
                    var changed = properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)).ToList();
                    if (changed.Count == 0)
                    {
                        return null;
                    }

                    var action = changed.FirstOrDefault(p => p.Metadata.Name == nameof(ISoftDeletable.IsDeleted)) is { } deleted
                        ? (bool)deleted.CurrentValue! ? DeleteAction : RestoreAction
                        : UpdateAction;
                    return new Draft(
                        entry,
                        action,
                        changed.ToDictionary(p => p.Metadata, p => p.OriginalValue),
                        changed.ToDictionary(p => p.Metadata, p => p.CurrentValue));
            }
        }

        /// <summary>The entity a single-column foreign key points at; null for any other property.</summary>
        public static IEntityType? ForeignKeyPrincipal(IProperty property) =>
            property.GetContainingForeignKeys().FirstOrDefault(fk => fk.Properties.Count == 1)?.PrincipalEntityType;

        public void RequestKeys(KeyIndex keys)
        {
            foreach (var property in (Old?.Keys.AsEnumerable() ?? []).Concat(New?.Keys.AsEnumerable() ?? []))
            {
                if (ForeignKeyPrincipal(property) is { } principal && Value(property) is { } id)
                {
                    keys.Request(principal, id);
                }
            }

            if (_owner is not null && OwnerId() is { } ownerId)
            {
                keys.Request(_owner.PrincipalEntityType, ownerId);
            }

            long? Value(IProperty property)
            {
                var values = new[] { Old?.GetValueOrDefault(property), New?.GetValueOrDefault(property) };
                return values.FirstOrDefault(v => v is not null) is { } v
                    ? Convert.ToInt64(v, CultureInfo.InvariantCulture)
                    : null;
            }
        }

        /// <summary>
        /// The record's public key: its PublicId, else its natural key, else the PublicId of the aggregate it belongs
        /// to (a leave day under its application, a role grant under its role).
        /// </summary>
        public string EntityId(KeyIndex keys)
        {
            if (_entry.Entity is IHasPublicId withPublicId)
            {
                return withPublicId.PublicId.ToString();
            }

            if (AuditPolicy.NaturalKey(_entry.Entity) is { Length: > 0 } natural)
            {
                return natural;
            }

            return _owner is not null && OwnerId() is { } ownerId && keys.Find(_owner.PrincipalEntityType, ownerId) is { } key
                ? key
                : "unknown";
        }

        private long? OwnerId()
        {
            var property = _owner!.Properties[0];
            var value = _entry.State == EntityState.Deleted
                ? _entry.Property(property.Name).OriginalValue
                : _entry.Property(property.Name).CurrentValue;
            return value is null ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The aggregate a child row belongs to: the principal that holds it in a collection, preferring a foreign key
        /// that is part of the primary key (a join row such as UserRole files under its first key's entity).
        /// </summary>
        private static IForeignKey? FindOwner(IEntityType entityType)
        {
            var primaryKey = entityType.FindPrimaryKey()?.Properties.ToList() ?? [];
            return entityType.GetForeignKeys()
                .Where(fk => fk.Properties.Count == 1 && KeyKindOf(fk.PrincipalEntityType) != AuditKeyKind.None)
                .OrderBy(fk => primaryKey.IndexOf(fk.Properties[0]) is var i and >= 0 ? i : int.MaxValue)
                .ThenBy(fk => fk.PrincipalToDependent?.IsCollection == true ? 0 : 1)
                .FirstOrDefault();
        }
    }
}
