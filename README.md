# KodaWallet — Fullstack E-Wallet Platform (.NET 10 + React)

Aplikasi E-Wallet fullstack berbasis **ASP.NET Core (.NET 10)** dengan **Clean Architecture** dan frontend SPA berbasis **React (Vite + Tailwind CSS)**, dilengkapi autentikasi JWT & Refresh Token Rotation, RBAC berbasis claim policy, Optimistic Concurrency, Idempotency Key, Redis Caching, Observability, Resilience, serta Automated Testing (Unit & Integration Tests).

---

## 1. Arsitektur Aplikasi & Analisis Perbaikan

```text
├── src/
│   ├── Ewallet.Domain/           # Entity inti (Wallet, Transaction, WalletMutation, TopUpRequest, AuditLog) & Enum
│   ├── Ewallet.Application/      # DTOs, Result<T>, Interfaces (Repository, ICacheService, IUnitOfWork), Services
│   ├── Ewallet.Infrastructure/   # EF Core (AppDbContext), Identity, JWT, Repositories, RedisCacheService
│   └── Ewallet.Api/              # Thin Controllers, Middlewares, Health Checks, Rate Limiting, Resilience
│
├── react/                        # Frontend React + Vite + Tailwind CSS
│   └── src/
│       ├── context/              # AuthContext (session, roles, permissions)
│       ├── lib/                  # api.js (auto Bearer token, auto refresh 401, redirect /login)
│       ├── components/           # UI components, ProtectedRoute
│       └── pages/                # Dashboard, TopUp, Transfer, Activities, Settings, Admin Panel
│
└── tests/
    ├── Ewallet.Tests/            # Unit Testing (xUnit + Moq)
    └── Ewallet.IntegrationTests/ # Integration Testing (WebApplicationFactory + EF Core InMemory)
```

### Aturan Dependensi Clean Architecture
- **Ewallet.Domain**: Bebas dari dependensi eksternal (tidak bergantung pada EF Core, HTTP, atau library pihak ketiga).
- **Ewallet.Application**: Hanya bergantung pada `Domain` dan `Microsoft.Extensions.Logging.Abstractions`. Seluruh akses database, cache, dan user context diabstraksikan melalui interface (`IWalletRepository`, `IUnitOfWork`, `ICacheService`, `ICurrentUser`).
- **Ewallet.Infrastructure**: Mengimplementasikan EF Core (`AppDbContext`), ASP.NET Core Identity, `JwtTokenGenerator`, `RedisCacheService`, dan repositori konkrit dengan `AsNoTracking()` serta projection ke DTO untuk query read-only.
- **Ewallet.Api**: Thin controllers yang hanya mendelegasikan request ke service dan memetakan `Result<T>` atau exception melalui middleware.

### Analisis Perbaikan & Pemilihan Design Pattern
1. **Result Pattern (`Result<T>`) & `GlobalExceptionMiddleware`**:
   - Kegagalan bisnis yang terprediksi (seperti `INSUFFICIENT_BALANCE` atau `ROWVERSION_INVALID`) dikembalikan melalui `Result<T>` dan dipetakan oleh `ResultExtensions.ToActionResult` ke format JSON seragam `{ status, errorCode, error, correlationId }` tanpa membocorkan stack trace internal.
   - Exception domain (`WalletNotFoundException`, `ConflictException`, `UnauthorizedException`, dll.) ditangani terpusat di `GlobalExceptionMiddleware`.
2. **Unit of Work (`IUnitOfWork`) & Database Transaction (`IDbTransaction`)**:
   - Operasi kritis (`TransferAsync`, `ConfirmAsync` Top Up, `RegisterAsync`) dibungkus dalam transaksi database eksplisit agar perubahan saldo wallet, pencatatan `Transaction`, `WalletMutation` (double-entry `IN`/`OUT`), dan `AuditLog` bersifat atomik (all-or-nothing).
   - `AuditLogService.RecordIndependentAsync` memanggil `DiscardPendingChanges()` untuk mencatat audit penolakan/kegagalan secara terpisah dari transaksi utama yang di-rollback.
