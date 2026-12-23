# VS Cafe backend

ASP.NET Core 9 API using Clean Architecture, SQL Server, Entity Framework Core, JWT bearer authentication, and SignalR. Cafe configuration, menu, tables, help content, orders, and payment records are read from and written to SQL Server. The application does not include demo cafes, menu items, sample QR codes, or fallback business data.

## Requirements

- .NET SDK 9.0
- SQL Server (LocalDB is the default in `appsettings.json`; use a SQL Server connection string for other environments)
- Payment provider credentials for online checkout and webhook secrets for payment confirmation

## Configure and run

Set secrets through user-secrets or environment variables. Do not commit provider secrets or production JWT signing keys. In Development, if `Jwt:SigningKey` is unset, the API generates a cryptographically random in-memory key so it starts immediately; issued tokens become invalid after restart. Configure a stable key with user-secrets for persistent local sessions. Non-Development environments still require an explicit signing key and fail fast without one.

```powershell
dotnet user-secrets init --project src\VsCafe.Api
dotnet user-secrets set "Jwt:SigningKey" "<random secret of at least 32 bytes>" --project src\VsCafe.Api
dotnet user-secrets set "Cors:AllowedOrigins:0" "http://localhost:5173" --project src\VsCafe.Api
```

Configure `ConnectionStrings:CafeDatabase` for your SQL Server. Before first run, create the schema with the included EF migration:

```powershell
dotnet ef database update --project src\VsCafe.Infrastructure --startup-project src\VsCafe.Api
dotnet run --project src\VsCafe.Api
```

The API does not apply schema changes automatically at startup. In Development, Swagger UI is available at `/swagger` (spec at `/swagger/v1/swagger.json`), and OpenAPI JSON is also available at `/openapi/v1.json`.

To provision the first Super Admin, set both `Bootstrap:SuperAdminEmail` and `Bootstrap:SuperAdminPassword` (at least 12 characters) through user-secrets or environment variables, then start the app after applying migrations. The optional bootstrap creates only that configured account in SQL; it does not create cafe/business records. Subsequent staff accounts are managed through the Super Admin API. Remove the bootstrap values after the first account is provisioned.

To run tests:

```powershell
dotnet test VsCafe.sln
```

If `dotnet ef` is not installed, install the EF Core 9 CLI once with `dotnet tool install --global dotnet-ef --version 9.0.11`.

## Payments

Configure Razorpay using `Razorpay:KeyId`, `Razorpay:KeySecret`, and `Razorpay:WebhookSecret`. Configure Stripe using `Stripe:SecretKey`, `Stripe:WebhookSecret`, `Stripe:SuccessUrl`, and `Stripe:CancelUrl`. Set callbacks to `/api/v1/webhooks/razorpay` and `/api/v1/webhooks/stripe` respectively, and configure the provider's raw-body signature header (`X-Razorpay-Signature` or `Stripe-Signature`).

`POST /api/v1/orders/{orderId}/payments` creates a real provider session. Missing credentials produce an explicit service-unavailable error; payment is never simulated. Razorpay responds with a provider order `sessionId`, a browser `publicKey`, and `checkoutUrl: null`. `amount` is an integer in the currency's smallest unit (for example INR 100.00 is 10000 paise). Stripe provides a hosted `checkoutUrl`. Webhook signature verification is required before payment status changes. Configure reachable HTTPS webhook URLs in the provider dashboards for non-local environments.

## API contract

All routes below are prefixed with `/api/v1`. JSON enums are strings. Timestamps are UTC ISO-8601 values; `estimatedReadyAt` may be null.

### Public cafe, menu, QR, and help

| Method and route | Request | Response |
|---|---|---|
| `GET /public/cafes/{cafeSlug}` | — | `{id,cafeId,slug,name,currency,timeZone,description,logoUrl,coverImageUrl,promotionalText,isActive}` |
| `GET /public/cafes/{cafeSlug}/menu` | — | `{categories:[{id,name,items:[{id,name,description,price,imageUrl,isAvailable}]}]}` |
| `GET /public/cafes/{cafeSlug}/tables/{tableCode}` | — | `{cafeId,cafeSlug,tableCode,tableNumber}` |
| `GET /public/cafes/{cafeSlug}/help` | — | `{cafeName,answers:[{question,answer}]}` |
| `POST /cafes/{cafeSlug}/orders` | `{tableCode,customerName,customerPhone?,items:[{menuItemId,quantity}],notes?}` | Order DTO; guest orders additionally return `guestAccessToken` and `guestTokenExpiresAt` |
| `GET /orders/{orderId}` | — | Order DTO; order owner, matching guest token, same-cafe Manager, or SuperAdmin only |
| `GET /me/orders` | — | Order DTO array for the authenticated Customer |

`OrderDto` is `{id,orderNumber,cafeId,tableNumber,status,subtotal,total,estimatedReadyAt,createdAt,items:[{menuItemId,name,quantity,unitPrice,lineTotal}],customerName,customerPhone,notes,guestAccessToken?,guestTokenExpiresAt?}`. New orders start in `PendingPayment`. A guest order mints a seven-day, order-scoped guest JWT. Send it as `Authorization: Bearer <guestAccessToken>` for order reads and payment creation, and use it as the SignalR `accessTokenFactory` result. Clients must not create credentials themselves.

### Authentication, staff, and cafe administration

