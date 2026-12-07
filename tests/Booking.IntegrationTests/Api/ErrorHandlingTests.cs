using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Booking.Api.Errors;
using Booking.Application.Abstractions;
using Booking.Application.Validation;
using Booking.Domain.Common;
using Booking.IntegrationTests.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Api;

/// <summary>F-17: every error is ProblemDetails with <c>code</c> and <c>traceId</c>, and none discloses internals.</summary>
public class ErrorHandlingTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unhandled_exception_is_a_bare_500()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/test/errors/throw", UriKind.Relative), Ct);

        var problem = await ProblemAsync(response, HttpStatusCode.InternalServerError, "internal_error");
        problem.GetProperty("type").GetString().ShouldBe(ApiProblems.ServerErrorType);
        problem.GetProperty("title").GetString().ShouldBe("An unexpected error occurred.");
        var body = problem.GetRawText();
        body.ShouldNotContain(ErrorProbeController.Secret);
        body.ShouldNotContain("InvalidOperationException");
        body.ShouldNotContain("at Booking.");
        problem.TryGetProperty("detail", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Domain_error_maps_to_its_status_type_and_code()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/test/errors/room-not-found", UriKind.Relative), Ct);

        var problem = await ProblemAsync(response, HttpStatusCode.NotFound, "room_not_found");
        problem.GetProperty("type").GetString().ShouldBe("https://hotel-booking.example/problems/room-not-found");
        problem.GetProperty("title").GetString().ShouldBe("Room not found");
    }

    [Fact]
    public async Task Concurrent_change_is_a_409_concurrency_conflict()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/test/errors/concurrency", UriKind.Relative), Ct);

        await ProblemAsync(response, HttpStatusCode.Conflict, "concurrency_conflict");
    }

    [Fact]
    public async Task Problems_are_json_even_when_the_client_asks_for_html()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/errors/concurrency");
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, Ct);

        await ProblemAsync(response, HttpStatusCode.Conflict, "concurrency_conflict");
    }

    [Fact]
    public async Task Failed_rules_are_validation_problem_details_keyed_by_field()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/test/errors/stay", new { checkIn = "2020-01-10", checkOut = "2020-01-10" }, Ct);

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("type").GetString().ShouldBe(ApiProblems.ValidationType);
        problem.GetProperty("errors").GetProperty("checkIn")[0].GetString().ShouldBe("Choose a check-in date from today onwards (hotel time).");
        problem.GetProperty("errors").GetProperty("checkOut")[0].GetString().ShouldBe("Check-out must be after check-in.");
        problem.GetProperty("errorCodes").GetProperty("checkIn")[0].GetString().ShouldBe(StayDateCodes.CheckInInPast);
        problem.GetProperty("errorCodes").GetProperty("checkOut")[0].GetString().ShouldBe(StayDateCodes.CheckOutAfterCheckIn);
    }

    [Fact]
    public async Task Valid_request_passes_validation()
    {
        using var client = factory.CreateClient();
        var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        using var response = await client.PostAsJsonAsync("/test/errors/stay", new { checkIn, checkOut = checkIn.AddDays(3) }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Model_binding_failures_use_the_same_shape()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/test/errors/annotated", new { name = "" }, Ct);

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errors").TryGetProperty("name", out _).ShouldBeTrue();
        problem.GetProperty("errorCodes").GetProperty("name")[0].GetString().ShouldBe("invalid_value");
    }

    [Fact]
    public async Task Malformed_json_is_reported_without_serializer_internals()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("""{ "checkIn": "not-a-date", "checkOut": "2027-01-12" }""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(new Uri("/test/errors/stay", UriKind.Relative), content, Ct);

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty("checkIn")[0].GetString().ShouldBe("invalid_format");
        var body = problem.GetRawText();
        body.ShouldNotContain("System.");
        body.ShouldNotContain("LineNumber");
    }

    [Fact]
    public async Task Unsupported_media_type_is_a_problem()
    {
        using var client = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);
        using var content = new StringContent("checkIn=2027-01-10", Encoding.UTF8, "text/plain");

        using var response = await client.PostAsync(new Uri("/test/errors/stay", UriKind.Relative), content, Ct);

        await ProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "unsupported_media_type");
    }

    [Fact]
    public async Task Unknown_route_and_wrong_method_are_problems()
    {
        using var client = await factory.CreateClientAsAsync("guest1", AuthApiFactory.GuestPassword);

        using var notFound = await client.GetAsync(new Uri("/api/does-not-exist", UriKind.Relative), Ct);
        using var wrongMethod = await client.DeleteAsync(new Uri("/test/errors/stay", UriKind.Relative), Ct);

        await ProblemAsync(notFound, HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(wrongMethod, HttpStatusCode.MethodNotAllowed, "method_not_allowed");
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        problem.GetProperty("code").GetString().ShouldBe(code);
        problem.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
        return problem;
    }
}

/// <summary>Test-only endpoints that fail in each way the API must answer with ProblemDetails.</summary>
[ApiController]
[AllowAnonymous]
[Route("test/errors")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "MVC only discovers instance actions.")]
public sealed class ErrorProbeController(IHotelClock clock) : ControllerBase
{
    public const string Secret = "connection-string-password=hunter2";

    [HttpGet("throw")]
    public IActionResult Throw() => throw new InvalidOperationException(Secret);

    [HttpGet("room-not-found")]
    public IActionResult RoomNotFound() => this.Problem(DomainError.NotFound("room_not_found", "Room not found"));

    [HttpGet("concurrency")]
    public IActionResult Concurrency() => throw new DbUpdateConcurrencyException();

    [HttpPost("stay")]
    public async Task<IActionResult> Stay(StayRequest request, CancellationToken cancellationToken)
    {
        var error = await RequestValidation.ValidateAsync(request, [new StayDatesValidator<StayRequest>(clock)], cancellationToken);
        return error is null ? NoContent() : this.Problem(error);
    }

    [HttpPost("annotated")]
    public IActionResult Annotated(AnnotatedRequest request) => Ok(request);
}

public sealed record StayRequest(DateOnly CheckIn, DateOnly CheckOut) : IStayDates;

public sealed record AnnotatedRequest([Required, StringLength(10, MinimumLength = 1)] string Name);
