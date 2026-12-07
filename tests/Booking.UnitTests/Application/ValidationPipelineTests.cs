using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Validation;
using Booking.Domain.Common;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Application;

public class ValidationPipelineTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<CallCounter>();
        services.AddScoped<IValidator<RenameGuest>, RenameGuestValidator>();
        services.AddScoped<IValidator<FindGuest>, FindGuestValidator>();
        services.AddHandlersFrom(typeof(ValidationPipelineTests).Assembly);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    [Fact]
    public async Task Invalid_command_returns_field_errors_and_never_reaches_the_handler()
    {
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RenameGuest, string>>();

        var result = await handler.HandleAsync(new RenameGuest(FirstName: ""), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        var error = result.Error.ShouldBeOfType<ValidationError>();
        error.Code.ShouldBe("validation_failed");
        error.Type.ShouldBe(ErrorType.Validation);
        error.Errors.ShouldHaveSingleItem().ShouldBe(new FieldError("firstName", "first_name_required", "First name is required."));
        provider.GetRequiredService<CallCounter>().Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Valid_command_reaches_the_handler()
    {
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<RenameGuest, string>>();

        var result = await handler.HandleAsync(new RenameGuest("Avery"), TestContext.Current.CancellationToken);

        result.Value.ShouldBe("Avery");
        provider.GetRequiredService<CallCounter>().Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Queries_are_validated_too()
    {
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<IQueryHandler<FindGuest, int>>();

        (await handler.HandleAsync(new FindGuest(0), TestContext.Current.CancellationToken)).Error.ShouldBeOfType<ValidationError>();
        (await handler.HandleAsync(new FindGuest(7), TestContext.Current.CancellationToken)).Value.ShouldBe(7);
    }

    [Theory]
    [InlineData("CheckIn", "checkIn")]
    [InlineData("Guest.Email", "guest.email")]
    [InlineData("roomId", "roomId")]
    [InlineData("Items[0].Name", "items[0].name")]
    public void Field_names_are_camel_case(string propertyPath, string expected) =>
        RequestValidation.ToCamelCase(propertyPath).ShouldBe(expected);

    [Fact]
    public async Task Handlers_resolve_only_through_the_validation_decorator()
    {
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<ICommandHandler<RenameGuest, string>>().GetType().Name.ShouldStartWith("ValidatingCommandHandler");
        scope.ServiceProvider.GetRequiredService<IQueryHandler<FindGuest, int>>().GetType().Name.ShouldStartWith("ValidatingQueryHandler");
        scope.ServiceProvider.GetService<RenameGuestHandler>().ShouldBeNull();
    }

    [Theory]
    [InlineData("NotEmptyValidator", "not_empty")]
    [InlineData("GreaterThanValidator", "greater_than")]
    [InlineData("checkin_in_past", "checkin_in_past")]
    public void Default_error_codes_never_expose_type_names(string errorCode, string expected) =>
        RequestValidation.ToErrorCode(errorCode).ShouldBe(expected);

    [Fact]
    public void A_validation_error_needs_a_field_error() =>
        Should.Throw<ArgumentException>(() => new ValidationError([]));

    public sealed record RenameGuest(string FirstName);

    public sealed record FindGuest(int Id);

    public sealed class CallCounter
    {
        public int Calls { get; set; }
    }

    public sealed class RenameGuestHandler(CallCounter counter) : ICommandHandler<RenameGuest, string>
    {
        public Task<Result<string>> HandleAsync(RenameGuest command, CancellationToken cancellationToken)
        {
            counter.Calls++;
            return Task.FromResult(Result.Success(command.FirstName));
        }
    }

    public sealed class FindGuestHandler : IQueryHandler<FindGuest, int>
    {
        public Task<Result<int>> HandleAsync(FindGuest query, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(query.Id));
    }

    public sealed class RenameGuestValidator : AbstractValidator<RenameGuest>
    {
        public RenameGuestValidator() =>
            RuleFor(c => c.FirstName).NotEmpty().WithErrorCode("first_name_required").WithMessage("First name is required.");
    }

    public sealed class FindGuestValidator : AbstractValidator<FindGuest>
    {
        public FindGuestValidator() => RuleFor(q => q.Id).GreaterThan(0);
    }
}
