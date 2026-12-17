<div align="center">

# دار · Dar

**A bilingual (Arabic / English) real-estate platform built for the Syrian market.**

Buy, sell and rent property with verified agencies, real-time chat, smart alerts and prices in both USD and SYP.

![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?logo=dotnet&logoColor=white)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET%20Core-Web%20API-512BD4)
![Angular 21](https://img.shields.io/badge/Angular-21%20SSR-DD0031?logo=angular&logoColor=white)
![SQL Server](https://img.shields.io/badge/SQL%20Server-EF%20Core%209-CC2927?logo=microsoftsqlserver&logoColor=white)
![SignalR](https://img.shields.io/badge/SignalR-realtime-0078D4)
![Hangfire](https://img.shields.io/badge/Hangfire-jobs-4B8BBE)
![PWA](https://img.shields.io/badge/PWA-Web%20Push-5A0FC8)

[Screenshots](#screenshots) · [Features](#features) · [Architecture](#architecture) · [Getting started](#getting-started) · [Testing](#testing) · [Documentation](#documentation) · [بالعربية](#بالعربية)

</div>

---

## Overview

**Dar** (دار, "home") is a full-stack property marketplace designed around how real estate actually works in Syria: listings priced in US dollars and Syrian pounds with a live exchange rate, phone-first sign-in with OTP, agencies and individual owners side by side, manual moderation before a listing goes live, and a right-to-left Arabic interface with a complete English version.

The backend is an **ASP.NET Core 9** API organised with **Clean Architecture**. The frontend is an **Angular 21** application with **server-side rendering** for SEO and a service worker for offline support and push notifications.

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/home-ar.png" alt="Home page in Arabic"><p align="center"><b>Home</b> (Arabic, RTL)</p></td>
    <td width="50%"><img src="docs/screenshots/home-en-dark.png" alt="Home page in English, dark theme"><p align="center"><b>Home</b> (English, dark theme)</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/search-ar.png" alt="Search with filters"><p align="center"><b>Search</b> with filters</p></td>
    <td><img src="docs/screenshots/listing-ar.png" alt="Listing details"><p align="center"><b>Listing</b> with USD and SYP prices</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/chat-ar.png" alt="Real-time chat"><p align="center"><b>Real-time chat</b> with receipts and photos</p></td>
    <td><img src="docs/screenshots/notifications-bell-ar.png" alt="Notification bell"><p align="center"><b>Notifications</b>, grouped and live</p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/notification-settings-ar.png" alt="Notification settings"><p align="center"><b>Notification settings</b> per type and channel</p></td>
    <td><img src="docs/screenshots/dashboard-listings-ar.png" alt="Owner dashboard"><p align="center"><b>Owner dashboard</b></p></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/admin-ar.png" alt="Admin overview"><p align="center"><b>Admin</b> overview</p></td>
    <td>
      <table><tr>
        <td><img src="docs/screenshots/mobile-home-ar.png" alt="Mobile home"></td>
        <td><img src="docs/screenshots/mobile-listing-ar.png" alt="Mobile listing"></td>
      </tr></table>
      <p align="center"><b>Mobile</b></p>
    </td>
  </tr>
</table>

> The demo data uses generated placeholder photos. Regenerate these screenshots with `node tests/e2e/screenshots.mjs`.

## Features

### For people looking for a home
- **Search** with filters for city, district, property type, offer type, price, area, rooms, finishing and furnishing. Saved filters are shareable as URLs.
- **Listing pages** with photo galleries, map location, amenities, price in USD and SYP, and similar listings.
- **Favourites** and **saved searches** with instant, daily or weekly alerts.
- **Price-drop alerts** for listings you've saved.
- **Real-time chat** with the advertiser, including photos, listing cards, read receipts, typing indicators and online presence.

### For owners and agencies
- **Listing editor** with a multi-step form, image upload (resized and converted to WebP), and drafts.
- **Dashboard** with your listings, their status (draft, pending review, published, rejected, expired), views and messages.
- **Agency profiles** with document verification and a public page listing the agency's properties.
- **Expiry reminders** and one-click renewal.

### Notifications
- **In-app** bell and notifications page, updated live over SignalR.
- **Web Push** using VAPID and `aes128gcm`, so it works with the PWA when the site is closed.
- **Email and SMS** for important events such as moderation decisions.
- **Per-type × per-channel preferences**, quiet hours in the user's time zone, and a weekly digest.
- Chat notifications are **grouped**, so ten messages in a conversation become one item.

### Administration
- **Moderation queue** to approve or reject listings with a reason.
- **Reports** on listings, users and conversations.
- **User and agency management**, including verification.
- **Exchange-rate management** and site statistics.
- **Background-jobs dashboard** (Hangfire), behind admin-only, short-lived access.

### Platform qualities
- **Bilingual and RTL-first.** Every text lives in translation files, and API errors are localised.
- **SEO:** server-side rendering, localised URLs, structured data and a sitemap.
- **Security:** JWT with refresh-token rotation, rate limiting, content filtering in chat (links, shorteners, profanity), signed time-limited URLs for private images, and an SSRF allow-list for push endpoints.
- **Accessibility:** checked with axe-core against WCAG 2.1 AA, in light and dark themes.
- **Production-ready setup:** forwarded headers, persistent Data Protection keys, an optional Redis backplane for SignalR and presence, health checks and structured logging with Serilog.

## Tech stack

| Layer | Technologies |
|---|---|
| **API** | ASP.NET Core 9, API versioning, FluentValidation, Serilog, Swagger |
| **Data** | EF Core 9, SQL Server (Full-Text Search, spatial types via NetTopologySuite) |
| **Identity** | ASP.NET Core Identity, JWT and refresh tokens, phone OTP |
| **Realtime** | SignalR (ChatHub and NotificationHub), optional Redis backplane |
| **Background jobs** | Hangfire on SQL Server, with prioritised queues |
| **Push** | Web Push (VAPID, RFC 8291), Angular service worker |
| **Images** | ImageSharp (resize and WebP), with pluggable local or S3 storage |
| **Frontend** | Angular 21 (standalone, Signals, OnPush), SSR, PrimeNG, `@microsoft/signalr` |
| **Testing** | xUnit, NSubstitute, Shouldly, integration tests on real SQL Server, Puppeteer end-to-end scripts |

## Architecture

```
┌─────────────────────────┐        ┌──────────────────────────────────────────────┐
│  Angular 21 (SSR + PWA) │  HTTP  │  RealEstate.API                              │
│  · Express SSR server   ├───────►│  Controllers · SignalR hubs · middleware      │
│  · service worker       │   WS   ├──────────────────────────────────────────────┤
│  · SignalR client       │◄──────►│  RealEstate.Application                      │
└─────────────────────────┘        │  Use cases · DTOs · validators · policies    │
                                   ├──────────────────────────────────────────────┤
                                   │  RealEstate.Domain                           │
                                   │  Entities · enums · domain rules             │
                                   ├──────────────────────────────────────────────┤
                                   │  RealEstate.Infrastructure                   │
                                   │  EF Core · Identity · Hangfire · Web Push ·  │
                                   │  email / SMS · storage · Redis               │
                                   └──────────────┬───────────────────────────────┘
                                                  │
                                    SQL Server · (optional) Redis · SMTP · SMS gateway
```

Dependencies point inward: **Domain** has no dependencies, **Application** depends only on Domain and defines ports (interfaces), and **Infrastructure** and **API** implement them.

### Repository layout

```
├── src/
│   ├── RealEstate.Domain/           # Entities, enums, domain rules
│   ├── RealEstate.Application/      # Features (Listings, Search, Chat, Notifications, Alerts, Admin, …)
│   ├── RealEstate.Infrastructure/   # Persistence, identity, jobs, push, storage, messaging
│   └── RealEstate.API/              # Web API, SignalR hubs, configuration
├── web/                             # Angular 21 SSR application
├── tests/
│   ├── RealEstate.UnitTests/
│   ├── RealEstate.IntegrationTests/
│   └── e2e/                         # Protocol and browser end-to-end scripts
├── docs/                            # Design documents
└── deploy/                          # nginx and environment templates
```

## Getting started

### Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) 20.19+ or 22.12+, with npm
- SQL Server (LocalDB, Express or full edition)

### 1. Configure the API

Secrets are never committed. Set them with user-secrets:

```bash
dotnet tool restore
dotnet user-secrets set "Jwt:SigningKey" "<at least 64 random characters>" --project src/RealEstate.API
dotnet user-secrets set "Seed:AdminEmail" "admin@example.com"                 --project src/RealEstate.API
dotnet user-secrets set "Seed:AdminPassword" "<a strong password>"              --project src/RealEstate.API
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  "Server=(localdb)\MSSQLLocalDB;Database=RealEstate_Dev;Trusted_Connection=True;TrustServerCertificate=True" \
  --project src/RealEstate.API
```

Web Push is optional. To enable it, generate a VAPID key pair (see [docs/deployment.md](docs/deployment.md)) and set `WebPush:PublicKey` and `WebPush:PrivateKey`.

### 2. Run the API

```bash
dotnet run --project src/RealEstate.API --launch-profile http
```

- The API listens on `http://localhost:5056`. Swagger is at `/swagger` and health checks are at `/health/live` and `/health/ready`.
- In Development, migrations are applied automatically and the first admin account is seeded.
- Without a real SMS provider, OTP codes are written to the log. Emails are saved as HTML files under `src/RealEstate.API/logs/dev-mail`.

### 3. Run the web app

```bash
cd web
npm install
npm start          # ng serve on http://localhost:4200
```

Open **http://localhost:4200/ar** for Arabic or **/en** for English.

### Production build (SSR)

```bash
cd web
npm run build
PORT=4000 API_ORIGIN=http://localhost:5056 NG_ALLOWED_HOSTS=localhost SITE_URL=http://localhost:4000 \
  node dist/realestate-web/server/server.mjs
```

See [docs/deployment.md](docs/deployment.md) for reverse-proxy, nginx, Redis, Data Protection and multi-instance setup.

## Testing

```bash
# Unit tests
dotnet test tests/RealEstate.UnitTests

# Integration tests against a real SQL Server (a temporary database is created and dropped)
export RUN_INTEGRATION_TESTS=1
export TEST_SQL_CONNECTION="Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True"
dotnet test tests/RealEstate.IntegrationTests

# End-to-end scripts (API and site running; browser scripts run from PowerShell on Windows)
cd tests/e2e && npm install && npm run all
```

The end-to-end suite drives the running system the way real clients do. It covers two-user chat over SignalR, the notification pipeline (online and offline push, quiet hours), Hangfire jobs, Web Push decryption against a mock push service, and browser flows. See [tests/e2e/README.md](tests/e2e/README.md).

## Documentation

| Document | Contents |
|---|---|
| [docs/database-design.md](docs/database-design.md) | Data model, ER diagram, design decisions |
| [docs/backend-architecture.md](docs/backend-architecture.md) | API structure, conventions, security, local setup |
| [docs/realtime-design.md](docs/realtime-design.md) | Chat, notifications, Web Push and background jobs |
| [docs/deployment.md](docs/deployment.md) | Production deployment guide |

## Roadmap

- [x] Database design
- [x] Backend API (listings, search, accounts, agencies, moderation, admin)
- [x] Angular SSR frontend (bilingual, RTL, PWA)
- [x] Real-time chat, notifications and background jobs
- [ ] Viewing requests and verified reviews
- [ ] Subscriptions, featured listings and local payment methods
- [ ] CI/CD, monitoring and launch hardening

---

## بالعربية

**دار** منصة عقارية ثنائية اللغة (عربي وإنجليزي)، مصمّمة للسوق السوري: بيع وشراء وإيجار العقارات.

**أهم ما فيها:**

- **الأسعار:** تُعرض بالدولار والليرة السورية معاً، حسب سعر صرف يُحدَّث باستمرار.
- **الدخول:** برقم الهاتف ورمز تحقق (OTP).
- **المعلنون:** مكاتب عقارية موثّقة ومالكون أفراد.
- **المراجعة:** كل إعلان يراجعه المشرفون قبل نشره.
- **البحث:** بحث متقدّم، وتنبيهات للبحث المحفوظ، وتنبيه عند انخفاض سعر إعلان في مفضّلتك.
- **المحادثة:** فورية مع المعلن، وفيها الصور وإيصالات القراءة وحالة الاتصال.
- **الإشعارات:** داخل الموقع، وإشعارات فورية للمتصفح (Web Push)، وبريد إلكتروني وSMS. وللمستخدم إعدادات لكل نوع وساعات هدوء.
- **الإدارة:** لوحة لإدارة الإعلانات والبلاغات والمستخدمين والمكاتب وأسعار الصرف.

**التقنيات:** ‏ASP.NET Core 9 بمعمارية Clean Architecture، و‏EF Core مع SQL Server، و‏SignalR، و‏Hangfire. والواجهة ‏Angular 21 مع SSR، وتعمل كتطبيق ويب تقدّمي (PWA).

خطوات التشغيل المحلي في قسم [Getting started](#getting-started) أعلاه، والتوثيق التفصيلي (أغلبه بالعربية) في مجلد [docs](docs).
