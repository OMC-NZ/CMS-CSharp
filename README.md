# CMS-CSharp API

ASP.NET Core API for OMC CMS, backed by MySQL/MariaDB.

## Local Development

Start the Development environment with automatic full restarts:

```powershell
dotnet watch --no-hot-reload run --launch-profile development
```

Default URL:

```text
http://localhost:5089
```

Run with the local Production profile:

```powershell
dotnet run --launch-profile production
```

## API Endpoints

### API Status

```http
GET /
```

Returns the API name, running status, environment, and server time.

Success response: `200 OK`

```json
{
  "name": "OMC CMS API",
  "status": "running",
  "environment": "Development",
  "utcTime": "2026-08-25T00:00:00Z"
}
```

### Health Check

```http
GET /health
```

Success response: `200 OK`

```text
Healthy
```

### Login

```http
POST /api/auth/login
Content-Type: application/json
```

Validates an account by normalized email and password against the database configured by `ConnectionStrings:AuthConnection`. Both the Account and associated User must have `status = 1`. Successful login creates a hashed refresh-token session, updates `accounts.last_login_at`, and returns the active roles and permissions used by the frontend.

Request body:

```json
{
  "email": "admin@example.com",
  "password": "Admin12345"
}
```

Success response: `200 OK`

```json
{
  "success": true,
  "accessToken": "eyJ...",
  "refreshToken": "generated-refresh-token",
  "tokenType": "Bearer",
  "expiresAt": "2026-09-30T04:15:00Z",
  "user": {
    "id": 1,
    "accountId": 1,
    "email": "admin@example.com",
    "firstName": "Chris",
    "lastName": "He",
    "displayName": "Chris He"
  },
  "roles": ["SUPER_ADMIN"],
  "permissions": ["accounts.create", "claims.view"]
}
```

Filtering and validation rules:

- Email is required, trimmed, lowercased, and validated.
- Password is required and verified against `accounts.pwd_hash` with ASP.NET Core Identity's password hasher.
- Disabled Accounts and Users cannot log in.
- Only active roles and active permissions are returned.
- The refresh token itself is returned only once; only its SHA-256 hash is stored in `sessions`.

Relevant status codes:

- `200 OK`: Login succeeded.
- `400 Bad Request`: Email or password is missing, or the email format is invalid.
- `401 Unauthorized`: Email or password is incorrect.
- `403 Forbidden`: The Account or User is disabled.
- `503 Service Unavailable`: Authentication configuration or the Auth database is unavailable.

Authentication configuration:

| Key | Required | Description |
| --- | --- | --- |
| `JWT_SECRET` | Yes | Private signing secret of at least 32 bytes. Never commit its real value. |
| `JWT_ISSUER` | Yes | JWT issuer. |
| `JWT_AUDIENCE` | Yes | JWT audience. |
| `JWT_ACCESS_TOKEN_MINUTES` | No | Access-token lifetime; defaults to 480 minutes (8 hours). |
| `JWT_REFRESH_TOKEN_DAYS` | No | Refresh-token session lifetime; defaults to 7 days. |

### Access Token Validation

Protected endpoints require the access token returned by `POST /api/auth/login`:

```http
Authorization: Bearer {accessToken}
```

The authentication middleware validates the HS256 signature, issuer, audience, expiration time, and required `sub`, `user_id`, `sid`, and `security_version` claims. It then checks `accounts`, `users`, and `sessions` through `AuthConnection`. The Account and User must be active; the Session must exist, belong to the Account, be unexpired and not revoked; and the Account, Session, and token security versions must match.

Missing, malformed, expired, revoked, disabled, or otherwise invalid authentication returns `401 Unauthorized`:

```json
{
  "success": false,
  "message": "Authentication is required."
}
```

Authentication is required by default for every API endpoint. Only the following endpoints are explicitly public:

- `GET /`
- `GET /health`
- `POST /api/auth/login`
- `GET /api/promotions/eligible`
- `POST /api/claims`

All other current and future endpoints return `401 Unauthorized` when a valid Bearer access token and active login session are not supplied. Protected business endpoints also enforce the permission mapping documented below.

### Permission Authorization

After JWT and Session validation succeed, the middleware reloads the Account's current active Roles and Permissions from the Auth database. Permission decisions therefore do not rely on permission values that may be stale inside the access token.

An authenticated Account without the required active Permission receives `403 Forbidden`:

```json
{
  "success": false,
  "message": "You do not have permission to perform this action."
}
```

Current endpoint permission mapping:

| Permission code | Protected endpoints |
| --- | --- |
| `accounts.view` | Account list/search endpoints and `GET /database/status` |
| `accounts.create` | `POST /api/accounts` |
| `roles.view` | `GET /api/roles` |
| `devices.view` | All Device search endpoints |
| `devices.create` | `POST /api/devices/import` |
| `devices.edit` | `PATCH /api/devices/{imei}` |
| `promotions.view` | Channel and Gift lookups, Promotion list, and Promotion details |
| `events.view` | `GET /api/events` |
| `events.create` | `POST /api/events` |
| `promotions.create` | `POST /api/promotions` and `POST /api/gifts` |
| `promotions.edit` | `PATCH /api/promotions/{promotionId}` and `PATCH /api/gifts/{id}` |
| `promotions.delete` | `DELETE /api/gifts/{id}` |
| `claims.view` | Claim list, search, and view endpoints |
| `claims.export` | Claim fulfilment endpoints |
| `claims.edit` | `PATCH /api/claims/{claimId}` and `POST /api/claims/{claimId}/confirmation-email` |
| `claims.delete` | `DELETE /api/claims/{claimId}` |

The permission code must exist in `permissions` with `status = 1`, and the Account's active Role must be connected to it through `role_permissions`. A Super Admin must also have these mappings; the Role name alone does not bypass permission checks.

### Create Account

```http
POST /api/accounts
Content-Type: application/json
Authorization: Bearer {accessToken}
```

Creates one active login account, its associated CMS user profile, and its role assignments in the database configured by `ConnectionStrings:AuthConnection`. All writes use one transaction. The password is stored only as an ASP.NET Core Identity password hash.

Request body:

| Field | Required | Description |
| --- | --- | --- |
| `email` | Yes | Valid email address. It is trimmed, lowercased, and must be unique. |
| `password` | Yes | 8-128 characters with at least one uppercase letter, one lowercase letter, and one digit. |
| `firstName` | Yes | CMS user's first name. It is trimmed and converted to title case. |
| `lastName` | Yes | CMS user's last name. It is trimmed and converted to title case. |
| `displayName` | No | Display name. When omitted, `firstName + lastName` is used. |
| `roleCodes` | Yes | Array containing at least one active role code. Codes are trimmed, uppercased, resolved to role IDs, and then stored in `account_roles`. |

Example request:

```json
{
  "email": "staff@example.com",
  "password": "Example123",
  "firstName": "Chris",
  "lastName": "He",
  "displayName": "Chris He",
  "roleCodes": ["SUPER_ADMIN"]
}
```

Success response: `201 Created`

```json
{
  "success": true,
  "accountId": 10,
  "userId": 10,
  "roleCodes": ["SUPER_ADMIN"]
}
```

Relevant status codes:

- `201 Created`: Account, user profile, and role assignments were created.
- `400 Bad Request`: Input validation failed or an active role code was not found.
- `401 Unauthorized`: The access token or its login session is invalid.
- `409 Conflict`: The normalized email address already exists.
- `503 Service Unavailable`: `AuthConnection` is unavailable or a database operation failed.

This endpoint requires a valid login and the `accounts.create` Permission.

### Get Accounts

```http
GET /api/accounts
Authorization: Bearer {accessToken}
```

Returns the compact fields needed by the Account list UI: Account ID, email, User display name, Account status, last-login time, and assigned Role names. The endpoint has no query parameters, filtering, pagination, or row limit. It never returns password hashes, access tokens, refresh tokens, or Session secrets. The caller must have `accounts.view`.

Success response: `200 OK`

```json
{
  "total": 1,
  "items": [
    {
      "accountId": 1,
      "email": "admin@example.com",
      "displayName": "Chris He",
      "status": 1,
      "lastLoginAt": "2026-10-07T09:00:00",
      "roles": ["Super Administrator"]
    }
  ]
}
```

Filtering rules:

- Accounts are ordered by `accounts.created_at` descending and then Account ID descending.
- `roles` contains the distinct names of all Roles assigned to the Account.
- Missing `users.display_name` is returned as `null` instead of removing the Account from the result.

Relevant status codes:

- `200 OK`: Accounts returned; an empty database returns `{ "total": 0, "items": [] }`.
- `401 Unauthorized`: The access token or Session is invalid.
- `403 Forbidden`: The Account does not have `accounts.view`.
- `503 Service Unavailable`: `AuthConnection` is unavailable or the query failed.

### Get Account by ID

```http
GET /api/accounts/{accountId}
Authorization: Bearer {accessToken}
```

Returns one Account selected by its exact positive `accounts.id`, including its User names, Account and User statuses, security version, assigned Role names, and current effective active Permissions. The caller must have `accounts.view`.

Success response: `200 OK`

```json
{
  "accountId": 1,
  "email": "admin@example.com",
  "firstName": "Chris",
  "lastName": "He",
  "displayName": "Chris He",
  "status": 1,
  "userStatus": 1,
  "securityVersion": 1,
  "lastLoginAt": "2026-10-07T09:00:00",
  "roles": ["Super Administrator"],
  "permissions": [
    {
      "id": 1,
      "code": "accounts.view",
      "module": "accounts",
      "action": "view"
    }
  ]
}
```

`permissions` contains only active Permissions inherited through active assigned Roles. `securityVersion` is the Account security revision used to invalidate previously issued Tokens and Sessions after security-sensitive changes.

Relevant status codes:

- `200 OK`: Account returned.
- `400 Bad Request`: `accountId` is not a positive integer.
- `401 Unauthorized`: The access token or Session is invalid.
- `403 Forbidden`: The Account does not have `accounts.view`.
- `404 Not Found`: No Account has the requested ID.
- `503 Service Unavailable`: `AuthConnection` is unavailable or the query failed.

