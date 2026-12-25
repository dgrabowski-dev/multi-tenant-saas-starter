# Multi-tenant SaaS starter

[![CI](https://github.com/dgrabowski-dev/multi-tenant-saas-starter/actions/workflows/ci.yml/badge.svg)](https://github.com/dgrabowski-dev/multi-tenant-saas-starter/actions/workflows/ci.yml)

Every SaaS product has to decide how to keep its customers' data apart, and most pick one model and live with it. I wanted to compare all three properly, so I built a small task-board API (projects and work items) that supports each of them, chosen **per tenant** when it signs up:

- **Shared tables:** every tenant in one set of tables, told apart by `TenantId`
- **Schema per tenant:** one database, a schema each
- **Database per tenant:** a database each

The API, the EF Core model and the migrations are the same for all three. My tests prove that one tenant can't read or change another's data in any mode, even through raw SQL that names the other tenant's tables.
## How I enforce isolation

I don't trust any single layer to get this right, so there are several:

```mermaid
flowchart LR
    C[Client] -->|X-Api-Key| AUTH[ApiKeyAuthentication<br/>key hash → tenant claims]
    AUTH --> TC[ITenantContext<br/>from claims only]
    TC --> DB[TaskBoardDbContext<br/>connection + schema per tenant]
    DB -->|1. global query filter<br/>2. SaveChanges guard| EF[EF Core]
    EF -->|on every connection open:<br/>sp_set_session_context TenantId| SQL[(SQL Server)]
    SQL -->|3. Row-Level Security policy<br/>filter + block predicates| SQL
    CAT[(Catalog DB<br/>tenants, key hashes,<br/>database + schema)] -.-> AUTH
```

| Layer | Stops | Where |
|---|---|---|
| Tenant from the credential only | A caller changing a header to act as another tenant | `ApiKeyAuthentication` |
| Global query filter | Reads of other tenants' rows through EF Core | `TaskBoardDbContext.OnModelCreating` |
| SaveChanges guard | Writing, deleting or moving rows across tenants | `TaskBoardDbContext.StampAndGuard` |
| Row-Level Security | Everything else: raw SQL, another schema or database named explicitly, a forgotten filter, a direct connection | `AddRowLevelSecurity` migration + `SessionContextInterceptor` |
| Architecture test | `IgnoreQueryFilters`, `FromSqlRaw` and `ExecuteSqlRaw` creeping into app code | `ArchitectureTests` |

Other pieces that took more thought than I expected:

- **Schema-aware migrations:** one set of migrations creates and upgrades dbo and every tenant schema.
- **Model cache keyed by schema:** each tenant schema gets its own EF Core model.
- **Provisioning serialised with `sp_getapplock`:** two tenants signing up at once no longer race to `CREATE DATABASE`, across app instances. My tests found that race.
- **Slugs restricted to `[a-z0-9]{3,30}`**, because they end up in DDL, where parameters are not allowed.
- **404 for other tenants' ids**, the same as for missing ones, so ids reveal nothing.

## API

| Endpoint | |
|---|---|
| `POST /admin/tenants` `{ slug, name, isolation }` + `X-Admin-Key` | Provisions storage and returns the tenant's API key (shown once) |
| `GET /me` | The tenant behind the key |
| `GET, POST /projects` · `GET, PUT, DELETE /projects/{id}` | Projects |
| `POST /projects/{id}/items` | Work items |
| `GET /search?q=` | Search projects and items |
| `GET /health` | Health check, anonymous |

```bash
curl -X POST localhost:5300/admin/tenants -H "X-Admin-Key: $ADMIN_KEY" -H "Content-Type: application/json" \
     -d '{"slug":"acme","name":"Acme Ltd","isolation":"DatabasePerTenant"}'
# → { "id": "…", "slug": "acme", "isolation": "DatabasePerTenant", "apiKey": "tb_acme_…" }
curl localhost:5300/projects -H "X-Api-Key: tb_acme_…"
```

## Run it

You need the .NET 10 SDK and SQL Server: LocalDB on Windows (Development settings point at it), or `docker compose up -d`.

```bash
dotnet user-secrets --project src/TaskBoard.Api set TaskBoard:AdminKey "<32 or more random characters>"
dotnet run --project src/TaskBoard.Api        # http://localhost:5300; creates TaskBoard_* databases as tenants sign up
```

## Tests

| Suite | What it proves | Needs |
|---|---|---|
| `TaskBoard.Tests` (20) | Slug rules, including an injection attempt; per-schema models; every tenant-owned entity filtered; stamping and the cross-tenant write guard; banned APIs | nothing |
| `TaskBoard.IntegrationTests` (27) | For **each** of the three modes: list, get, update, delete, add item and search never cross tenants; raw SQL naming the other tenant's table returns 0 rows; inserting for another tenant is blocked by the database; plus: a connection with no tenant sees nothing; the three modes coexist; headers cannot override the key; admin key, slug validation, duplicate slug, validation problems | Docker, or `TASKBOARD_TEST_SQLSERVER` |

```bash
dotnet test
# Without Docker, against LocalDB (creates and drops TBTest* databases):
TASKBOARD_TEST_SQLSERVER="Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True" dotnet test
```

## Known limitations

- **API keys only.** People would sign in with OpenID Connect and a `tenant_id` claim; the tenant plumbing only reads claims, so that is a swap at the edge.
- **Every request reads the catalog** to resolve its key. I'd add a short cache before real traffic.
- **Migrations run inside the sign-up request.** At scale, I'd move this to a background job that migrates tenants with progress tracking and resume.
- **The app connects with a login that could alter the RLS policy.** Production needs a least-privileged login with no `ALTER` on security policies, or RLS is only a guard against mistakes, not against a compromised app.
- **No tenant offboarding** (export, delete) or moving tenants between modes yet. The `TenantId`-on-every-row design makes both straightforward.
- **`MigrationsAssembly` is an EF Core internal API**, so a major EF Core upgrade may need a small change to `SchemaAwareMigrationsAssembly`.

## Licence

MIT
