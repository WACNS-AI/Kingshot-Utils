# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

Kingshot players, both equally (confirmed 2026-11-12):

- **Alliance leaders and officers (R4/R5).** They plan: they check rosters, scout opponents, run KvK prep and organize events.
- **Ordinary members.** They make quick checks: looking themselves up, gift codes, schedules, events.

Both use the site mostly on phones, often between game sessions. Many aren't comfortable with Discord or other extra apps, and many read Arabic rather than English.

## Product Purpose

A public hub that makes the Kingshot data in MightPulse useful to an alliance:

- **Tracking opponents:** players, alliances, kingdoms, KvK.
- **Managing the alliance roster.**
- **Insights over time:** growth, stalling, who moved where, from the site's own snapshots.
- **Alliance tools:** merge planner, Bear Hunt tracker, KvK buff scheduler, event sign-ups, gift codes.

Success means officers stop stitching together screenshots and spreadsheets, and members can find what they need without help.

## Positioning

- It's the web-first, no-Discord-required alternative to the bot-based tools (Draeve, kingshot-explorer): everything works from a link on a phone.
- It's bilingual from day one (English and Arabic, right-to-left).
- It keeps its own history on top of MightPulse's current-only data.

## Operating Context

- Players move between the game and the site on the same phone, checking numbers in short bursts.
- Usage peaks around KvK prep days, Bear Hunts, alliance events and new gift codes.
- Officers share links in alliance chat.
- The game runs on UTC, so times are shown in both UTC and the player's local time.

## Capabilities and Constraints

- **Stack:** ASP.NET Core MVC (C#, .NET 10) with server-rendered Razor and Bootstrap 5 (already in the project); MySQL through the owner's MySqlConnector foundation.
- **Data:** from the MightPulse API (Mighty tier). The data can be up to an hour old, troop, building and hero-gear power exist only for top-100 board players, and there's no map artwork or terrain.
- **Languages:** English and Arabic at launch, with more to follow. Layout must work right-to-left.
- **Access:** public, with no accounts. The owner admin area sits behind a password. Restricting access is a later decision.
- **Discord bot:** planned for a later stage.
- **Full spec:** `docs/superpowers/specs/2026-11-11-kingshot-utils-design.md`.

## Brand Commitments

- **Name:** "Kingshot Utils". It's a generic community tool, not branded to one alliance (confirmed).
- **Game art:** the site leans on Kingshot game art (confirmed), for example hero portraits, gear and item icons, and event imagery, so it feels part of the game's world.
  - Sources: the icon URLs MightPulse returns, and community asset sets (kingshotdata.com, g2384/Kingshot-Data).
  - It's an unofficial fan tool. It must say so ("not affiliated with Century Games"), and must never imitate the official game's or publisher's branding, logo or site.

## Evidence on Hand

- The logo is the stitched shield (DESIGN.md, Logo), chosen by the owner on 2026-11-16.
- There are no testimonials or usage numbers yet. Don't invent any.
- Real game data is available live from the API.

## Product Principles

1. **Phone first, link first.** Every feature works from a shared link on a phone, with no install and no sign-in.
2. **Show what's true, and how old it is.** Always show data age, mark stale data, and show "not available" rather than a fake zero.
3. **Both audiences, neither buried.** Officers' depth and members' quick answers each get a fast path.
4. **Arabic is a first-class reader, not a translation afterthought.**
5. **Never break on bad days.** If the API is down or the quota is spent, fall back to saved data with a clear notice.

## Accessibility & Inclusion

- Full right-to-left support for Arabic.
- Mixed-script names (Latin, Arabic, CJK, emoji) render correctly with `dir="auto"`.
- Readable on small, cheap phones in bright light.
- Large touch targets.
- Aim for WCAG 2.2 AA.
