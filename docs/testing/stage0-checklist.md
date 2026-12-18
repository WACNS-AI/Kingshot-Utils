# Stage 0 checklist (for the owner, on a phone)

Run this on the staging site, on your phone, and tick each line. Do every feature once in English and once in Arabic
(Menu, then the language button). In Arabic the page must read right to left, and numbers, alliance tags and "KvK" must
stay readable as left to right. On every page also check: nothing scrolls sideways, nothing is cut off, no page shows an
error or a blank block, and nowhere on the site is the data provider named.

The automatic browser journeys (`Kingshot-Utils.Journeys`, run by GitHub CI) already open every page below at a phone and
a desktop width in both languages and fail on errors, sideways scrolling or the wrong direction. This list covers what a
machine cannot judge: whether the answer is right, clear and in your words.

Legend: SI = signed in, SO = signed out.

## 1. Home

- [ ] SO: open `/`. You see "My Command" (Arabic: the matching title). The first screen leads with an answer, not a form.
- [ ] SO: with no home kingdom set, you see a short "pick your kingdom" start, not an empty page.
- [ ] SI, no player linked: Home shows the first-run start (find your player). Follow it; Home then shows your player.
- [ ] SI, player linked: Home shows your player, the KvK now card, alerts from my targets, and the gift code card.
- [ ] Empty: SI with nothing tracked, the alerts block says you track nothing yet and offers "find something to track".
- [ ] Quiet: SI with targets but no changes, the alerts block says it is quiet for the last N days.
- [ ] Error: if one block cannot load, only that block says it could not load; the rest of Home still works.
- [ ] The five tabs (Home, Scout, KvK, Codes and the rest) each open their page and the current tab is marked.

## 2. Player profile

- [ ] Search a player name (Scout), open a result. The page leads with the name, alliance tag, kingdom and power.
- [ ] The share card (pass) shows with a QR code; "Share" opens the phone's share sheet or copies the link and says so.
- [ ] The "Track" button: SO it asks you to sign in; SI it opens a small menu and adds the player.
- [ ] Changes page (`/players/<id>/changes`) lists recent changes, or says there are none.
- [ ] A player who asked to be removed shows no data (see 9, removal).
- [ ] Unknown id: a plain "not found" page, not an error.

## 3. Alliance tabs

- [ ] Open an alliance. The roster starts inside the first screen on a phone, under one hero showing the power once.
- [ ] Each tab of the alliance opens and is marked as current; the back button returns to the previous tab.
- [ ] The tag shows as `[TAG]` and reads left to right in Arabic.
- [ ] Compare two alliances: both columns show; on a phone the table scrolls inside its own box, not the page.
- [ ] "Roster CSV": SO you are told to sign in or that it is not open; SI with access, a file downloads.

## 4. Kingdom page

- [ ] `/kingdoms` shows the kingdom form; type a kingdom number and go to its page.
- [ ] The kingdom page shows its title, the boards (rankings) and a link into each board.
- [ ] A board lists its rows with a pager; the page number in the address works.
- [ ] A kingdom number that does not exist gives a clear message, not an error.

## 5. KvK war room

- [ ] Menu, KvK: goes to your home kingdom's page and shows the matchup, your kingdom against the opponent.
- [ ] Both kingdom names show with numbers (Arabic: the number words stay readable).
- [ ] Matchups (`/kvk/matchups`) lists the pairings.
- [ ] Opponent (`/kvk/opponent`): SO you see the sign-in notice; SI with access you see the dossier or "no data yet".
- [ ] No home kingdom: KvK shows the kingdom form instead of a broken page.

## 6. Schedule (with chips)

- [ ] Open the schedule. The three views Now, Today and Week switch and the current one is marked.
- [ ] Chips: tap a chip; the list narrows to that kind and the chip is marked on; tap "All" and the list is whole again.
- [ ] SI: a "Mine" chip appears; SO it does not. With "Mine" on, only your alliance's and your own items show.
- [ ] Empty: a chip with nothing in it shows a short "nothing here" line, not a blank gap.
- [ ] The kingdom box: type a kingdom number and go; a wrong value shows an error under the box.
- [ ] Stale or missing data: a notice says the saved copy is X old (it never names the source).
- [ ] Times show in your zone (SI) or UTC with a note (SO).
- [ ] The page refreshes quietly (no jump to the top) while you watch Now.

