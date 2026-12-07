---
version: 2
slug: "kingshot-utils-views-home-index-cshtml"
primary_target: "Kingshot-Utils/Features/Home/Views/Home/Index.cshtml"
related_targets: ["Kingshot-Utils/Views/Shared/_Layout.cshtml", "Kingshot-Utils/Features/Kvk/Views/Kvk", "Kingshot-Utils/Features/Alliances/Views/Alliances/Details.cshtml"]
---

# Surface: site shell, Today (Home) and the war room

**Mode:** Operate.
**World:** Aurora, bold and game-like (DESIGN.md is the source of truth; this brief only frames the surface).
**Scope:** the shared layout (top bar, phone tab bar, Me menu, footer), the Today page ("My Command") and the KvK war room. Every other page inherits this world.

**Audience and job:**
- Members, on phones between game sessions: "what needs me today?" (codes, reset, my player, the next event) in five seconds.
- Officers: the jumping-off point into the roster, scouting and KvK, and the war room during KvK.
- Many read Arabic; every layout mirrors and every number stays whole.

**Navigation:** five tabs by job: Today, Codes, Alliance, Scout, KvK. Account, appearance and language live in the Me menu. No page opens on an empty number box: the kingdom comes from the user, then this device's last kingdom, then the site's.

**Content:**
- Today: ranked briefing cards, my player (portrait, scoreboard power, verdict), KvK now, gift codes, alliance pulse.
- War room: phase bar and countdown, scoreboard with the centre shield seal, numbered shield day badges, mirrored head-to-head, links to the opponent dossier and prep boards.

**Constraints:**
- True-black ground; the aurora must be visible behind every page (the body never paints an opaque ground).
- Game art leads every game thing (portraits 48 to 64 px, gear icons 32 px); missing art is a monogram, never an empty square.
- One accent per theme; quality tiers and chart series are data colours; moods tint the aurora and, when live, the chrome's edge line.
- EN/AR with RTL; no tracking or mono on Arabic; KvK, R4/R5, UTC and tags stay Latin.
- Readable outdoors on cheap phones; 44 px targets.
- Unofficial: no Century Games or Kingshot logos, panels or UI chrome.

**Memorable moment:** during a KvK prep day the whole site lights up: the aurora turns amber, the tab bar's edge breathes in the same light, and the war room opens on its own with the live score.

**Not this:** a grey-white card grid; gold on navy "fake game panels"; violet-and-cyan glow as decoration; every page as H1 + notice + card stack + lookup form.

**First viewport, phone (390 x 844), Today, signed in:**
1. Slim top bar: crest, kingdom chip, search, language button, Me.
2. Briefing hero with up to four ranked cards (one tap each).
3. My player: 64 px portrait, scoreboard power, verdict line.
4. Floating near-opaque tab bar: Today, Codes, Alliance, Scout, KvK.

**Critique gate:** the detector runs on served URLs (390 and 1280, en and ar), never on `.cshtml` files. Route list: `.impeccable/gate-routes.txt`.
