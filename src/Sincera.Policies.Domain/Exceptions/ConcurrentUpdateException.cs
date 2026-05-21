namespace Sincera.Policies.Domain.Exceptions;

public sealed class ConcurrentUpdateException : DomainException
{
    public ConcurrentUpdateException(string entity, string id)
        : base("concurrent_update", $"{entity} {id} was modified by another request. Reload and try again.")
    {
        Entity = entity;
        EntityId = id;
    }

    public string Entity { get; }
    public string EntityId { get; }
}
