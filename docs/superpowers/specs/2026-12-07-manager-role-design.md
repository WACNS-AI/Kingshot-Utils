# Manager role — design (2026-12-07)

Owner asked for a role that opens the admin area to a second account (first use: the "Dummy" test account Claude
signs in with), without the owner's powers. Detail calls below were made by Claude under the standing delegation.

## Rules

1. **New role `manager`.** Migration `0054_manager_role.sql` inserts `(3, 'manager', 'Manager')` into `roles`. Any number of
   accounts may hold it. The owner account never also holds it.
2. **Fail closed.** `AdminAuth.OwnerPolicy` is unchanged and still means the owner only. A new `AdminAuth.StaffPolicy`
   (owner role, break-glass Admin cookie, or manager role) is applied only to the areas listed as staff below. Anything
   not listed stays owner-only, so a new admin page is owner-only until someone opts it in.
3. **Read-only by default.** A manager may open staff pages (GET/HEAD). Any other method on a staff endpoint is refused
   with 403 unless the setting `ManagerCanChange` is on. Owner-only endpoints refuse managers whatever that setting says.
4. **Switch.** The switch `ManagerRoleEnabled` (default on) turns the role off: a manager then counts as a plain user.
   Both switches appear in Admin → Users → the role section and are owner-only, audited changes. They live in their own table
   (`manager_switches`, migration 0054), not in the shared site settings record, so no other settings save can write them back
   (lost update). The staff policy reads them, and re-checks in the database that the account still holds the role, through a
   cache of at most 5 seconds; a change made on the Users page applies on the next request.
5. **Who opens what.**
   - Staff (managers can see): Overview, Data (+ History, Crawler, Usage, Alliance accent), Gift codes, Gift redeem,
     Bear Hunt admin, Events admin (+ event types), Watchlist manager, Style guide, and in `AdminController`
     the read-only pages `settings`, `controls` and `status`.
   - Owner only: Users, Claims, Removals, Blocking, Access (break-glass), Keys, API accounts, Providers, Plans, Reset,
     Diagnostics, Traffic, Site log, Audit, and in `AdminController` backup, password, every POST that changes settings,
     login/claim/logout handling. Reasons: these show secrets or personal data the site promises only the owner sees (emails,
     IPs, removal contacts, claim screenshots), decide who can do what (blocking can lock the owner out), or destroy or export
     data in bulk.
   - Owner-only actions inside staff controllers (action-level Owner policy): Data `delete`, `delete-all`, `images-clear`;
     Crawler `clear`, `reseed`; History `settings` (retention can purge history); Usage `settings` (the website-source URL is fetched server-side); Gift redeem `proxies/clear`; Events
     `signups.csv` (export).
   - Mixed controllers use a class-level Staff policy plus an action-level Owner policy (both must pass).
6. **Granting.** Admin → Users → a user's page gets "Make manager" / "Remove manager" (owner only, POST, audited). The owner
   account cannot be made a manager. Moving ownership to a manager removes their manager role in the same transaction. Any
   role change bumps the account's security stamp so open sessions pick up the new role at the next validation.
7. **Shell.** The admin menu, top bar and status chip show for staff. For a manager the owner-only sections are hidden,
   the role label reads "Manager", and a read-only notice shows while `ManagerCanChange` is off. Buttons that only make sense
   for someone who can change things (watch / manage on profiles, the watchlist and Bear Hunt pages) check the change variant
   of the staff policy (`StaffChangePolicy`): hidden from a manager while `ManagerCanChange` is off.
   Gift-code source fetches connect only to public addresses (same guard as the proxy-list download).
8. **Audit.** Every non-GET request a manager makes on a staff endpoint is audited, like the owner's.
9. **Untouched.** View-as, password links, ownership transfer and the break-glass login stay owner-only. `CurrentVisitor`
   gains `HoldsManagerRole` (the cookie says so; it ignores `ManagerRoleEnabled` and grants nothing). `IsOwner` keeps meaning the owner only, so owner-only perks elsewhere (gift redeem lanes, live API
   limits and the like) do not extend to managers.
