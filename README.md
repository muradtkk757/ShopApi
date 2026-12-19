# Shop API — Task 5 (Full Backend System with Roles & Deployment)

> 🌐 **Language / Dil:** [English](#shop-api--task-5-full-backend-system-with-roles--deployment) | [Azərbaycan dili](#azərbaycan-dili)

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

## Live Demo

- **API Docs (Scalar):** https://shop-api-ih4k.onrender.com/scalar/v1
- **Swagger UI:** https://shop-api-ih4k.onrender.com/swagger
- **Health Check:** https://shop-api-ih4k.onrender.com/health
- **Demo Admin:** `testadmin@example.com` / `!Admintest55` *(free tier spins down after 15 min of inactivity; first request may take ~30–60s)*

---

## Azərbaycan dili

**ASP.NET Core (.NET 10)**, **PostgreSQL + EF Core**, **JWT**, **BCrypt** və **FluentValidation** ilə hazırlanmış mini e-ticarət (e-commerce) backend sistemi.

### Tapşırıq tələbləri → tətbiq

| Tələb | Harada tətbiq olunub |
|---|---|
| Tam backend sistemi (mini e-ticarət) | İstifadəçilər (`Users`), Kateqoriyalar (`Categories`), Məhsullar (`Products`), Sifarişlər (`Orders` + `OrderItems`) |
| Rol əsaslı giriş nəzarəti (`Admin` vs `User`) | JWT `role` claim-i, `AdminOnly` policy, sifarişlərdə sahiblik yoxlaması |
| Siyahı endpoint-lərində səhifələmə və filtrləmə | `GET /api/products`, `/api/orders`, `/api/users` |
| Canlı serverə deploy | `Dockerfile` + `render.yaml` (Render), Railway-də də işləyir |
| JWT, verilənlər bazası | JWT Bearer autentifikasiya, PostgreSQL |

### Rollar

| Əməliyyat | Qonaq (Token-sız) | User | Admin |
|---|:-:|:-:|:-:|
| Qeydiyyat / Giriş | ✅ | ✅ | ✅ |
| Məhsullara və kateqoriyalara baxmaq | ✅ (yalnız aktiv) | ✅ (yalnız aktiv) | ✅ (passivlər daxil) |
| Məhsul və kateqoriya yaratmaq / yeniləmək / silmək | ❌ 401 | ❌ 403 | ✅ |
| Sifariş vermək, **öz** sifarişlərinə baxmaq / ləğv etmək (yalnız `Pending`) | ❌ 401 | ✅ | ✅ |
| **Bütün** sifarişlərə baxmaq, statusunu dəyişmək, istənilən sifarişi ləğv etmək | ❌ | ❌ 403 | ✅ |
| İstifadəçiləri siyahılamaq, rol dəyişmək | ❌ | ❌ 403 | ✅ |

Qeydiyyat zamanı həmişə `User` rolu verilir. İlk admin tətbiq işə düşərkən `Admin__Email` / `Admin__Password` ətraf mühit dəyişənlərindən yaradılır; adminlər digər istifadəçilərin rolunu `PATCH /api/users/{id}/role` vasitəsilə dəyişə bilər.

### Siyahı sorğu parametrləri (Pagination & Filtering)

Bütün siyahılarda: `page` (varsayılan `1`), `pageSize` (`1–100`, varsayılan `10`). Cavab formatı: `{ items, page, pageSize, totalCount, totalPages, hasNext, hasPrevious }`.

- **Məhsullar (`GET /api/products`)**: `search`, `categoryId`, `minPrice`, `maxPrice`, `inStock`, `sortBy` (`name|price|createdAt`), `sortDir` (`asc|desc`)
- **Sifarişlər (`GET /api/orders`)**: `status`, `from`, `to`, `minTotal`, `sortDir` və adminlər üçün `userId`
- **İstifadəçilər (`GET /api/users`, admin)**: `search`, `role`

### Biznes qaydaları
- Sifariş yaradılarkən hər bir məhsul yoxlanılır, stokdan çıxılır və məhsulun adı/qiyməti sifarişə qeyd olunur. Stok sahəsində EF Core concurrency token istifadə olunduğu üçün paralel sifarişlərdə artıq satış (oversell) baş vermir (toqquşmada `409`).
- Sifariş status axını: `Pending → Paid → Shipped → Delivered`; `Pending/Paid → Cancelled` (stok geri qaytarılır). Yanlış status keçidləri `409` qaytarır.
- Sifarişlərdə iştirak edən məhsul silindikdə tarixçəni qorumaq üçün verilənlər bazasından silinmir, `isActive = false` edilir.
- Xətalar RFC 7807 `ProblemDetails` formatında qaytarılır (`400`, `401`, `403`, `404`, `409`, `500`).

### Lokal işə salmaq

Tələblər: .NET 10 SDK və PostgreSQL (və ya Docker).

```bash
# Variant A: Docker (API http://localhost:5083 ünvanında işləyir)
docker compose up --build

# Variant B: dotnet
docker compose up -d postgres
cd src/ShopApi
dotnet run          # Development: avtomatik migration, demo kataloq və admin@shop.local / Admin12345 yaradır
```

Sənədlər: `http://localhost:5083/scalar/v1`. Testlər: `dotnet test` (in-memory DB, 6 inteqrasiya testi).

### Canlı Demo

- **API Sənədləri (Scalar):** https://shop-api-ih4k.onrender.com/scalar/v1
- **Swagger UI:** https://shop-api-ih4k.onrender.com/swagger
- **Health Check:** https://shop-api-ih4k.onrender.com/health
- **Demo Admin:** `testadmin@example.com` / `!Admintest55` *(pulsuz planda 15 dəqiqə istifadə olunmadıqda servis yuxu rejiminə keçir; ilk sorğu ~30–60 saniyə çəkə bilər)*
