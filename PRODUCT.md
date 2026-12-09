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

- **Stack:** ASP.NET Core MVC (C#, .NET 10) with server-rendered Razor and our own stylesheet (no CSS framework); MySQL through the owner's MySqlConnector foundation.
- **Data:** from the MightPulse API (Mighty tier). The data can be up to an hour old, troop, building and hero-gear power exist only for top-100 board players, and there's no map artwork or terrain.
- **Languages:** English and Arabic at launch, with more to follow. Layout must work right-to-left.
- **Access:** sign-in required for the site itself (owner decision, 2026-12-06; restated 2026-12-09). A shared link opened signed-out shows a read-only preview (the profile header, verdict lines and share card), and that preview is the public face. The owner admin area sits behind its own password.
- **Chat bot:** planned; the stage-1 alliances' chat app (Telegram or Discord) gets its bot first.
- **Full spec:** `docs/superpowers/specs/2026-11-11-kingshot-utils-design.md`.

## Brand Commitments

- **Name:** "Kingdom Command" (Arabic: قيادة المملكة). It's a generic community tool, not branded to one alliance. The address is unchanged (kingshot.wacns.com). The stored site name still reads "Kingshot Utils" until the owner changes it in Admin → Settings.
- **Look:** "Aurora": a true-black ground with frosted-glass surfaces and slow, soft colour light behind them, one violet-to-cyan accent by default, large tight type. Five themes (Night, Day, Ember, Jade, High contrast) and Auto, picked by the visitor, with the default and the offered themes set by the owner (DESIGN.md, Colors; `docs/themes-moods-and-alliance-colours.md`). Not the grey-white card grid, not gold-on-dark, and not a copy of the game's own panels.
- **Logo:** a silver-metal shield crest with a "K" and a soft glow in the current theme's accent, with no crown and no game artwork (DESIGN.md, Logo). It must not resemble the official Kingshot logo.
- **Living with the game:** the site shows what is happening in the kingdom through its mood (a KvK battle, a KvK prep day, a fresh gift code, an open event), which tints the background light and nothing else. Alliances may carry their own accent hue, set by the owner.
- **Game art:** the site leans on Kingshot game art (confirmed), for example hero portraits, gear and item icons, and event imagery, so it feels part of the game's world.
  - Sources: the icon URLs MightPulse returns, and community asset sets (kingshotdata.com, g2384/Kingshot-Data).
  - It's an unofficial fan tool. It must say so ("not affiliated with Century Games"), and must never imitate the official game's or publisher's branding, logo or site.

## Evidence on Hand

- The logo is the silver crest (DESIGN.md, Logo), made for the v2 Aurora redesign. The owner should compare it with the official logo before launch.
- There are no testimonials or usage numbers yet. Don't invent any.
- Real game data is available live from the API.

## Product Principles

1. **Phone first, link first.** Every feature works from a shared link on a phone, with no install. Signed-out, the link shows its preview; signed-in, the full page.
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