3. **Optimistic Concurrency (`RowVersion`)**:
   - Entity `Wallet` memiliki kolom `RowVersion` (`byte[]`). Saat ada pembaruan saldo bersamaan, EF Core mendeteksi `DbUpdateConcurrencyException` yang diterjemahkan menjadi `ConcurrencyConflictException` (`409 Conflict`).
4. **Idempotency Key (`IdempotencyKey`)**:
   - `POST /api/transfers` dan `POST /api/topups` mendukung `IdempotencyKey` (unik per `SenderWalletId` / `WalletId`). Jika request yang sama dikirim ulang akibat retry jaringan, backend mengembalikan transaksi lama tanpa memotong atau menambah saldo dua kali.
   - Di frontend React (`TopUpPage.jsx` dan `TransferPage.jsx`), `crypto.randomUUID()` di-generate saat masuk ke tahap konfirmasi, tombol submit di-disable selama `isSubmitting`, dan key dipertahankan saat retry hingga transaksi berhasil atau form diubah.
5. **Observability (`X-Correlation-ID`, Request Timing, Structured Logging)**:
   - `CorrelationIdMiddleware` menyisipkan header `X-Correlation-ID` pada setiap response dan scope logger.
   - `RequestTimingMiddleware` mencatat durasi eksekusi request secara terpisah dari `AuditLog` bisnis.
   - Endpoint `/health`, `/health/live`, dan `/health/ready` memantau kesehatan aplikasi, Database, dan Redis.
6. **Resilience Pattern**:
   - `AddHttpClient("PaymentProvider").AddStandardResilienceHandler()` mengonfigurasi Timeout, Retry, dan Circuit Breaker standar untuk komunikasi ke layanan eksternal.

---

## 2. Panduan Setup & Menjalankan Aplikasi