### Search Accounts by Email

```http
GET /api/accounts/search?email={email1}&email={email2}
Authorization: Bearer {accessToken}
```

Performs an exact lookup for one or more Account email addresses and returns the same `{ total, items }` response shape as `GET /api/accounts`. It does not return Accounts that were not requested.

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `email` | Yes | May be supplied once or repeated. Comma-separated and line-separated values are also accepted. Every value is trimmed, lowercased, validated, and matched exactly against `accounts.email`. |

Examples:

```http
GET /api/accounts/search?email=first@example.com
```

```http
GET /api/accounts/search?email=first@example.com&email=second@example.com
```

Duplicate email inputs are removed case-insensitively. The endpoint has no 50-item application limit. Unknown emails are omitted; if none match, it returns:

```json
{
  "total": 0,
  "items": []
}
```

Relevant status codes:

- `200 OK`: Matching Accounts returned.
- `400 Bad Request`: No email was supplied or one of the values is not a valid email address.
- `401 Unauthorized`: The access token or Session is invalid.
- `403 Forbidden`: The Account does not have `accounts.view`.
- `503 Service Unavailable`: `AuthConnection` is unavailable or the query failed.

### Get Active Roles

```http
GET /api/roles
Authorization: Bearer {accessToken}
```

Returns all roles with `status = 1`, ordered by `name` and then `id`. The endpoint has no inputs. A frontend account form should display the role name and send the selected `code` in the `roleCodes` array to `POST /api/accounts`. The backend resolves each code to its database role ID.

Success response: `200 OK`

```json
[
  {
    "id": 1,
    "code": "SUPER_ADMIN",
    "name": "Super Administrator",
    "description": "Full CMS access"
  }
]
```

When no active roles exist, the endpoint returns `200 OK` with an empty array:

```json
[]
```

Database or configuration failure response: `503 Service Unavailable`

Missing or invalid authentication response: `401 Unauthorized`

### Database Connection Status

```http
GET /database/status
```

Opens a real database connection and executes a query. It does not only check whether a connection string exists.

Success response: `200 OK`

```json
{
  "connected": true,
  "provider": "MySql",
  "database": "OMC_Promotions_Dev",
  "server": "OPPONZ",
  "version": "10.3.32-MariaDB"
}
```

Failure response: `503 Service Unavailable`

### Database Configuration

`ConnectionStrings:DefaultConnection` is the single source for all MySQL connection settings, including server, port, database, user, password, and SSL options. MySqlConnector connection pooling is enabled by default, so opening and disposing connections per request reuses pooled connections efficiently.

The backend forces MySqlConnector `TreatTinyAsBoolean=False` for every connection. This ensures numeric `TINYINT(1)` status columns such as `Claims.status` preserve values such as `2`, `3`, and `4` instead of being converted to Boolean `true` and returned as `1`.

### Reusable Database Lookups

Reusable lookups for reference tables are defined by `Data/Repositories/IReferenceDataRepository.cs` and implemented in `Data/Repositories/ReferenceDataRepository.cs`. Feature services receive the repository through dependency injection and pass their current MySQL connection and transaction into it. This keeps SQL out of HTTP routes, avoids duplicate lookup code, and allows several writes and lookups to participate in the same transaction.

The repository currently provides:

- Channel lookup by unique `code`.
- Device-to-channel lookup by `model` and selected channel codes.
- Gift ID lookup by unique `alias`.

### Reusable Input Validation

Shared text normalization and validation rules are located in `Validation/CommonInputRules.cs`. Feature services can reuse the same methods for title-cased names and address text, normalized email addresses, digit-only contacts, four-digit postcodes, fixed-length numeric values, and required or optional printable ASCII text.

### Get Eligible Promotions by IMEI

```http
GET /api/promotions/eligible?imei={imei}
```

Finds a Device by its exact 15-digit IMEI and uses the Device `model` and `channel_code` to find applicable Promotions.

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `imei` | Yes | Exact 15-digit value from `Devices.imei`. |

Matching rules:

- `Promotion_Devices.eligible_model` must match the Device model.
- `Promotion_Channels.channel_code` must match the Device channel code.
- A matched `Promotion_Channels.end_date` must be on or after the New Zealand current calendar date minus three calendar months. Promotions that ended before that cutoff are excluded; ongoing and future Promotions remain eligible for this lookup.
- Matching Promotions are ordered by the matched Channel's `start_date` descending, then `end_date` descending, and then Promotion ID descending.
- The endpoint returns at most the three most recent matching Promotions. It may return one or two when fewer matches exist, and an empty array when none exist.
- Device category and redemption status are not used as filters.
- `Promotions.banner_url` is treated as the stored banner filename and expanded to `{R2_PUBLIC_ASSETS_URL}/banners/Promotions/{banner-file}`. An already absolute banner URL is returned unchanged.
- The response returns the public image URL; it does not proxy the image binary through this API.
- Device model, channel code, Promotion description, and Gifts are used or resolved internally as needed but are not included in the response. The queried IMEI is included in the response.
- Device matching, the three most recent Promotions within the three-month window, and Claim records are read in one database command to reduce request latency.
- `claimIds` contains an object with `Claims.id` as `id` and `Claims.status` as `status` for every Claim belonging to the queried IMEI. Items are ordered by `created_at` and then ID descending. It is an empty array when the IMEI has no Claim, so its length always equals the number of matching Claims.
- Each returned Promotion includes the matched `Channels.name` as `channelName` and the corresponding `Promotion_Channels.start_date`, `end_date`, and `redeem_end_date`, formatted as `yyyy-MM-dd HH:mm:ss`. The response fields are `startDate`, `endDate`, and `redeemEndDate`; the channel code is not returned.

Success response: `200 OK`

```json
{
  "imei": "490154203237518",
  "claimIds": [
    {
      "id": "OPNZPROCLM-260828-4EUZB66Y",
      "status": 1
    },
    {
      "id": "OPNZPROCLM-260827-8KM80SDG",
      "status": 0
    }
  ],
  "promotions": [
    {
      "id": 123,
      "name": "Example Promotion",
      "bannerUrl": "https://assets.example.com/banners/Promotions/banner-uuid.webp",
      "channelName": "Spark",
      "startDate": "2026-09-01 00:00:00",
      "endDate": "2026-09-28 23:59:59",
      "redeemEndDate": "2026-10-12 23:59:59"
    }
  ]
}
```

An existing Device with no applicable Promotions returns `200 OK` with an empty `promotions` array.

Invalid or missing IMEI response: `400 Bad Request`

Unknown IMEI response: `404 Not Found`

Database or configuration failure response: `503 Service Unavailable`

### Create Event

```http
POST /api/events
Content-Type: multipart/form-data
```

Requires a valid Bearer access token and the `events.create` permission. Creates the Event and all supplied configuration in one database transaction. It does not create Event Claims, Customers, addresses, scratch codes, or tracking records.

Multipart parts:

| Part | Required | Description |
| --- | --- | --- |
| `data` | Yes | JSON object text matching the example below. |
| `banner` | Yes | One non-empty JPG, JPEG, PNG, WEBP, or GIF image. |
| `terms` | Yes | Either the exact text `/terms` or one non-empty PDF, JPG, JPEG, or PNG file. Do not send both. |

Example `data` value:

```json
{
  "name": "OPPO Experience Event",
  "startDate": "2026-11-01",
  "endDate": "2026-11-30",
  "requiresImei": true,
  "requiresChannel": true,
  "requiresDelivery": false,
  "models": ["CPH2831"],
  "channelCodes": ["SPK"],
  "sections": [
    {
      "title": "Purchase Details",
      "sortOrder": 1,
      "fields": [
        {
          "key": "purchase_location",
          "label": "Purchase Location",
          "type": "select",
          "placeholder": "Select a location",
          "required": true,
          "sortOrder": 1,
          "validation": null,
          "options": [
            { "value": "spark", "label": "Spark", "sortOrder": 1 }
          ]
        }
      ]
    }
  ],
  "uploads": [
    { "key": "receipt", "label": "Upload Receipt" }
  ]
}
```

Rules and storage:

- `name`, `startDate`, and `endDate` are required. Name is trimmed and limited to 255 characters. Dates use `yyyy-MM-dd`; start time becomes `00:00:00`, end time becomes `23:59:59`. End cannot precede start. These are Event local calendar values consistent with the list endpoint's Pacific/Auckland comparison.
- `requiresImei` and `requiresChannel` default to `true`; `requiresDelivery` defaults to `false`.
- `models`, `channelCodes`, `sections`, and `uploads` default to empty arrays when omitted; explicit `null` is rejected. `channelCodes` must be non-empty when `requiresChannel` is true.
- Models and Channel codes are trimmed, uppercased, and deduplicated. Every model must exist in `Devices.model`; every code must exist in `Channels.code`. Invalid references reject the whole request. Event model and Channel eligibility lists are validated independently.
- `Event_Channels` and `Event_Models` link to the generated Event ID. Event dates are stored on `Events`, not on each Channel.
- Sections link to the generated Event ID; fields link to generated Section IDs; options link to generated Field IDs. Section `fields` and field `options` can be omitted or null to mean empty lists. Null array elements are rejected.
- Section title and field placeholder are optional and limited to 255 characters. Field `key` (100), `label` (255), and `type` (50) are required. Keys are unique across all fields and uploads within an Event, ignoring case. Field type is stored as supplied and must match the frontend renderer's supported types.
- Field `validation` is an optional JSON object stored in `validation_json`; this endpoint stores configuration, not customer answers. `required` defaults to false and `sortOrder` defaults to zero.
- Option `value` and `label` are required, limited to 255 characters, and option values must be unique within a field. Upload `key` (100) and `label` (255) are required. Upload rows define future form file inputs; they do not contain uploaded Claim files.
- Banner and custom Terms files are UUID-renamed. Banner is uploaded to `banners/Events/imgs/`, and only the filename is stored in `Events.banner_url`. Custom Terms is uploaded to `terms/Events/`, and its public URL is stored in `Events.terms_url`; text Terms stores `/terms`.
- Each file must fit `R2_UPLOAD_MAX_BYTES`. Existing HTTP server multipart size limits also apply.
- A unique slug without a leading route prefix is generated from the name and a UUID suffix. No Event ID, Section ID, or Field ID is required from the client.
- A database failure rolls back all inserted records and attempts to remove files uploaded by this request. Event name/date duplicates are not rejected by a business duplicate detector.