| Method and route | Access | Contract |
|---|---|---|
| `POST /auth/register` | Public | `{email,displayName,password}` -> `{accessToken,expiresAt,role,cafeId,displayName}`; creates a normal `Customer` account |
| `POST /auth/login` | Public | `{email,password}` -> `{accessToken,expiresAt,role,cafeId,displayName}`; `role` is `Customer`, `Manager`, or `SuperAdmin` |
| `GET /admin/cafes` | `SuperAdmin` | Raw `CafeSummary[]`: `{cafeId,slug,name,currency,timeZone,isActive}` |
| `POST /admin/cafes` | `SuperAdmin` | `{name,currency,timeZone}` -> one `CafeSummary`; ID and unique slug are generated by the API |
| `GET /admin/cafes/{cafeId}/settings` | `SuperAdmin` | Cafe DTO including `isActive` and nullable description/logo/cover/promo fields |
| `PUT /admin/cafes/{cafeId}/settings` | `SuperAdmin` | `{name,currency,timeZone,description,logoUrl,coverImageUrl,promotionalText,isActive}` -> updated cafe DTO |
| `POST /admin/staff` | `SuperAdmin` | `{cafeId?,email,displayName,password,role}`; create a `Manager` assigned to a cafe or an unassigned `SuperAdmin` |
| `GET /admin/cafes/{cafeId}/tables` | `SuperAdmin` | Raw `CafeTableDto[]`: `{id,cafeId,code,number,isActive}` |
| `POST /admin/cafes/{cafeId}/tables` | `SuperAdmin` | `{code,number}` -> persisted `CafeTableDto` |

The API also exposes `POST /admin/cafes/{cafeId}/categories`, `/menu-items`, and `/help` to add SQL-backed cafe content. Managers can add the same resource types under `/manager/tables`, `/manager/categories`, `/manager/menu-items`, and `/manager/help`; their `cafeId` is taken from the JWT, not the request body. Staff passwords must contain at least 12 characters.

JWT claims include `sub`, `role`, and, for cafe staff and guests, `cafeId`; guest tokens also contain `orderId`. Send tokens with `Authorization: Bearer <token>`. Supported roles are `Customer`, `Manager`, `SuperAdmin`, and the server-issued `Guest` role. Manager order queries and updates are tenant-scoped on the server.

### Orders and live updates

| Method and route | Access | Contract |
|---|---|---|
| `GET /manager/orders?status={status}&date=YYYY-MM-DD` | `Manager` | Raw `OrderDto[]` for the current cafe |
| `PATCH /manager/orders/{orderId}/status` | `Manager` | `{status,estimatedReadyAt?}` -> updated `OrderDto` |
| `GET /manager/tables` | `Manager` | Raw `CafeTableDto[]` for the manager's cafe |
| `POST /manager/tables` | `Manager` | `{code,number}` -> persisted `CafeTableDto` |

`CafeTableDto` contains `{id,cafeId,code,number,isActive}`. `number` is an integer; both `code` (maximum 80 characters) and `number` must be unique within the cafe, including inactive rows. Table-code values and activation state come from SQL Server; QR codes should encode the public cafe slug and table code. Inactive rows are included in staff table listings so they remain visible during management. Both create endpoints return the DTO directly with HTTP 200.

Statuses are `PendingPayment`, `Placed`, `Preparing`, `Ready`, `Completed`, `Cancelled`, and `PaymentFailed`. The optional queue `date` filter uses the cafe's configured timezone. Managers cannot set payment-controlled states (`PendingPayment` or `PaymentFailed`), and orders cannot advance beyond those states until the payment provider confirms payment; managers may cancel them. ETA is an absolute UTC timestamp, not a duration.

SignalR hub URL: `/hubs/orders`. Connect with the JWT bearer token (`accessTokenFactory` in browser clients; the server accepts `access_token` query transport only for this hub). Invoke `JoinOrder(orderId)` for an order the token may read, or `JoinCafe(cafeId)` for the manager's own cafe. The server emits `OrderStatusChanged` with `{orderId,orderNumber,cafeId,tableNumber,status,estimatedReadyAt,updatedAt}` after manager status changes and verified payment webhooks.

### Payments

| Method and route | Access | Contract |
|---|---|---|
| `POST /public/orders/lookup` | Public (phone check) | `{orderNumber,phone}` -> Order DTO with an order-scoped `guestAccessToken`; phone digits are compared ignoring spacing and country code
`POST /orders/{orderId}/payments` | Order owner, same-cafe Manager, or SuperAdmin | `{provider:"Razorpay"|"Stripe"}` -> `{provider,checkoutUrl,sessionId,publicKey,amount,currency}` |
| `POST /webhooks/razorpay` | Provider signature | Verifies `X-Razorpay-Signature` |
| `POST /webhooks/stripe` | Provider signature | Verifies `Stripe-Signature` |

The payment response `amount` is an integer in the provider currency's smallest unit. Razorpay browser checkout uses `sessionId` as its order ID and `publicKey`; Stripe uses `checkoutUrl`.

## CORS

Set `Cors:AllowedOrigins` to the exact HTTPS origin(s) of the frontend (and local development origin when needed), for example `Cors__AllowedOrigins__0=https://cafe.example`. Credentials are enabled only for configured origins; with no origins configured, browser cross-origin requests are denied. Never use wildcard origins with credentials.

## Data provisioning

There are no runtime business-data seeds or frontend fallback values. Use the Super Admin and Manager APIs to create cafe settings, table QR codes, menu categories/items, and help content. Public catalog, branding, pricing, table validation, order state, and ETA are all backed by SQL Server. Test-only fixtures are isolated to the test project.
