# Themes, moods and alliance colours: owner guide

For the site owner. This explains what visitors see and which admin page changes it. Nothing here needs a developer or a deploy.

## Themes

A theme is the colour scheme of the whole site. There are five, plus Automatic.

| Theme | What it looks like |
|---|---|
| Night | The default dark look. Pure black, violet-to-cyan accent. |
| Day | A light look: pale grey page, white cards, violet accent. |
| Ember | Dark with warm red-brown, orange and amber accents. |
| Jade | Dark with a green tint, green and sky-blue accents. |
| High contrast | Black, white and bright yellow, no moving background. For people who need the clearest possible text. |
| Automatic | Not a colour scheme of its own: Night on a dark phone, Day on a light phone. |

**Automatic is always available.** You cannot switch it off.

### Which themes visitors can pick

Admin → Settings → open **Look and share cards**.

- **Themes visitors can pick:** tick the themes the theme switch offers. At least one must stay ticked. Untick a theme and it disappears from the switch. A visitor who had picked it earlier quietly gets the default instead; nothing breaks.
- **Default theme:** what a visitor sees until they pick one. Choose Automatic, or one of the ticked themes. Out of the box all five are enabled and the default is Automatic.

Press Save at the bottom of the Settings page for the change to apply.

### How a visitor picks

At the bottom of every page there is an **Appearance** link. It opens a sheet with a small preview of each enabled theme, Automatic first. The choice is remembered on that device. If the visitor is signed in, it is also saved on their account, so it follows them to another phone. A signed-in choice wins over what the device remembers.

### Seeing every theme side by side

Admin → Style guide (`/admin/style`) shows every component in every theme. Useful for checking a theme before you enable it.

## Moods

The mood is a gentle tint of the moving light behind every page. It tells visitors at a glance that something is going on. It changes only the background glow, never the text, buttons or layout.

| Mood | When | What changes |
|---|---|---|
| Battle | The home kingdom's KvK is in a battle stage | The glow turns red and moves faster |
| Prep | A KvK prep day is in progress | The glow turns amber and moves a little faster |
| Gift | A gift code was published recently | The glow turns warm amber and green |
| Event | A game event is open right now | The glow turns cooler, toward blue |
| Calm | None of the above | The theme's normal colours |

If several are true at once the first one in this list wins: Battle, then Prep, then Gift, then Event, then Calm. In High contrast there is no glow, so the mood has nothing to show.

The mood is worked out from data the site already holds (the saved KvK data, the event calendar and the gift code list). It never uses up any MightPulse quota. If anything fails, the site shows Calm and writes a warning to the logs.

### The settings

All in Admin → Settings → **Look and share cards**.

- **KvK stage names that mean battle:** a comma-separated list of the stage names the game data reports once the fighting starts. Letter case does not matter. **Leave it empty and the mood never turns to Battle.** Fill it in once you have seen what the data calls the battle stage.
- **How long a gift code counts as new (hours):** 1 to 168, default 24. A code published within that many hours turns the mood to Gift.
- **How long the mood is kept (seconds):** 10 to 3600, default 60. The site works the mood out once and reuses it for this long. A larger number means fewer lookups but a slower reaction.

Which kingdom counts as "the home kingdom" for KvK is set in Admin → Settings → **Home alliance** → **Kingdom number**. With no home kingdom set, KvK never changes the mood; gifts and events still do.

### Moving light and reduced motion

The glow drifts slowly. It stands still (not hidden) for visitors whose device asks for reduced motion and for visitors on Data Saver. Nothing to configure.

## Alliance colours

An alliance can have its own accent colour. It replaces the theme's accent (the colour of the main buttons, the focus ring and the current item) on that alliance's pages.

- A visitor who is **signed in and has an approved governor claim** in that alliance sees the colour on every page, not only the alliance's own.
- Everyone else sees it only on that alliance's pages.

### How to set one

1. Open the alliance's page on the site while signed in as owner.
2. Press **Change this alliance's colour** (only you see this button). It opens Admin, alliance colour for that kingdom and tag.
3. Enter a **hue** from 0 to 359 and save. A rough guide: 0 red, 30 orange, 60 yellow, 120 green, 180 cyan, 240 blue, 300 magenta.
4. To remove the colour, empty the field and save.

You choose only the hue. Each theme decides how bright and strong the colour is, so text stays readable on every theme and for every hue. You cannot make an unreadable colour by accident.

Things to know:

- An alliance is its kingdom number plus its tag. Only alliances the site's search index already knows can be coloured.
- If an alliance renames its tag, the colour is lost and you set it again for the new tag.
- Members see a change after at most the **mood is kept** time above (default one minute), because the colour of a signed-in member's alliance is remembered for that long.

## Quick reference: where each setting lives

| What | Where |
|---|---|
| Themes visitors can pick | Admin → Settings → Look and share cards → Themes visitors can pick |
| Default theme | Admin → Settings → Look and share cards → Default theme |
| KvK stage names that mean battle | Admin → Settings → Look and share cards |
| Gift code freshness for the mood | Admin → Settings → Look and share cards |
| Mood refresh time | Admin → Settings → Look and share cards |
| Home kingdom (used by the mood) | Admin → Settings → Home alliance → Kingdom number |
| An alliance's colour | The alliance's page → Change this alliance's colour |
| See every theme | Admin → Style guide |
