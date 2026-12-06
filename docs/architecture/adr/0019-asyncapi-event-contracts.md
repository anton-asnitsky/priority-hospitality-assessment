# ADR 0019 - AsyncAPI 3.0 contracts for integration events

- **Status:** Proposed (awaiting gate G2)
- **Date:** 2026-12-06
- **Deciders:** Anton (human, direction below), `arch-architecture-lead` (approver), `arch-software-architect` (author), `dev-tech-leader` (contract tests, consumers), `devops-tech-leader` (CI job), `arch-security-architect` (consulted: headers, no PII)
- **Traces:** B-07, B-09, B-15, B-17, B-23; F-32, F-52, F-53, F-62, F-66, F-68, F-71
- **Decision driver:** human direction 2026-12-06 - *"Event-Driven: Consider to use AsyncAPI contracts standard."* Treated as a direction to adopt; recorded as D-16 in the [architecture overview](../README.md#decisions-requiring-anton-at-g2) (and consolidation ruling 11).

## Context and problem statement

HTTP contracts are described in a standard, machine-readable format
([`openapi.yaml`](../../api/openapi.yaml), OpenAPI 3.1). Integration events
([ADR 0006](0006-async-messaging-with-outbox.md)) were described by JSON Schemas
for the payloads plus prose and tables in
[`events/README.md`](../events/README.md) for everything else: exchanges, routing
keys, queues, which service sends and which receives, AMQP properties and headers,
retry and dead-letter topology. That prose cannot be validated, rendered or
diffed by tools, and nothing stops the code's topology from drifting from it.

Anton asked us to use the AsyncAPI standard. The question is how, without
duplicating the payload schemas and without changing the wire format that
ADR 0006 and the schemas already define.

## Decision drivers

- **Human direction: AsyncAPI** (2026-12-06)
- One source of truth per concern: payload shape in JSON Schema, transport and roles in one machine-readable document
- No change to the wire format (envelope v1, routing keys, headers) - nothing is published before M5, but the contracts are already reviewed
- Lintable and diffable in CI like OpenAPI; human-readable generated docs for reviewers
- Contract tests on both sides (producer emits what the contract says; consumer accepts what the contract says)
- Small: no code generation or framework that the in-house messaging layer (ADR 0006) does not need

## Considered options

| Option | Pros | Cons |
|--------|------|------|
| **1. AsyncAPI 3.0 document + existing JSON Schemas (payloads by `$ref`)** | Industry standard for event-driven APIs (Linux Foundation); 3.0 separates channels (addresses) from operations (`send` / `receive`), which maps cleanly onto "exchange + routing key" vs "consumer queue"; official AMQP 0-9-1 bindings (exchange type, durability, vhost, queue, delivery mode, message type); `correlationId` object; CLI validation, HTML/Markdown docs, Studio; payloads stay in the JSON Schemas we already have | A second contract file to keep in sync with code (mitigated by the topology test below); AsyncAPI 3.0 tooling **must** support JSON Schema draft-07 only, our schemas declare draft 2020-12 (see rule 4); no field for queue arguments or queue-to-exchange bindings, so we use `x-` extensions |
| 2. JSON Schema + README only (status quo) | Already written; zero new tooling | Transport, roles, headers and topology are prose: not validated, not rendered, drift undetected; not what Anton asked for |
| 3. CloudEvents only (adopt the CloudEvents envelope as the contract) | CNCF graduated standard (Jan 2024; core spec v1.0.2); SDKs; native in cloud event routers | CloudEvents standardises the **envelope** (context attributes), not the catalogue: it does not describe channels, who sends or receives, routing keys, queues or retries - the gap Anton pointed at remains. Adopting its envelope now would be a breaking change to envelope v1. Its AMQP binding targets AMQP 1.0, while we use AMQP 0-9-1 (`RabbitMQ.Client`, ADR 0006) |
| 4. AsyncAPI with payload schemas copied inline | Single self-contained file | Two copies of every payload schema - drift is guaranteed; rejected |

**CloudEvents and our envelope.** They are complementary, not alternatives:
AsyncAPI describes *where and between whom* messages flow; CloudEvents describes
*a message envelope*. Our envelope v1 already carries the same information, so a
CloudEvents adapter (for example for Azure Event Grid in a cloud variant) is a
pure mapping, with no new data:

| Envelope v1 | CloudEvents 1.0 attribute |
|-------------|---------------------------|
| `eventId` | `id` |
| `producer` | `source` (as a URI reference, e.g. `/booking`) |
| `eventType` + `version` | `type` (e.g. `com.hotel-booking.booking.created.v1`) and `dataschema` (schema `$id`) |
| `occurredAt` | `time` |
| `streamId` | `subject` |
| `correlationId`, `causationId`, `streamVersion` | extension attributes `correlationid`, `causationid`, `streamversion` (CloudEvents requires lower-case alphanumeric names) |
| `data` | `data`, with `datacontenttype: application/json` |

We do **not** switch the wire format to CloudEvents now; if a CloudEvents-native
consumer appears, it gets an adapter, or envelope v2 with its own ADR.

## Decision outcome

**Chosen: option 1 - [`docs/api/asyncapi.yaml`](../../api/asyncapi.yaml)
(AsyncAPI 3.0.0) describes the broker, exchanges, routing keys, consumer queues,
send/receive operations per service, AMQP bindings, headers and correlation id;
every message payload is a `$ref` to the JSON Schema in
[`docs/architecture/events/`](../events/README.md), which remain the single
source of payload truth.**

### Rules

1. **Payloads only by `$ref`** to `docs/architecture/events/*.schema.json`; no
   inline payload schema in `asyncapi.yaml`. The envelope schema stays the base of
   every event schema.
2. **Mapping to RabbitMQ (ADR 0006):** a producer channel = routing key on the
   producer's topic exchange (`booking.events`, `loyalty.events`; AMQP binding
   `is: routingKey`); a consumer channel = one durable quorum queue
   `{consumer}.{event-kebab}.v{major}` (`is: queue`), with `x-bound-to` (exchange +
   routing key) and `x-queue-arguments` (`x-queue-type: quorum`,
   `x-dead-letter-exchange`, `x-delivery-limit`) as specification extensions.
   Retry delay and dead-letter queues are parameterised channels
   (`{consumer}.delay.{tier}`, `{consumer}.dead-letter`) without operations.
   Operations: `send` for each producer, `receive` for each consumer queue,
   tagged with the owning service.