Success: `201 Created`

```json
{
  "success": true,
  "eventId": 12,
  "slugUrl": "oppo-experience-event-550e8400e29b41d4a716446655440000"
}
```

Status codes: `400` for invalid fields, JSON, references, or file validation; `401` for missing/invalid login; `403` for missing `events.create`; `415` for a non-multipart request; `503` for database, R2, or configuration failures. Application errors contain an `error` string. No Event date or status filter is applied during creation.

### List Events

```http
GET /api/events
```

Returns all Events ordered by `Events.id` descending, with no date filter, status filter, or row limit. No inputs are required. This Setup list contains only Event summary fields; it does not load related Channels, Models, dynamic form configuration, or Claims.

Requires a valid Bearer access token and the `events.view` permission assigned through the Auth database.

Success response: `200 OK`

```json
[
  {
    "id": 12,
    "name": "OPPO Experience Event",
    "bannerUrl": "https://assets.example.com/banners/Events/imgs/banner.webp",
    "startDate": "2026-11-01 00:00:00",
    "endDate": "2026-11-30 23:59:59",
    "status": "upcoming",
    "updatedAt": "2026-10-30 10:30:00"
  }
]
```

Fields come from `Events.id`, `name`, `banner_url`, `start_date`, `end_date`, and `updated_at`. Existing absolute HTTP(S) banner URLs are preserved. For relative values, the filename is extracted and joined to `R2_PUBLIC_ASSETS_URL` under `banners/Events/imgs/`; empty values return `null`.

Dates use `yyyy-MM-dd HH:mm:ss`. Activity status compares the current Pacific/Auckland time with the stored Event date values: `upcoming` before the start, `active` from start through end inclusive, and `ended` after the end. A missing start or end date returns `status: null`; nullable dates return `null`.

No Events returns `200 OK` with `[]`. Missing or invalid authentication returns `401`; missing permission returns `403`. Database or required R2 public URL configuration failures return `503` with an `error` message.

### List Promotions

```http
GET /api/promotions
```

Returns the latest 15 normal Promotions for display without query parameters. The reserved General Case Promotion (`Promotions.id = 0`) is excluded. "Latest" means the highest `Promotions.id` values, ordered descending. No date window is applied.

Data and aggregation rules:

- `promotionId`, `name`, and the stored Banner filename come from `Promotions`.
- `bannerUrl` is a complete clickable URL under `{R2_PUBLIC_ASSETS_URL}/banners/Promotions/{banner-file}`. An already absolute database URL is returned unchanged; the API does not proxy the image binary.
- `channelCategories` contains distinct `Channels.category` values joined through `Promotion_Channels.channel_code = Channels.code`. Ten Channels with the same Category therefore return that Category only once.
- `marketNames` contains distinct `Devices.market_name` values joined through `Promotion_Devices.eligible_model = Devices.model`. Empty values and `temp` are excluded after trimming and case-insensitive comparison.
- `gifts` contains objects joined through `Promotion_Gifts` and `Gifts`. Each object's `name` is the display value `Gifts.name + " " + Gifts.color`; when color is empty or equals `Empty` case-insensitively, it contains only `Gifts.name`. The object's `alias` comes from `Gifts.alias`, and `gift_comb` comes from `Promotion_Gifts.gift_comb`. Items are grouped by combination number, then sorted by name and alias. The same Gift is returned separately when it belongs to different combinations.
- Related values are returned as arrays and are empty when the Promotion has no matching rows. All relationship queries are limited to the same latest 15 Promotion IDs, and the separate queries avoid multiplication caused by joining several many-to-many relationships together.

Success response: `200 OK`

```json
[
  {
    "promotionId": 123,
    "name": "Example Promotion",
    "bannerUrl": "https://assets.example.com/banners/Promotions/banner-uuid.webp",
    "channelCategories": ["Carrier", "Retailer"],
    "marketNames": ["Find X8 Pro", "Reno14"],
    "gifts": [
      {
        "name": "OPPO Watch X2 Black",
        "alias": "WATCH X2 BLACK"
      },
      {
        "name": "Travel Bag",
        "alias": "TRAVEL BAG"
      }
    ]
  }
]
```

No matching Promotions response: `200 OK` with `[]`

Database, R2 public URL configuration, or connection failure response: `503 Service Unavailable`

### Search Promotion Banners by Device Market Name

```http
GET /api/promotions/search/banner?market_name=Find
```

Requires a valid Bearer access token and `promotions.view`. The required non-empty `market_name` query parameter is trimmed and used for a contains search against `Devices.market_name`, with case sensitivity determined by the database collation. SQL wildcard characters `%` and `_` are treated literally.

Matches follow `Devices.model = Promotion_Devices.eligible_model` and `Promotion_Devices.promotion_id = Promotions.id`. Non-empty `Promotions.banner_url` values are deduplicated and ordered by the stored value. Each result contains `banner_url` with the unmodified database value and `bannerUrl` with the full public image URL using `R2_PUBLIC_ASSETS_URL/banners/Promotions/{filename}`. Existing absolute HTTP(S) URLs are preserved. Different stored values are retained even if they resolve to the same public URL. No date, Channel, Device category, redemption status, or row-count restriction is applied. The frontend can use `bannerUrl` directly as an image source; the browser loads the image from Cloudflare R2. The API returns JSON links, not image bytes, and does not check object existence.

Success: `200 OK`

```json
[
  {
    "bannerUrl": "https://assets.example.com/banners/Promotions/550e8400e29b41d4a716446655440000.webp",
    "banner_url": "550e8400e29b41d4a716446655440000.webp"
  }
]
```

No matches return `200` with `[]`. Missing or blank input returns `400`; missing/invalid login returns `401`; missing permission returns `403`; database or configuration failures return `503` with an `error` message.

### Get Promotion Details

```http
GET /api/promotions/{promotionId}
```

Returns one Promotion and the related Channel periods and eligible Device models for the exact numeric Promotion ID. No date window is applied.

Response rules:

- `promotionId`, `description`, `slugUrl`, and `termsUrl` come from `Promotions.id`, `description`, `slug_url`, and `terms_url`.
- `slugUrl` is returned exactly as stored and does not receive a `/promotions/` prefix.
- `termsUrl` is returned exactly as stored. It may be `/terms` or the complete public R2 URL of an uploaded Terms file.
- `channels` joins `Promotion_Channels.channel_code` to `Channels.code` and returns `Channels.name`, `Promotion_Channels.start_date`, and `end_date`. `redeem_end_date` and channel code are not returned.
- `devices` joins `Promotion_Devices.eligible_model` to `Devices.model` and returns distinct `Devices.market_name` and `Promotion_Devices.eligible_model` as `marketName` and `model`.
- Device market names that are empty or equal `temp` after trimming and case-insensitive comparison are excluded.
- Dates use `yyyy-MM-dd HH:mm:ss`. Related collections are empty arrays when no rows match.

Success response: `200 OK`

```json
{
  "promotionId": 123,
  "description": "Example promotion description",
  "slugUrl": "example-promotion-a1b2c3d4",
  "termsUrl": "/terms",
  "channels": [
    {
      "name": "Example Retailer",
      "startDate": "2026-09-01 00:00:00",
      "endDate": "2026-09-30 23:59:59"
    }
  ],
  "devices": [
    {
      "marketName": "Find X8 Pro",
      "model": "CPH2659"
    }
  ]
}
```

Negative Promotion ID response: `400 Bad Request`

Unknown Promotion response: `404 Not Found`

Database, configuration, or connection failure response: `503 Service Unavailable`

### Promotion Gift Combinations

`Promotion_Gifts.gift_comb` is a positive integer, default `1`. Within a combination all Gifts apply together (AND); different combinations are alternatives (OR). `Gifts` continues to store individual items.

Recommended multipart input for `POST /api/promotions` and `PATCH /api/promotions/{promotionId}`:

```json
giftCombos = [
  {
    "gift_comb": 1,
    "gifts": [{"alias":"WATCH BLACK"},{"alias":"BUDS WHITE"}]
  },
  {
    "gift_comb": 2,
    "gifts": [{"alias":"WATCH SILVER"}]
  }
]
```

Each group requires a unique positive `gift_comb` and a non-empty `gifts` array of existing aliases. Put `gift_comb` on the outer group; child objects need only `alias`. Do not submit both `giftCombos` and the legacy `gifts` field: this returns `400`. Existing clients may continue submitting the flat `gifts` array with optional `gift_comb` (default `1`). Creation requires at least one Gift. For PATCH, omit both fields to keep all combinations, or send `giftCombos: []` to remove all of them; otherwise send the entire final combination list.

Frontend creation example (the API prefix below is the server origin, without `/api`):

```ts
const formData = new FormData();
formData.append("name", promotionName);
formData.append("description", description);
formData.append("products", JSON.stringify([{ model: "CPH2831" }]));
formData.append("channels", JSON.stringify([
  { code: "SPK", startDate: "2026-11-01", endDate: "2026-11-30" }
]));
formData.append("giftCombos", JSON.stringify([
  { gift_comb: 1, gifts: [{ alias: "WATCH BLACK" }, { alias: "BUDS WHITE" }] },
  { gift_comb: 2, gifts: [{ alias: "WATCH SILVER" }] }
]));
formData.append("banner", bannerFile);
formData.append("terms", termsFile ?? "/terms");

const response = await fetch(`${API_PREFIX}/api/promotions`, {
  method: "POST",
  headers: { Authorization: `Bearer ${accessToken}` },
  body: formData
});
const result = await response.json();
if (!response.ok) throw new Error(result.error ?? "Unable to create promotion.");
```

If `API_PREFIX` already ends with `/api`, append `/promotions` instead. Do not set the multipart Content-Type manually. `market_name` is not required in products. Supply either a `banner` file or an existing filename in the `banner_url` text field.

