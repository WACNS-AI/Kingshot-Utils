-- N2: "Was this useful?" on verdict lines. Counters only: one row per day, page kind, verdict kind and language, with how many people
-- said useful and not useful. No user id, no IP, no governor, player, alliance or kingdom id: `verdict_key` is a text key from a closed
-- list (for example Insight.Trend.Growing or Kvk.Verdict.Lead), never a name or a number, and `surface` is one of profile, kingdom,
-- alliance, kvk. Old days are deleted by the daily purge (feedback.verdict.keep_days).
-- Numbered 0108 (reserved for this PR; 0109 is the notes table of the same PR).
CREATE TABLE verdict_feedback_daily (
    day DATE NOT NULL,
    surface VARCHAR(16) NOT NULL,
    verdict_key VARCHAR(64) NOT NULL,
    lang VARCHAR(16) NOT NULL,
    useful BIGINT UNSIGNED NOT NULL DEFAULT 0,
    not_useful BIGINT UNSIGNED NOT NULL DEFAULT 0,
    PRIMARY KEY (day, surface, verdict_key, lang)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
