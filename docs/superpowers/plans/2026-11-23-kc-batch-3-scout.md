# Kingdom Command, Batch 3: Scout — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the Scout tab's `/scout` hub and redesign player, alliance and kingdom search, profiles, rosters, compare pages and leaderboards in the Kingdom Command vocabulary, with every big list paged and every secondary section folded.

**Architecture:** One hub view (`Views/Scout/Index.cshtml`) serves `/scout`, `/players` and `/alliances` (same forms, type preselected). Search results page in SQL (`LIMIT/OFFSET` + a capped `COUNT`). Rosters, leaderboards and the kingdom list come from MightPulse in one call each (stored JSON copy or API page); they are sliced with the shared `Paged<T>`/`PageRequest` and rendered with `_Pager`. Per-member and per-hero detail sits in `kc-fold` rows. No new JS.

**Tech Stack:** ASP.NET Core MVC (.NET 10), Razor, Dapper/MySQL, Bootstrap 5.3.3 dark, xUnit with `SiteFactory`.

**Spec:** `docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md` (sections 6.3, 6.5, 6.7, 8; Appendix A "3 Scout"). Batch 1 plan for format: `docs/superpowers/plans/2026-11-23-kc-batch-1-foundation.md`.

## Global Constraints

- Worktree `.claude/worktrees/kc-scout`, branch `feature/kc-scout`, stacked on batch 1b (`feature/kc-paging`). One PR; **never merge**.
- Tests: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild --filter <...> -- xUnit.MaxParallelThreads=2` (never without those flags). Full suite once at the end, in the background.
- **Interfaces from batch 1b (consumed, not built here):** `Kingshot_Utils.Paging.PageRequest(int Page, int Size)` with `Offset`, `static From(int? page, int size)`; `Paged<T>(IReadOnlyList<T> Items, int Page, int Size, long Total)` with `Pages`, `HasPrev`, `HasNext`, `IsEmpty`, `FirstRow`, `LastRow`; `Views/Shared/_Pager.cshtml` with model `PagerVm.For(paged, "page")` (keeps the query string, hides when `Pages <= 1`); `kc-fold` markup `<details class="kc-panel kc-fold"><summary class="kc-fold-head">title + optional count chip</summary><div class="kc-fold-body">…</div></details>`; `SiteSettings.ListPageSize` (default 25, 5…100). If a name differs once 1b lands, follow 1b.
- Vocabulary from batch 1 (`site.css`): `kc-panel`, `kc-panel--gold`, `kc-hero`, `kc-sheen`, `kc-section-title`, `kc-btn`, `kc-btn--ghost`, `kc-chip`, `kc-code`, `kc-feed`, `kc-feed-row`, `kc-feed-icon--{gold,ember,win,enemy,info}`, `kc-feed-title`, `kc-feed-meta`, `kc-tiles`, `kc-tile`, `kc-tile-icon--{gold,ember,sage,crimson,violet,teal}`, `kc-split`, `kc-rise`, `kc-slide`. Tokens `--ks-*` (spec 6.2). Names and copy: "Kingdom Command", "قيادة المملكة".
- Spec 6.7: no unbounded list; page size only from `SiteSettings.ListPageSize` (nothing hard-codes a size); a closed heavy fold must not run its query until opened.
- CSS: all new rules go in ONE block at the end of `wwwroot/css/site.css`: `/* ==== kc batch 3: scout ==== */ … /* ==== end kc batch 3 ==== */`. Class prefix `sc-`. Strings: one block at the end of `Resources/SharedResource.resx` and `.ar.resx`: `<!-- kc batch 3 -->` … `<!-- end kc batch 3 -->`. Task 1 creates the three blocks (empty); later tasks append inside them.
- No new JS, no jQuery. Do not edit `site.js` (the sort-table script stays; other batches use it).
- Quality bar: 390px and 1280px, English and Arabic RTL, AA contrast, 44px targets, visible focus, reduced motion. Numbers, ids, tags stay LTR (`dir="ltr"`/`bdi`). Null stats stay "not available", never 0.
- Keep: every data-age label (`_DataStatus`), `_ApiProblem`, `retry-after` meta, removal-list behaviour (`data-removed-player`), feature gates (`player.lookup`, `player.compare`, `alliance.lookup`, `alliance.compare`, `player.location`, `player.heroes-gear`, `player.full-image`, `kingdom.browse-other`), link preview (`LinkPreview.Set`), `data-validation=` hooks, `data-search-*` hooks, `data-stat=` hooks, activity fields never shown.
- Do not touch: `Views/Shared/Components/History/*` and `HistoryViewComponent` (batch 2), `Views/Shared/_KingdomGoForm.cshtml` (Events/KvK use it), `Views/Shared/_SearchSuggest.cshtml` markup (Home uses it; only its CSS may be re-skinned inside the batch block).

## Lists on these pages and how each is bounded (goes in the PR body)

| List | Source | Bound |
|---|---|---|
| Player search results | `search_players` (MySQL) | SQL `LIMIT @take OFFSET @offset` + capped `COUNT`; size `ListPageSize`; reach `SearchMaxResults` |
| Alliance search results | `search_alliances` (MySQL) | same |
| Search suggestions | `search_*` | existing `LIMIT SearchSuggestResults` (unchanged) |
| Kingdom list | MightPulse `kingdoms` page call | API `page`+`size=ListPageSize`; one page per request |
| Alliance roster | one stored/API alliance copy (no SQL table exists) | alliance size is capped by the game; sorted server-side, only `ListPageSize` rows rendered per page; per-member detail in `kc-fold` rows |
| Leaderboard rows | one ranks call, the existing request limit of 100 | sliced to `ListPageSize` per page |
| Player ranks | `LeaderboardCatalog.All` | fixed 26 |
| Heroes, hero gear, governor gear | the profile copy | per-hero `kc-fold`; whole section a closed `kc-fold`; gear already folded |
| Kingdom board links | `LeaderboardCatalog.All` | fixed 26, in four grouped folds |
| Player compare | batch call | `IdParsing.MaxCompareIds` = 50, the API's own batch cap; not paged because a comparison must show all chosen players; client sort stays |
| Alliance compare | two alliance copies | fixed: 4 overview rows, `AllianceCompare.TcBucketLabels`, 10 power bands |
| Embedded History | `HistoryService` (MySQL) | closed fold; the component runs only when the URL has `?open=history` |

## Review Focus

1. **Page past the end** (`/players/search?q=x&page=99`, `/alliances/1241/NAM?page=40`, board `?page=9`): redirect to the last page, never an empty page with no way back. Pinned Tasks 2, 4, 5.
2. **Search matching more rows than the reach cap**: total shown is the cap, offsets never read past it, the count query itself is capped. Pinned Task 2.
3. **Roster with null power/kills/TC and removed members**: nulls sort last in both directions, removed members keep their rank slot and show no name or link. Pinned Task 5.
4. **Hidden feature** (`player.lookup` hidden): hub drops the Players switch; `/scout` still works for the rest; compare/heroes gates still strip data before the view. Pinned Tasks 1, 6.
5. **Arabic visitor**: hub, results and roster mirror; tags/ids stay LTR. Pinned by `ar` render tests in Tasks 1, 3, 5 plus Task 8 screenshots.

---

### Task 1: Scout hub (`/scout`), navigation, shared blocks

**Files:**
- Create: `Kingshot-Utils/Controllers/ScoutController.cs`, `Kingshot-Utils/Features/Scout/ScoutViewModels.cs`, `Kingshot-Utils/Views/Scout/Index.cshtml`, `Kingshot-Utils/Views/Scout/_KingdomGo.cshtml`
- Modify: `Features/SiteNavigation.cs`, `Controllers/PlayersController.cs` (`Index`, `Lookup` and `Compare` invalid branches), `Controllers/AlliancesController.cs` (`Index`, `Lookup`, `Compare`, `Details` invalid branches), `Controllers/KingdomsController.cs` (`Go` invalid branch), `wwwroot/css/site.css`, `Resources/SharedResource.resx`, `.ar.resx`
- Delete: `Views/Players/Index.cshtml`, `Views/Alliances/Index.cshtml`
- Test: `Kingshot-Utils.Tests/Features/ScoutHubTests.cs` (new); update `SiteNavigationTests.cs`, `PlayersPagesTests.cs`, `AlliancesPagesTests.cs`

**Interfaces:**
- Produces, in `Kingshot_Utils.Features.Scout`:
  `public sealed record ScoutHubVm(string Type, IReadOnlyList<string> Types, PlayersIndexVm Players, AlliancesIndexVm Alliances, string? GoValue, bool GoInvalid, Kingshot_Utils.Accounts.HomeChoice? Home)`. `Type` is `"players"`, `"alliances"` or `"kingdoms"`; `Types` is the visible subset in that order.
  `public static class ScoutHub { public static string ResolveType(string? requested, IReadOnlyList<string> visible); }` returns `requested` if visible, else `visible[0]`.
  `ScoutController`: `[Route("scout")]`, `Index(string? type, string? a, string? b, CancellationToken)`; `a`/`b` prefill the alliance-compare sides. No rate limiting (no API call).
  Other controllers return `View("~/Views/Scout/Index.cshtml", vm)` so their old validation echoes (`LookupInvalid`, `CompareInvalid`, `GoInvalid`) still render.
- Consumes: `IAccessService.GateAsync("player.lookup" | "alliance.lookup")` (Hidden removes that type), `HomeKingdomResolver.ResolveAsync()` → `HomeChoice(Kid, Tag, Personal)`.

Layout of `Views/Scout/Index.cshtml` (mockup D): a `kc-hero` (title, lede, `kc-sheen`) holding the **type switch**: `<nav class="sc-switch">` of up to three `<a class="sc-switch-item" href="/scout?type=players" aria-current="page">` links (no JS, linkable, ≥ 44px). Below it a `kc-panel` with the forms of the chosen type:
- players: `Views/Players/_LookupForm` (name or ID, with suggestions); then a closed `kc-fold` "Compare players" holding `Views/Players/_CompareForm` (`id="compare-ids"` stays).
- alliances: `Views/Alliances/_SearchForm`; closed `kc-fold` `Scout.Fold.ExactLookup` holding `Alliances/_LookupForm`; `kc-fold` "Compare alliances" (`id="compare"`, open when `CompareInvalid` or `a`/`b` given) holding `Alliances/_CompareForm` prefilled.
- kingdoms: `Views/Scout/_KingdomGo.cshtml` (own copy of the go form: same ids, `action="/kingdoms/go"`, `data-validation="KingdomGo"`) and a `kc-btn kc-btn--ghost` "Browse all kingdoms" → `/kingdoms`.
Then "Quick links" as `kc-tiles` (links only, no API call, no numbers): Your kingdom {Kid} → `/kingdoms/{Kid}` and Strongest governors → `/kingdoms/{Kid}/boards/personal_power` (only when `Home` is set); Browse all kingdoms; Compare players → `/scout?type=players#compare-ids`; Compare alliances → `/scout?type=alliances#compare`. Tiles of a hidden feature are not rendered.

- [ ] **Step 1: Failing tests** in `ScoutHubTests`:
  - `Scout_without_type_shows_players_forms_and_makes_no_api_call`: GET `/scout` → 200; contains `action="/players/lookup"`, `class="sc-switch"`, `aria-current="page"`; `fake.TotalCalls == 0`.
  - `Scout_type_alliances_shows_search_lookup_and_compare`: `/scout?type=alliances&a=1241:NAM` contains `action="/alliances/search"`, `action="/alliances/lookup"`, `action="/alliances/compare"`, `value="1241:NAM"`.
  - `Scout_type_kingdoms_shows_go_form`: contains `action="/kingdoms/go"`.
  - `Unknown_type_falls_back_to_first_visible`: `/scout?type=zzz` shows the players form.
  - `Hidden_player_lookup_drops_the_players_switch`: gate `player.lookup` hidden (pattern from `Access/FeatureGatingTests`); `/scout` has no `type=players` link and shows the alliances form.
  - `Old_entry_pages_render_the_hub`: `/players` contains `action="/players/compare"` and `sc-switch`; `/alliances` contains `action="/alliances/compare"`; `/players/lookup?id=%25%25` still contains `data-validation="GovernorId"`.
  - `Scout_renders_in_arabic_rtl`: Arabic culture cookie → `dir="rtl"` and `قيادة المملكة` in `<title>`.
  - `SiteNavigationTests`: scout tab `Href == "/scout"` (also when two sections are hidden; update the two existing tests); `TabFor("scout") == "scout"`; `IsKnownSection("scout")`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~ScoutHubTests|FullyQualifiedName~SiteNavigationTests"`; expect FAIL.
- [ ] **Step 3:** Implement. `SiteNavigation`: scout spec `Href = "/scout"`; add `["scout"]="scout"` to `TabOfSection`. Create the three delimited blocks and add the Task 1 strings below plus `.sc-switch`, `.sc-switch-item[aria-current="page"]` (gold fill, dark ink), `.sc-hub`. Delete the two old Index views; adjust existing assertions in `PlayersPagesTests`/`AlliancesPagesTests` only where markup they pin moved (the form `action=` hooks stay).
- [ ] **Step 4:** Re-run the filter plus `PlayersPagesTests|AlliancesPagesTests|ShellTests`; expect PASS.
- [ ] **Step 5:** Commit `Scout hub: /scout with a type switch; /players and /alliances reuse it`.

**Resource keys for Task 1** (en | ar):
- `Scout.Title` Scout | الاستكشاف
- `Scout.Lede` Find any player, alliance or kingdom this site knows about. | ابحث عن أي لاعب أو تحالف أو مملكة يعرفها هذا الموقع.
- `Scout.Type.Label` What are you looking for? | عمّ تبحث؟
- `Scout.Type.players` Players | اللاعبون
- `Scout.Type.alliances` Alliances | التحالفات
- `Scout.Type.kingdoms` Kingdoms | الممالك
- `Scout.Fold.ExactLookup` Know the kingdom and tag? | تعرف المملكة والوسم؟
- `Scout.Jump.Title` Quick links | روابط سريعة
- `Scout.Jump.YourKingdom` Your kingdom {0} | مملكتك {0}
- `Scout.Jump.YourBoard` Strongest governors in kingdom {0} | أقوى الحكام في المملكة {0}
- `Scout.Jump.Browse` Browse all kingdoms | تصفح كل الممالك
- `Scout.Jump.ComparePlayers` Compare players | قارن اللاعبين
- `Scout.Jump.CompareAlliances` Compare alliances | قارن التحالفات

### Task 2: SQL-paged player and alliance search

**Files:**
- Modify: `Kingshot-Utils/Search/SearchIndex.cs`, `Settings/SiteSettings.cs` (`SearchMaxResults` default 25 → 100; comment: "most matches one search can reach, across all its pages"), `Controllers/PlayersController.cs` (`Search`), `Controllers/AlliancesController.cs` (`Search`), `Features/Players/PlayerViewModels.cs` (`PlayerSearchVm`), `Features/Alliances/AllianceViewModels.cs` (`AllianceSearchVm`)
- Test: `Kingshot-Utils.Tests/Features/SearchPagingTests.cs` (new); update `SearchTests.cs`

**Interfaces:**
- Produces on `SearchIndex`:
  `Task<Paged<PlayerHit>> SearchPlayersPagedAsync(string q, PageRequest request, int reachCap, CancellationToken ct = default)`
  `Task<Paged<AllianceHit>> SearchAlliancesPagedAsync(string q, PageRequest request, int reachCap, CancellationToken ct = default)`
  Same ordering as `SearchPlayersAsync`/`SearchAlliancesAsync` (keep those for suggestions; share the SQL builder so ordering cannot drift). `Total = min(matches, reachCap)`. Data query ends `LIMIT @take OFFSET @offset` with `take = clamp(reachCap - offset, 0, size)`. Count query: `SELECT COUNT(*) FROM (<same UNION selecting only the key column> LIMIT @reachCap) c`. Blank `q` → empty `Paged` (Total 0).
  `PlayerSearchVm(string Query, Paged<PlayerHit> Hits, bool TooShort, int MinChars)` and `AllianceSearchVm(string Query, Paged<AllianceHit> Hits, bool Empty)` (the `MaxResults` parameter goes).
- Controllers: `Search(string? q, int? page, CancellationToken)`; `PageRequest.From(page, s.ListPageSize)`; when `Hits.IsEmpty && Hits.Total > 0 && Hits.Page > 1` → `RedirectToAction(nameof(Search), new { q = text, page = Hits.Pages })`.

- [ ] **Step 1: Failing tests** in `SearchPagingTests` (seed 60 `player:governor:` copies named `Zedd 1`…`Zedd 60` the way `SearchTests` does):
  - `Page_two_returns_the_next_slice_and_total`: `SearchPlayersPagedAsync("Zedd", new PageRequest(2, 25), 200)` → `Items.Count == 25`, `Total == 60`, `Pages == 3`, ids disjoint from page 1.
  - `Last_page_is_short`: page 3 → 10 items.
  - `Reach_cap_bounds_total_and_offset`: cap 30 → `Total == 30`; page 2 has 5 items; page 3 empty.
  - `Page_never_returns_more_than_its_size`: size 7 → 7 items.
  - `Alliance_paging_matches`: 30 alliances (copies of the `alliance_full.json` fixture with changed tags) → size 10 page 3 has 10 items; cap 15 → total 15.
  - `Blank_query_is_empty`.
  - HTTP: `/players/search?q=Zedd&page=2` contains `data-search-count="60"` (cap raised in the test) and exactly 25 `data-search-player=`; `/players/search?q=Zedd&page=99` → 302 to `/players/search?q=Zedd&page=3`.
  - In `SearchTests.Search_pages_list_matches_and_follow_the_settings` keep the capped assertions (`data-search-count="5"`, 5 rows): the value is now `Total`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~SearchPagingTests|FullyQualifiedName~SearchTests"`; expect FAIL.
- [ ] **Step 3:** Implement; reuse the existing `LIKE`/`MATCH` parts, add `@take`, `@offset`, `@reachCap`. Update the two search views minimally to read `Hits.Items` so the build passes (Task 3 redesigns them).
- [ ] **Step 4:** Re-run the filter plus `SearchSuggestTests`; expect PASS.
- [ ] **Step 5:** Commit `Search results page in SQL with a capped count`.

### Task 3: Search result pages (players and alliances)

**Files:**
- Modify: `Views/Players/Search.cshtml`, `Views/Alliances/Search.cshtml`, `Views/Players/_LookupForm.cshtml`, `Views/Alliances/_SearchForm.cshtml` (classes only), `wwwroot/css/site.css` (batch block), resx blocks
- Test: `Features/SearchPagesTests.cs` (new); update `SearchTests.Search_results_show_compact_power_with_exact_title` if the markup it pins moved

**Interfaces:** consumes `PlayerSearchVm`/`AllianceSearchVm` (Task 2), `PagerVm.For(vm.Hits, "page")`, `_CopyButton`, `Html.CompactNumber`.

Markup: the search form sits in a `kc-panel`. Results are `<ul class="kc-feed sc-results">` of `<li class="sc-row" data-search-player="{id}">` (alliances: `data-search-alliance="{kid}:{tag}"`). A row is a grid: round icon tile (`kc-feed-icon--gold` players, `--ember` alliances, with the name's first letter), body (name link `/players/{id}` with `dir="auto"`; meta line: kingdom link `/kingdoms/{kid}`, `[TAG]` link `/alliances/{kid}/{tag}` in `dir="ltr"`, id + `_CopyButton`), aside (compact power with the exact `title`). Links are siblings, never nested. Count line `data-search-count="@Total"` using `Search.Found`, or `Search.ShowingFirst` when `Total >= SearchMaxResults`. `_Pager` under the list. A cross-link under the results: players page offers "Search alliances for “q”", alliances page the reverse. Keep `data-search-short`, `data-search-empty` and the `Search.StoredOnly` note.

- [ ] **Step 1: Failing tests** in `SearchPagesTests` (seed as Task 2):
  - `Results_are_rows_with_sibling_links`: `/players/search?q=Zedd` contains `class="sc-row"` and `href="/players/55555551"`; regex `<a[^>]*>(?:(?!</a>).)*<a ` (Singleline) does not match.
  - `Pager_shows_on_many_results_and_keeps_q`: contains a link with `page=2` and `q=Zedd`.
  - `Pager_hidden_for_few_results`: `/players/search?q=Scorpio` has no pager root element.
  - `Cross_link_between_kinds`: players page contains `href="/alliances/search?q=Zedd"`.
  - `Alliance_results_rows`: `/alliances/search?q=NewAge` contains `data-search-alliance="1241:NAM"`.
  - `Search_results_render_in_arabic`: `dir="rtl"`; the tag sits inside `dir="ltr"`.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SearchPagesTests`; expect FAIL.
- [ ] **Step 3:** Implement views and the `sc-results`/`sc-row` CSS (min row height 44px, gold focus ring, aside stays LTR, aside drops under the body below 576px).
- [ ] **Step 4:** Re-run with `SearchTests|SearchSuggestTests|PlayersPagesTests`; expect PASS.
- [ ] **Step 5:** Commit `Search results as paged rows`.

**Resource keys** (en | ar): `Scout.Results.CrossAlliances` Search alliances for “{0}” | ابحث عن تحالفات باسم «{0}»; `Scout.Results.CrossPlayers` Search players for “{0}” | ابحث عن لاعبين باسم «{0}».

### Task 4: Kingdoms (paged list, grouped boards, paged leaderboard)

**Files:**
- Create: `Kingshot-Utils/Features/Kingdoms/BoardGroups.cs`, `Kingshot-Utils/Features/ListSlice.cs`
- Modify: `Features/Kingdoms/KingdomService.cs`, `KingdomViewModels.cs`, `Controllers/KingdomsController.cs`, `Views/Kingdoms/Index.cshtml`, `Details.cshtml`, `Leaderboard.cshtml`; delete `Views/Kingdoms/_SortHead.cshtml` if no other view uses it (grep first; `Players/Compare` inlines its own); `site.css` block, resx blocks
- Create (shared with Task 5, create here if not yet present): `Views/Scout/_HistoryFold.cshtml` (see Task 5)
- Test: `Features/KingdomPagingTests.cs` (new); update `KingdomServiceTests.cs` (line 61) and `KingdomsPagesTests.cs` (`Kingdom_list_paginates`)

**Interfaces:**
- Produces:
  `public static class ListSlice { public static Paged<T> Page<T>(IReadOnlyList<T> all, PageRequest request); }` — `Items = all.Skip(request.Offset).Take(request.Size)`, `Total = all.Count`.
  `KingdomService.ListAsync(PageRequest request, CancellationToken ct)` → `PageResult<Paged<KingdomListItemVm>>`; calls `client.GetKingdomsAsync(request.Page, request.Size)`; `Total = dto.Count ?? (dto.Pages ?? 1) * request.Size`. Remove `KingdomService.PageSize` and `KingdomListVm`.
  `KingdomsIndexVm(PageResult<Paged<KingdomListItemVm>> Page, string? GoValue = null, bool GoInvalid = false)`.
  `KingdomBoardPageVm(int Kid, string Slug, PageResult<BoardVm> Page, IReadOnlySet<string>? RemovedIds, Paged<BoardRowVm>? Rows)`; controller `Board(int kid, string slug, int? page, …)` slices `Page.Model.Rows` with `ListSlice.Page` and redirects to the last page when past the end.
  `public static class BoardGroups { public sealed record Group(string Id, string TitleKey, string Tile, bool OpenByDefault, IReadOnlyList<string> Slugs); public static readonly IReadOnlyList<Group> All; }` with exactly:
  - `alliances` (`Scout.Kingdom.Group.Alliances`, tile `gold`, open): `alliance_power, alliance_kills`
  - `governors` (`Scout.Kingdom.Group.Governors`, `ember`, open): `personal_power, kills, troop_power, building_power, research_power, pet_power, master_power`
  - `heroes` (`Scout.Kingdom.Group.Heroes`, `violet`, closed): `single_hero, hero_total, hero_no_equip, hero_equip, gov_gear, gov_charm`
  - `trials` (`Scout.Kingdom.Group.Trials`, `teal`, closed): `town_center, rebel_conquest, island_prosperity, migrant_score, mystic_trial, coliseum, forest_of_life, crystal_cave, knowledge_nexus, molten_fort, radiant_spire`
- Controllers: `Index(int? page)`/`Go` build `PageRequest.From(page, (await settings.GetAsync()).ListPageSize)` (inject `ISiteSettingsService`).

Designs. **List** (`/kingdoms`): `kc-hero` with the go-by-id form (existing ids and `data-validation="KingdomGo"`) and a "Your kingdom" chip when `HomeKingdomResolver` has a home; below it `<ul class="kc-feed sc-results">` rows: banner tile, "Kingdom 1241" link + name, power, power-rank chip, players and alliances counts; `_Pager`; keep `_DataStatus`, `_ApiProblem`, `retry-after`. Client sort removed (it would sort one page); API order kept. **Details**: `kc-hero` (banner via `_ProfileImage`, kingdom number with `_CopyButton`, name, `_DataStatus`) with the four stats (`data-stat=` hooks kept); concentration meters kept (`data-block="concentration"`, `data-concentration`); "Leaderboards" as four `kc-fold` groups from `BoardGroups` (`data-board-group="{id}"`, count chip, each link keeps `class="board-link"` with name and total); "Facts" a closed `kc-fold`; History via the fold helper. **Leaderboard**: hero with board name, back link, `CapturedAt` (`data-local`), the board picker form (select of 26, kept); rows `<li class="sc-row">` with rank numeral (top 3 tinted, `cell-rank--top` hook kept), name or tag with `AllianceColour.CssClass`, score aside; removed players keep `data-removed-player`; `_Pager`.

- [ ] **Step 1: Failing tests** in `KingdomPagingTests`:
  - `ListSlice_pages_and_totals`: 60 ints, `PageRequest(3, 25)` → 10 items, `Total 60`, `Pages 3`.
  - `BoardGroups_cover_every_board_once`: sorted `BoardGroups.All.SelectMany(g => g.Slugs)` equals sorted `LeaderboardCatalog.All.Select(b => b.Slug)`, no duplicates.
  - `Kingdom_list_asks_the_api_for_the_configured_size`: save `ListPageSize = 10`; GET `/kingdoms?page=2` → `fake.KingdomsRequests` is a single `(2, 10)`; default settings → `(1, 25)`.
  - `Kingdom_page_groups_all_26_boards_in_folds`: 26 `class="board-link"`; four `data-board-group=`; the `heroes` and `trials` folds have no `open` attribute.
  - `Leaderboard_renders_only_one_page_of_rows`: a `RanksDto` of 60 rows, `ListPageSize = 25` → exactly 25 `<li class="sc-row"`; `?page=3` → 10; `?page=9` → 302 to `?page=3`.
  - `Leaderboard_keeps_removed_player_rows`: row has `data-removed-player`, no `/players/` link for that id.
  - Update `KingdomServiceTests` to call `ListAsync(new PageRequest(2, 24), ct)` and assert the request `(2, 24)`; update `Kingdom_list_paginates` to assert hrefs by regex `href="[^"]*page=1"` and `href="[^"]*page=3"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~KingdomPagingTests|FullyQualifiedName~KingdomServiceTests|FullyQualifiedName~KingdomsPagesTests"`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run; expect PASS (also `Every_board_has_en_and_ar_label`, `Kingdom_page_links_all_26_boards`).
- [ ] **Step 5:** Commit `Kingdom list, board groups and leaderboard, paged and folded`.

**Resource keys** (en | ar): `Scout.Kingdom.Group.Alliances` Alliance boards | لوحات التحالفات; `Scout.Kingdom.Group.Governors` Governor power | قوة الحكام; `Scout.Kingdom.Group.Heroes` Heroes and gear | الأبطال والعتاد; `Scout.Kingdom.Group.Trials` Progress and trials | التقدم والتحديات; `Scout.Kingdom.YourKingdom` Your kingdom | مملكتك.

### Task 5: Alliance details and roster (paged, server-sorted, member folds)

**Files:**
- Create: `Kingshot-Utils/Features/Alliances/RosterPaging.cs`, `Kingshot-Utils/Views/Scout/_HistoryFold.cshtml` (if Task 4 has not)
- Modify: `Features/Alliances/AllianceViewModels.cs` (`AllianceDetailsPageVm`), `Controllers/AlliancesController.cs` (`Details`), `Views/Alliances/Details.cshtml`, `Views/Shared/Components/WatchButton/Default.cshtml` (classes only: `kc-btn kc-btn--ghost`, 44px; forms and `data-watch` unchanged), `site.css` block, resx blocks
- Test: `Features/RosterPagingTests.cs` (new); update `AlliancesPagesTests.Details_shows_info_and_a_sortable_roster` and `Details_renders_in_arabic_rtl`

**Interfaces:**
- Produces:
  `public enum RosterSort { Power, Kills, TownCenter, Rank, Name }`
  `public static class RosterPaging { public static RosterSort ParseSort(string? s); public static bool ParseDescending(string? dir, RosterSort sort); public static Paged<AllianceMemberVm> Page(IReadOnlyList<AllianceMemberVm> roster, RosterSort sort, bool descending, PageRequest request); }` — `ParseSort` accepts `power|kills|tc|rank|name`, unknown → `Power`; `ParseDescending` honours `asc`/`desc`, default descending for Power, Kills, TownCenter and ascending for Rank, Name; nulls sort last in both directions; ties break by `GovernorId` ascending (stable pages).
  `AllianceDetailsPageVm` gains `Paged<AllianceMemberVm>? Members`, `RosterSort Sort`, `bool Descending`, `bool OpenHistory`. Controller: `Details(int kid, string tag, string? sort, string? dir, int? page, string? open, CancellationToken)`; `OpenHistory = open == "history"`; past-the-end page → redirect to the last page keeping `sort`/`dir`.
  `Views/Scout/_HistoryFold.cshtml`, model `HistoryFoldVm(bool Open, string Kind, long? GovernorId, long? Uid, int? Kid, string? Tag, long? Aid)` (in `Kingshot_Utils.Features.Scout`): a `kc-fold` titled `Scout.Fold.History`, `id="history"`, `open` only when `Open`; closed body is the hint plus `<a class="kc-btn kc-btn--ghost" href="?open=history#history" data-history-load>`; open body is `await Component.InvokeAsync("History", …)` with the same arguments as today. The query string is rebuilt keeping `sort`/`dir`/`page`.

Layout: `kc-hero` with flag, `[TAG]` + name (`ally-c{n}` class and `ally-swatch` kept), kingdom chip, leader line (removed leader keeps `data-removed-player`), WatchButton, quiet-members link (same two conditions as today), `_DataStatus`; stat trio power / power rank / members (`data-stat=` kept); compare becomes a `kc-btn kc-btn--ghost` to `/scout?type=alliances&a={kid}:{tag}#compare` (not rendered when `alliance.compare` is Hidden). **Roster**: sort chips (`<a class="kc-chip" href="?sort=power&dir=desc">` for Power, Kills, Town Center, Rank, Name; active one `aria-current="true"`, toggles direction, drops `page`), then `<ul class="sc-roster">` of `<li><details class="kc-panel kc-fold sc-member">`: summary = avatar (`AvatarUrl`, else initial), name, `rank-tag`, power; from 768px also Kills and Town Center columns in the summary. Body: definition list (Kills, Town Center, Rank, governor id + `_CopyButton`) and a `kc-btn kc-btn--ghost` "Open profile". Removed members: no body, name replaced by `Players.RemovedName`, row keeps `data-removed-player`. `_Pager` below, then the History fold.

- [ ] **Step 1: Failing tests** in `RosterPagingTests`:
  - `Default_sort_is_power_descending_with_nulls_last` (powers 5, null, 9 → 9, 5, null).
  - `Ascending_puts_nulls_last_too`.
  - `Kills_tc_rank_and_name_sorts` (one assertion each; Rank ascending by default).
  - `Ties_break_by_governor_id`.
  - `Page_slices_to_size_and_reports_total`: 100 members, `PageRequest(2, 25)` → 25 items, `Total 100`, `Pages 4`.
  - `ParseSort_unknown_is_power`.
  In `AlliancesPagesTests`:
  - `Details_shows_a_member_fold_per_row`: each fixture roster row is `class="kc-panel kc-fold sc-member"`; no `data-sortable`; `href="/players/134423818"`, `KungfuQwerty` and the exact kills `110591010` (in a `title`) present.
  - `Details_roster_pages_by_list_page_size`: `ListPageSize = 5`, 12-member roster built from the fixture → 5 `sc-member`; `?page=3` → 2; `?page=9` → 302 to `?page=3`.
  - `Details_sort_param_orders_rows`: `?sort=name&dir=asc` lists names alphabetically.
  - `Details_history_is_not_loaded_until_asked`: without `open` the fold has no `open` attribute and the History component's root class is absent; with `?open=history` and two seeded snapshot days it is present.
  - `Removed_member_row_has_hook_and_no_link`: seed `PlayerRemovals` the way `Privacy/` tests do.
  - `Details_renders_in_arabic_rtl`: `dir="rtl"`.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RosterPagingTests|FullyQualifiedName~AlliancesPagesTests"`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run with `AllianceServiceTests` and `--filter FullyQualifiedName~Watch`; expect PASS.
- [ ] **Step 5:** Commit `Alliance page: hero, paged roster with member folds`.

**Resource keys** (en | ar): `Scout.Roster.Open` Open profile | افتح الملف; `Scout.Fold.History` History | السجل; `Scout.History.Load` Load history | عرض السجل; `Scout.History.Hint` History loads only when you ask for it, to keep this page light. | لا يُحمَّل السجل إلا عند طلبه لتبقى هذه الصفحة خفيفة.; `Scout.Roster.SortLabel` Sort members by | رتّب الأعضاء حسب; `Scout.Roster.Name` Name | الاسم.

### Task 6: Player profile, player compare, alliance compare, removed page

**Files:**
- Modify: `Views/Players/Profile.cshtml`, `_HeroCard.cshtml`, `Compare.cshtml`, `Removed.cshtml`, `Views/Alliances/Compare.cshtml`, `Controllers/PlayersController.cs` (`Profile` gets `string? open`), `Features/Players/PlayerViewModels.cs` (`PlayerProfilePageVm.OpenHistory`, `bool`, init), `Features/Alliances/AllianceViewModels.cs` (`AllianceCompareVm` gains `double? SplitPercentForA`), `Features/Alliances/AllianceCompare.cs` (fill it), `site.css` block, resx blocks
- Test: `Features/ScoutProfileTests.cs` (new), `Features/AllianceCompareSplitTests.cs` (new); update `PlayersPagesTests`, `AlliancesPagesTests.Compare_renders_both_sides_with_buckets_and_tags_as_given`, `UxPassTests` (folded hero gear) where markup moved

**Interfaces:** consumes `HistoryFoldVm` (Task 5). `SplitPercentForA` = `A.TotalPower / (A.TotalPower + B.TotalPower) * 100`, null unless both totals are known and > 0.

Designs. **Profile**: `kc-hero`: avatar, name, id with copy, kingdom chip, alliance chip with rank label (plain text when no kingdom, as today), WatchButton, `_DataStatus`; headline stats power, kills, town center big, plus VIP and coordinates (gate behaviour unchanged; `data-stat`/`data-gated` hooks and the `Players.Stats` `dl` kept). Open: **Ranks** (table kept, fixed 26, `cell-rank--top` kept). Closed folds: **Heroes (N)** whose body is a stack of per-hero `kc-fold` rows (summary: icon, name, level, stars; body: skills, exclusive gear, gear table, still folded as today — the Nov 15 fix); **Governor gear (N)**; **History** via the fold helper. Sections absent when the gate is Hidden, `_FeatureGate` when restricted (data already removed in the controller). `LinkPreview.Set` kept. **Player compare**: `kc-hero` summary (found of asked, total power, total kills: real values), the Pending/NotFound/Failed notices unchanged (`data-problem=` hooks), results table kept with `data-sortable` (bounded at 50) in a `kc-panel`, "Compare again" as a `kc-fold`. **Alliance compare**: `kc-hero` "versus": both sides with colour swatch, tag, name, linked; a `kc-split` bar (`style="--kc-split: {pct}%"`, `role="img"`, `aria-label` from `Scout.Compare.ShareLabel`) only when `SplitPercentForA` is set; overview table open; "Town Center levels" open fold; "Power spread" closed fold; "Compare again" fold. **Removed**: `kc-panel` with the same message and `data-player-removed`.

- [ ] **Step 1: Failing tests**:
  `ScoutProfileTests` (fake `Player` returns `player_full.json`):
  - `Profile_hero_shows_headline_stats_and_keeps_hooks`: `kc-hero`, `data-stat="power"`, `data-stat="kills"`, `data-stat="town-center"`, the id with a copy button.
  - `Profile_heroes_are_folded_per_hero_and_closed`: one hero `kc-fold` per fixture hero, the section fold has no `open`, hero names still in the HTML.
  - `Profile_hides_gated_data_before_the_view`: `player.heroes-gear` Hidden → no hero names; `player.location` restricted → no `X ` coordinates.
  - `Profile_history_runs_only_when_asked`: without `open` no history marker and a `?open=history` link; with it and seeded history, the marker.
  - `Profile_never_shows_activity_fields` (keep the existing assertion).
  - `Player_compare_summary_shows_totals`: `data-sortable` present, total power text present, one batch call.
  - `Removed_profile_is_410_with_hook`.
  `AllianceCompareSplitTests`: `Split_is_share_of_combined_power` (A 300, B 100 → 75.0); `Split_is_null_when_a_total_is_unknown_or_zero`.
  In `AlliancesPagesTests`: `Compare_shows_split_bar_only_when_both_totals_known` (`--kc-split:` between 0 and 100; absent when one power is missing).
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~ScoutProfileTests|FullyQualifiedName~AllianceCompareSplitTests|FullyQualifiedName~PlayersPagesTests|FullyQualifiedName~AlliancesPagesTests|FullyQualifiedName~UxPassTests"`; expect FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Re-run; expect PASS.
- [ ] **Step 5:** Commit `Player profile, compare pages and removed page in Kingdom Command style`.

**Resource keys** (en | ar): `Scout.Compare.ShareLabel` Share of combined power: {0}% to {1}, {2}% to {3} | حصة القوة المشتركة: {0}% لـ {1}، و{2}% لـ {3}; `Scout.Compare.Versus` versus | مقابل; `Scout.Profile.HeroesFold` Heroes | الأبطال; `Scout.Profile.GearFold` Governor gear | عتاد الحاكم.

### Task 7: CSS audit, old CSS cleanup, function checklist

**Files:** Modify `wwwroot/css/site.css`; Test `Kingshot-Utils.Tests/Features/SiteCssTests.cs` (batch 1 file; add cases)

- [ ] **Step 1: Failing tests** (append to `SiteCssTests`):
  - `Batch3_block_is_delimited_and_at_the_end`: `/* ==== kc batch 3: scout ==== */` precedes `/* ==== end kc batch 3 ==== */`, and only other `kc batch` blocks follow it.
  - `Batch3_block_has_no_raw_colours`: inside the block no `#hex` or `rgb(` outside `var(` fallbacks (batch 1's rule).
  - `Batch3_motion_stops_under_reduced_motion`: every `@keyframes` in the block is named `kc-*` or `sc-*`, and the existing reduced-motion rule still precedes the end of the file.
  - Existing `Every_custom_property_used_is_defined` still passes.
