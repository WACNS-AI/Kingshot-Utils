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