`GET /api/promotions`, `GET /api/promotions/{promotionId}`, and every Promotion returned by `GET /api/promotions/eligible?imei=...` include `giftCombos`:

```json
{
  "giftCombos": [
    {
      "gift_comb": 1,
      "gifts": [
        {"id":10,"name":"OPPO Watch","alias":"WATCH BLACK","color":"Black"},
        {"id":11,"name":"OPPO Buds","alias":"BUDS WHITE","color":"White"}
      ]
    },
    {
      "gift_comb": 2,
      "gifts": [
        {"id":12,"name":"OPPO Watch","alias":"WATCH SILVER","color":"Silver"}
      ]
    }
  ]
}
```

Groups are ordered by `gift_comb`; no groups returns `[]`. Existing response fields are retained, including the flat `gifts` summary in the Promotion list. Use `giftCombos` to render selectable packages. Promotion list date/row limits and eligible-Promotion filtering remain as documented for those endpoints. These additive response changes introduce no new inputs or status codes for GET requests.

`POST /api/claims` accepts `giftAliases` and checks only that each alias exists in `Gifts`; it does not require membership in the selected Promotion. `PATCH /api/claims/{claimId}` still checks Gift membership for normal Promotions, with the existing `promotionId = 0` exemption. Neither endpoint checks `gift_comb`, package completeness, or cross-package selections. Existing Claim history, Claim GET responses, exports, and confirmation emails continue to use the actual Gifts recorded in `Claim_Gifts`, not all available Promotion combinations.

Gift deletion continues to return `409` if the Gift appears in any Promotion combination or Claim. Changing combination numbers alone does not bypass Promotion duplicate detection, which compares package contents rather than the label numbers.

### Create Promotion

```http
POST /api/promotions
Content-Type: multipart/form-data
```

Creates a promotion, uploads its files to Cloudflare R2, and inserts all related database records in one MySQL transaction.

Channel, Device, Gift, and duplicate-conflict lookups are batched. When both a banner and Terms file are supplied, their R2 uploads run concurrently.

Multipart form fields:

| Field | Type | Required | Description |
| --- | --- | --- | --- |
| `name` | Text | Yes | Promotion name. |
| `description` | Text | Yes | Promotion description. |
| `products` | JSON array text | Yes | Devices selected by `model`. |
| `channels` | JSON array text | Yes | Channels selected by unique `code`; `startDate` and `endDate` use `yyyy-MM-dd` without a time component. |
| `giftCombos` | JSON array text | Conditional | Recommended Gift package structure shown above. Supply this or legacy `gifts`. |
| `gifts` | JSON array text | Conditional | Legacy existing Gifts selected by unique `alias`, with optional positive integer `gift_comb` (default `1`). |
| `banner` | File | Conditional | Non-empty image file. Required unless `banner_url` is supplied. |
| `banner_url` | Text | Conditional | Existing Banner filename returned by the banner search API. Required unless `banner` is supplied; saved directly without uploading or renaming. |
| `terms` | Text or file | Yes | Either the exact text `/terms` or one uploaded terms file, but not both. |

Example JSON value for `products`:

```json
[{"model":"CPH2831"}]
```

Example JSON value for `channels`:

```json
[
  {
    "code": "SPK",
    "startDate": "2026-09-01",
    "endDate": "2026-09-28"
  }
]
```

Example JSON value for `gifts`:

```json
[{"alias":"ENCO BUDS3PRO WHITE"}]
```

Storage and database behavior:

- The banner is renamed to a UUID while retaining a safe extension.
- The preceding upload rule applies only to a `banner` file. Alternatively send `banner_url` as text to reuse an existing filename without any R2 upload or rename. Never submit both. A filename is trimmed, must contain 1–255 characters, and must not contain a URL, directory path, or control characters. Existing object presence is not checked; an invalid filename may lead to a broken preview. Banner input validation failures return `400`.
- The banner is uploaded to `banners/Promotions/{uuid}.{extension}`.
- `Promotions.banner_url` stores the renamed banner file name, not the full URL.
- A terms file is renamed to a UUID and uploaded to `terms/Promotions/{uuid}.{extension}`.
- For a terms file, `Promotions.terms_url` stores its public R2 URL.
- For text terms, `Promotions.terms_url` stores `/terms`.
- `Promotions.slug_url` is generated from the promotion name as `{name-slug}-{unique-suffix}` and checked against existing promotion slugs before insertion. The stored value does not include a `/promotions/` prefix.
- The backend stores `startDate` as `start_date` at `00:00:00` and `endDate` as `end_date` at `23:59:59`.
- `redeem_end_date` is exactly 14 calendar days after `end_date` and retains `23:59:59` (for example, an `endDate` of `2026-08-31` produces `2026-09-14 23:59:59`).
- The backend resolves the effective models, channels, channel periods, and gift IDs before inserting the promotion. It runs the reusable conflict detector against existing promotions, then inserts `Promotions` first and uses its generated ID for the related rows.
- A channel must exist by its unique `code`.
- A product is matched only by its unique `model`. The Devices table must contain that model with at least one submitted, valid channel code. Otherwise the model is skipped and is not inserted into `Promotion_Devices.eligible_model`.
- A valid submitted channel is inserted into `Promotion_Channels` only when at least one accepted device model is associated with that channel in the Devices table.
- Gifts are matched only by unique `alias`; an unknown alias rejects the request with `400 Bad Request`.
- A conflict exists when an existing promotion has exactly the same effective model set, channel-code set, and Gift combination structure, and at least one matching channel period overlaps inclusively. Combination numbers are labels: renumbering identical packages does not bypass conflict detection. Periods overlap when `newStart <= existingEnd` and `newEnd >= existingStart`. An end date followed by the next calendar day's start date is allowed; using the same calendar date is an overlap.
- Valid related rows are inserted into `Promotion_Devices`, `Promotion_Channels`, and `Promotion_Gifts`.
- If database work fails, the transaction is rolled back and files uploaded by the request are removed from R2.

Success response: `201 Created`

```json
{
  "id": 123,
  "name": "OPPO Buds3 Pro for A6 5G Spark Only",
  "slugUrl": "oppo-buds3-pro-for-a6-5g-spark-only-a1b2c3d4",
  "termsUrl": "/terms",
  "bannerFileName": "e42f7f58dd3f4de1b06573bd7b8dbb20.webp",
  "productCount": 1,
  "skippedProductCount": 0,
  "channelCount": 1,
  "skippedChannelCount": 0,
  "giftCount": 1
}
```

The success counts report inserted and skipped products/channels. A promotion can be created with zero related device or channel rows if none of the submitted products or channels match their source tables.

Validation failure response: `400 Bad Request`

Duplicate or overlapping promotion response: `409 Conflict`

```json
{
  "error": "A promotion with the same models, channels, and gifts has an overlapping channel period.",
  "existingPromotion": {
    "id": 122,
    "name": "Existing promotion",
    "slugUrl": "existing-promotion-a1b2c3d4"
  },
  "overlappingChannelCodes": ["SPK"]
}
```

Non-multipart request response: `415 Unsupported Media Type`

Database or R2 failure response: `503 Service Unavailable`

### Update Promotion

```http
PATCH /api/promotions/{promotionId}
Content-Type: multipart/form-data
```

Partially updates one existing Promotion. The positive integer `promotionId` identifies `Promotions.id`. Every form field is optional, but the request must contain at least one effective change. The endpoint requires a valid Bearer access token and the `promotions.edit` permission.

Multipart form fields:

| Field | Type | Required | Description |
| --- | --- | --- | --- |
| `name` | Text | No | Replaces `Promotions.name`. An empty supplied value is rejected. The existing `slug_url` is preserved. |
| `description` | Text | No | Replaces `Promotions.description`. An empty supplied value is rejected. |
| `products` | JSON array text | No | Final complete Device model list. Omission keeps the current list; `[]` removes every model. |
| `channels` | JSON array text | No | Final complete Channel and period list. Omission keeps the current list; `[]` removes every Channel period. |
| `gifts` | JSON array text | No | Final complete Gift alias and `gift_comb` list. Omission preserves all current combinations; `[]` removes every Gift. |
| `giftCombos` | JSON array text | No | Recommended final complete package list. Mutually exclusive with `gifts`; `[]` removes all packages. |
| `banner` | File | No | Replaces the banner with a non-empty image. The new file is UUID-renamed and uploaded to `banners/Promotions/`. |
| `banner_url` | Text | No | Replaces the Banner database value with an existing filename without R2 upload or rename. Mutually exclusive with `banner`; filename validation matches creation. |
| `termsAction` | Text | No | `keep` (default), `upload`, or `delete`. |
| `terms` | File | Conditional | Required only when `termsAction=upload`; rejected for `keep` or `delete`. |

Array examples:

```json
products = [{"model":"CPH2831"},{"model":"CPH2717"}]
```

```json
channels = [
  {"code":"SPK","startDate":"2026-11-01","endDate":"2026-11-30"},
  {"code":"NLG","startDate":"2026-12-01","endDate":"2026-12-31"}
]
```

```json
gifts = [{"alias":"WATCH BLACK","gift_comb":1},{"alias":"ENCO AIR4 WHITE","gift_comb":1}]
```

For both `POST /api/promotions` and `PATCH /api/promotions/{promotionId}`, submit multiple Gift combinations in the existing `gifts` multipart JSON array:

```json
[
  { "alias": "WATCH BLACK", "gift_comb": 1 },
  { "alias": "BUDS WHITE", "gift_comb": 1 },
  { "alias": "WATCH SILVER", "gift_comb": 2 },
  { "alias": "BUDS WHITE", "gift_comb": 2 }
]
```

Gifts with the same `gift_comb` are an AND package; packages are OR alternatives. Numbers start at `1` and are scoped to one Promotion. Omitted `gift_comb` defaults to `1` for legacy flat inputs. Zero, negative, null, fractional, or nonnumeric values are rejected with `400`. Duplicate `(gift_comb, gift_id)` entries are merged, while the same Gift can appear in different combinations. `giftCount` continues to count distinct Gift IDs across all combinations. The database must allow repeated `(promotion_id, gift_id)` across combinations; use a unique index on `(promotion_id, gift_comb, gift_id)` instead of a two-column uniqueness rule if one exists. Claim creation and Claim Gift edits do not validate combinations.

