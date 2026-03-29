using EventTicketing.Infrastructure.Data;
using EventTicketing.Infrastructure.Entities;
using EventTicketing.Infrastructure.Enums;
using EventTicketing.Infrastructure.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Infrastructure.Services;

public class EventService : IEventService
{
    private readonly EventTicketingDbContext _context;

    public EventService(EventTicketingDbContext context)
    {
        _context = context;
    }

    public async Task<IEnumerable<Event>> GetAllAsync()
        => await _context.Events
            .Include(e => e.PricingTiers)
            .OrderBy(e => e.Date)
            .ToListAsync();

    public async Task<Event?> GetByIdAsync(Guid id)
        => await _context.Events
            .Include(e => e.PricingTiers)
            .Include(e => e.Tickets)
            .FirstOrDefaultAsync(e => e.Id == id);

    public async Task<Event> CreateAsync(Event entity, List<PricingTier> tiers)
    {
        var totalTierCapacity = tiers.Sum(t => t.Capacity);
        if (totalTierCapacity != entity.TotalCapacity)
            throw new InvalidOperationException(
                $"Pricing tier capacities ({totalTierCapacity}) must equal total event capacity ({entity.TotalCapacity}).");

        entity.Id = Guid.NewGuid();
        entity.AvailableTickets = entity.TotalCapacity;
        entity.Status = EventStatus.Draft;
        entity.CreatedAt = DateTime.UtcNow;
        entity.UpdatedAt = DateTime.UtcNow;

        foreach (var tier in tiers)
        {
            tier.Id = Guid.NewGuid();
            tier.EventId = entity.Id;
            tier.AvailableTickets = tier.Capacity;
        }

        entity.PricingTiers = tiers;

        _context.Events.Add(entity);
        await _context.SaveChangesAsync();
        return entity;
    }

    public async Task<Event> UpdateAsync(Guid id, UpdateEventModel request)
    {
        var existing = await _context.Events
                            .Include(e => e.PricingTiers)
                            .Include(e => e.Tickets)
                            .FirstOrDefaultAsync(e => e.Id == id)
                            ?? throw new EventNotFoundException(id);


        // Prevent updates if event is cancelled
        if (existing.Status == EventStatus.Cancelled)
            throw new InvalidOperationException("Cancelled events cannot be modified.");

        // Update basic fields
        if (request.Name != null) existing.Name = request.Name;
        if (request.Description != null) existing.Description = request.Description;
        if (request.Venue != null) existing.Venue = request.Venue;
        if (request.Date != null) existing.Date = request.Date.Date;
        if (request.Time != null) existing.Time = request.Time;

        // Pricing Tier Updates
        if (request.PricingTiers != null)
        {
            var hasSoldTickets = existing.Tickets.Any();

            var existingTiers = existing.PricingTiers.ToList();

            var incomingIds = request.PricingTiers
                .Where(t => t.Id.HasValue)
                .Select(t => t.Id!.Value)
                .ToHashSet();

            // Handle Removed Tiers
            var tiersToRemove = existingTiers
                .Where(t => !incomingIds.Contains(t.Id))
                .ToList();

            if (tiersToRemove.Any())
            {
                if (hasSoldTickets)
                    throw new InvalidOperationException("Cannot remove tiers after ticket sales have started.");

                _context.PricingTiers.RemoveRange(tiersToRemove);
            }

            foreach (var tierRequest in request.PricingTiers)
            {
                if (tierRequest.Id.HasValue)
                {
                    // Update Existing Tier
                    var existingTier = existingTiers
                        .FirstOrDefault(t => t.Id == tierRequest.Id.Value)
                        ?? throw new InvalidOperationException("Invalid pricing tier ID.");

                    var soldTickets = existingTier.Capacity - existingTier.AvailableTickets;

                    // Prevent invalid capacity reduction
                    if (tierRequest.Capacity < soldTickets)
                        throw new InvalidOperationException(
                            $"Cannot reduce capacity below sold tickets ({soldTickets}).");

                    existingTier.Name = tierRequest.Name;
                    existingTier.Price = tierRequest.Price;
                    existingTier.Capacity = tierRequest.Capacity;

                    existingTier.MinQuantityPerOrder = tierRequest.MinQuantityPerOrder;
                    existingTier.MaxQuantityPerOrder = tierRequest.MaxQuantityPerOrder;
                    existingTier.TierType = tierRequest.TierType;
                    existingTier.SaleEndDate = tierRequest.SaleEndDate;

                    existingTier.AvailableTickets = tierRequest.Capacity - soldTickets;
                }
                else
                {
                    // Add New Tier
                    if (hasSoldTickets)
                        throw new InvalidOperationException("Cannot add new tiers after ticket sales have started.");

                    var newTier = new PricingTier
                    {
                        Id = Guid.NewGuid(),
                        EventId = existing.Id,
                        Name = tierRequest.Name,
                        Price = tierRequest.Price,
                        Capacity = tierRequest.Capacity,
                        AvailableTickets = tierRequest.Capacity,
                        MinQuantityPerOrder = tierRequest.MinQuantityPerOrder,
                        MaxQuantityPerOrder = tierRequest.MaxQuantityPerOrder,
                        TierType = tierRequest.TierType,
                        SaleEndDate = tierRequest.SaleEndDate
                    };

                    _context.PricingTiers.Add(newTier);
                }
            }

            // Recalculate totals
            existing.TotalCapacity = existing.PricingTiers.Sum(t => t.Capacity);
            existing.AvailableTickets = existing.PricingTiers.Sum(t => t.AvailableTickets);
        }

        existing.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return existing;
    }
    public async Task<Event> UpdateStatusAsync(Guid id, EventStatus newStatus)
    {
        var existing = await GetByIdAsync(id)
            ?? throw new EventNotFoundException(id);

        // Prevent invalid transitions
        switch (existing.Status)
        {
            case EventStatus.Draft:
                if (newStatus != EventStatus.Active && newStatus != EventStatus.Cancelled)
                    throw new InvalidOperationException("Draft can only move to Active or Cancelled.");
                break;

            case EventStatus.Active:
                if (newStatus != EventStatus.Completed && newStatus != EventStatus.Cancelled)
                    throw new InvalidOperationException("Active can only move to Completed or Cancelled.");
                break;

            case EventStatus.Completed:
            case EventStatus.Cancelled:
                throw new InvalidOperationException("Finalized events cannot change status.");
        }

        // Additional validation before activation
        if (newStatus == EventStatus.Active)
        {
            if (!existing.PricingTiers.Any())
                throw new InvalidOperationException("Cannot activate event without pricing tiers.");

            if (existing.Date <= DateTime.UtcNow)
                throw new InvalidOperationException("Cannot activate past events.");
        }

        existing.Status = newStatus;
        existing.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return existing;
    }
    public async Task DeleteAsync(Guid id)
    {
        var existing = await _context.Events
            .Include(e => e.Tickets)
            .FirstOrDefaultAsync(e => e.Id == id)
            ?? throw new EventNotFoundException(id);

        if (existing.Status != EventStatus.Draft)
            throw new InvalidOperationException("Only draft events can be deleted.");

        if (existing.Tickets.Any())
            throw new EventDeletionNotAllowedException(id);

        _context.Events.Remove(existing);
        await _context.SaveChangesAsync();
    }
}