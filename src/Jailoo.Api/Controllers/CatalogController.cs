using Jailoo.Application.Catalog;
using Microsoft.AspNetCore.Mvc;

namespace Jailoo.Api.Controllers;

[ApiController]
[Route("api/v1")]
public class CatalogController(ICatalogService catalog, IAvailabilityService availability) : ControllerBase
{
    [HttpGet("regions")]
    public async Task<IActionResult> Regions(CancellationToken ct) =>
        Ok(await catalog.GetRegionsAsync(Lang.From(Request), ct));

    [HttpGet("locations")]
    public async Task<IActionResult> Locations([FromQuery] string? region, [FromQuery] string? q, CancellationToken ct) =>
        Ok(await catalog.GetLocationsAsync(region, q, Lang.From(Request), ct));

    [HttpGet("locations/{slug}")]
    public async Task<IActionResult> Location(string slug, CancellationToken ct) =>
        Ok(await catalog.GetLocationAsync(slug, Lang.From(Request), ct));

    [HttpGet("locations/{slug}/services")]
    public async Task<IActionResult> LocationServices(string slug, CancellationToken ct) =>
        Ok(await catalog.GetLocationServicesAsync(slug, Lang.From(Request), ct));

    [HttpGet("properties/{id:guid}")]
    public async Task<IActionResult> Property(Guid id, CancellationToken ct) =>
        Ok(await catalog.GetPropertyAsync(id, Lang.From(Request), ct));

    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] SearchQuery query, CancellationToken ct) =>
        Ok(await availability.SearchAsync(query, Lang.From(Request), ct));

    [HttpGet("units/{id:guid}/calendar")]
    public async Task<IActionResult> Calendar(Guid id, [FromQuery] string? month, CancellationToken ct) =>
        Ok(await availability.GetCalendarAsync(id, month, ct));
}
