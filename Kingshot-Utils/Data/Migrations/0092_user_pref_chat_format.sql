-- The chat format a signed-in player last copied in with "Copy for chat", so the sheet can open on it on a new device.
-- NULL means no choice saved yet. A nullable column added at the end of the table is an instant change (no table copy).
-- Numbered 0092 from the Q1 reserved list (the index planned 0088; the numbers above it moved with the other Q1 work).
ALTER TABLE user_preference
    ADD COLUMN chat_format VARCHAR(12) NULL,
    ALGORITHM=INSTANT;