3. **Headers and properties:** the message trait declares the AMQP application
   headers (`X-Correlation-ID`, `traceparent`, `tracestate`, `x-event-version`,
   `x-retry-count`, `x-failure-reason`, broker `x-death`); AMQP basic properties
   (`message-id` = `eventId`, `type`, `correlation-id`, `content-type`,
   persistent `delivery-mode`) are documented in the header schema description
   and the bindings (`messageType`, `deliveryMode: 2`). `correlationId` location:
   `$message.header#/X-Correlation-ID`.
4. **Versions.** AsyncAPI **3.0.0**. 3.1.0 (31 Jan 2026) is the latest and only
   adds a ROS 2 binding with no breaking change; we move to it with a one-line
   change once the pinned CLI, parser and HTML template all accept it. Payloads
   declare `schemaFormat: application/schema+json;version=draft-2020-12`, which
   is truthful for our schemas but is **not** in the list AsyncAPI 3.0 tooling
   must support (draft-07, AsyncAPI schema). The M5 spike proves the CI path;
   if the CLI rejects the format, we (a) validate with a small script that uses
   `@asyncapi/parser` with a registered 2020-12 schema parser (Ajv 2020), or
   (b) declare draft-07 - our schemas use only keywords that behave the same in
   draft-07 (`$defs` addressed by JSON pointer, `const`, `allOf`, type arrays),
   kept so by a lint rule. Rule 1 holds in both cases.
5. **Schema resolution.** Event schemas have `$id`s under
   `https://hotel-booking.example/schemas/events/`, which is not hosted; validators
   load all schemas from the folder and register them by `$id` (JsonSchema.Net
   `SchemaRegistry` in .NET, `ajv.addSchema` in Node) instead of fetching.
6. **Compatibility** follows [`events/README.md`](../events/README.md) section 3:
   new event type or new consumer = additive channels and operations; a new major
   = new `...v2` channels next to `...v1` plus an ADR. `asyncapi.yaml` and the
   schemas change in the same PR as the code that changes the topology.
