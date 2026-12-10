// Defines static document access rules.

namespace EInvoice.SDK.Persistence;

public sealed record DocumentGrant(string ActorId, string TenantId, AuditAction Action);

/// <summary>Immutable explicit grants for applications that authenticate identities separately.</summary>
public sealed class StaticDocumentAccessPolicy : IDocumentAccessPolicy
{
    private readonly HashSet<DocumentGrant> grants;

    public StaticDocumentAccessPolicy(IEnumerable<DocumentGrant> grants)
    {
        ArgumentNullException.ThrowIfNull(grants);
        this.grants = new HashSet<DocumentGrant>();
        foreach (var grant in grants)
        {
            ArgumentNullException.ThrowIfNull(grant);
            ArgumentException.ThrowIfNullOrWhiteSpace(grant.ActorId);
            ArgumentException.ThrowIfNullOrWhiteSpace(grant.TenantId);
            if (!Enum.IsDefined(grant.Action))
                throw new ArgumentOutOfRangeException(nameof(grants));
            this.grants.Add(grant);
        }
    }

    public ValueTask<bool> IsAllowedAsync(string actorId, string tenantId, AuditAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(grants.Contains(new DocumentGrant(actorId, tenantId, action)));
    }
}
