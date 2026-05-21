using MediatR;
using Microsoft.EntityFrameworkCore;
using Sincera.Policies.Application.Abstractions;
using Sincera.Policies.Application.Common;
using Sincera.Policies.Domain.Common;
using Sincera.Policies.Domain.Exceptions;
using Sincera.Policies.Domain.Policies;

namespace Sincera.Policies.Infrastructure.Persistence;

public sealed class UnitOfWork : IUnitOfWork
{
    private readonly PoliciesDbContext _db;
    private readonly IMediator _mediator;

    public UnitOfWork(PoliciesDbContext db, IMediator mediator)
    {
        _db = db;
        _mediator = mediator;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        var aggregates = _db.ChangeTracker
            .Entries()
            .Where(e => e.Entity is IHasDomainEvents h && h.DomainEvents.Count > 0)
            .Select(e => (IHasDomainEvents)e.Entity)
            .ToList();

        var events = aggregates.SelectMany(a => a.DomainEvents).ToList();

        int changes;
        try
        {
            changes = await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            var conflict = ex.Entries.FirstOrDefault();
            var entity = conflict?.Entity.GetType().Name ?? "Entity";
            var id = conflict?.Entity is Policy p ? p.Id.Value : "<unknown>";
            throw new ConcurrentUpdateException(entity, id);
        }

        foreach (var ev in events)
        {
            var notificationType = typeof(DomainEventNotification<>).MakeGenericType(ev.GetType());
            var notification = Activator.CreateInstance(notificationType, ev)!;
            await _mediator.Publish(notification, cancellationToken);
        }

        foreach (var aggregate in aggregates)
            aggregate.ClearDomainEvents();

        return changes;
    }
}
