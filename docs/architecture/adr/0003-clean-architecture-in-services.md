# ADR 0003 - Clean Architecture inside services

- **Status:** Accepted (G2, 2026-12-06)
- **Date:** 2026-12-06
- **Deciders:** `arch-architecture-lead` (approver), `arch-software-architect` (author), `dev-tech-leader`, `dba-tech-leader`; Anton at G2
- **Traces:** R-01, R-03, R-32, B-06, B-21, B-22; F-01, F-13, F-17, F-18, F-53, F-54, F-55

## Context and problem statement

The brief weighs "code quality and architectural decisions over feature
completeness". The Booking service must be small enough to build in ~2 hours
(M1), yet grow into pricing integration, caching, messaging, event sourcing and
CQRS (M5) without rewrites. Later services (Pricing, Notification, Analytics,
Loyalty) have much thinner domains. How should code be structured inside a service?

## Decision drivers

- Business rules (stay period, overlap, pricing, status transitions) testable without a database or web host
- Infrastructure (pricing provider, cache, broker, event store) swappable behind ports without touching use cases
- Layout fixed by the project (`Booking.Domain | Application | Infrastructure | Api`, F-01)
- Low ceremony: one developer, 2-hour budget for M1
- Clear for reviewers; enforceable, not just a convention

## Considered options

1. **Clean Architecture (4 projects) with explicit command/query handlers and ports**
2. Single ASP.NET project with folders (vertical slices, DbContext in endpoints)
3. Clean Architecture + MediatR + AutoMapper + generic repository ("template" style)

| Option | Pros | Cons |
|--------|------|------|
| 1 | Dependency rule enforced by project references; domain unit-testable; ports are the evolution seams (static -> HTTP pricing, no-op -> Redis cache, in-process -> outbox) | More projects and DI wiring than a tiny service needs |
| 2 | Fastest to write; least indirection | Business rules leak into endpoints and EF queries; M5 changes ripple everywhere; weak evidence of design skill |
| 3 | Familiar to many .NET teams | MediatR is moving to a commercial licence; AutoMapper prohibited by our stack rules (reflection mapping); generic repositories hide EF capabilities; ceremony without benefit |

## Decision outcome

**Chosen: option 1 for Booking; proportionate structure for the other services.**

Booking projects and the dependency rule (inner layers know nothing of outer ones):

| Project | Contains | References |
|---------|----------|------------|
| `Booking.Domain` | `Booking` aggregate (`Create`, `ChangeStay`, `Cancel`), `Room`, `Guest`, value objects `StayPeriod`, `Money`, domain events (`BookingCreated` ...), domain errors | nothing |
| `Booking.Application` | Command handlers (`CreateBooking`, `ChangeBooking`, `CancelBooking`), query handlers (`SearchAvailability`, `GetBooking`, `GetGuestBookings`), FluentValidation validators, DTOs (records) + explicit mapping, **ports**: `IBookingRepository`, `IUnitOfWork`, `IAvailabilityQuery`, `IPricingProvider`, `IAvailabilityCache`, `IClock`, `ICurrentUser`; from M5 `IMessagePublisher` (outbox enqueue) | Domain |
| `Booking.Infrastructure` | EF Core `DbContext` + Npgsql configurations and migrations, repositories, SaveChanges interceptor (audit -> later event store + outbox), `StaticPricingProvider` (M1) / `PricingServiceClient` (M5), Redis cache (M5), outbox + RabbitMQ adapters from `BuildingBlocks.Messaging` (M5, [ADR 0006](0006-async-messaging-with-outbox.md)) | Application, Domain |
| `Booking.Api` | Thin controllers, JWT auth + policies, ProblemDetails / exception mapping (`23P01` -> 409), Swagger, health, SignalR hub (M6), composition root | all (composition only) |
| `Booking.Contracts` (M5) | Integration event records matching `docs/architecture/events/*.schema.json` | nothing |

Rules:
- **Handlers, not a mediator library.** `ICommandHandler<TCommand, TResult>` /
  `IQueryHandler<TQuery, TResult>` interfaces registered in DI; cross-cutting
  behaviour (validation, logging) via decorators. This gives the read/write
  separation F-55 asks for without a licensed dependency.
- **Repositories only for aggregates** on the write side; query handlers use
  dedicated read ports (`IAvailabilityQuery`) that may use projections or raw SQL.
- **Domain errors are values** (`Result`/error types), mapped to HTTP in one
  place in `Booking.Api`; exceptions are for the unexpected.
- **Domain events are raised by the aggregate from M1.** In M1 the SaveChanges
  interceptor turns them into `AuditLog` rows (F-18); in M5 the same interceptor
  also appends to the event store and the outbox. This is the seam that makes
  event sourcing additive (ADR 0007).
- Enforced by an **architecture test** (NetArchTest or ArchUnitNET) in
  `Booking.UnitTests`: Domain has no references; Application does not reference
  EF Core, ASP.NET Core or `RabbitMQ.Client` (messaging only through the
  `IMessagePublisher` / `IIntegrationEventHandler<T>` ports, ADR 0006).

Other services follow the same dependency rule at a **proportionate size**:
Pricing and Loyalty (real rules) use Domain/Application/Infrastructure/Api;
Notification and Analytics (mostly translation and projection) use one project
with `Domain`, `Application`, `Infrastructure` folders and the same
architecture test on namespaces.

### Consequences

- Good: domain + application unit-testable to the >= 80 % coverage target; M5
  features plug in by adding adapters, not editing use cases.
- Good: reviewers can read the use cases in one folder.
- Bad: more files and DI registrations than a CRUD service strictly needs;
  mitigated by keeping each handler small and avoiding generic abstractions.
- Neutral: EF Core is visible in Infrastructure only; the DBA team owns the
  configurations and migrations there.
- **Decided by Anton at G2, 2026-12-06 (D-02): no MediatR.** MediatR moved to a
  commercial licence; F-55 says "MediatR-style", which the hand-written
  `ICommandHandler`/`IQueryHandler` interfaces satisfy (`dev-tech-leader`
  endorses). A later switch to a library would be confined to
  `Booking.Application` registrations and `Booking.Api` dispatch.
- Time (D-09, G2): `IClock` exposes UTC `now` and the hotel-zone `today`
  (`IClock.TodayFor(hotelId)`, zone from configuration for Hotel 1, `Hotels.TimeZone`
  from M7); validators use it for `checkIn >= today`, so the rule is unit-testable.

## Links

- [ADR 0004](0004-service-decomposition-and-evolution.md), [ADR 0005](0005-double-booking-prevention.md), [ADR 0007](0007-event-sourced-audit-and-cqrs.md), [ADR 0008](0008-pricing-integration.md), [ADR 0014](0014-identity-and-access.md) (ownership checks in the application layer via `ICurrentUser`)
- [`../services.md`](../services.md) section 6.1 (component view)
- Technical environment (stack, prohibitions): `aidlc/spaces/default/knowledge/aidlc-shared/technical-environment.md`
