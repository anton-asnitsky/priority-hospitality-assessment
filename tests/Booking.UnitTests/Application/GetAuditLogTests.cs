using Booking.Application;
using Booking.Application.Abstractions;
using Booking.Application.Audit;
using Booking.Application.Security;
using Booking.Application.Validation;
using Booking.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Application;

public class GetAuditLogTests
{
    private static readonly DateTimeOffset Jan1 = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Admin_gets_a_page_and_the_filter_reaches_the_query()
    {
        var query = new FakeAuditLogQuery(total: 7);
        var filter = new GetAuditLog("Booking", "0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d", Jan1, Jan1.AddDays(1), Page: 3, PageSize: 2);

        var result = await HandleAsync(query, new FakeUser(UserRole.Admin, null), filter);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Page.ShouldBe(3);
        result.Value.PageSize.ShouldBe(2);
        result.Value.TotalCount.ShouldBe(7);
        result.Value.Items.ShouldHaveSingleItem().Action.ShouldBe("Created");
        query.Last.ShouldBe((filter, 4, 2));
    }

    [Fact]
    public async Task Defaults_are_the_first_page_of_fifty()
    {
        var query = new FakeAuditLogQuery(total: 0);

        var result = await HandleAsync(query, new FakeUser(UserRole.Admin, null), new GetAuditLog());

        result.Value.Page.ShouldBe(1);
        result.Value.PageSize.ShouldBe(GetAuditLog.DefaultPageSize);
        query.Last!.Value.Skip.ShouldBe(0);
        query.Last!.Value.Take.ShouldBe(50);
    }

    [Theory]
    [InlineData(UserRole.Staff)]
    [InlineData(UserRole.Guest)]
    [InlineData(null)]
    public async Task Anyone_but_admin_is_refused_even_behind_the_policy(UserRole? role)
    {
        var query = new FakeAuditLogQuery(total: 1);

        var result = await HandleAsync(query, new FakeUser(role, null), new GetAuditLog());

        result.Error.ShouldBe(AuditErrors.AdminOnly);
        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        query.Last.ShouldBeNull();
    }

    [Fact]
    public async Task Anonymous_is_refused()
    {
        var query = new FakeAuditLogQuery(total: 1);

        var result = await HandleAsync(query, new AnonymousUser(), new GetAuditLog());

        result.Error.ShouldBe(AuditErrors.AdminOnly);
        query.Last.ShouldBeNull();
    }

    public static TheoryData<GetAuditLog, string, string> InvalidFilters => new()
    {
        { new GetAuditLog(EntityId: "abc"), "entityType", "required" },
        { new GetAuditLog(EntityType: "Book ing"), "entityType", "invalid_value" },
        { new GetAuditLog(EntityType: new string('a', 65)), "entityType", "invalid_value" },
        { new GetAuditLog(EntityType: "Booking", EntityId: "a'b"), "entityId", "invalid_value" },
        { new GetAuditLog(From: Jan1, To: Jan1), "to", "invalid_value" },
        { new GetAuditLog(From: Jan1, To: Jan1.AddTicks(-1)), "to", "invalid_value" },
        { new GetAuditLog(Page: 0), "page", "invalid_value" },
        { new GetAuditLog(Page: GetAuditLog.MaxPage + 1), "page", "invalid_value" },
        { new GetAuditLog(PageSize: 0), "pageSize", "invalid_value" },
        { new GetAuditLog(PageSize: GetAuditLog.MaxPageSize + 1), "pageSize", "invalid_value" },
    };

    [Theory]
    [MemberData(nameof(InvalidFilters))]
    public async Task Invalid_filters_are_field_errors(GetAuditLog filter, string field, string code)
    {
        var query = new FakeAuditLogQuery(total: 1);

        var result = await HandleAsync(query, new FakeUser(UserRole.Admin, null), filter);

        var error = result.Error.ShouldBeOfType<ValidationError>().Errors.ShouldHaveSingleItem();
        error.Field.ShouldBe(field);
        error.Code.ShouldBe(code);
        query.Last.ShouldBeNull();
    }

    [Fact]
    public async Task Open_ended_windows_and_an_entity_type_alone_are_valid()
    {
        var query = new FakeAuditLogQuery(total: 0);
        var user = new FakeUser(UserRole.Admin, null);

        (await HandleAsync(query, user, new GetAuditLog(From: Jan1))).IsSuccess.ShouldBeTrue();
        (await HandleAsync(query, user, new GetAuditLog(To: Jan1))).IsSuccess.ShouldBeTrue();
        (await HandleAsync(query, user, new GetAuditLog(EntityType: "Booking"))).IsSuccess.ShouldBeTrue();
    }

    private static async Task<Result<AuditLogPage>> HandleAsync(FakeAuditLogQuery query, ICurrentUser user, GetAuditLog request)
    {
        await using var provider = new ServiceCollection()
            .AddApplication()
            .AddSingleton(user)
            .AddSingleton<IAuditLogQuery>(query)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IQueryHandler<GetAuditLog, AuditLogPage>>()
            .HandleAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed class FakeAuditLogQuery(int total) : IAuditLogQuery
    {
        public (GetAuditLog Filter, int Skip, int Take)? Last { get; private set; }

        public Task<(IReadOnlyList<AuditLogRecord> Items, int TotalCount)> FindAsync(GetAuditLog filter, int skip, int take, CancellationToken cancellationToken)
        {
            Last = (filter, skip, take);
            IReadOnlyList<AuditLogRecord> items = total == 0
                ? []
                : [new AuditLogRecord(1, "Created", "Booking", "0194a2d7-3b1e-7f4c-a5d6-8e9f0a1b2c3d", null, Jan1, null, null)];
            return Task.FromResult((items, total));
        }
    }

    private sealed class AnonymousUser : ICurrentUser
    {
        public bool IsAuthenticated => false;

        public Guid? UserId => null;

        public UserRole? Role => null;

        public Guid? GuestId => null;
    }
}
