# Event Ticketing System API

A clean, production-ready RESTful API for managing events and ticket sales, built with .NET 8 and Entity Framework Core.

---

## Table of Contents

- [Overview](#overview)
- [Project Structure](#project-structure)
- [Technology Choices](#technology-choices)
- [Prerequisites](#prerequisites)
- [Setup Instructions](#setup-instructions)
- [Running the Application](#running-the-application)
- [API Reference](#api-reference)
- [Running Tests](#running-tests)
- [Architecture & Design Decisions](#architecture--design-decisions)
- [Trade-offs & Considerations](#trade-offs--considerations)
- [Scalability Considerations](#scalability-considerations)
- [AI Tool Usage](#ai-tool-usage)
- [Future Improvements](#future-improvements)

---

## Overview

This system provides a RESTful API for:

- **Event Management** – Create, read, update, and delete events with multiple pricing tiers
- **Ticket Sales** – Purchase tickets with real-time inventory management and overselling prevention
- **Reporting** – Sales summaries per event with tier-level breakdowns

---

## Project Structure




---

## Technology Choices

| Technology              | Purpose                | Reason                                        |
|-------------------------|------------------------|-----------------------------------------------|
| .NET 8                  | Framework              | Latest LTS, modern C# features                |
| ASP.NET Core            | Web API                | Built-in DI, routing, validation              |
| Entity Framework Core   | ORM                    | Type-safe queries, migrations, easy setup     |
| SQLite                  | Database               | Zero-config, file-based, swap-friendly        |
| xUnit                   | Test framework         | .NET standard, great async support            |
| Moq                     | Mocking                | Clean and expressive mock setup               |
| FluentAssertions        | Test assertions        | Readable, descriptive assertions              |
| Swagger/OpenAPI         | API documentation      | Interactive docs out of the box               |

---

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Visual Studio 2022 / VS Code / Rider

Verify your installation:
dotnet --version

Expected: 8.0.x


---

## Setup Instructions

### 1. Clone the Repository

git clone <repository-url> cd EventTicketing

### 2. Restore Dependencies
dotnet restore

### 3. Apply Migrations and Seed Database
Install EF tools if not installed
dotnet tool install --global dotnet-ef

Run migrations
cd src/EventTicketing.API dotnet ef database update

This will create the eventticketing.db (SQLite database) in the API project directory and seed it with initial data.

### 4. Build the Solution
dotnet build


---

## Running the Application

### Option A – CLI
dotnet run --project src/EventTicketing.API


### Option B – Visual Studio 2022

1. Open `EventTicketing.sln`
2. Set `EventTicketing.API` as the startup project
3. Press `F5`

### Access Points

| Resource     | URL                                    |
|--------------|----------------------------------------|
| Swagger UI   | https://localhost:7001/swagger         |
| API Base URL | https://localhost:7001/api             |

---

## API Reference

### Events

| Method   | Endpoint              | Description         |
|----------|-----------------------|---------------------|
| `GET`    | `/api/events`         | List all events     |
| `GET`    | `/api/events/{id}`    | Get event by ID     |
| `POST`   | `/api/events`         | Create event        |
| `PUT`    | `/api/events/{id}`    | Update event        |
| `DELETE` | `/api/events/{id}`    | Delete event        |

### Tickets

| Method | Endpoint                                       | Description              |
|--------|------------------------------------------------|--------------------------|
| `GET`  | `/api/events/{eventId}/tickets/availability`   | Check availability       |
| `POST` | `/api/events/{eventId}/tickets/purchase`       | Purchase tickets         |

### Reports

| Method | Endpoint                        | Description                |
|--------|---------------------------------|----------------------------|
| `GET`  | `/api/reports/sales`            | All event sales summaries  |
| `GET`  | `/api/reports/sales/{eventId}`  | Single event sales summary |

---

### Example: Create Event
POST /api/events Content-Type: application/json
{ "name": "Summer Music Festival", "description": "Annual outdoor festival", "venue": "Central Park", "date": "2026-07-15T00:00:00Z", "time": "18:00:00", "totalCapacity": 1000, "pricingTiers": [ { "name": "VIP",     "price": 199.99, "capacity": 200 }, { "name": "General", "price": 79.99,  "capacity": 800 } ] }

**Important**: `pricingTiers[].capacity` values must sum to `totalCapacity`.

### Example: Purchase Tickets
POST /api/events/{eventId}/tickets/purchase Content-Type: application/json
{ "pricingTierId": "3fa85f64-5717-4562-b3fc-2c963f66afa6", "quantity": 2, "purchaserName": "Jane Doe", "purchaserEmail": "jane@example.com" }


### Error Response Format

All errors follow a consistent shape:
{ "error": "Only 1 ticket(s) available in the 'VIP' tier.", "statusCode": 400, "timestamp": "2026-03-27T12:00:00Z" }


---

## Running Tests
All tests
dotnet test
Unit tests only
dotnet test tests/EventTicketing.UnitTests
Integration tests only
dotnet test tests/EventTicketing.IntegrationTests
With output
dotnet test --logger "console;verbosity=normal"


---

## Architecture & Design Decisions

### Pragmatic Layered Architecture

I chose a two-project layered approach over a full Clean Architecture setup:
- **EventTicketing.API**: HTTP concerns only (controllers, DTOs, middleware) 
- EventTicketing.Infrastructure →  Data access + business logic (services, repos, entities)

- 
**Why not full Clean Architecture (use cases, domain events)?**
Given the 4–6 hour scope, full Clean Architecture would add indirection without benefit.
The layered approach achieves the same separation of concerns with less ceremony.

---------------
The solution is structured into separate API and Core layers to maintain a clear
separation of concerns. The API layer is responsible for HTTP handling, while
the Core layer contains business logic and data access.

Although a single-project approach would be sufficient for a small application,
this structure was chosen to improve maintainability, testability, and to reflect
real-world architectural practices without introducing unnecessary complexity.
------------
To keep the solution simple and focused, EF Core was used directly
instead of introducing a repository layer, avoiding unnecessary abstraction.
-----------

User authentication and email delivery were intentionally simplified.
A full authentication system and real email integration were considered
out of scope for this assignment. Instead, a minimal approach was used
to keep focus on core ticketing functionality.
---------------

### Repository Pattern

Repositories abstract EF Core from the service layer. This:
- Enables clean unit testing via mocking
- Decouples business logic from data access
- Makes future database changes low-risk


- -----------------
For this assignment, EF Core is used directly instead of introducing
a repository layer. EF Core already implements the repository and unit
of work patterns, and adding an additional abstraction would introduce
unnecessary complexity for the scope of this task.

This approach keeps the design simple while remaining testable using
an in-memory database.

--------------------------

### Transaction-Based Overselling Prevention

Ticket purchases use explicit database transactions:

await using var transaction = await _context.Database.BeginTransactionAsync(); // Lock tier row → validate → update → commit


This ensures that concurrent purchases are serialised at the database level,
preventing overselling even under simultaneous requests.

### DTO Separation

Request and response models are kept separate from domain entities. This:
- Protects against over-posting vulnerabilities
- Allows the API contract to evolve independently of the database schema
- Keeps controllers lean and focused

### Global Exception Middleware

Rather than try/catch in every controller, exceptions are handled centrally
and mapped to consistent HTTP responses. Service layer throws typed exceptions
(`KeyNotFoundException`, `InvalidOperationException`) and the middleware maps them.

---

## Trade-offs & Considerations

| Decision                         | Chosen                       | Considered              | Reason for Choice                        |
|----------------------------------|------------------------------|-------------------------|------------------------------------------|
| Architecture                     | Pragmatic Layered            | Clean / DDD             | Right fit for scope, less overhead       |
| Database                         | SQLite                       | PostgreSQL, SQL Server  | Zero config; easy swap for production    |
| ORM                              | Entity Framework Core        | Dapper                  | Migrations + LINQ; faster to develop     |
| Concurrency control              | DB transactions              | Optimistic concurrency  | Simpler, reliable for this scale         |
| Mapping                          | Manual mapping               | AutoMapper              | Transparent, no magic, easy to debug     |
| Validation                       | Data annotations + service   | FluentValidation        | Sufficient for scope; no extra dependency|

---

## Scalability Considerations

**What scales well today:**
- Stateless API – horizontally scalable (add instances behind a load balancer)
- Database indexes on `EventDate` and `TicketNumber`
- Eager loading to avoid N+1 queries

**Bottlenecks and solutions at higher load:**

| Bottleneck               | Solution                                                            |
|--------------------------|---------------------------------------------------------------------|
| Ticket purchase contention | Queue-based async processing (RabbitMQ / Azure Service Bus)       |
| Repeated event queries   | Redis caching with cache invalidation on update                     |
| SQLite single-writer     | Migrate to PostgreSQL or SQL Server for production                  |
| Report generation        | Pre-aggregated read models (CQRS read side)                         |
| API under load           | Rate limiting, API gateway (Azure API Management)                   |

---

## AI Tool Usage

**Tool used: GitHub Copilot (Visual Studio 2022)**

### What AI accelerated

| Task                          | Time saved | How AI helped                                              |
|-------------------------------|------------|------------------------------------------------------------|
| Entity & DTO boilerplate      | ~30 min    | Generated initial class structures from descriptions       |
| Repository implementation     | ~20 min    | Scaffolded EF Core query patterns                          |
| Test class structure          | ~25 min    | Generated Arrange-Act-Assert skeletons                     |
| Middleware pattern            | ~15 min    | Suggested exception-to-status-code switch pattern          |
| README tables & formatting    | ~20 min    | Generated markdown table structures                        |

### What I did manually

- All architectural decisions (layered approach, transaction strategy)
- Core business logic (capacity validation, ticket purchase algorithm)
- Deciding which edge cases to test and why
- Test assertions and verification logic
- README content – trade-offs, reasoning, and operationalising thoughts

### Thought process on using AI

I used Copilot as an accelerant, not as a replacement for thinking.
I prompted it with context and intent, reviewed every suggestion critically,
and refined or rewrote where it missed business requirements.
The value was in reducing time spent on mechanical tasks,
freeing focus for design decisions that actually matter.

---

## Future Improvements

Given more time I would prioritise:

1. **Authentication & Authorisation** – JWT with role-based access (Organiser, Attendee)
2. **Pagination** – `GET /api/events?page=1&pageSize=20` for large datasets
3. **Payment Integration** – Stripe with webhook confirmation before ticket issuance
4. **Email Notifications** – Ticket confirmation on purchase
5. **Idempotency Keys** – Prevent duplicate purchases on network retry
6. **Soft Deletes** – Retain historical data for audit purposes
7. **Structured Logging** – Serilog with correlation IDs for distributed tracing
8. **Rate Limiting** – Protect purchase endpoints from abuse
9. **Health Checks** – `/health` endpoint for load balancer probing
10. **QR Code Generation** – Printable/scannable tickets

---