7. **No code generation from AsyncAPI** for now: C# records in
   `src/Booking.Contracts` are hand-written and checked by contract tests (below).
   Generators (e.g. Modelina) can be revisited if the number of events grows.

### Tooling and CI

| Check | Mechanism | From |
|-------|-----------|------|
| Contract lint | `asyncapi validate docs/api/asyncapi.yaml` (`@asyncapi/cli`, pinned) next to the OpenAPI lint (Redocly CLI or Spectral - `dev-tech-leader` picks) in one `contracts-lint` job; fails the PR | M0 (both files exist now; seconds of CI) |
| Generated docs | `asyncapi generate fromTemplate docs/api/asyncapi.yaml @asyncapi/html-template` produces HTML as a CI artefact for reviewers; generated output is not committed | M5 |
| Producer contract test | Serialise each integration event record from `Booking.Contracts` / Loyalty contracts with the real serializer and validate against its JSON Schema (draft 2020-12, JsonSchema.Net); assert the outbox row's routing key and headers equal the AsyncAPI `send` operation's channel and header schema | M5 |
| Consumer contract test | Every consumer deserialises the schema `examples` and the AsyncAPI message examples into its handler input for every version it consumes; unknown fields and enum values are tolerated (tolerant reader) | M5 |
| Topology test | Testcontainers RabbitMQ: start each service's topology declaration, read exchanges, queues, arguments and bindings from the management API, compare with `asyncapi.yaml` channels and `x-` extensions | M5 |
| Privacy scan | Existing payload PII scan runs over AsyncAPI examples too | M5 |

### Consequences

- Good: events now have the same kind of contract as HTTP - one file a reviewer
  or a new consumer team reads to see every exchange, routing key, queue, sender
  and receiver; validated and rendered by standard tools.
- Good: drift between documentation and broker topology becomes a test failure.
- Good: no wire-format change; JSON Schemas remain the payload truth and are
  reused unchanged (only their prose descriptions were aligned with ADR 0006).
- Good: CloudEvents interoperability is a documented mapping, not a rewrite.
- Bad: one more file to maintain; a topology change touches code, schema (if the
  payload changes) and `asyncapi.yaml`. Mitigated by the topology test.
- Bad: JSON Schema 2020-12 is outside AsyncAPI 3.0's required formats; the CI
  path must be proven in the M5 spike (rule 4 fallbacks).
- Bad: queue arguments and bindings need `x-` extensions that generic tools ignore.
- Neutral: effort about 15 minutes for the CI lint job (M0/M1) and about 30-45
  minutes in M5 for contract and topology tests, inside the F-52 work already
  re-planned for the in-house messaging layer.
- Follow-up: [`events/README.md`](../events/README.md) points to `asyncapi.yaml`
  as the transport contract; routing tables there are kept as a summary.

## Links

- [`../../api/asyncapi.yaml`](../../api/asyncapi.yaml), [`../../api/README.md`](../../api/README.md), [`../events/README.md`](../events/README.md)
- [ADR 0006](0006-async-messaging-with-outbox.md) (messaging, topology), [ADR 0007](0007-event-sourced-audit-and-cqrs.md) (domain vs integration events), [ADR 0012](0012-observability-opentelemetry.md) (trace context), [ADR 0015](0015-gdpr-erasure-with-event-sourcing.md) (no PII on the wire)
- Sources (checked 2026-12-06): [AsyncAPI 3.0.0 release notes](https://www.asyncapi.com/blog/release-notes-3.0.0), [AsyncAPI 3.1.0 release notes](https://www.asyncapi.com/blog/release-notes-3.1.0) (31 Jan 2026), [AsyncAPI spec releases](https://www.github.com/asyncapi/spec/releases), [AMQP 0-9-1 bindings](https://github.com/asyncapi/bindings/blob/master/amqp/README.md) (binding version 0.3.0), [AsyncAPI 3.0 multi-format schema definition](https://unpkg.com/@asyncapi/specs@6.8.0/definitions/3.0.0/multiFormatSchema.json) (required schema formats), [AsyncAPI JS parser](https://github.com/asyncapi/parser-js) (custom schema parsers), [CloudEvents](https://cdn.jsdelivr.net/gh/cloudevents/spec@main/README.md) (v1.0.2, protocol bindings), [CloudEvents graduation](https://www.infoq.com/news/2024/04/cncf-cloudevents-graduation)