Relationship replacement rules:

- An omitted array leaves that relationship unchanged.
- A supplied array is the final desired state, not an add-only list.
- A supplied empty array removes every corresponding relationship.
- When either `products` or `channels` is supplied, the endpoint recalculates both effective Device and Channel relationships so that only model/channel combinations found in `Devices` are stored.
- Unknown Channel codes and models that do not match a submitted Channel are skipped and reported in the success counts.
- Every submitted Gift alias must exist; an unknown alias rejects the request with `400 Bad Request`.
- Channel `startDate` is stored at `00:00:00`, `endDate` at `23:59:59`, and `redeem_end_date` at `23:59:59` exactly 14 calendar days after `endDate`.
- Duplicate and overlapping Promotion detection uses the final model, Channel, period, and Gift sets and excludes the Promotion currently being edited.

Terms behavior:

- `keep` or omitted: keeps the existing Terms value and file.
- `upload`: requires a `terms` file, UUID-renames it, uploads it to `terms/Promotions/`, and replaces `Promotions.terms_url`.
- `delete`: sets `Promotions.terms_url` to `/terms` and removes the previous custom Terms object from R2 after the database transaction commits.

File replacement behavior:

- New files are uploaded before the database update.
- A database failure rolls back all database changes and removes newly uploaded files.
- Old custom Terms objects are deleted only after the database transaction succeeds. Old Banner objects are retained because multiple Promotions can share them.
- Omitting both `banner` and `banner_url` keeps the current banner. A supplied blank or invalid `banner_url`, or sending both inputs, returns `400`.

To reuse a Banner found by `GET /api/promotions/search/banner?market_name=...`, send the returned `banner_url` filename as text (not the full `bannerUrl` preview link):

```ts
formData.append("banner_url", selectedBanner.banner_url);
// Do not append a banner file in this case.
```

To upload a new Banner instead:

```ts
formData.append("banner", bannerFile);
// Do not append banner_url in this case.
```

Both forms apply to `POST /api/promotions` and `PATCH /api/promotions/{promotionId}`. The route, authentication requirements, other form fields, and response shapes are unchanged. `bannerFileName` in the creation response is the saved filename for either source. Shared existing files are never included in failed-request R2 cleanup.

Success response: `200 OK`

```json
{
  "success": true,
  "promotionId": 249,
  "updatedFields": ["name", "banner", "terms", "products", "channels", "gifts"],
  "productCount": 2,
  "skippedProductCount": 0,
  "channelCount": 2,
  "skippedChannelCount": 0,
  "giftCount": 2
}
```

- Invalid ID, empty update, malformed JSON, invalid date, invalid file, or invalid relationship: `400 Bad Request`
- Promotion not found: `404 Not Found`
- Final relationship sets conflict with an overlapping existing Promotion: `409 Conflict`
- Non-multipart request: `415 Unsupported Media Type`
- Database or R2 failure: `503 Service Unavailable`

### Manually Send Claim Confirmation Email

```http
POST /api/claims/{claimId}/confirmation-email
Content-Type: application/json
```

Requires a valid Bearer access token and `claims.edit`. The route identifies an existing `Claims.id`; no new Claim ID or Claim is created. This endpoint sends immediately using the same text and HTML confirmation template used after Claim creation.

All request fields are required:

```json
{
  "name": "Chris Example",
  "email": "customer@example.com",
  "gift": "OPPO Watch Black",
  "address": "1 Example Street, Newmarket, Auckland 1023"
}
```

`name` is the customer's full display name, `gift` is the gift display text (multiple gifts can be combined into one string), and `address` is the complete delivery address. Text is trimmed and validated using the shared printable ASCII rules. Email format is validated. These values populate the email only and do not update Customer, Gift, or address records. No status or date filter is applied to the Claim lookup. An email can be resent even if its previous `email_status` was `1`.

After SMTP submission succeeds, `Claims.email_status` is set to `1` and `Claims.updated_at` is updated. A failed manual attempt does not clear a previously recorded email status. SMTP acceptance does not guarantee inbox delivery.

Success: `200 OK`

```json
{
  "success": true,
  "claimId": "OPNZPROCLM-260903-4EUZB66Y",
  "emailStatus": 1
}
```

- Invalid or missing input: `400 Bad Request` with `{ "success": false, "error": "..." }`.
- Missing or invalid login: `401 Unauthorized`.
- Missing `claims.edit`: `403 Forbidden`.
- Claim not found: `404 Not Found` with `{ "success": false, "error": "Claim was not found." }`.
- Database, email configuration, SMTP, or status-recording failure: `503 Service Unavailable` with `{ "success": false, "error": "..." }`. If SMTP succeeds but recording the status fails, the email may already have been sent.

### Get Claims

```http
GET /api/claims
```

Returns the union of (1) Claims created from the start of the previous New Zealand calendar week through the current request time and (2) all Claims whose current `Claims.status` equals `0` or `1`, regardless of creation date. For example, a request made on Wednesday returns the complete previous Monday-to-Sunday period, the current Monday through Wednesday up to the request time, and any older status-0 or status-1 Claims. A Claim matching both rules is returned only once. Results are ordered by `Claims.created_at` descending and then Claim ID descending.

Rules:

- `claimId` comes from `Claims.id`.
- `promotionId` comes from `Claims.promotion_id`.
- `imei` comes from `Claims.imei`.
- `fullName` combines `Customers.first_name` and `Customers.last_name` with one space.
- `email` comes from `Customers.email`.
- `status` and `createdAt` come from `Claims.status` and `Claims.created_at`.
- `gifts` contains distinct values from Gifts linked through `Claim_Gifts`. Each value is `Gifts.name + space + Gifts.color`; when `color` is empty or equals `Empty` (case-insensitive), only `Gifts.name` is returned. Multiple Gifts do not duplicate the Claim row.
- `createdAt` is formatted as `yyyy-MM-dd HH:mm:ss`. Historical rows whose `Claims.created_at` is database `NULL` return `createdAt: null` instead of failing the request.
- Week boundaries are calculated in the `Pacific/Auckland` time zone and converted to UTC for comparison with `Claims.created_at`. The date boundary does not apply to status-0 or status-1 Claims.
- The endpoint has no pagination input or 50-row limit; it returns every Claim in this date range.

Success response: `200 OK`

```json
[
  {
    "claimId": "OPNZPROCLM-260903-4EUZB66Y",
    "promotionId": 249,
    "imei": "490154203237518",
    "fullName": "Chris Example",
    "email": "customer@example.com",
    "status": 0,
    "gifts": [
      "OPPO Gift Black"
    ],
    "createdAt": "2026-09-03 10:30:00"
  }
]
```

When no Claims exist, the endpoint returns `200 OK` with an empty array.

Database or configuration failure response: `503 Service Unavailable`

### Search Claims by Claim ID

```http
GET /api/claims/search?claim_id={claimId}
```

Performs a case-insensitive contains search against `Claims.id` without applying the previous-week/current-week date restriction used by `GET /api/claims`.

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `claim_id` | Yes | Full or partial Claim ID. `%`, `_`, and the escape character are treated as literal search text. |

The response shape, Gift formatting, deduplication, and ordering are the same as `GET /api/claims`. Results are ordered by `Claims.created_at` descending and then Claim ID descending.

Success response: `200 OK`

```json
[
  {
    "claimId": "OPNZPROCLM-260831-KICYCCH1",
    "promotionId": 249,
    "imei": "868874080676538",
    "fullName": "Chris Example",
    "email": "customer@example.com",
    "status": 2,
    "gifts": [
      "OPPO Gift Black"
    ],
    "createdAt": "2026-08-30 23:32:57"
  }
]
```

No matches response: `200 OK` with an empty array.

Missing or empty `claim_id` response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Search Claims by IMEI

```http
GET /api/claims/search/imei?imei={imei}
```

Performs a contains search against `Claims.imei` without a date restriction. The response shape, Gift formatting, deduplication, and ordering are the same as `GET /api/claims`.

The required `imei` parameter may contain a full or partial IMEI. `%`, `_`, and the escape character are treated as literal search text.

Success response: `200 OK`; no matches return an empty array.

Missing or empty `imei` response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Search Claims by Customer Email

```http
GET /api/claims/search/email?email={email}
```

Performs a contains search against `Customers.email`, joined through `Claims.customer_id = Customers.id`, without a date restriction. The response shape, Gift formatting, deduplication, and ordering are the same as `GET /api/claims`.

The required `email` parameter may contain a full or partial customer email. `%`, `_`, and the escape character are treated as literal search text.

Success response: `200 OK`; no matches return an empty array.

Missing or empty `email` response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Search Claims by Delivery Reference

```http
GET /api/claims/search/reference?reference={reference}
```

Performs a contains search against `Deliveries.reference`, matched through `Deliveries.claim_id = Claims.id`, without a date or Claim-status restriction. Any matching Delivery reference qualifies its Claim; multiple matching Delivery rows do not duplicate the Claim. The required `reference` parameter accepts full or partial text, with `%`, `_`, and the escape character treated literally.

The response is the same Claim array as the Claim ID, IMEI, and Email searches: `claimId`, `promotionId`, `imei`, `fullName`, `email`, `status`, `gifts`, and `createdAt`. Gift display names are deduplicated, and results are ordered by `Claims.created_at` descending and Claim ID descending. A database `NULL` creation date returns `createdAt: null`.

Success response: `200 OK`; no matches return `[]`.

Missing or empty `reference` response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Get Claim Details

```http
GET /api/claims/view/{claimId}
```

Returns exactly one Claim matched by `Claims.id`.

Response rules:

