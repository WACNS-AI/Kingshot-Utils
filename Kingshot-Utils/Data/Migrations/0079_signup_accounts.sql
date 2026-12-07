-- S7-d: a sign-up can belong to an account, so a member keeps the right to change or withdraw it after the browser cookie is gone.
-- Planned 0076 in the Q1 plan; numbered 0079 because 0076 to 0078 went to other Q1 work first.
-- NULL for every entry made before this and for entries typed in by someone who is not signed in. The account's deletion keeps the entry.
ALTER TABLE event_signups
    ADD COLUMN user_id BIGINT NULL AFTER governor_id,
    ADD KEY ix_event_signups_user (user_id, event_id),
    ADD CONSTRAINT fk_event_signups_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE SET NULL;