### Prasyarat
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Node.js 20+](https://nodejs.org/) & `pnpm`
- SQL Server (lokal atau Docker)
- Redis Server (lokal atau Docker)

### A. Konfigurasi Backend (`user-secrets` / Environment Variables)
Jangan simpan password atau JWT signing key di file yang ter-commit. Gunakan `dotnet user-secrets` untuk development lokal:

```bash
cd src/Ewallet.Api
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,1433;Database=EwalletDb;User Id=sa;Password=<YourStrongPassword>;TrustServerCertificate=True"
dotnet user-secrets set "ConnectionStrings:Redis" "localhost:6379"
dotnet user-secrets set "Jwt:Key" "<Minimal32KarakterSecretKeyUntukSigningJwt>"
dotnet user-secrets set "AdminSeed:Email" "admin@kodawallet.local"
dotnet user-secrets set "AdminSeed:Password" "<StrongAdminPassword>"
```

### B. Menjalankan SQL Server & Redis (Contoh via Docker)
```bash
docker compose up -d
```

### C. EF Core Migration & Database Seeding
```bash
dotnet ef database update --project src/Ewallet.Infrastructure --startup-project src/Ewallet.Api
dotnet run --project src/Ewallet.Api
```
Pada environment `Development`, `DbSeeder.SeedAsync` otomatis melakukan seeding role (`ADMIN`, `CUSTOMER`), permission claims, akun admin (jika dikonfigurasi), payment methods (`BANK_TRANSFER`, `QRIS`, `CREDIT_CARD`), serta akun & transaksi contoh. Dokumentasi Scalar API tersedia di `/scalar`.

### D. Menjalankan Frontend React
```bash
cd react
pnpm install
# Opsional: buat react/.env berisi VITE_API_URL=http://localhost:5000
pnpm dev
```
Aplikasi berjalan di `http://localhost:5173`. Untuk build produksi:
```bash
pnpm build
```

### E. Menjalankan Automated Tests
```bash
dotnet test
```

---

## 3. Strategi Redis Caching

Caching diimplementasikan melalui abstraksi `ICacheService` (`RedisCacheService` berbasis `IDistributedCache`) dengan mekanisme **Cache-Aside**:

| Data | Cache Key | TTL | Invalidasi |
| :--- | :--- | :--- | :--- |
| Daftar Payment Method aktif | `payment-methods:active` | 10 menit | Expire otomatis sesuai TTL |
| Informasi & saldo Wallet | `wallet:info:{walletId}` | 2 menit | Dihapus (`RemoveAsync`) saat `TopUpService.ConfirmAsync` dan `TransferService.TransferAsync` (wallet pengirim & penerima) berhasil commit |

### Mekanisme Fallback Aman
Pada `RedisCacheService`, seluruh operasi `GetAsync`, `SetAsync`, dan `RemoveAsync` dibungkus `try/catch`. Jika Redis mati atau tidak dapat dijangkau:
- `GetAsync` mencatat warning ke `ILogger` dan mengembalikan `default` (`null`), sehingga service otomatis melakukan fallback ke SQL Server tanpa crash.
- `SetAsync` dan `RemoveAsync` mencatat warning tanpa membatalkan transaksi database yang sudah berjalan.

### Evaluasi Perbandingan Performa (Sebelum vs Sesudah Redis)
- **Sebelum Redis**: Setiap pemuatan halaman Top Up (`GET /api/payment-methods`) dan Dashboard/Wallet (`GET /api/wallets/me`) mengeksekusi query `JOIN` / `SELECT` ke SQL Server (`AppDbContext`).
- **Sesudah Redis**: Pada kondisi cache hit, data dikembalikan langsung dari memori Redis tanpa round-trip ke SQL Server, menurunkan latensi pembacaan berulang dan mengurangi beban koneksi database pada endpoint yang paling sering diakses (`GET /api/wallets/me` dan `GET /api/payment-methods`), sambil tetap menjaga konsistensi saldo melalui invalidasi segera setelah transaksi Top Up/Transfer ter-commit.

---

## 4. Ringkasan Automated Testing

Seluruh test dijalankan secara independen menggunakan `dotnet test` tanpa ketergantungan pada SQL Server maupun Redis eksternal:

1. **Unit Tests (`tests/Ewallet.Tests` — `xUnit` + `Moq`, pola AAA)** — **23 Passed, 0 Failed**:
   - `TransferServiceTests`: transfer sukses + mutasi `In`/`Out` + invalidasi cache, saldo tidak mencukupi (`INSUFFICIENT_BALANCE`), nominal `<= 0` atau desimal `> 2`, self-transfer, wallet tidak ditemukan, wallet/user non-aktif, dan duplikat `IdempotencyKey`.
   - `TopUpServiceTests`: request sukses, duplikat `IdempotencyKey`, `ConfirmAsync` menambah saldo + mutasi + invalidasi cache, konfirmasi ulang pada status `Paid` (`ConflictException`), dan top-up kedaluwarsa (`Expired`).
   - `WalletServiceTests`: otorisasi kepemilikan wallet (IDOR protection non-admin vs admin) dan cache-aside `ICacheService` hit.
   - `PaymentMethodServiceTests`: perilaku cache-aside `ICacheService` (cache hit vs cache miss).

2. **Integration Tests (`tests/Ewallet.IntegrationTests` — `WebApplicationFactory<Program>` + EF Core InMemory + `FakeCacheService`)** — **9 Passed, 0 Failed**:
   - `AuthAndRbacTests`: endpoint `/health` & header `X-Correlation-ID`, `Register` otomatis membuat wallet saldo `0`, `Login` mengembalikan JWT, akses tanpa token (`401`), customer mengakses endpoint admin (`403`), admin berhasil (`200`), dan `GlobalExceptionMiddleware` (`404` terstruktur).
   - `WalletAndTransactionFlowTests`: IDOR protection (`GET /api/wallets/{otherId}` ditolak), integritas saldo pada alur TopUp → Confirm → Transfer, serta duplikat `POST /api/transfers` dengan `IdempotencyKey` yang sama hanya memotong saldo satu kali.