- `claimId` comes from `Claims.id`.
- `marketName` comes from `Devices.market_name`, matched by `Claims.imei = Devices.imei`. If no matching Device exists or its market name is `NULL`, the value is `null`; the Claim is still returned.
- `email` and `contact` come from the related `Customers` row.
- `emailStatus` comes from `Claims.email_status` and is returned as a number; a database `NULL` returns `null`.
- `street`, `suburb`, `city`, `postcode`, and `instructions` come from the latest current `Deliver_Addresses` row. Missing or database `NULL` values are returned as empty strings. `fullAddress` is also retained as the combined display value.
- `giftAliases` contains every related `Gifts.alias` found through `Claim_Gifts`; no Gift returns an empty array.
- `receiptUrl` and `imeiCopyUrl` use the filenames from `Claims.receipt_url` and `Claims.screenshot_url`. The backend obtains `Claims.promotion_id` and searches Cloudflare R2 with the prefix `claims/promotions/{promotionId}/{partial-file-name}`. A unique match is returned with its complete UUID filename and extension. Both lookups run concurrently.
- `receiptSha256` and `imeiCopySha256` are lowercase SHA-256 hashes calculated from the resolved R2 object contents. They are `null` for legacy absolute URLs, unresolved or ambiguous object prefixes, or an R2 read failure.
- If an older database value contains folders, only its final filename is used for the new Promotion-ID folder lookup. Legacy absolute URLs are returned unchanged. If a prefix finds no object, finds multiple objects, or the R2 lookup fails, the API uses the unresolved Promotion-ID path and logs a warning instead of selecting an uncertain file.
- `Claims.status` is used internally but is not returned. When it equals `1`, `reference` contains the latest related `Deliveries.reference` and `trackLink` is `null`.
- When the internal status equals `2`, `reference` contains the latest related `Deliveries.reference` and `trackLink` contains the latest `Track_Trace.track_link` for the current delivery address.
- For all other internal statuses, `reference` and `trackLink` are `null`.
- The API returns public file URLs, not image binary data.

Success response: `200 OK`

```json
{
  "claimId": "OPNZPROCLM-260903-4EUZB66Y",
  "promotionName": "Example Promotion",
  "marketName": "Example Device",
  "email": "customer@example.com",
  "contact": "0211234567",
  "street": "1 Example Street",
  "suburb": "Newmarket",
  "city": "Auckland",
  "postcode": "1023",
  "instructions": "Leave at reception",
  "fullAddress": "1 Example Street, Newmarket, Auckland, 1023",
  "giftAliases": ["ENCO BUDS3PRO WHITE"],
  "receiptUrl": "https://assets.example.com/claims/promotions/123/receipt-uuid.jpg",
  "receiptSha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
  "emailStatus": 1,
  "imeiCopyUrl": "https://assets.example.com/claims/promotions/123/imei-copy-uuid.png",
  "imeiCopySha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
  "reference": "DELIVERY-REFERENCE-123",
  "trackLink": "https://tracking.example.com/example-reference"
}
```

Unknown Claim response: `404 Not Found`

Invalid Claim ID response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Get Claim Fulfilment Rows

```http
GET /api/claims/fulfilment/{claimId}
```

For one or more Claim IDs in a single request, use:

```http
GET /api/claims/fulfilment?claimIds={claimId1}&claimIds={claimId2}
```

The `claimIds` parameter may be supplied once or repeated, and comma-separated IDs are also accepted. Duplicate IDs are removed case-insensitively. This exact-ID lookup does not impose a 50-item application limit. The original path route remains available for one exact `Claims.id`.

The endpoint joins `Claims`, `Customers`, `Claim_Gifts`, `Gifts`, and `Deliver_Addresses`. The response is always one flat array with one row per related Claim Gift/SKU. Therefore, two requested Claims with two Gifts each may return four rows. Claim, customer, and delivery values repeat for each Gift. Unknown IDs and Claims without a related Gift are omitted from the batch response; if none match, it returns `200 OK` with `[]`.

The latest delivery address is selected by preferring `is_current = 1` and then the highest `Deliver_Addresses.id`. Missing nullable address values and instructions are returned as empty strings.

Response field rules:

- Direct database values retain their database column names except that `Claims.id` is returned as `claimId`. The remaining direct names are `alias`, `street`, `suburb`, `city`, `postcode`, `contact`, `email`, and `instructions`. IMEI and Promotion ID are not returned.
- `clientOrderNumber`, `consigneePoNumber`, and `shippingAddressLine3` are generated empty strings.
- `lineId` is the generated constant `GWP`; `qty` is the generated constant integer `1`.
- `fullName` is generated by combining `Customers.first_name` and `last_name`.
- `alias` comes from `Gifts.alias` through `Claim_Gifts`.

Success response: `200 OK`

```json
[
  {
    "claimId": "OPNZPROCLM-260903-QZ9RHCVK",
    "clientOrderNumber": "",
    "consigneePoNumber": "",
    "lineId": "GWP",
    "alias": "WATCH X2 BLACK",
    "qty": 1,
    "fullName": "Example Customer",
    "street": "1 Example Street",
    "suburb": "Newmarket",
    "shippingAddressLine3": "",
    "city": "Auckland",
    "postcode": "1023",
    "contact": "0211234567",
    "email": "customer@example.com",
    "instructions": "Leave at reception"
  }
]
```

The single-ID path returns `404 Not Found` for an unknown Claim or a Claim without a related Gift.

Missing or empty IDs response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Update Claim

```http
PATCH /api/claims/{claimId}
Content-Type: multipart/form-data
```

Partially updates one Claim and its related Customer, current delivery address, Gifts, and R2 assets. Only submitted fields are changed.

Multipart form fields:

| Field | Type | Required | Description |
| --- | --- | --- | --- |
| `email` | Text | No | Replaces the related `Customers.email`; normalized and validated like Claim creation. |
| `contact` | Text | No | Replaces `Customers.contact`; whitespace is removed and the result must contain digits only. |
| `street` | Text | No | Replaces the current delivery address street. |
| `suburb` | Text | No | Replaces the current delivery address suburb. |
| `city` | Text | No | Replaces the current delivery address city. |
| `postcode` | Text | No | Replaces the current delivery postcode and must contain exactly four digits. |
| `instructions` | Text | No | Replaces delivery instructions. An explicitly submitted empty value is stored as `""`; omission leaves the existing value unchanged. |
| `giftAliases` | JSON array text | No | Replaces all existing `Claim_Gifts`. When supplied, the array must contain at least one unique Gift alias. |
| `receipt` | File | No | Replaces the existing Receipt with a UUID-named JPG, JPEG, PNG, or PDF file up to 5 MB. |
| `imeiCopy` | File | No | Replaces the existing IMEI-copy image stored through `Claims.screenshot_url`; accepts JPG, JPEG, PNG, or PDF up to 5 MB. |

At least one field or replacement file must be supplied. Gift aliases are resolved to real `Gifts.id` values. For Claims with `promotion_id > 0`, each supplied Gift must belong to that Promotion. The endpoint does not validate `gift_comb`, package completeness, or cross-package selections. For the General Case with `promotion_id = 0`, Promotion-Gift membership is not checked.

Replacement files are uploaded to `claims/promotions/{promotionId}/{uuid}.{extension}`. The database continues to store only the UUID filename and extension. Database changes are transactional. A newly uploaded file is removed if the database update fails; after a successful commit, the old corresponding R2 file is deleted. Omitting a file keeps the existing file unchanged.

The endpoint does not change the Claim ID, Promotion ID, IMEI, purchase date, Claim status, email status, customer name, or Device row.

Success response: `200 OK`

```json
{
  "success": true,
  "claimId": "OPNZPROCLM-260903-4EUZB66Y"
}
```

Invalid fields, files, Gifts, or an empty update response: `400 Bad Request`

Unknown Claim response: `404 Not Found`

Wrong content type response: `415 Unsupported Media Type`

Database, configuration, or R2 failure response: `503 Service Unavailable`

### Delete Claim

```http
DELETE /api/claims/{claimId}
```

Deletes one Claim and its directly related records in a single MySQL transaction.

Deletion order and rules:

1. Lock the matching `Claims` row and read its `customer_id`.
2. Delete all matching `Claim_Gifts` rows by `claim_id`.
3. Delete all matching `Deliver_Addresses` rows by `claim_id`.
4. Delete the matching `Claims` row by ID.
5. Delete the corresponding `Customers` row only when no other Claim still references that Customer.

The endpoint does not delete or update the matching `Devices` row or IMEI. If any database deletion fails, the transaction rolls back all database deletions. After the database transaction commits, Receipt and Screenshot are deleted concurrently from Cloudflare R2 using `claims/promotions/{promotionId}/{stored-file-name}` prefix matching.

MySQL and Cloudflare R2 cannot participate in one shared transaction. If R2 cleanup fails or a stored partial filename does not resolve uniquely, the committed database deletion remains successful, the failed object is not guessed or deleted, and the response reports the cleanup result.

Success response: `200 OK`

```json
{
  "success": true,
  "claimId": "OPNZPROCLM-260903-4EUZB66Y",
  "assetsCleanupSucceeded": true
}
```

Database row counts and the R2 deletion count are written to the backend log and are not exposed in the API response. `success` means the database deletion committed. `assetsCleanupSucceeded` is `true` only when both R2 files were deleted.

Unknown Claim response: `404 Not Found`

Invalid Claim ID response: `400 Bad Request`

Database constraint or connection failure response: `503 Service Unavailable`

### Create Claim

```http
POST /api/claims
Content-Type: multipart/form-data
```

Creates a customer and claim, records its gifts and delivery address, uploads the receipt and screenshot to Cloudflare R2, marks the Device as redeemed, and queues the claim confirmation email for background delivery.

The receipt and screenshot are uploaded concurrently. Reference checks are batched before the short database write transaction to reduce request latency and lock time.

Multipart form fields:

