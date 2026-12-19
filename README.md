# Shop API — Task 5 (Full Backend System with Roles & Deployment)

Mini e-commerce backend built with **ASP.NET Core (.NET 10)**, **PostgreSQL + EF Core**, **JWT**, **BCrypt** and **FluentValidation**.

## Task requirements → implementation

| Requirement | Where |
|---|---|
| Complete backend system (mini e-commerce) | Users, Categories, Products, Orders (+ items) |
| Role-based access control (admin vs user) | JWT `role` claim, `AdminOnly` policy, ownership checks on orders |
| Pagination / filtering on list endpoints | `GET /api/products`, `/api/orders`, `/api/users` |
| Deploy to a live server | `Dockerfile` + `render.yaml` (Render), works on Railway too |
| JWT, database | JWT bearer auth, PostgreSQL |

## Roles

| Action | Anonymous | User | Admin |
|---|:-:|:-:|:-:|
| Register / login | ✅ | ✅ | ✅ |
| Browse products & categories | ✅ (active only) | ✅ (active only) | ✅ (incl. inactive) |
| Create / update / delete products & categories | ❌ 401 | ❌ 403 | ✅ |
| Place order, view / cancel **own** orders (Pending only) | ❌ 401 | ✅ | ✅ |
| View **all** orders, change order status, cancel any order | ❌ | ❌ 403 | ✅ |
| List users, change user role | ❌ | ❌ 403 | ✅ |

Self-registration always creates a `User`. The first admin is created from `Admin__Email` / `Admin__Password` on startup; admins can promote others via `PATCH /api/users/{id}/role`.

## Endpoints

```
POST   /api/auth/register          POST /api/auth/login        GET /api/auth/me
GET    /api/categories             GET /api/categories/{id}
POST   /api/categories             PUT/DELETE /api/categories/{id}          (admin)
GET    /api/products               GET /api/products/{id}
POST   /api/products               PUT/DELETE /api/products/{id}            (admin)
POST   /api/orders                 GET /api/orders             GET /api/orders/{id}
POST   /api/orders/{id}/cancel     PATCH /api/orders/{id}/status            (admin)
GET    /api/users                  GET /api/users/{id}         PATCH /api/users/{id}/role   (admin)
GET    /health                     GET /scalar/v1 (docs)       GET /swagger
```

### List query parameters

All lists: `page` (default 1), `pageSize` (1–100, default 10). Response: `{ items, page, pageSize, totalCount, totalPages, hasNext, hasPrevious }`.

- **Products**: `search`, `categoryId`, `minPrice`, `maxPrice`, `inStock`, `sortBy` (`name|price|createdAt`), `sortDir` (`asc|desc`)
- **Orders**: `status`, `from`, `to`, `minTotal`, `sortDir`, and for admins `userId`
- **Users** (admin): `search`, `role`

Example: `GET /api/products?categoryId=1&minPrice=20&maxPrice=100&inStock=true&sortBy=price&sortDir=asc&page=1&pageSize=5`

### Business rules
- Order creation validates every item, reserves stock and snapshots product name/price. Stock uses an EF concurrency token, so parallel orders cannot oversell (409 on conflict).
- Order status flow: `Pending → Paid → Shipped → Delivered`; `Pending/Paid → Cancelled` (restores stock). Invalid jumps return 409.
- Deleting a product that appears in orders deactivates it instead (history is preserved).
- Errors use RFC 7807 `ProblemDetails` (400 validation, 401, 403, 404, 409, 500).

## Run locally

Requirements: .NET 10 SDK and PostgreSQL (or Docker).

```bash
# Option A: Docker (API on http://localhost:5083)
docker compose up --build

# Option B: dotnet
docker compose up -d postgres
cd src/ShopApi
dotnet run          # Development: auto-migrates, seeds demo catalog and admin@shop.local / Admin12345
```

Docs: `http://localhost:5083/scalar/v1`. Tests: `dotnet test` (in-memory DB, 6 integration tests).

Migrations: `dotnet tool restore && dotnet ef migrations add <Name> --project src/ShopApi --output-dir Data/Migrations`

## Configuration

| Variable | Purpose |
|---|---|
| `DATABASE_URL` or `ConnectionStrings__DefaultConnection` | PostgreSQL connection (Render/Railway URL format supported) |
| `Jwt__SecretKey` | JWT signing key, **≥ 32 chars, required** |
| `Admin__Email`, `Admin__Password` | Bootstrap admin account |
| `AUTO_MIGRATE`, `SEED_DATA` | Apply migrations / seed demo products on startup |
| `PORT` | Honoured automatically (Render, Railway) |

## Deploy to Render

1. Push this folder to a GitHub repository (the repo root must contain `Dockerfile` and `render.yaml`).
2. In Render: **New → Blueprint**, select the repo. It creates the web service and a free PostgreSQL database and wires `DATABASE_URL`.
3. When prompted, set `Admin__Email` and `Admin__Password` (use a strong password).
4. After deploy, open `https://<your-service>.onrender.com/scalar/v1` and check `/health`.

**Railway**: create a project from the repo (Dockerfile detected), add a PostgreSQL plugin, then set `DATABASE_URL=${{Postgres.DATABASE_URL}}`, `Jwt__SecretKey`, `Admin__Email`, `Admin__Password`, `AUTO_MIGRATE=true`, `SEED_DATA=true`.

Live URL: _add here after deployment_
