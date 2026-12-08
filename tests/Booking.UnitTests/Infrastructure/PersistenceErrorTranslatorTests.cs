using Booking.Application.Abstractions;
using Booking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.UnitTests.Infrastructure;

/// <summary>Exclusion and foreign-key outcomes are checked against a real database in the integration tests.</summary>
public class PersistenceErrorTranslatorTests
{
    private readonly PersistenceErrorTranslator _translator = new();

    [Fact]
    public void Concurrent_change_is_a_concurrency_conflict() =>
        _translator.Translate(new DbUpdateConcurrencyException()).ShouldBe(PersistenceErrors.ConcurrencyConflict);

    [Theory]
    [InlineData(PostgresErrorCodes.SerializationFailure, "concurrency_conflict")]
    [InlineData(PostgresErrorCodes.DeadlockDetected, "concurrency_conflict")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "duplicate")]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, "invalid_reference")]
    [InlineData(PostgresErrorCodes.CheckViolation, "invalid_request")]
    public void Known_sql_states_are_translated_even_when_wrapped(string sqlState, string code)
    {
        var wrapped = new DbUpdateException("save failed", new PostgresException("db said no", "ERROR", "ERROR", sqlState));

        _translator.Translate(wrapped)!.Code.ShouldBe(code);
    }

    [Fact]
    public void Deadlock_is_found_inside_efs_transient_failure_wrapper()
    {
        var wrapped = new InvalidOperationException("transient", new DbUpdateException("save failed", new PostgresException("deadlock", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected)));

        PersistenceErrorTranslator.IsDeadlock(wrapped).ShouldBeTrue();
        PersistenceErrorTranslator.IsDeadlock(new DbUpdateException("x", new PostgresException("x", "ERROR", "ERROR", PostgresErrorCodes.ExclusionViolation))).ShouldBeFalse();
    }

    [Fact]
    public void Exclusion_violation_of_another_constraint_is_not_an_overlap() =>
        _translator.Translate(new PostgresException("other", "ERROR", "ERROR", PostgresErrorCodes.ExclusionViolation)).ShouldBeNull();

    [Fact]
    public void Unknown_failures_are_left_to_the_500_handler()
    {
        _translator.Translate(new InvalidOperationException("boom")).ShouldBeNull();
        _translator.Translate(new PostgresException("disk full", "ERROR", "ERROR", PostgresErrorCodes.DiskFull)).ShouldBeNull();
    }

    [Fact]
    public void A_taken_stream_version_is_a_concurrency_conflict()
    {
        var taken = new PostgresException(
            "duplicate key", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: BookingConstraints.StreamVersion);

        _translator.Translate(new DbUpdateException("save failed", taken)).ShouldBe(PersistenceErrors.ConcurrencyConflict);
    }

    [Fact]
    public void A_taken_room_night_is_room_unavailable()
    {
        var taken = new PostgresException(
            "duplicate key", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation, constraintName: BookingConstraints.RoomNight);

        _translator.Translate(new DbUpdateException("save failed", taken)).ShouldBe(PersistenceErrors.RoomUnavailable);
    }
}