| Field | Type | Required | Description |
| --- | --- | --- | --- |
| `promotionId` | Integer | Yes | ID of the selected existing Promotion. `0` is the reserved General Case Promotion ID. Negative values are rejected. |
| `imei` | Text | Yes | An exact 15-digit Device IMEI. |
| `purchaseDate` | Text | Yes | Purchase date in `yyyy-MM-dd` format. |
| `firstName` | Text | Yes | Customer first name. |
| `lastName` | Text | Yes | Customer last name. |
| `email` | Text | Yes | Customer email address. |
| `contact` | Text | Yes | Customer contact number. |
| `street` | Text | Yes | Delivery street. |
| `suburb` | Text | Yes | Delivery suburb. |
| `city` | Text | Yes | Delivery city. |
| `postcode` | Text | Yes | Delivery postcode. |
| `instructions` | Text | No | Optional delivery instructions. If omitted, empty, or whitespace-only, the backend stores an empty string (`""`), not `NULL`. |
| `giftAliases` | JSON array text | Yes | One or more unique Gift aliases selected from the Promotion. |
| `receipt` | File | Yes | JPG, JPEG, PNG, or PDF file up to 5 MB. |
| `screenshot` | File | Yes | JPG, JPEG, PNG, or PDF file up to 5 MB. |

Example `giftAliases` value:

```json
["ENCO BUDS3PRO WHITE"]
```

Validation and persistence rules:

- All submitted text is trimmed before validation and storage, so stored values do not end with spaces.
- Text fields accept printable ASCII English letters, digits, spaces, and symbols only.
- `firstName`, `lastName`, `street`, `suburb`, and `city` are normalized to title case for every space-separated word; repeated spaces are collapsed.
- `email` is trimmed, converted to lowercase, and validated as an email address.
- All whitespace is removed from `contact`, which must then contain digits only.
- `postcode` must contain exactly four digits; a leading zero is retained.
- The Promotion must exist, including the reserved `Promotions.id = 0` row when `promotionId` is `0`.
- The IMEI must contain exactly 15 digits and exist in `Devices`. Its existing `redemption_status` value is not used to reject the Claim.
- Device model, channel, and `purchaseDate` are not used to determine Claim eligibility. `purchaseDate` is validated only as `yyyy-MM-dd` and stored in `Claims.purchase_date`.
- Every Gift alias is resolved to a real `Gifts.id`; unknown aliases return `400`. Any existing Gift may be recorded in `Claim_Gifts`, regardless of `promotionId`. This creation endpoint does not query `Promotion_Gifts` or validate Gift membership, `gift_comb`, package completeness, or cross-package selections. The selected Promotion itself must still exist.
- A new `Customers` row is inserted first and its generated ID is stored in `Claims.customer_id`.
- The Claim ID format is `OPNZPROCLM-yyMMdd-XXXXXXXX`, using the current `Pacific/Auckland` date. The final eight characters are cryptographically generated uppercase letters or digits, and the generated ID is checked against `Claims.id` before use.
- Receipt and screenshot files are independently renamed to UUID filenames while retaining their validated extensions. The backend validates both the extension and the file signature, rejects files larger than 5 MB, and uploads both files concurrently.
- Both files are uploaded under `claims/promotions/{promotionId}/{uuid}.{extension}`.
- `Claims.receipt_url` and `Claims.screenshot_url` store only `{uuid}.{extension}`. The public domain, `claims/promotions/` prefix, and Promotion ID folder are not stored in these columns.
- `Claims.status` and `Claims.email_status` initially use `0`.
- Selected Gifts are inserted into `Claim_Gifts`, and the delivery address is inserted into the existing `Deliver_Addresses` table with `is_current = 1`.
- Before the Claim transaction commits, the matching Device is always updated to `redemption_status = 1`, regardless of its previous value.
- If any database operation fails, the transaction is rolled back and files uploaded by the request are removed from R2.
- After the Claim transaction commits, the backend queues the confirmation email and returns without waiting for SMTP. A background service sends the email to `Customers.email`; the message contains the customer name, Claim ID, selected Gift names and colors, and delivery address.
- A successful email changes `Claims.email_status` to `1`. A failed email leaves it at `0`, logs the failure, and attempts to notify `EMAIL_ADMIN`.
- SMTP failure does not roll back an already committed Claim and does not make the frontend retry the full Claim creation request.

Success response: `201 Created`

```json
{
  "id": "OPNZPROCLM-260827-4EUZB66Y",
  "promotionId": 123,
  "customerId": 456,
  "imei": "490154203237518",
  "giftIds": [12],
  "receiptUrl": "uuid.pdf",
  "screenshotUrl": "uuid.png",
  "emailQueued": true
}
```

`emailQueued` reports whether the committed Claim was accepted by the in-process email queue; it does not mean SMTP delivery has already completed. `Claims.email_status` remains `0` while queued or after a failed send and changes to `1` only after successful delivery.

Validation failure response: `400 Bad Request`

Non-multipart request response: `415 Unsupported Media Type`

Database or R2 failure response: `503 Service Unavailable`

### Import Devices

```http
POST /api/devices/import
Content-Type: application/json
```

Accepts Device data already extracted from a file by the frontend. The backend does not receive, identify, open, or parse the original Excel file. The `devices` array must contain between 1 and 100,000 items.

Request body:

```json
{
  "devices": [
    {
      "imei": "861234567890123",
      "model": "CPH0000",
      "marketName": "OPPO Example Device",
      "color": "Black",
      "category": 11
    }
  ]
}
```

Input and database mappings:

| JSON field | Devices column | Rule |
| --- | --- | --- |
| `marketName` | `market_name` | Required, maximum 45 characters. A leading `OPPO ` is removed case-insensitively and surrounding whitespace is trimmed. |
| `imei` | `imei` | Required; must start with `86` and contain exactly 15 digits. |
| `model` | `model` | Required; maximum 7 characters. |
| `color` | `color` | Required; maximum 45 characters. |
| `category` | `category` | Optional integer from -128 to 127. When supplied, its value is inserted. When omitted or `null`, the column is excluded from that row's INSERT and the database default is used. |

The backend validates every item even when the frontend has already validated it. It deduplicates IMEIs in memory, checks existing IMEIs in database batches, separates rows with and without `category`, and inserts new Devices in batches of 500 inside one database transaction. Existing IMEIs and repeated IMEIs later in the same request are skipped and never overwrite existing Device data. Invalid items are skipped while valid items continue to import. At most the first 100 item errors are returned. Imported rows receive `redemption_status = 0`; other Device columns not listed above use their database defaults.

Success response: `200 OK`

```json
{
  "itemsReceived": 10000,
  "validUniqueItems": 9980,
  "insertedItems": 9500,
  "existingItems": 480,
  "duplicateItemsInRequest": 10,
  "invalidItems": 10,
  "errors": [
    {
      "index": 25,
      "imei": "12345",
      "message": "IMEI must start with 86 and contain exactly 15 digits."
    }
  ],
  "errorsTruncated": false
}
```

Missing or empty `devices`, too many items, or an otherwise invalid request response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Search Device Records by IMEI

```http
GET /api/devices/search/imei?imei={imei1}&imei={imei2}
```

Performs exact matches against `Devices.imei`. At least one `imei` is required and every value must contain exactly 15 digits. Supply multiple values by repeating the query parameter. Duplicate search values are ignored.

### Search Device Records by Model

```http
GET /api/devices/search/model?model={model1}&model={model2}
```

Performs case-insensitive contains searches against `Devices.model`. Supply multiple values by repeating `model`. Each value may be supplied as `CPH1234`, `cph1234`, or digits such as `1234`. The backend trims it, converts it to uppercase, and adds the `CPH` prefix when only digits are supplied. Partial values are supported, so `123` searches for models containing `CPH123`. Other formats return `400 Bad Request`, duplicate normalized values are ignored, and `%`, `_`, and the escape character are treated as literal search text.

### Search Device Records by Market Name

```http
GET /api/devices/search/market-name?market_name={name1}&market_name={name2}
```

Performs a case-insensitive contains search against `Devices.market_name`. A Device matches when its market name contains any supplied value. Supply multiple values by repeating `market_name`. Values are trimmed and deduplicated case-insensitively. `%`, `_`, and the escape character are treated as literal search text.

Each endpoint accepts at most 100 unique search values. The recommended frontend input is a textarea with one value per line. The frontend should split and trim the lines, then append each value using the same query parameter name. For example, two IMEIs become `?imei=861111111111111&imei=862222222222222`. For compatibility, the backend also splits CR/LF characters contained inside a single decoded query value, but repeated parameters are the preferred wire format.

All three Device record search endpoints use the same response shape. `total` is the complete number of Device rows matching any supplied value, while `items` contains at most the latest 30 rows ordered by `Devices.created_at` descending and then IMEI. A Device matching more than one search value is counted and returned once. Each item includes `Devices.category`. `Devices.channel_code` is used internally to left join `Channels.code`; `channelName` is returned and channel code is not exposed. A Device with no matching Channel is still returned with `channelName: null`. `createdAt` and `updatedAt` use `yyyy-MM-dd HH:mm:ss`; nullable database values return `null`.

Success response: `200 OK`

```json
{
  "total": 42,
  "items": [
    {
      "imei": "861234567890123",
      "model": "CPH1234",
      "category": 11,
      "marketName": "Example Device",
      "color": "Black",
      "channelName": "Example Retailer",
      "redemptionStatus": 0,
      "createdAt": "2026-09-22 09:30:00",
      "updatedAt": "2026-09-22 09:40:00"
    }
  ]
}
```

Missing or invalid query parameter response: `400 Bad Request`

Database or configuration failure response: `503 Service Unavailable`

### Update Device by IMEI

```http
PATCH /api/devices/{imei}
Content-Type: application/json
```

Updates exactly one Device selected by its 15-digit `Devices.imei`. The request may include `category`, `channelCode`, or both. Only fields with non-null values are updated; omitted fields and fields explicitly set to `null` remain unchanged. At least one field must be supplied with a non-null value. This endpoint cannot change `Devices.redemption_status`.

Request body example:

```json
{
  "category": 11,
  "channelCode": "HVNM"
}
```

Rules:

- `category` must be an integer from `-128` through `127`.
- `channelCode` is trimmed, converted to uppercase, limited to four characters, and must exactly match an existing `Channels.code`.
- `Devices.updated_at` is set to the current database timestamp after an update.
- The validation, Channel lookup, and Device update run in one database transaction.

Success response: `200 OK`

```json
{
  "success": true,
  "imei": "861234567890123",
  "updatedFields": [
    "category",
    "channelCode"
  ]
}
```

Missing update values, invalid values, or unknown Channel code response: `400 Bad Request`