- [ ] **Step 2:** Run `--filter FullyQualifiedName~SiteCssTests`; expect FAIL for any missing piece.
- [ ] **Step 3:** Delete old CSS no view still uses. For each selector grep `Views/` first. Candidates: `.roster-sort*`, `.roster-sub*`, `.roster-table`, `.pager`, `.pager-link*`, `.pager-where` (only if 1b removed its own use and no other view uses them), `.board-links`/`.board-link*` (keep if the new groups reuse them), `.panel-pair` (delete if only the two old Index views used it), `.fact-list`. Delete only on zero hits.
- [ ] **Step 4:** Re-run `SiteCssTests` plus the whole batch filter (`ScoutHub|SearchPaging|SearchPages|KingdomPaging|RosterPaging|ScoutProfile|AllianceCompareSplit|PlayersPages|AlliancesPages|KingdomsPages|SiteNavigation|Shell`); expect PASS.
- [ ] **Step 5:** Commit `Scout CSS block and cleanup of unused old rules`.

**Function checklist: every function on the old pages and where it lives now** (tick each in the PR body):

| Old function | Now |
|---|---|
| Players/Index: lookup by id or name, compare-ids form, validation echo | `/scout?type=players` (also `/players`); same forms, same `data-validation` hooks |
| Alliances/Index: kingdom+tag lookup, name/tag search, compare form | `/scout?type=alliances` (also `/alliances`); lookup in a fold |
| Kingdoms/Index: go-by-id, list, pager, client sort | `/kingdoms` hero form + paged rows; client sort dropped (paged list), API order |
| Player search page, suggest endpoints, stored-only note, too-short and empty states | Task 3 rows; suggest endpoints untouched |
| Alliance search page | Task 3 |
| Player profile: avatar/full-image gate, id + copy, kingdom, alliance + rank, watch button, data status, stats, location gate, ranks, gov gear, heroes (folded gear), history, link preview, 404/pending/stale, removed 410 | Task 6 (same gates and hooks) |
| Alliance details: flag/full image, tag + colour, leader (removed-safe), kingdom link, watch button, quiet link (two conditions), data status, 3 stats, compare link, roster (rank label, power, kills, TC, copy id, removed rows, sort), history | Task 5 (sort is now server-side chips) |
| Alliance compare: overview, TC buckets, power spread, compare-again, validation | Task 6 |
| Player compare: found count, data status, pending/not-found/failed notices, sortable table with totals, compare-again | Task 6 |
| Kingdom details: banner, stats, concentration, facts, 26 board links with totals, history | Task 4 |
| Leaderboard: board picker, captured-at, alliance and player boards, removed rows, colours, back link | Task 4 |
| Watch button add/remove | Task 5 (classes only) |

