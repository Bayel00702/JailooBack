namespace Jailoo.Domain.Enums;

// В БД enum'ы хранятся строками в snake_case (PendingPayment -> "pending_payment").

public enum PartnerStatus { Pending, Active, Blocked }

public enum PropertyType { YurtCamp, Guesthouse, Hotel, Pansionat, Camping, Aframe }

public enum ServiceKind { Meal, Transfer, Tour, Horse, Rental }

public enum PriceUnit { PerPerson, PerPersonDay, PerGroup, PerItem }

/// <summary>
/// 4 основных: PendingPayment -> Paid -> Confirmed -> Completed.
/// Остальные: Expired, Cancelled, Rejected, Refunded (уточнить по схеме из ТЗ, раздел 5).
/// </summary>
public enum BookingStatus
{
    PendingPayment, Paid, Confirmed, Completed,
    Expired, Cancelled, Rejected, Refunded
}

public enum PaymentMode { Deposit, Full }

public enum BookingItemKind { Unit, Service }

public enum PartnerItemStatus { Pending, Confirmed, Rejected }

public enum PaymentStatus { Created, Pending, Succeeded, Failed, Refunded }

public enum PayoutStatus { Planned, Sent, Failed }

public enum ReviewStatus { Pending, Approved, Hidden }

public enum PhotoOwnerType { Location, Property, Unit }
