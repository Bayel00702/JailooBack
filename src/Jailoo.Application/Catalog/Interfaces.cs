using Jailoo.Application.Availability;

namespace Jailoo.Application.Catalog;

public interface ICatalogService
{
    Task<IReadOnlyList<RegionDto>> GetRegionsAsync(string lang, CancellationToken ct);
    Task<IReadOnlyList<LocationListItemDto>> GetLocationsAsync(string? regionSlug, string? q, string lang, CancellationToken ct);
    Task<LocationDetailDto> GetLocationAsync(string slug, string lang, CancellationToken ct);
    Task<IReadOnlyList<ServiceDto>> GetLocationServicesAsync(string slug, string lang, CancellationToken ct);
    Task<PropertyDetailDto> GetPropertyAsync(Guid id, string lang, CancellationToken ct);
}

public interface IAvailabilityService
{
    Task<IReadOnlyDictionary<Guid, UnitState>> LoadUnitStatesAsync(IReadOnlyCollection<Guid> unitIds, DatePeriod stay, CancellationToken ct);
    Task<IReadOnlyList<SearchResultDto>> SearchAsync(SearchQuery query, string lang, CancellationToken ct);
    Task<IReadOnlyList<CalendarDayDto>> GetCalendarAsync(Guid unitId, string? month, CancellationToken ct);
}

public interface IQuoteService
{
    Task<QuoteDto> QuoteAsync(QuoteRequest request, string lang, Guid? userId, CancellationToken ct);
}
