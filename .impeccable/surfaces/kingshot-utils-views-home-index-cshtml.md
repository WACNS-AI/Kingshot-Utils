---
version: 1
slug: "kingshot-utils-views-home-index-cshtml"
primary_target: "Kingshot-Utils/Views/Home/Index.cshtml"
related_targets: ["Kingshot-Utils/Views/Shared/_Layout.cshtml"]
---

# Surface: Site shell + Home dashboard

**Mode:** Operate.
**Scope:** the shared layout (header, navigation, footer) and the Home dashboard. Every later page inherits this world.

**Audience and job:**
- Officers and members, equally, on phones between game sessions.
- Members check the alliance, the KvK standing and the next events at a glance.
- Officers use it as the jumping-off point into rosters, scouting and KvK.

**Content:**
- home alliance stats
- KvK matchup with per-day prep scores
- next events in local time
- the chronicle of recent changes (phase 2; until then the band shows KvK results and events)

**Constraints:**
- EN/AR with RTL.
- Bootstrap 5 is in the project; the world restyles it through tokens rather than leaving stock components.
- Must stay readable outdoors on cheap phones.
- No imitation of official game branding.
- Leans on game art (hero and gear icons, alliance flags) per PRODUCT.md.

**Memorable moment:** the stitched chronicle band under the header. The kingdom's recent history reads like a tapestry strip, and in Arabic it runs right-to-left like the reading direction.

**Inspiration noted by the user:** mightpulse.com's kingdom page, for function (not look):
- KvK head-to-head mirrored stat bars
- prep-day score rows with numbered day badges
- top-10 power concentration
- town center division strip
- KvK history table
- "new this week"

## Direction contract

**THESIS:** The kingdom's story stitched as it happens. Recent events, KvK results and milestones live in a woven chronicle band, and everything else is clean, dense operating UI coloured in dyed wool. It refuses the category default of a grey-white card grid with one blue (MightPulse's look) and the dark-navy-and-gold fake-game panel.

**OWN-WORLD:**
- **Shell:** deep woad-indigo `#1F2D45` header and bottom tab bar, with a weld-gold `#D1A72A` rule.
- **Ground:** cool flax-grey linen `#E3E5E0` with a faint warp/weft texture, and lighter linen cards `#F3F4F0` with a `#C5C9BF` hairline. Never a warm cream or beige ground; the warmth comes from the wool colours.
- **Wool data series:** woad `#2E5C8A`, madder `#A23B2C`, weld `#D1A72A`, sage `#6E8B4E`, teal `#3E7E78`, plus indigo, buff, sky and heather extras. Alliances use woad, madder, sky, sage, teal, heather, buff; never weld or indigo.
  - Each alliance keeps one wool colour everywhere: map, tables, charts. A legend decodes it.
- **States:** madder means loss or enemy, sage means win or joined, weld means milestone or stale warning.
- **Stitching:** dashed "stitch" rules mark woven elements (the chronicle band, score bars). Plain hairlines elsewhere.
- **Type:** Readex Pro (Latin and Arabic in one family), with tabular numerals. Small uppercase tracked labels for section heads.
- **Data tables:** one size, ranked by weight and case.
- **Action colour:** woad, only on things you can press.
- **Raises carried from the round:**
  - a thumb bottom bar on phones
  - capacities drawn as a fill against a hard limit
  - the live KvK score owns the first phone screen during KvK

**STORY:** A visitor opens the link, sees immediately what changed in the kingdom (the chronicle), where KvK stands and what's next. They tap into an alliance, a player or KvK from the bottom bar or from any name or number, because everything links. They trust it because every block shows how old its data is.

**FIRST VIEWPORT** (phone, 390 wide):
1. Indigo header, 56px: "Kingshot Utils", with kingdom and tag under it, the UTC clock and the EN · ع switch on the end side.
2. A full-bleed chronicle band, about 70px: a dashed stitch rule top and bottom, a tracked "Chronicle · last 7 days" label, then a horizontally scrollable row of event chips, each with a wool-colour swatch.
3. **KvK card:**
   - kingdom names in woad versus madder
   - the two totals at 20px tabular
   - a stitched split bar
   - five Roman-numeral day cells tinted win or lose
   - "updated N min ago"
4. Home alliance card: three stats (power with rank, kills, 7-day growth) and a members fill bar against 100.
5. "Next events (your time)" list.
6. Fixed 64px indigo bottom tab bar: Home, Players, Alliances, KvK, More. The active tab gets a weld marker.

On desktop, the bottom bar becomes a top nav in the header, and the cards flow into a two-column grid under a full-width chronicle band.

**Signature interaction:** chronicle chips are links into the event's page. The band scrolls on touch, and in RTL it scrolls right-to-left. A new event stitches in with a short dashed-outline draw animation, removed under reduced motion.

**FORM:** Chronicle Thread, candidate 7 of 7 on the grounded list (medieval embroidered chronicle tapestry). seed:9f327daddc098c35

**FINISH:** unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance
