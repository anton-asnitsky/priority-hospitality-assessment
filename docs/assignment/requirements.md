# Assessment requirements (normalised)

> Source: *Senior Full-Stack Developer Take-Home Assignment - Hotel Booking
> Platform (5-hour version)* from Priority Hospitality. The original brief is kept
> outside this public repository; this page restates it as traceable
> requirement IDs (`R-xx` mandatory, `B-xx` bonus) so every feature, issue and
> test can point back to it. Wording is paraphrased.

**Evaluation emphasis:** code quality and architectural decisions over feature
completeness. Demonstrates microservices architecture, clean code and
full-stack integration.

## Fixed assumptions (constraints - do not change without a decision)
| ID | Assumption |
|----|------------|
| A-01 | Single hotel: Hotel ID `1`, name "Grand Hotel" |
| A-02 | Static pricing: every room $100 per night |
| A-03 | Room types: Standard, Deluxe, Suite |
| A-04 | A room is available if it is not booked for any of the requested dates |
| A-05 | Mock authentication: simple JWT with hard-coded demo users |

## Mandatory requirements (~3.5 h)
### Backend core - Booking Service (~2 h)
| ID | Requirement |
|----|-------------|
| R-01 | RESTful API with correct HTTP status codes |
| R-02 | Entity Framework with SQL Server or PostgreSQL |
| R-03 | Input validation and error handling |
| R-04 | Basic authentication middleware |
| R-05 | `GET /api/rooms/availability?checkin={date}&checkout={date}` |
| R-06 | `POST /api/bookings` |
| R-07 | `GET /api/bookings/{id}` |
| R-08 | `PUT /api/bookings/{id}` |
| R-09 | `DELETE /api/bookings/{id}` |
| R-10 | `GET /api/guests/{id}/bookings` |
| R-11 | Schema `Rooms(Id, RoomNumber, RoomType, Status)` |
| R-12 | Schema `Guests(Id, FirstName, LastName, Email, Phone)` |
| R-13 | Schema `Bookings(Id, GuestId, RoomId, CheckIn, CheckOut, Status, TotalAmount)` |
| R-14 | Schema `AuditLog(Id, Action, EntityType, EntityId, UserId, Timestamp)` |

### Frontend core - React (~1.5 h)
| ID | Requirement |
|----|-------------|
| R-20 | `/search` - room availability search |
| R-21 | `/booking/:id` - view / edit booking |
| R-22 | `/guest/:id` - guest dashboard with booking history |
| R-23 | Responsive, mobile-first design |
| R-24 | Form validation with error display |
| R-25 | Loading states |
| R-26 | Routing with React Router |

### Documentation (~30 min)
| ID | Requirement |
|----|-------------|
| R-30 | README.md with setup instructions |
| R-31 | API documentation (Swagger / OpenAPI) |
| R-32 | Brief architecture explanation |

### Submission checklist
| ID | Item |
|----|------|
| S-01 | README.md with clear setup instructions |
| S-02 | Working backend API |
| S-03 | Functional React frontend |
| S-04 | Database migration scripts |
| S-05 | API documentation (Swagger) |
| S-06 | Test coverage report |
| S-07 | Architecture diagram |
| S-08 | *(optional)* Docker setup |
| S-09 | *(optional)* Performance benchmarks |
| S-10 | *(optional)* Demo video |

The brief also leaves a **Time Management Strategy** (Foundation / Backend core /
Frontend core / Polish & bonuses, "Hour X") for the candidate to fill in - see
[`docs/product/roadmap.md`](../product/roadmap.md#time-management-strategy).

## Bonus menu ("choose your adventure")
| ID | Category | Bonus |
|----|----------|-------|
| B-01 | Architecture & DevOps | Docker containerisation with docker-compose |
| B-02 | Architecture & DevOps | API Gateway pattern |
| B-03 | Architecture & DevOps | Redis caching for availability searches |
| B-04 | Architecture & DevOps | Health check endpoints |
| B-05 | Architecture & DevOps | Structured logging with correlation IDs |
| B-06 | Business logic | Pricing microservice (dynamic, occupancy/season) |
| B-07 | Business logic | Notification service (email confirmations, mock SMTP) |
| B-08 | Business logic | Guest preferences (room, dietary) |
| B-09 | Business logic | Loyalty program (points, tiers) |
| B-10 | Business logic | Multi-property support |
| B-11 | UX & localisation | English + Hebrew with RTL |
| B-12 | UX & localisation | Advanced search (room type, price range, amenities) |
| B-13 | UX & localisation | Real-time updates (WebSocket) |
| B-14 | UX & localisation | PWA with offline capability |
| B-15 | UX & localisation | Analytics dashboard (trends, occupancy) |
| B-16 | Security & quality | Role-based access (Staff / Admin / Guest) |
| B-17 | Security & quality | GDPR features (data export / delete) |
| B-18 | Security & quality | Rate limiting on availability search |
| B-19 | Security & quality | End-to-end API integration tests |
| B-20 | Security & quality | Load testing with documented results |
| B-21 | Advanced technical | Event sourcing for the audit trail |
| B-22 | Advanced technical | CQRS (separate read/write models) |
| B-23 | Advanced technical | Message queue between services (RabbitMQ / Azure Service Bus) |
| B-24 | Advanced technical | CI/CD pipeline with GitHub Actions + deployment |
| B-25 | Advanced technical | Monitoring (application insights, dashboards) |
