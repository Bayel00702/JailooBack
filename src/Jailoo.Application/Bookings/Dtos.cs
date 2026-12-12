using Jailoo.Application.Catalog;

namespace Jailoo.Application.Bookings;

public class CreateBookingRequest : QuoteRequest
{
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
}

public record BookingItemDto(
    string Kind, string Name, DateOnly DateFrom, DateOnly DateTo, int Quantity,
    int UnitPrice, int LineTotal, string PartnerStatus,
    DateOnly? ServiceDate = null, string? ServiceTime = null, string? MeetingPoint = null,
    string? Direction = null, int? People = null);

public record PartnerContactDto(string Name, string Phone);

public record BookingListItemDto(
    Guid Id, string Code, string Status, DateOnly CheckIn, DateOnly CheckOut,
    int Total, int AmountDueOnline, DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt);

/// <summary>PartnerContacts заполняется только после оплаты (paid/confirmed/completed).</summary>
public record BookingDetailDto(
    Guid Id, string Code, string Status, DateOnly CheckIn, DateOnly CheckOut, int Adults, int Children,
    string ContactName, string ContactPhone, int Subtotal, int Discount, int Total, int CommissionTotal,
    int AmountDueOnline, int PayOnSiteTotal, string PaymentMode, DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt,
    int CancellationDays, int? RefundIfCancelledNow,
    IReadOnlyList<BookingItemDto> Items, IReadOnlyList<PartnerContactDto>? PartnerContacts);

public record CancelResultDto(string Status, int RefundAmount);

public interface IBookingService
{
    Task<BookingDetailDto> CreateAsync(Guid userId, CreateBookingRequest request, string lang, CancellationToken ct);
    Task<IReadOnlyList<BookingListItemDto>> ListAsync(Guid userId, CancellationToken ct);
    Task<BookingDetailDto> GetAsync(Guid userId, Guid bookingId, string lang, CancellationToken ct);
    Task<CancelResultDto> CancelAsync(Guid userId, Guid bookingId, CancellationToken ct);
}
