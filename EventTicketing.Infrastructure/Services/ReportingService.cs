using EventTicketing.Infrastructure.Data;
using EventTicketing.Infrastructure.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace EventTicketing.Infrastructure.Services;

public class ReportingService : IReportingService
{
    private readonly EventTicketingDbContext _context;

    public ReportingService(EventTicketingDbContext context)
    {
        _context = context;
    }

    public async Task<EventSalesSummary> GetSalesSummaryAsync(Guid eventId)
    {
        var eventEntity = await _context.Events
            .Include(e => e.PricingTiers)
            .Include(e => e.Tickets)
            .FirstOrDefaultAsync(e => e.Id == eventId)
            ?? throw new EventNotFoundException(eventId);

        var tierBreakdown = eventEntity.PricingTiers.Select(tier =>
        {
            var tierTickets = eventEntity.Tickets.Where(t => t.PricingTierId == tier.Id).ToList();
            return new TierSalesSummary(
                tier.Name,
                tierTickets.Count,
                tierTickets.Sum(t => t.PricePaid),
                tier.AvailableTickets);
        });

        return new EventSalesSummary(
            eventEntity.Id,
            eventEntity.Name,
            eventEntity.Tickets.Count,
            eventEntity.Tickets.Sum(t => t.PricePaid),
            eventEntity.AvailableTickets,
            tierBreakdown);
    }

    public async Task<IEnumerable<EventSalesSummary>> GetAllSalesSummariesAsync()
    {
        // Single query loads all events with related data — no N+1 queries
        var events = await _context.Events
            .Include(e => e.PricingTiers)
            .Include(e => e.Tickets)
            .OrderBy(e => e.Date)
            .ToListAsync();

        return events.Select(e =>
        {
            var tierBreakdown = e.PricingTiers.Select(tier =>
            {
                var tierTickets = e.Tickets.Where(t => t.PricingTierId == tier.Id).ToList();
                return new TierSalesSummary(
                    tier.Name,
                    tierTickets.Count,
                    tierTickets.Sum(t => t.PricePaid),
                    tier.AvailableTickets);
            });

            return new EventSalesSummary(
                e.Id,
                e.Name,
                e.Tickets.Count,
                e.Tickets.Sum(t => t.PricePaid),
                e.AvailableTickets,
                tierBreakdown);
        });
    }
}