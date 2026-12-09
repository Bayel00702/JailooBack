namespace Jailoo.Application.Bookings;

public record VoucherItemDto(string Name, DateOnly DateFrom, DateOnly DateTo, int Quantity);
public record VoucherPartnerDto(string Name, string Phone, int PayOnSite);
public record VoucherPlaceDto(string Name, double Lat, double Lng, string HowToGet, string ImportantNotes);

public record VoucherDto(
    string Code, string Status, DateOnly CheckIn, DateOnly CheckOut, int Nights, int Adults, int Children,
    string GuestName, string GuestPhone, IReadOnlyList<VoucherItemDto> Items,
    IReadOnlyList<VoucherPartnerDto> Partners, VoucherPlaceDto? Place,
    int CancellationDays, int PaidOnline, int PayOnSiteTotal);

public interface IVoucherService
{
    Task<VoucherDto> GetAsync(Guid userId, Guid bookingId, string lang, CancellationToken ct);
}