## 7. My targets and target alerts

- [ ] SO: opening My targets sends you to sign in, and brings you back after.
- [ ] SI, nothing tracked: you see "you track nothing yet" with a "find a player" button.
- [ ] On a player page tap Track; open My targets: the player is in the list with its kind, note and group.
- [ ] Filter chips (All, Players, Alliances, Kingdoms) and the sort box change the list; the count updates.
- [ ] Open an item: edit the note, move it to a new group, switch alerts off and on, save. The change sticks after reload.
- [ ] Alerts: when something changed, the alerts block lists the changes, newest first, with a "new" count; "Mark all read" clears the count.
- [ ] Alert rules: set a percent and the kinds you want; a value outside the allowed range is refused with a message.
- [ ] Cap: at the cap the page says so and Track on a player page says "at the limit".
- [ ] Remove: "Stop tracking" removes the item and the list (or the empty state) shows again.

## 8. Notifications and web push settings

- [ ] SO: Notifications asks you to sign in.
- [ ] SI: Notifications shows the inbox, or "nothing yet". Opening an item marks it read.
- [ ] Settings tab: per-type switches, quiet hours and the lock-screen privacy choice save and show "Saved".
- [ ] A bad quiet-hours value is refused with a message and your other switches are kept.
- [ ] "This device" card: it says it is checking, then shows one state: ask, on, blocked, unsupported, iPhone-needs-install, or site-off.
- [ ] Ask: "Turn on" explains first, then the phone asks for permission; allow it and the card says on.
- [ ] On: "Send a test" delivers a push to this phone; "Turn off" returns the card to ask.
- [ ] Blocked: the card says how to allow notifications in the phone's settings.
- [ ] Push: a new gift code reaches the phone as a push within a minute.

## 9. Privacy pages and removal receipt

- [ ] `/privacy` explains what is stored, for how long, and why, in plain words; every store is listed.
- [ ] `/privacy/delete-data` explains how to delete your data and the link to do it works.
- [ ] SI: `/account/privacy` shows what the site holds about you, with an export and a delete choice.
- [ ] `/privacy/remove-player`: submit with the form empty; each missing field shows its own error and nothing is sent.
- [ ] Fill a governor id and a reason, send. You see "sent" and a private receipt link, shown once, with Copy and Open.
- [ ] Open the receipt link: it shows the request's status (waiting, accepted or declined) and the time.
- [ ] A made-up receipt link shows a plain "not found" page, the same as a link that does not exist.
- [ ] Verified holder (SI): the request is accepted at once and the player disappears from search and pages.

## 10. Shared-link preview

- [ ] Paste a player, alliance, gift codes and schedule link into WhatsApp or Telegram (to yourself).
- [ ] Each preview shows a title, one short line that leads with an answer, and a picture.
- [ ] Player and alliance links show their own card picture; other links show the site picture.
- [ ] The line is in the language of the page the link points to, and never names the data source.

## 11. Copy for chat

- [ ] The gift codes list and one code offer "Copy for chat" (or the share sheet) with the formats the owner turned on.
- [ ] Each format (plain, WhatsApp, Telegram, and so on) puts text on the clipboard; paste it into a chat and check it reads well.
- [ ] Times in the text show your zone and also UTC; links are full addresses.
- [ ] Long text is within the chat app's limit, or says it was cut.
- [ ] If the owner switches it off, the button is gone and the address answers "not found".
- [ ] SI: the format you chose last is remembered the next time.

## 12. Switch-on ledger (owner)

