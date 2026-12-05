# Task 2.2: Players pages on k- markup

PR: https://github.com/wacns/Kingshot-Utils/pull/214

- Players search, profile, compare and hero row moved to k- markup (K/_PageHeader, K/_Pass hero, K/_Stat, K/_Fold, k-table); `60-players.css` added.
- K/_Pass writes view-transition-name on the avatar and the name from VtKey ("kind-id").
- Removed 24 unused sc-* rules from `20-kc-scout.css`; sc-* still used by Alliances kept.
- New test: profile og:image is `/og/player/{id}.png` and the hero names are present. Pass probe test and pending-player test updated.
- Tests: full filter Players|Scout|Search|V2. ran 400 tests; the 2 failures were fixed (test expectations) and re-run green with SiteCssClassUsage.
- Not done: screenshots (journey harness only, none taken).
- Known: the Alliances scout forms still use kc-field/kc-button (task 2.3).
