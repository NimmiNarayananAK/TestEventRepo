using EventTicketing.Infrastructure.Data;
using EventTicketing.Infrastructure.Entities;
using EventTicketing.Infrastructure.Enums;
using EventTicketing.Infrastructure.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace EventTicketing.Infrastructure.Services;

public class TicketService : ITicketService
{
    private readonly EventTicketingDbContext _context;
    private readonly ILogger<TicketService> _logger;

    public TicketService(
        EventTicketingDbContext context,
        ILogger<TicketService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<Ticket>> PurchaseAsync(Guid eventId, Guid pricingTierId, int quantity, string purchaserName, string purchaserEmail)
    {
        _logger.LogInformation("Starting ticket purchase for Tier {TierId}", pricingTierId);

        // InMemory provider does not support transactions — use a null transaction for tests
        var isInMemory = _context.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory";
        IDbContextTransaction? transaction = isInMemory
            ? null
            : await _context.Database.BeginTransactionAsync();

        try
        {
            var tier = await _context.PricingTiers
                .FirstOrDefaultAsync(p => p.Id == pricingTierId && p.EventId == eventId)
                ?? throw new KeyNotFoundException("Pricing tier not found for this event.");

            // Enforce Early Bird expiry
            if (!tier.IsSaleActive(DateTime.UtcNow))
                throw new EarlyBirdExpiredException(tier.Name, tier.SaleEndDate!.Value);

            // Enforce tier-specific order quantity limits
            if (quantity < tier.MinQuantityPerOrder)
                throw new InvalidOperationException(
                    $"Minimum order quantity for '{tier.Name}' is {tier.MinQuantityPerOrder}.");

            if (quantity > tier.MaxQuantityPerOrder)
                throw new InvalidOperationException(
                    $"Maximum order quantity for '{tier.Name}' is {tier.MaxQuantityPerOrder}.");

            if (tier.AvailableTickets < quantity)
                throw InsufficientTicketsException.ForTier(tier.Name, quantity, tier.AvailableTickets);

            var eventEntity = await _context.Events.FindAsync(eventId)
                ?? throw new EventNotFoundException(eventId);

            if (eventEntity.Status != EventStatus.Active)
                throw new InvalidOperationException("Tickets can only be purchased for Active events.");

            if (eventEntity.AvailableTickets < quantity)
                throw InsufficientTicketsException.ForEvent(
                    eventId, quantity, eventEntity.AvailableTickets);

            var now = DateTime.UtcNow;
            var tickets = Enumerable.Range(0, quantity).Select(_ => new Ticket
            {
                Id = Guid.NewGuid(),
                EventId = eventId,
                PricingTierId = pricingTierId,
                PurchaserName = purchaserName,
                PurchaserEmail = purchaserEmail,
                PricePaid = tier.Price,
                PurchasedAt = now,
                Status = TicketStatus.Active,
                TicketNumber = GenerateTicketNumber(eventId)
            }).ToList();

            _context.Tickets.AddRange(tickets);
            tier.AvailableTickets -= quantity;
            eventEntity.AvailableTickets -= quantity;
            await _context.SaveChangesAsync();

            if (transaction != null)
                await transaction.CommitAsync();

            _logger.LogInformation("Tickets purchased successfully for {Email}", purchaserEmail);
            return tickets;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            if (transaction != null)
                await transaction.RollbackAsync();

            _logger.LogError(ex, "Concurrency conflict during ticket purchase");
            throw new InvalidOperationException("Another purchase occurred simultaneously. Please retry.");
        }
        catch (Exception ex)
        {
            if (transaction != null)
                await transaction.RollbackAsync();

            throw;
        }
        finally
        {
            if (transaction != null)
                await transaction.DisposeAsync();
        }
    }

    public async Task<(int TotalAvailable, IEnumerable<PricingTier> Tiers)> GetAvailabilityAsync(Guid eventId)
    {
        var eventEntity = await _context.Events
            .Include(e => e.PricingTiers)
            .FirstOrDefaultAsync(e => e.Id == eventId && e.Status.Equals(EventStatus.Active))
            ?? throw new EventNotFoundException(eventId);

        return (eventEntity.AvailableTickets, eventEntity.PricingTiers);
    }

    public async Task<List<Ticket>> GetTicketsForEventAsync(Guid eventId)
    {
        return await _context.Tickets
            .Include(t => t.PricingTier)
            .Where(t => t.EventId == eventId)// && t.Status == TicketStatus.Active)
            .ToListAsync();
    }

    //private static string GenerateTicketNumber(Guid eventId)
    //    => $"TKT-{eventId.ToString()[..8].ToUpper()}-{Guid.NewGuid().ToString()[..8].ToUpper()}";
    public async Task CancelAsync(Guid eventId, Guid ticketId)
    {
        var ticket = await _context.Tickets
            .Include(t => t.Event)
            .Include(t => t.PricingTier)
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.EventId == eventId)
            ?? throw new KeyNotFoundException("Ticket not found.");

        if (ticket.Status == TicketStatus.Cancelled)
            throw new InvalidOperationException("Ticket already cancelled.");

        // Prevent cancellation after event date
        if (ticket.Event.Date < DateTime.UtcNow)
            throw new InvalidOperationException("Cannot cancel tickets after the event date.");

        // Update status
        ticket.Status = TicketStatus.Cancelled;

        // Restore inventory
        ticket.PricingTier.AvailableTickets += 1;
        ticket.Event.AvailableTickets += 1;

        await _context.SaveChangesAsync();
    }
    private static string GenerateTicketNumber(Guid eventId)
        => $"TKT-{DateTime.UtcNow:yyyyMMdd}-{eventId.ToString("N")[..6].ToUpper()}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
}