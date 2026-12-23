# VS Cafe architecture

## Solution structure

- `VsCafe.Domain`: cafe, table, menu, user, order, payment, and help entities and their domain enums; no persistence or web dependencies.
- `VsCafe.Application`: API contracts, `IAppDbContext`, token/password/payment/notifier ports, and the cafe/order application service.
- `VsCafe.Infrastructure`: EF Core SQL Server persistence, entity mappings, JWT creation, password hashing, and Razorpay/Stripe HTTP integrations.
- `VsCafe.Api`: ASP.NET Core composition root, controllers, authorization, Problem Details middleware, OpenAPI, CORS, and SignalR.
- `VsCafe.UnitTests`: isolated unit tests and test-only in-memory fixtures; no demo content is applied to runtime databases.
- `VsCafe.IntegrationTests`: HTTP pipeline coverage for public catalog/order flow and authenticated manager/admin table management.

## Data and tenant isolation

SQL Server is the source of truth for cafes, optional brand content, table codes/numbers, menu categories/items, FAQs, accounts, orders, and payment sessions. There are no baked-in cafe names, promotional strings, menu products, image URLs, pricing, or QR table codes. EF Core migrations define the schema; operators explicitly apply migrations with `dotnet ef database update`.

Every table, menu category/item, order, and published help row is associated with a `CafeId`. Public endpoints resolve the cafe from the route slug and validate table codes against that cafe. Manager identity includes a `cafeId` claim and all manager queue, status, menu, table, and help operations are constrained to that cafe. Order reads validate the customer ID, order-scoped guest claim, staff tenant, or SuperAdmin role. Price and item name are snapshotted into order lines when placed.

## Main request flows

1. The frontend fetches cafe content and menu from public SQL-backed APIs. Staff load persisted table records from `/manager/tables` or `/admin/cafes/{cafeId}/tables`; QR codes encode the cafe slug and table code, and the API verifies both before placing an order.
2. Anonymous order placement mints a short-lived, order-scoped guest JWT. Authenticated customers are attached to their account instead. Payment initiation validates that token's order claim before creating a provider session.
3. Staff authenticate with a password-backed account. Optional bootstrap configuration can provision the first SuperAdmin after the schema has been applied; the account is stored in SQL and the bootstrap setting is not a permanent application identity.
4. A Manager updates status and optional absolute UTC ETA. The API saves the change then emits `OrderStatusChanged` to the order and cafe SignalR groups. Signed provider webhooks persist payment results and notify the same groups.

## Security and external services

The API validates JWT issuer, audience, lifetime, and signing key. Role authorization is server-side; guest tokens are scoped to one order and expire after a configurable seven days. The browser SignalR token query parameter is accepted only on `/hubs/orders`. CORS requires explicit frontend origins and never combines wildcard origins with credentials.

Razorpay and Stripe credentials are configuration secrets and remain on the server. Checkout requests fail explicitly if required keys/URLs are absent; there is no simulated payment success. Razorpay and Stripe webhooks use their respective raw-body HMAC signatures, and only verified events can update payment/order state.

## Frontend integration

Use the route/DTO tables in `README.md` as the contract. API base is the backend origin plus `/api/v1`; signalR hub is `/hubs/orders`. Public branding, menu, table context, and order help load from the backend. The order status enum and `estimatedReadyAt` field are shared by REST and SignalR. Razorpay checkout `amount` is expressed in the smallest currency unit; Stripe primarily uses the hosted `checkoutUrl`. Configure allowed origins and provider callbacks in server settings.

## Operational configuration

Use `ConnectionStrings:CafeDatabase` for SQL Server, `Jwt:SigningKey` (32 bytes minimum), `Cors:AllowedOrigins`, optional bootstrap credentials, and provider credentials/webhook secrets from environment variables or a secret store. Apply EF migrations explicitly before launching. The API publishes Swagger UI at `/swagger` and OpenAPI JSON at `/openapi/v1.json` in Development.