Unknown IMEI response: `404 Not Found`

Database or configuration failure response: `503 Service Unavailable`

### Search Device Models

```http
GET /api/devices/search?market_name={market_name}
```

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `market_name` | Yes | Performs a contains search against `Devices.market_name`. |

Additional filters:

- `category` must be exactly `11`.
- `redemption_status` must be `0`.
- The related `Channels.category` must be `Retailer` or `Carrier` (case-insensitive).
- No Channel codes are excluded individually.
- Devices are joined to `Channels` by `Devices.channel_code = Channels.code`.
- Duplicate Device results are merged by `market_name + model`.
- Each Device result contains all distinct matching Channel names and codes.

Example request:

```http
GET /api/devices/search?market_name=Tem
```

Success response: `200 OK`

```json
[
  {
    "market_name": "Temp",
    "model": "CPH2689",
    "channels": [
      {
        "channel_name": "Example Retailer",
        "channel_code": "EX01"
      }
    ]
  }
]
```

Missing or empty parameter response: `400 Bad Request`

Database failure response: `503 Service Unavailable`

### Search Gifts

```http
GET /api/gifts/search?keyword={keyword}
```

Backward-compatible name-only form:

```http
GET /api/gifts/search?name={name}
```

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `keyword` | Conditional | Performs a contains search against both `Gifts.name` and `Gifts.alias`. |
| `name` | Conditional | Preserved for backward compatibility and performs a contains search against only `Gifts.name`. |

At least one of `keyword` or `name` is required. When both are supplied, `keyword` takes precedence. The search uses the database collation for case sensitivity. `%`, `_`, and the escape character are treated as literal search text. No status filter or result limit is applied. Results are ordered by `updated_at` descending, then by `name` and `alias`.

Gift status values:

- `0`: Available and active.
- `1`: No longer offered and should not be selected for new claims.
- `2`: Temporarily out of stock.

Example request:

```http
GET /api/gifts/search?keyword=Watch
```

Success response: `200 OK`

```json
[
  {
    "id": 123,
    "name": "OPPO Watch",
    "alias": "WATCH BLACK",
    "color": "Black",
    "status": 0,
    "updatedAt": "2026-10-20T10:30:00"
  }
]
```

Both `keyword` and `name` missing or empty response: `400 Bad Request`

Database failure response: `503 Service Unavailable`

Requires a valid Bearer access token and the `promotions.view` permission.

### Get Gifts

```http
GET /api/gifts
```

Returns all Gifts. The endpoint does not accept query parameters or apply status filtering. Results are ordered by `updated_at` descending, then by `name` and `alias`.

Success response: `200 OK`

```json
[
  {
    "id": 123,
    "name": "OPPO Watch",
    "alias": "Watch",
    "color": "Black",
    "status": 0,
    "updatedAt": "2026-10-20T10:30:00"
  }
]
```

Gift status values:

- `0`: Available and active.
- `1`: No longer offered and should not be selected for new claims.
- `2`: Temporarily out of stock.

Authentication and authorization:

- Requires a valid Bearer access token.
- Requires the `promotions.view` permission.

Database or configuration failure response: `503 Service Unavailable`

### Create Gift

```http
POST /api/gifts
Content-Type: application/json
```

Request body:

```json
{
  "name": "OPPO Watch",
  "alias": "WATCH BLACK",
  "color": "Black"
}
```

All three fields are required. `name`, `alias`, and `color` are trimmed and may contain at most 45 characters. `alias` must be unique. The backend always creates the Gift with `status = 0`; the client does not send `status`. `updated_at` is set by the database to the current timestamp.

Success response: `201 Created`, containing the created Gift in the same shape as `GET /api/gifts`.

- Invalid input: `400 Bad Request`
- Duplicate alias: `409 Conflict`
- Database or configuration failure: `503 Service Unavailable`
- Requires a valid Bearer access token and the `promotions.create` permission.

### Update Gift

```http
PATCH /api/gifts/{id}
Content-Type: application/json
```

The positive integer route `id` identifies the existing Gift by `Gifts.id`.

Request body example:

```json
{
  "name": "OPPO Watch X2",
  "alias": "WATCH X2 BLACK",
  "color": "Black",
  "status": 2
}
```

Every request field is optional, but at least one of `name`, `alias`, `color`, or `status` must be supplied. Only supplied fields are changed. String values are trimmed, empty supplied strings are rejected, the 45-character limits apply, and `status` must be `0`, `1`, or `2`. When `alias` is supplied, it becomes the new unique alias. `updated_at` is set to the current database timestamp.

Success response: `200 OK`, containing the updated Gift in the same shape as `GET /api/gifts`.

- ID is zero or negative, invalid input, or an empty update: `400 Bad Request`
- Gift not found: `404 Not Found`
- Duplicate replacement alias: `409 Conflict`
- Database or configuration failure: `503 Service Unavailable`
- Requires a valid Bearer access token and the `promotions.edit` permission.

### Delete Gift

```http
DELETE /api/gifts/{id}
```

The positive integer route `id` identifies one Gift by `Gifts.id`. The endpoint deletes only the matching row from `Gifts`; it never deletes related Promotion or Claim data.

Deletion is rejected when the Gift is referenced by `Promotion_Gifts` or `Claim_Gifts`.

Success response: `200 OK`

```json
{
  "success": true,
  "id": 123
}
```

- ID is zero or negative: `400 Bad Request`
- Gift not found: `404 Not Found`
- Gift is used by an existing Promotion or Claim: `409 Conflict`
- Database or configuration failure: `503 Service Unavailable`
- Requires a valid Bearer access token and the `promotions.delete` permission.

### Get Channels

```http
GET /api/channels
```

Returns all channels ordered by `code`. This endpoint does not accept search parameters.

Success response: `200 OK`

```json
[
  {
    "code": "HVNM",
    "name": "Harvey Norman",
    "category": "Retailer"
  }
]
```

Database failure response: `503 Service Unavailable`

### Search Channels

```http
GET /api/channels/search?name={name}
```

Query parameters:

| Parameter | Required | Description |
| --- | --- | --- |
| `name` | Yes | Performs a contains search against `Channels.name`. |

Identical results are merged by `name + code + category`.

Example request:

```http
GET /api/channels/search?name=Harvey
```

Success response: `200 OK`

```json
[
  {
    "name": "Harvey Norman",
    "code": "HVNM",
    "category": "Retailer"
  }
]
```

Missing or empty parameter response: `400 Bad Request`

Database failure response: `503 Service Unavailable`

## Development CORS

The Development environment allows credentials from these frontend origins:

```text
http://localhost:3000
```

The allowed origins are configured in `appsettings.Development.json`.

## Email Configuration

Development and Production configuration files are ignored by Git and may contain local or server-specific values. Real deployment credentials should preferably be supplied through process environment variables or a secrets provider instead of being committed to Git.

| Key | Purpose |
| --- | --- |
| `EMAIL_HOST` | SMTP server hostname. |
| `EMAIL_PORT` | SMTP server port. |
| `EMAIL_USER` | SMTP authentication username and customer-service contact shown in Claim confirmation emails. |
| `EMAIL_PASS` | SMTP authentication password. |
| `EMAIL_FROM` | Sender address used in the email `From` header. |
| `EMAIL_ADMIN` | Administrative recipient for Claim email failure alerts. |

PowerShell environment-variable example:

```powershell
$env:EMAIL_HOST="smtp.example.com"
$env:EMAIL_PORT="587"
$env:EMAIL_USER="smtp-user"
$env:EMAIL_PASS="smtp-password"
$env:EMAIL_FROM="no-reply@example.com"
$env:EMAIL_ADMIN="admin@example.com"
```

## Development Cloudflare R2 Configuration

The Development environment defines these Cloudflare R2 configuration placeholders in `appsettings.Development.json`:

| Key | Description |
| --- | --- |
| `R2_PUBLIC_ASSETS_URL` | Public base URL used to access uploaded assets. |
| `R2_ENDPOINT` | Cloudflare R2 S3-compatible endpoint. |
| `R2_BUCKET` | R2 bucket name. |
| `R2_ACCESS_KEY_ID` | R2 access key ID. |
| `R2_SECRET_ACCESS_KEY` | R2 secret access key. |
| `R2_UPLOAD_MAX_BYTES` | Maximum allowed upload size in bytes. |

Keep secret values out of committed configuration. Set real local values through environment variables when possible. PowerShell example:

```powershell
$env:R2_PUBLIC_ASSETS_URL="https://assets.example.com"
$env:R2_ENDPOINT="https://account-id.r2.cloudflarestorage.com"
$env:R2_BUCKET="bucket-name"
$env:R2_ACCESS_KEY_ID="access-key-id"
$env:R2_SECRET_ACCESS_KEY="secret-access-key"
$env:R2_UPLOAD_MAX_BYTES="10485760"
```

### Internal R2 Upload Service

`IR2StorageService` is an internal service registered as a singleton dependency. It can only be injected into application services inside this project and is not exposed as a general-purpose HTTP upload endpoint. It validates the R2 configuration, rejects files larger than `R2_UPLOAD_MAX_BYTES`, uploads through the R2 S3-compatible API, supports cleanup deletion, and returns the object key, public URL, ETag, and uploaded size. Upload requests disable the AWS SDK streaming SigV4 payload/trailer format and default SDK checksum trailer because Cloudflare R2 does not support that upload format.

Example usage:

```csharp
internal sealed class AssetService(IR2StorageService storage)
{
    internal Task<R2UploadResult> UploadAsync(
        Stream content,
        string fileName,
        string contentType,
        CancellationToken cancellationToken)
    {
        var objectKey = $"assets/{Guid.NewGuid():N}-{fileName}";

        return storage.UploadAsync(
            content,
            objectKey,
            contentType,
            cancellationToken);
    }
}
```

The upload service does not close streams supplied by the caller. No public upload API endpoint is currently exposed.

## API Documentation Maintenance Rule

Every API addition, modification, rename, or deletion must update this README in the same change. Keep the endpoint list, request parameters, filtering rules, response formats, examples, and HTTP status codes synchronized with the implementation.
