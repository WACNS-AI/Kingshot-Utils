# Adding a feature

A feature is one folder under `Kingshot-Utils/Features/<Name>/` that holds everything the feature owns. `Program.cs`
reads as a table of contents: platform first, then one `Add<Name>()` line per feature.

## Folder layout

Take `Features/Events/` as the model:

```
Features/Events/
  Controllers/        EventsController.cs, SignupsController.cs, AdminEventsController.cs ...
  Views/<Controller>/ Events/Index.cshtml, Signups/..., AdminEvents/...   (one folder per controller)
  Views/Shared/       partials only this feature uses (optional)
  EventsHubVm.cs      view models, next to the code that builds them
  EventStore.cs       stores: all SQL lives here (Dapper through IMySqlDb)
  EventsService.cs    services: rules and orchestration; new code keeps SQL in the store, no HTTP
  EventScheduleJob.cs a background job, if there is one
  EventsServiceCollectionExtensions.cs   public static IServiceCollection AddEvents(...)
```

- Namespace is `Kingshot_Utils.Features.<Name>` (controllers: `Kingshot_Utils.Features.<Name>.Controllers`). The namespace is what ties a controller to its views (below).
- `AddEvents()` registers the feature's stores, services and jobs. Add one line to `Program.cs` in the right section.
  **Order matters there:** hosted services start in registration order, `AddSiteTraffic()` must run before
  `AddMightPulse()` (which only TryAdds `SummaryCache` and `TimeProvider`), and the middleware pipeline below
  `builder.Build()` is never reordered. `Kingshot-Utils.Tests/Features/ServiceRegistrationOrderTests.cs` pins the
  registrations and the hosted start order; if you add a job, update its snapshot on purpose (run that test once with
  `KS_WRITE_SNAPSHOT=1`) and say so in the PR.
- Cross-cutting registrations (database, settings, diagnostics, jobs, traffic) are the `AddSite...()` methods in
  `Platform/PlatformServiceCollectionExtensions.cs`. Access is shared by every area, so it is a feature folder of its own:
  `Features/Access/` holds the gate, rate limiting and block list, and `AddSiteAccess()` (called from the platform section of
  `Program.cs`). A feature does not add to either.

## How views are found

`Features/FeatureViewLocationExpander.cs` takes the first namespace segment after `Kingshot_Utils.Features.` and looks, before
the default folders (`Views/...`), in `/Features/<Name>/Views/{controller}/{view}.cshtml` and `/Features/<Name>/Views/Shared/{view}.cshtml`.
So `EventsController.Index` renders `Features/Events/Views/Events/Index.cshtml`. A view that is not found there falls
through to `Views/Shared`. Because the feature folders come first, a `Features/<Name>/Views/Shared/_X.cshtml` shadows a shared
`Views/Shared/_X.cshtml` of the same name on that feature's pages, so give feature partials their own names.
View components rendered from a feature controller find `Features/<Name>/Views/Shared/Components/...` the same way. A view
component that the layout renders, or that more than one feature renders, keeps its views in `Views/Shared/Components`: the
layout searches the current request's feature folder first, so a component whose views live in one feature's folder is not
found on another feature's pages.

## What stays shared

| Shared | Where |
|---|---|
| Layout, `_Layout.cshtml`, partials used by several features (`_Pager`, `_AdminFold`, `_Avatar` ...) | `Views/Shared/` |
| Components and tag helpers (`<k-field>`, `<k-table>`, `<k-button>` ...) | `Components/`, `TagHelpers/`, `ViewComponents/` |
| Text, English and Arabic | `Resources/SharedResource.resx` and `SharedResource.ar.resx` |
| SQL migrations (forward only, run at start-up) | `Data/Migrations/NNNN_snake_name.sql` |
| Styles | `wwwroot/css/v2/app/NN-name.css` (public) or `wwwroot/css/v2/admin/` (admin), joined into `app.css` and `admin.css` in file-name order by the build |
| Scripts | `wwwroot/js/core.js` plus `wwwroot/js/features/<module>.js`, loaded per page with `Html.UseModule(PageModules.X)` (add the constant to `Features/PageModules.cs`; the view that renders the markup names it) |

## The owner's standing rules

1. **Every limit is an admin setting.** A count, a page size, a time-out, a cache lifetime, a retry rule: never a constant in the
   feature. Add it end to end, as `HistoryCountsCacheSeconds` and `ListFoldRows` were:
   `Settings/SiteSettings.cs` (`MinX`/`MaxX` constants and an `init` property with its default; settings are one JSON blob, so no
   migration) -> the form model `Models/AdminPageModel.cs` (property and the mapping from `SiteSettings`) -> range check and
   `current with { ... }` in `Features/AdminSite/Controllers/AdminController.cs` (`errors.Add("XRange")`) -> the input in
   `Features/AdminSite/Views/Admin/Settings.cshtml` (with `min`/`max`) -> resource keys `Admin.Settings.X`, `Admin.Settings.XHelp`,
   `Admin.Error.XRange` in both `.resx` files -> a test like `Kingshot-Utils.Tests/Settings/HistoryCountsSettingsTests.cs`. The
   feature reads it through `ISiteSettingsService` (see `HistoryStore`, `ListFolds`).
2. **English and Arabic in parity.** Every new key goes in `SharedResource.resx` and `SharedResource.ar.resx`. Check the page
   in Arabic (RTL) and at 390 px wide.
3. **Logical CSS properties only:** `margin-inline-start`, `padding-block`, `inset-inline-end`, `text-align: start`; never
   `left`/`right` for layout. This is what makes RTL work.
4. **SQL lives in stores or services, never in controllers** (or views). A controller calls a service or store and shapes the result.
5. **Tests run on throwaway databases.** Use `SiteFactory` (a `kingshot_test_*` database per instance, reads
   `ConnectionStrings:TestServer`); never touch the `kingshot` schema. Wait with `FakeTimeProvider` or `Eventually.UntilAsync`,
   never a fixed sleep. Locally run small `--filter` runs with `--artifacts-path .testbuild` and `-- xUnit.MaxParallelThreads=2`.

## Checklist

- [ ] `Features/<Name>/` with `Controllers/`, `Views/<Controller>/`, view models, stores, services
- [ ] `Add<Name>()` in `<Name>ServiceCollectionExtensions.cs`, one line in the right section of `Program.cs`
- [ ] No SQL outside the stores; every limit is an admin setting, added end to end
- [ ] Resource keys in both `.resx` files; checked in Arabic and at 390 px
- [ ] Styles in `wwwroot/css/v2/app/` (or `v2/admin/`), tokens and logical properties only; script via `PageModules`
- [ ] Migration, if the schema changes: next free number in `Data/Migrations/`, forward only
- [ ] Route and access: `[RequireFeature]` and the admin feature-access list, if the feature can be hidden or gated
- [ ] Tests on `SiteFactory`; `EveryRouteTests`, `FeatureViewLocationExpanderTests` and `ServiceRegistrationOrderTests` still pass
- [ ] A test that is intermittently red goes on `docs/ops/flaky-tests.md` in the same PR, with its cause
- [ ] One PR for the feature; never merge from a branch (a merge to `main` deploys the site)
