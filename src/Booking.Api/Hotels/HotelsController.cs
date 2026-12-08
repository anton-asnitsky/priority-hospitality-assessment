using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Hotels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Booking.Api.Hotels;

/// <summary>
/// <c>GET /api/hotels</c> (F-72, B-10): the hotel catalogue for the search page's hotel selector. Anonymous like the
/// availability search; public reference data with no personal data, served from memory (<see cref="IHotelDirectory"/>).
/// </summary>
[ApiController]
[Route("api/hotels")]
public sealed class HotelsController(IQueryHandler<ListHotels, HotelListDto> listHotels) : ControllerBase
{
    /// <summary>Browsers and the gateway may keep the list this long; hotels change only with a migration.</summary>
    public const int MaxAgeSeconds = 300;

    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType<HotelListDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var result = await listHotels.HandleAsync(new ListHotels(), cancellationToken);
        if (!result.IsSuccess)
        {
            return this.Problem(result.Error);
        }

        Response.Headers.CacheControl = $"public, max-age={MaxAgeSeconds}";
        return Ok(result.Value);
    }
}
