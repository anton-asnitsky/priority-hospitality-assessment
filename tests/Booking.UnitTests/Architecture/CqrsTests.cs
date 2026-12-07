using System.Reflection;
using Booking.Application.Abstractions;
using Booking.Application.Bookings;
using Booking.Application.Rooms;

namespace Booking.UnitTests.Architecture;

/// <summary>
/// F-55 (B-22, ADR 0003 / 0007): commands decide on the write model and commit; queries read and never commit.
/// Read ports end in <c>Query</c> (availability, guest history, audit log, contacts, inventory).
/// </summary>
public class CqrsTests
{
    private static readonly Assembly Application = typeof(Booking.Application.AssemblyReference).Assembly;

    public static TheoryData<Type> CommandHandlers => Handlers(typeof(ICommandHandler<,>));

    public static TheoryData<Type> QueryHandlers => Handlers(typeof(IQueryHandler<,>));

    [Theory]
    [MemberData(nameof(CommandHandlers))]
    public void A_command_handler_decides_on_the_write_model_only(Type handler)
    {
        var readPorts = Dependencies(handler).Where(IsReadPort).ToList();

        readPorts.ShouldBeEmpty($"{handler.Name} must not decide on read models");
    }

    [Theory]
    [MemberData(nameof(QueryHandlers))]
    public void A_query_handler_never_commits(Type handler) =>
        Dependencies(handler).ShouldNotContain(typeof(IUnitOfWork), $"{handler.Name} is a query");

    [Fact]
    public void The_lists_and_the_search_read_the_read_models()
    {
        Dependencies(Handler(typeof(GetGuestBookings))).ShouldContain(typeof(IGuestBookingsQuery));
        Dependencies(Handler(typeof(SearchAvailability))).ShouldContain(typeof(IAvailabilityQuery));
    }

    [Fact]
    public void Every_handler_is_a_command_or_a_query()
    {
        var handlers = Application.GetTypes().Where(t => t.Name.EndsWith("Handler", StringComparison.Ordinal) && !t.IsInterface);

        handlers.ShouldAllBe(t => t.GetInterfaces().Any(i =>
            i.IsGenericType && (i.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) || i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>))));
    }

    private static TheoryData<Type> Handlers(Type contract)
    {
        var data = new TheoryData<Type>();
        foreach (var type in Application.GetTypes().Where(t => !t.IsAbstract && Implements(t, contract)))
        {
            data.Add(type);
        }

        return data;
    }

    private static Type Handler(Type request) =>
        Application.GetTypes().Single(t => !t.IsGenericTypeDefinition && t.GetInterfaces().Any(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>) && i.GetGenericArguments()[0] == request));

    private static bool Implements(Type type, Type contract) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == contract);

    private static IEnumerable<Type> Dependencies(Type handler) =>
        handler.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);

    private static bool IsReadPort(Type type) => type.IsInterface && type.Name.EndsWith("Query", StringComparison.Ordinal);
}
