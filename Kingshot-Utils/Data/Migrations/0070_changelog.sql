-- The changelog (what is new on the site) and which menu items a member has already looked at (the "new" dots).
CREATE TABLE changelog_entries (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    published_utc DATETIME(6) NOT NULL,      -- a future value is scheduled: hidden until then
    is_published TINYINT(1) NOT NULL DEFAULT 0,
    kind VARCHAR(16) NOT NULL,               -- a value from setting changelog.kinds
    nav_item VARCHAR(40) NULL,               -- menu item key that gets a dot, or NULL
    link_href VARCHAR(200) NULL,             -- internal path starting with "/", validated on save
    titles JSON NOT NULL,                    -- {"en":"..","ar":".."}
    bodies JSON NOT NULL,                    -- {"en":"..","ar":".."}
    announced_utc DATETIME(6) NULL,          -- set once when ChangelogEntryPublished is raised
    created_by BIGINT NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_changelog_published (is_published, published_utc, id),
    KEY ix_changelog_announce (is_published, announced_utc, published_utc),
    KEY ix_changelog_nav (nav_item, published_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE user_nav_seen (
    user_id BIGINT NOT NULL,
    nav_key VARCHAR(40) NOT NULL,            -- menu item key, or "changelog"
    seen_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (user_id, nav_key),
    CONSTRAINT fk_user_nav_seen_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- One published entry so the dot can be seen on the first deploy. It is marked announced, so no push goes out for it.
INSERT INTO changelog_entries (published_utc, is_published, kind, nav_item, link_href, titles, bodies, announced_utc, created_utc, updated_utc)
VALUES (
    UTC_TIMESTAMP(6), 1, 'new', 'scout.search', '/intel',
    JSON_OBJECT('en', 'A new menu and one search', 'ar', 'قائمة جديدة وبحث واحد'),
    JSON_OBJECT(
        'en', 'The menu is now grouped by what you want to do: Today, Codes, Alliance, Scout and KvK.\n\n- Search players, alliances and kingdoms from one place.\n- Your account, appearance and language are under Me.',
        'ar', 'أصبحت القائمة مرتبة حسب ما تريد فعله: اليوم، الرموز، التحالف، الاستكشاف وحرب الممالك.\n\n- ابحث عن اللاعبين والتحالفات والممالك من مكان واحد.\n- حسابك والمظهر واللغة تحت قائمتي.'
    ),
    UTC_TIMESTAMP(6), UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)
);
