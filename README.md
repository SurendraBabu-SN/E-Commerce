# E-Commerce Application

React 19 + Bootstrap 6, ASP.NET Core Web API (.NET 9, C#) with CQRS, and SQL Server.

## What you need
- Visual Studio 2022 (17.12 or later) or VS Code, with the .NET 9 SDK
- SQL Server 2016 or later, and SSMS
- Node.js 22.12 or later

## How to run
1. **Database**: in SSMS, run `database/01_ECommerceDB.sql`, then `database/02_AppUpdates.sql`.
   If you already ran the first script before, run only the second one.
2. **Connection**: open `backend/ECommerce.Api/appsettings.json`. If your SQL Server is not `localhost`, change `Server=`.
   For SQL Express use `Server=localhost\\SQLEXPRESS`.
3. **API**: open `ECommerceApp.sln`, set `ECommerce.Api` as the startup project and press F5.
   Or run `dotnet run --project backend/ECommerce.Api`. The API runs at http://localhost:5080 (it has no home page in development).
4. **Website**: in a second window run:
   ```
   cd frontend
   npm install
   npm run dev
   ```
   Open http://localhost:5173

## Test logins (development only)
Password for all: `Shop@12345`

| User name | Can do |
|---|---|
| `admin` or `meena` | Admin pages |
| `priya` | Shop as a customer |

The sample supplier and delivery users can log in too, but they have no pages of their own yet.

## Folders
| Folder | What is inside |
|---|---|
| `database` | The 2 SQL scripts |
| `backend/ECommerce.Api` | Controllers, login, error middleware, settings |
| `backend/ECommerce.Application/Cqrs` | Dispatcher, logging step, validation step |
| `backend/ECommerce.Application/Features` | All commands (change data) and queries (read data) |
| `backend/ECommerce.Payments` | Payment module: Cash, Razorpay, Simulator |
| `frontend/src` | React pages |

How a request moves: `Controller -> Dispatcher -> Logging -> Validation -> Handler -> SQL Server`

## Payments
| Option | How it works |
|---|---|
| Cash | The order is confirmed at once. Staff tick "cash collected" at delivery. |
| Credit card, debit card, net banking, BHIM UPI | Development: a test page, no real money. Live: Razorpay. |

Card numbers, UPI PINs and bank passwords are never typed on this website or saved in this database.

### Try Razorpay in test mode
Do not write keys in `appsettings.json`. Run these in `backend/ECommerce.Api`:
```
dotnet user-secrets set "Payments:OnlineProvider" "Razorpay"
dotnet user-secrets set "Payments:RazorpayKeyId" "your test key id"
dotnet user-secrets set "Payments:RazorpayKeySecret" "your test key secret"
dotnet user-secrets set "Payments:RazorpayWebhookSecret" "your webhook secret"
```
In the Razorpay dashboard, add the webhook `https://your-site/api/payments/webhook/razorpay` for the event `payment.captured`.
On a live server, set the same values as environment variables, for example `Payments__RazorpayKeyId`.

## Before you go live
- Move to .NET 10: change `net9.0` to `net10.0` in `backend/Directory.Build.props`. .NET 9 support ended on 10 November 2026.
- Bootstrap 6 is still an alpha version. Its exact version is fixed in `package.json`. Test again before you update it.
- Run with `ASPNETCORE_ENVIRONMENT=Production` and HTTPS. The test payment page does not work in Production.
- Use a new database, or delete the sample users. Their password is written in this file.
- Run `npm run build` and copy `frontend/dist` into `backend/ECommerce.Api/wwwroot`. Then the API also serves the website.
- If the site is behind a proxy or load balancer, set up forwarded headers. The login limit uses the visitor's address.
- If a Razorpay refund shows an error, check the Razorpay dashboard before you press Refund again.
- The dashboard note "Money to give back" stays after you refund the money in Razorpay, because that refund is made outside this app.
- Ask your accountant to check GST rates, invoice numbers (a new series each financial year) and credit notes for returns.
