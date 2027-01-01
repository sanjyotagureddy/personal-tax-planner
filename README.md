# Personal Tax Planning & CTC Optimizer

A private, locally operated, **non-SPA** web app for planning Indian salary structures, comparing Old vs New Tax Regimes (baseline **TY 2026-27**, Income-tax Act, 2025 & Rules, 2026), simulating hikes/offers, modeling HRA, tracking deductions/proofs, and projecting year-over-year post-tax pay.

> Planning estimator only — not tax filing software or tax advice. All values in source control are synthetic; personal salary data lives strictly in the gitignored `data/` folder.

## Architecture

Hybrid **Clean Architecture** (pure Domain core) + **Vertical Slice Architecture** + **lightweight CQRS** (hand-written `ICommandHandler` / `IQueryHandler`, no MediatR), running as a server-rendered **ASP.NET Core 11 Razor Pages + self-hosted HTMX + SQLite (Dapper)** MPA bound strictly to `127.0.0.1`.

```text
Browser (HTML + CSS + self-hosted HTMX; zero tax math, zero CDN calls)
   │  Full page routes (PRG + TempData) · HTMX partial previews
   ▼
TaxPlanner.Web            Razor Pages, ViewModels, DataAnnotations, DatabaseInitializer
   │
   ▼
TaxPlanner.Application    Vertical feature slices, CQRS handlers, Result/Error, ports
   │
   ├──► TaxPlanner.Domain           Pure C# decimal engine, TaxYear, rules, HRA, hike, YoY, suggestions
   └──◄ TaxPlanner.Infrastructure   Dapper + SQLite, migrations, attachment store, JSON rule catalog, seed
```

### Folder Layout

```text
rules/                            Versioned tax-year rule JSON (no personal data)
src/
  TaxPlanner.Domain/              Pure domain (zero I/O or JSON serialization attributes)
  TaxPlanner.Application/         Abstractions/ · Common/ · Features/<Slice>/
  TaxPlanner.Infrastructure/      Persistence/ (Dapper, Migrations, Repositories) · Rules/ · Seeding/
  TaxPlanner.Web/                 Pages/ (with Planner/ partials) · ViewModels/ · Infrastructure/ · wwwroot/
tests/
  TaxPlanner.Domain.Tests/        Golden fixtures, Sec. 516 rounding, HRA/suggestion/solver edge cases
  TaxPlanner.Application.Tests/   Handler DI/logging + pure handler tests with in-memory fakes
  TaxPlanner.Infrastructure.Tests/ Dapper repos, migrations, rollback/atomicity, golden-master snapshots
  TaxPlanner.Web.Tests/           WebApplicationFactory route, CSV, validation & PRG tests
data/                             GITIGNORED: taxplanner.db, seed.local.json, attachments/, keys/
```

## Run Locally

```powershell
dotnet run --project src/TaxPlanner.Web
```

Then open **http://localhost:5001** (dev `launchSettings.json`) or **http://127.0.0.1:5080** (default binding).

On first launch, `DatabaseInitializer` runs SQLite migrations, registers all profiles in `rules/*.json`, and imports the optional gitignored `data/seed.local.json` if the active tax year has no salary data yet.

## People and Rental Income

- Open the person menu in the top bar to switch people, edit the personal profile, or **Manage People**.
- Primary navigation is **Overview**, **Income**, **Tax Calculator**, **Planner** and **Settings**. Income sources and advanced tools are grouped in collapsible sections that open automatically for the current page. The top bar contains only person and tax-year menus.
- The original profile keeps `data/taxplanner.db` and its attachments unchanged. Other people use isolated `data/people/<id>/taxplanner.db` stores and attachment directories; `data/people.db` contains the local person catalog.
- Each person's tax-year selection, income, deductions, TDS, scenarios, resets and backup/restore operations are independent. New people start without copied financial data. A stale form is rejected if you switch people in another tab before saving.
- This remains a local operator tool, not a multi-user authentication system. Person selection is shared between tabs in the same browser.
- Set residency and age bracket in **Personal Profile**. Resident senior/super-senior basic exemptions are used in the old-regime comparison.
- Use **Rental Income** for annual let-out property values, municipal taxes actually paid, ownership percentage, loan interest and your own credited TDS. **Add Property** and **Edit** open the same reusable modal. These are separate from **HRA & Rent**, which records rent paid.
- Rental Income includes annual summary cards and a gross-to-net deduction chart. Investments & Other Income shows rental properties separately from interest/dividends, with a link back to the shared property editor.
- Salary in-hand is displayed only when salary is an active source. Unticking Salary in the tax preview hides its in-hand panel without deleting saved salary records or excluding other selected income sources.
- Property calculations apply ownership share, deduct municipal taxes and 30% of net annual value, then deduct interest. Old-regime cross-head property-loss set-off is capped at 200,000; new-regime cross-head loss set-off is disallowed. Carry-forward losses and automated expected-rent/vacancy valuation are not supported; enter the applicable gross annual value after checking with your CA. Do not claim the same interest again as a self-occupied home-loan deduction.
- Rental inputs are included in each tax-year backup. Draft tax rules still require verification before filing.
- Estimated take-home includes actual realized capital gains (sale value less original cost and transfer expenses), one-off income, and rental cash income. Tax exemptions, grandfathered costs and brought-forward losses affect tax, not this cash-income figure; it is not a bank-balance reconciliation.
- Enhanced surcharge tiers use income excluding specified special-rate gains and dividends. Threshold marginal relief retains those income components and their tax rates, rather than taxing all threshold income at slab rates. Rule profiles remain Draft; these corrections do not certify their tax-year values.

## Build & Test

```powershell
dotnet build personal-tax-planner.slnx
dotnet test personal-tax-planner.slnx
```

Shared MSBuild settings live in `Directory.Build.props` (`net11.0`, `UseArtifactsOutput`, `TreatWarningsAsErrors`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild`), with NuGet versions centralized in `Directory.Packages.props`.

GitHub Actions builds and tests a clean checkout using the SDK pinned in `global.json`.

## Adding a Feature Slice

1. Add domain calculations (if any) to `src/TaxPlanner.Domain/` with pure `decimal` arithmetic and unit tests in `TaxPlanner.Domain.Tests`.
2. Create `src/TaxPlanner.Application/Features/<Feature>/` containing `ICommand`/`IQuery` records and their handlers. `AddApplication()` registers handlers automatically by reflection (wrapped in logging decorators).
3. Add or extend a repository in `src/TaxPlanner.Infrastructure/Persistence/Repositories/` (row class ↔ record mapping) and wire it in `DependencyInjection.cs`.
4. Inject the handlers directly into the Razor PageModel under `src/TaxPlanner.Web/Pages/` (use DataAnnotations + `ModelState.IsValid` + PRG with `TempData` for mutations; return partials for HTMX previews).

## Database Migrations

SQLite migrations are embedded SQL scripts under `src/TaxPlanner.Infrastructure/Persistence/Migrations/` executed in order by `MigrationRunner` and recorded in `schema_version`. Add a new numbered file (`005_...sql`) and make statements safe for existing databases.

## Privacy & Security

- Zero telemetry, zero external CDN requests (`htmx.min.js` is self-hosted).
- DataProtection keys, SQLite database, attachments, and `seed.local.json` stay inside gitignored `data/` (override with `TAXPLANNER_DATA_DIR`).
- PAN/Aadhaar numbers are never stored (only readiness booleans).
- Backups include a SHA-256 integrity hash verified inside a single rollback-safe transaction on restore.
