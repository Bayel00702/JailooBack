using Jailoo.Domain.Enums;

namespace Jailoo.Application.Availability;

/// <summary>Всё, что нужно знать о юните для проверки доступности и расчёта цены на период.</summary>
public record UnitState(
    Guid UnitId, Guid PartnerId, Guid PropertyId, Guid LocationId, int BasePrice,
    string UnitNameRu, string UnitNameKy, string PropertyNameRu, string PropertyNameKy,
    PropertyType PropertyType, bool Verified, UnitAvailabilityInput Input);
