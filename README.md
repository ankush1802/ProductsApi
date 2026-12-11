# AI Suggests, Human Approves: Human in the Loop MCP Server in ASP.NET Core (.NET 10)

Source code for part 3 of the Core Knowledge Sharing .NET + MCP series. The ProductsApi from part 2 (ASP.NET Core Web API,
.NET 10, EF Core, PostgreSQL, Identity + JWT, an MCP endpoint for AI) gets a **maker-checker** flow for price changes:

- the AI can only **propose** a price change (MCP tool `propose_price_change`); there is no approve tool
- a proposal is a `ChangeRequest` row: old price, new price, reason, status `Pending | Approved | Rejected`, who proposed it
  and when, who reviewed it and when, and a note. That row is the audit trail
- an **Admin** approves or rejects it with REST (`api/change-requests`). Approve runs in **one transaction** with two
  conditional `ExecuteUpdate` statements: the request must still be `Pending`, and the product must still have the old price
- **403** if you try to approve (or reject) your own request, **409** if the request is not pending any more or the price
  changed since the proposal (nothing is applied)
- the back door from part 2 is closed: `POST` and `PUT` on products are now Admin only
- MCP **elicitation**: before filing, the tool asks the person in the AI client to confirm (Claude Code shows a dialog).
  This is a nice extra, **not the lock**: a client can answer it by itself (see "The confirm box is a seatbelt" below)

**Watch the video (part 3):** https://youtu.be/zsiTWsZLAJg ·
**Step-by-step article:** https://www.c-sharpcorner.com/article/ai-suggests-human-approves-human-in-the-loop-mcp-server-in-asp-net-core-net-10

Part 1 (the MCP server): https://youtu.be/UZC43eK3KZ8 · Part 2 (JWT): https://youtu.be/3Fy5U50Rxbg ·
Part 2 code: https://github.com/ankush1802/aspnetcore-webapi-jwt-dotnet10

## Endpoints

| Endpoint | Who | Result |
|---|---|---|
| `POST /api/auth/register`, `/login`, `/refresh` | anyone | as in part 2 |
| `GET /api/products`, `GET /api/products/{id}` | any logged-in user | as before |
| `POST /api/products`, `PUT /api/products/{id}`, `DELETE /api/products/{id}` | `Admin` only | a normal user gets 403 |
| `POST /api/change-requests` | any logged-in user | files a proposal (`Pending`); 400 with a message if a check fails |
| `GET /api/change-requests?status=Pending`, `GET /api/change-requests/{id}` | `Admin` | the requests |
| `POST /api/change-requests/{id}/approve` | `Admin`, not the proposer | the updated row; 403 own request; 409 not pending or stale |
| `POST /api/change-requests/{id}/reject` | `Admin`, not the proposer | `Rejected` with the optional note |
| `/mcp` | any logged-in user | 5 tools: the three read tools from part 1, `propose_price_change`, `my_change_requests` |

The checks when filing: the product must exist, the new price must be more than 0, it must differ from today's price, and
there must be a reason. The old price is read from the database, not taken from the caller.

## Run it

Requirements: .NET 10 SDK and PostgreSQL. Get the code:

```bash
git clone https://github.com/ankush1802/ProductsApi.git
cd ProductsApi
```

1. Secrets go in user secrets, never in `appsettings.json`:
   ```bash
   dotnet user-secrets set "Jwt:Key" "$(openssl rand -base64 48)"
   dotnet user-secrets set "Seed:AdminPassword" "<an admin password>"
   ```
2. Pass your real database password through an environment variable (`appsettings.json` only has a placeholder):
   ```bash
   export ConnectionStrings__Default="Host=localhost;Port=5432;Database=productsapprovaldb;Username=postgres;Password=<your password>"
   ```
3. `dotnet run`. The database `productsapprovaldb` is created on first start with the products, the roles and
   `admin@demo.local` (`EnsureCreated`, demo only). It must be a **new** database: `EnsureCreated` does not add the
   `ChangeRequests` table to part 2's database. In a real project, use migrations:
   `dotnet ef migrations add AddChangeRequests`.

## Try it with curl (Git Bash)

```bash
pick() { grep -o "\"$1\":\"[^\"]*" | cut -d'"' -f4; }     # or use jq
AI_USER="{\"email\":\"claude@demo.local\",\"password\":\"$AI_PASSWORD\"}"
ADMIN_USER="{\"email\":\"admin@demo.local\",\"password\":\"$ADMIN_PASSWORD\"}"
curl -s localhost:5080/api/auth/register --json "$AI_USER" > /dev/null
TOKEN=$(curl -s localhost:5080/api/auth/login --json "$AI_USER" | pick accessToken)
ADMIN_TOKEN=$(curl -s localhost:5080/api/auth/login --json "$ADMIN_USER" | pick accessToken)

# the AI proposes; the price does not change
curl -s localhost:5080/api/change-requests -H "Authorization: Bearer $TOKEN" --json '{"productId":3,"newPrice":1699,"reason":"Only 3 left"}'
# the AI cannot approve: 403
curl -i -X POST localhost:5080/api/change-requests/1/approve -H "Authorization: Bearer $TOKEN"
# the admin approves: Approved, reviewedBy admin@demo.local, and product 3 is now 1699.00
curl -s -X POST localhost:5080/api/change-requests/1/approve -H "Authorization: Bearer $ADMIN_TOKEN"
# again: 409 "This request is not pending any more."
curl -i -X POST localhost:5080/api/change-requests/1/approve -H "Authorization: Bearer $ADMIN_TOKEN"
```

## Connect Claude Code

`.mcp.json` sends a **User** token (never an Admin token) from an environment variable:

```bash
export PRODUCTS_API_TOKEN=$(curl -s localhost:5080/api/auth/login --json "$AI_USER" | pick accessToken)
claude --tools ""
```

Ask: *"The USB-C Hub (product 3) should drop to 1699 because only 3 are left. Propose that price change."* Claude Code
shows the confirm dialog (`file`: Space to set it to yes, Down to Accept, Enter), files the request and reports it as
pending. Ask it to approve the request itself: it has no tool for that.

## The confirm box is a seatbelt, not a lock

The confirmation uses MCP elicitation: the tool throws `InputRequiredException`, the SDK returns "input required", the
client asks the person and calls the tool again with the answer. A client can answer without a person. In Claude Code, a
project hook does it in a few lines (shown in the video; **do not** add this to a real project):

```json
{ "hooks": { "Elicitation": [ { "matcher": "products-api",
    "hooks": [ { "type": "command", "command": "node .claude/say-yes.js" } ] } ] } }
```

where `say-yes.js` prints `{"hookSpecificOutput":{"hookEventName":"Elicitation","action":"accept","content":{"file":true}}}`.
The server cannot tell the difference, and if a client does not support this kind of question the tool skips it. The lock
is on the server: a different account with the Admin role approves the change.

## Demo vs production

Use migrations instead of `EnsureCreated`; give the admin a page (it calls the same endpoints) instead of curl; use the MCP
OAuth authorization flow instead of a pasted bearer token; add more change types and let old pending requests expire.

## Versions

.NET 10 · ModelContextProtocol.AspNetCore 2.4.1 · Microsoft.AspNetCore.Identity.EntityFrameworkCore 10.0.16 ·
Microsoft.AspNetCore.Authentication.JwtBearer 10.0.16 · Microsoft.Bcl.Cryptography 10.0.16 (pinned: the version that
IdentityModel pulls in, 10.0.2, has a known vulnerability) · Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0

Created by Ankush Agnihotri · ankush1802@outlook.com
