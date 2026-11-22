-- The expiry check (GiftCodeExpiryCheck) asks the game about each listed code on the owner's interval: when it last
-- asked, and what it heard. A dead code becomes 'expired'; a live one only gets a new check time.
ALTER TABLE gift_codes
    ADD COLUMN expiry_checked_utc DATETIME(6) NULL,
    ADD COLUMN expiry_check_note VARCHAR(200) NULL;