- [ ] Sign in as owner, open the ledger. The top shows counts: live, waiting, off.
- [ ] The filter links (live, waiting, off) narrow the list and the count of rows matches the count shown.
- [ ] Each row names the feature, who it is on for, and since when; "waiting" rows say what they wait for.
- [ ] Accept a feature: it moves from waiting to live and the counts change. Undo it: it goes back.
- [ ] A change you cannot make (bad input) shows an error line, not a crash.
- [ ] Not signed in as owner: the page is not shown and you are sent to the owner sign-in.

## 13. Usage counts (owner)

- [ ] Open `/admin/feature-use`. You see the counts per feature per week.
- [ ] Change the number of weeks and the language filter; the table follows.
- [ ] The role split (guest, member, owner) adds up to the feature's total.
- [ ] No names, ids or addresses appear anywhere on the page.
- [ ] If counting is switched off, the page says so instead of showing zeros.
- [ ] Not signed in as owner: you are sent to the owner sign-in.

## Sign-off

- [ ] All sections ticked in English.
- [ ] All sections ticked in Arabic.
- [ ] Anything that failed is written down with the page address, the language and what you saw.

## Phone checks on CI (what a machine ticks for you)

The phone checks (`docs/testing/phone-checks.md`, workflow "phone checks") run this list in Chrome on an Android emulator
and in Safari on an iPhone simulator, in English and in Arabic, against the seeded test site. Each line below says which
check covers it (`tests/phone/flows/<flow>.yaml`, the line's number in its section in the comments), or why it is left to
you:

- **real phone only**: the line needs something an emulator does not have or a flow cannot see (a push arriving, the
  phone's permission prompt or share sheet, another app such as WhatsApp, the clipboard pasted into a chat).
- **not automated**: the line could be checked on an emulator, but the seeded test site has no data for it yet, or the
  check needs time or a count a flow cannot read. Do these by hand.
- **known site bug**: the check is written and fails because the site does not do what the line says (see
  `tests/phone/known-bugs.tsv`). Tick the line when the site is fixed and the check passes.

A passing check proves the right text and state appear, in both languages, on both engines. Whether the answer is right,
clear and in your words is still yours to judge, so read the screenshots or do the line on your phone.

| Line | Covered by |
|---|---|
| 1.1 SO `/`: My Command, leads with an answer | `01-home` |
| 1.2 SO, no home kingdom: "pick your kingdom" start | `01-home` |
| 1.3 SI, no player: first-run start, follow it, Home shows the player | `01-home` (My player shows the linked id; the name follows the nightly read) |
| 1.4 SI, player linked: player, KvK now, alerts, gift code card | `01-home` (player, alerts, gift code card); the KvK now card: not automated (the test site does not read a newly linked player, so Home has no kingdom of theirs to draw it for) |
| 1.5 Empty alerts: "track nothing yet" and "find something to track" | `01-home` |
| 1.6 Quiet alerts: quiet for the last N days | `01-home` |
| 1.7 Error: one block fails, the rest works | not automated (the test site cannot make one block fail from the phone; the site's unit tests cover it) |
| 1.8 The five tabs open their page; current tab marked | `01-home` (opens each; on iOS the Alliance tab's page is not read, see `phone-checks.md`; the mark is drawn by style only, which the phone's accessibility tree does not show: check it by eye) |
| 2.1 Search a name, open it: name, tag, kingdom, power | `02-player` |
| 2.2 Pass with QR; Share opens the share sheet or copies | `02-player` (card, QR, button); the share sheet itself: real phone only |
| 2.3 Track: SO asks to sign in; SI menu adds the player | `02-player` |
| 2.4 Changes page lists changes or says none | `02-player` |
| 2.5 A removed player shows no data | `02-player` |
| 2.6 Unknown id: plain "not found" | `02-player` (an address that is not a governor id opens the search, which says "no result"); a numeric id that does not exist: not automated (the test data answers every number) |
| 3.1 Roster in the first screen, one hero with the power | `03-alliance` on Android; iPhone: real phone only (the simulator reads the full roster page as empty, see `phone-checks.md`) |
| 3.2 Each tab opens; back returns to the previous tab | `03-alliance` (on iOS from the Changes tab) |
| 3.3 Tag shows as `[TAG]`, left to right in Arabic | `03-alliance` (the text; the direction in the screenshots) |
| 3.4 Compare: both columns; table scrolls in its own box | `03-alliance` (both columns and the power split; the test data answers every tag with the same alliance, so both sides read [NAM]); the scrolling box: check by eye |
| 3.5 Roster CSV: SO told to sign in or not open; SI downloads | not automated: on the test site the export is open to signed-out visitors (its audience setting), so the sign-in notice never shows; a download is not checked on the emulator |
| 4.1 `/kingdoms` box: type a number and go | `04-kingdom` (the page's box is the site search) |
| 4.2 Kingdom page: title, boards, a link into each | `04-kingdom` |
| 4.3 A board: rows, pager, page number in the address | `04-kingdom` |
| 4.4 A kingdom that does not exist: clear message | `04-kingdom` (kingdom 0: the test data answers for any real number) |
| 5.1 KvK: home kingdom's matchup | `05-kvk` (from the KvK tab); in Arabic the card does not fit a phone's width (a layout bug the check cannot see, see below) |
| 5.2 Both kingdom names with numbers | `05-kvk` |
| 5.3 Matchups lists the pairings | `05-kvk` |
| 5.4 Opponent: SO sign-in notice; SI dossier or "no data yet" | `05-kvk` |
| 5.5 No home kingdom: KvK shows the kingdom form | `05-kvk` |
| 6.1 Now, Today, Week switch; current one marked | `06-schedule` (the mark: by eye) |
| 6.2 A chip narrows the list; "All" makes it whole | `06-schedule` |
| 6.3 SI "Mine" chip; SO none; Mine shows only yours | `06-schedule` |
| 6.4 An empty chip says "nothing here" | `06-schedule` |
| 6.5 Kingdom box: go; a wrong value shows an error | `06-schedule` (the error, through the address the box submits) |
| 6.6 Stale or missing data notice | `06-schedule` (missing: the test site has no game calendar); stale: not automated |
| 6.7 Times in your zone (SI) or UTC with a note (SO) | `06-schedule` (SO, UTC); SI zone: not automated |
| 6.8 Quiet refresh while watching Now | not automated (needs minutes of watching) |
| 7.1 SO: My targets sends you to sign in and back | `07-targets` (to sign in); "back after": real phone only (needs a real Google or Discord sign-in) |
| 7.2 SI, nothing tracked: empty state with a button | `07-targets` |
| 7.3 Track a player: listed with kind, note, group | `07-targets` |
| 7.4 Filter chips and sort change the list | `07-targets` (chips); sort: not automated |
| 7.5 Edit note, group, alerts; save; sticks after reload | `07-targets` (note and alerts off); new group: not automated |
| 7.6 Alerts list newest first, "new" count, Mark all read | not automated (the seed has no tracked target that changed) |
| 7.7 Alert rules: out-of-range percent refused | `07-targets` |
| 7.8 Cap: page says so; Track says "at the limit" | `07-targets` |
| 7.9 Stop tracking removes it; empty state again | `07-targets` |
| 8.1 SO: Notifications asks to sign in | `08-notifications` |
| 8.2 SI: inbox or "nothing yet"; opening marks read | `08-notifications` ("nothing yet"); opening an item: not automated (no seeded alert) |
| 8.3 Switches, quiet hours, lock-screen choice save "Saved" | `08-notifications` |
| 8.4 A bad quiet-hours value is refused | not automated (the phone's time picker cannot type a bad value) |
| 8.5 "This device" card settles on one state | `08-notifications` (iOS must say iPhone-needs-install) |
| 8.6 Ask: explains, phone asks permission, card says on | real phone only (the browser's permission prompt and a push service) |
| 8.7 On: "Send a test" delivers a push; "Turn off" | real phone only (a push arriving) |
| 8.8 Blocked: says how to allow | real phone only (needs notifications blocked in the phone's settings) |
| 8.9 A new gift code reaches the phone as a push | real phone only |
| 9.1 `/privacy` explains what is stored; every store | `09-privacy` |
| 9.2 `/privacy/delete-data` and its link | `09-privacy` |
| 9.3 SI `/account/privacy`: what is held, export, delete | `09-my-data`; **known site bug**: there is no export (see below) |
| 9.4 Empty form: each field's own error, nothing sent | `09-privacy` |
| 9.5 Send: "sent", private receipt shown once, Copy and Open | `09-privacy` (what Copy puts on the clipboard: real phone only) |
| 9.6 Receipt link: status and time | `09-privacy` |
| 9.7 Made-up receipt: plain "not found" | `09-privacy` |
| 9.8 Verified holder: accepted at once, player disappears | not automated (no verified holder in the seed) |
| 10.1 Paste links into WhatsApp or Telegram | real phone only |
| 10.2 Preview: title, one line, picture | real phone only (the browser journeys check the preview tags) |
| 10.3 Player and alliance their own picture | real phone only (the browser journeys check the pictures load) |
| 10.4 Line in the page's language, no data source | real phone only |
| 11.1 Codes list and one code offer "Copy for chat" | `11-copy-for-chat-button`; **known site bug**: the button is on no page |
| 11.2 Each format puts text on the clipboard; reads well in chat | `11-copy-for-chat` (the text of each format); pasting into a chat: real phone only |
| 11.3 Times in your zone and UTC; full links | `11-copy-for-chat` |
| 11.4 Long text within the limit or says it was cut | not automated (the seed has one code) |
| 11.5 Switched off: button gone, address "not found" | `11-copy-for-chat` (the address) |
| 11.6 SI: the last format is remembered | not automated (needs the button, see 11.1) |
| 12.1 Owner: counts live, waiting, off | `12-ledger` |
| 12.2 Filter links narrow; row count matches | `12-ledger` (the filter); the count match: not automated |
| 12.3 Rows: feature, who, since when; waiting says what for | `12-ledger` |
| 12.4 Accept moves it to live; undo takes it back | `12-ledger` |
| 12.5 Bad input shows an error line | `12-ledger` (the error line the refused change lands on) |
| 12.6 Not owner: sent to the owner sign-in | `12-ledger` (the site's sign-in page: the owner is an account with the owner role) |
| 13.1 Counts per feature per week | `13-feature-use` |
| 13.2 Weeks and language filter | `13-feature-use` (through the address) |
| 13.3 Role split adds up to the total | not automated (a flow cannot add up a table) |
| 13.4 No names, ids or addresses | `13-feature-use` |
| 13.5 Counting off: the page says so | `13-feature-use` |
| 13.6 Not owner: sent to the owner sign-in | `13-feature-use` (as 12.6) |
| Sign-off (3 lines) | yours: the CI summary table gives the English and Arabic results on both engines |

Known site bugs the phone checks found (2026-12-15), in both languages and on both engines:

- **9.3** `/account/privacy` lists what the site holds and how to delete it, but offers no export of your data.
- **11.1** "Copy for chat" (`Views/Shared/K/_CopyForChat.cshtml`) is built but no page shows it: the gift codes list and
  a single code have no button. Its text addresses (`/share/chat/giftcodes/all?format=...`) work.

Layout bugs seen in the phone checks' screenshots (2026-12-18), in Arabic on both engines. The checks read text, not
layout, so they pass (one iOS run failed 5.1 on the clipped name, the next passed); they are for the owner to look at:

- **5.1** On `/kvk/1241` in Arabic the matchup card's scores are written with words ("4.47 مليار", "6.02 مليار") at
  the hero size and kept on one line, so on a phone about 400 points wide they are wider than their columns: they run
  over the VS seal and push the opponent's name ("المملكة 1305") past the right edge of the screen. English ("6.02B")
  fits.
- **3.3** (the same cause, seen on the iOS simulator) The alliance hero's power on `/alliances/1241/NAM` in Arabic
  breaks inside the word: "31.7 مليا" on one line and "ر" on the next. The check reads the text, not the layout, so it
  passes.