### Task 8: Screenshots, full suite, PR notes

**Files:** none (screenshots go to git-ignored `.superpowers/shots/batch-3/`)

- [ ] **Step 1:** Run the app: `$env:Jobs__Enabled='false'; dotnet run --project Kingshot-Utils --artifacts-path .runbuild --urls http://localhost:5199`.
- [ ] **Step 2:** With Playwright capture each page at 390×844 and 1280×800 in English and Arabic (cookie `.AspNetCore.Culture=c=ar|uic=ar`) into `.superpowers/shots/batch-3/<page>-<width>-<lang>.png`: `/scout`, `/scout?type=alliances`, `/scout?type=kingdoms`, `/players`, `/alliances`, `/players/search?q=a`, `/alliances/search?q=a`, `/kingdoms`, `/kingdoms/1241`, `/kingdoms/1241/boards/personal_power`, `/players/183828662`, `/alliances/1241/NAM`, `/players/compare?ids=183828662`, `/alliances/compare?a=1241:NAM&b=1241:ULU`. Pages that need a live API key or a database row the dev site lacks (profiles, alliance, kingdom and board pages, compare) are listed for the owner instead, each with the test that covers it.
- [ ] **Step 3:** Check by eye: 44px targets, focus ring on switch, rows, folds and pager, reduced motion (`emulateMedia` `reducedMotion`), no horizontal scroll at 390, tags and ids LTR in Arabic.
- [ ] **Step 4:** Full suite in the background: `dotnet test Kingshot-Utils.Tests --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2`; expect all PASS.
- [ ] **Step 5:** PR body (do not merge): the lists table, the function checklist, screenshots, and "**After merging: Admin → Crawler → Search max results is now the most matches one search can reach across its pages (default 100). If it still says 25, raise it.**"

---

## Self-review notes

- Spec 6.3 (Scout is one search page with a type switch; old entry pages keep working): Task 1. 6.5 (redesign, every function, Nov 15 audit fixes): Tasks 3–6 and the checklist; quiet link, suggestions, win colour and folded hero gear are kept. 6.7: lists table and Tasks 2–6.
- *Planner's call:* rosters and leaderboards have no SQL table (each is one stored API copy), so they are sorted server-side and sliced in memory, bounded by the game's alliance size and the existing 100-row board request; search and the kingdom list are paged at the source. No new table, per "no new data features".
- *Planner's call:* `SearchMaxResults` is reused as the reach cap instead of adding a setting, so the admin pages owned by 1b and batch 11 are untouched.
- *Planner's call:* client-side table sort is dropped on paged lists (it would sort one page); the roster gets server-side sort chips.
- *Planner's call:* embedded History stays batch 2's component; Scout only decides when to call it (`?open=history`).
