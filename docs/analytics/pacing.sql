-- Quantum Foundry pacing export (#767): one row per research, tier, wall, world and prestige event.
--
-- 1. Unity Dashboard > Analytics > SQL Data Explorer. Pick the environment (development for internal testers).
-- 2. Paste this query and run it. Change the 30 (days) in both places for a longer or shorter window.
-- 3. Export the results as CSV and save the file under local/analytics/ (git ignores local/: player data stays
--    off the repo).
-- 4. python scripts/pacing_report.py            (newest CSV in local/analytics/)
--    then open local/analytics/pacing-report.html.
--
-- EVENTS refreshes every 1-2 hours, so the last hour of play may be missing. The column names below are what
-- scripts/pacing_report.py reads (case does not matter). Events from builds before #767 have no RUN_COUNT on
-- research/tier rows; the report skips those rows.

WITH pacing AS (
    SELECT
        EVENT_TIMESTAMP,
        EVENT_NAME,
        -- Only EVENT_* columns are read directly: the table's other documented columns are not in every project's
        -- SQL Data Explorer (UNITY_ENVIRONMENT_NAME failed; the environment is the selector). A missing JSON key is
        -- NULL, never an error.
        EVENT_JSON:clientVersion::STRING              AS CLIENT_VERSION,
        EVENT_JSON:platform::STRING                   AS PLATFORM,
        EVENT_JSON:player_id::STRING                  AS PLAYER_ID,
        EVENT_JSON:collection_phase::STRING           AS PHASE,
        EVENT_JSON:run_count::INTEGER                 AS RUN_COUNT,
        EVENT_JSON:playtime_run_sec::INTEGER          AS RUN_SEC,
        EVENT_JSON:playtime_total_sec::INTEGER        AS TOTAL_SEC,
        EVENT_JSON:research_id::STRING                AS RESEARCH_ID,
        EVENT_JSON:world_id::STRING                   AS WORLD_ID,
        EVENT_JSON:tier::INTEGER                      AS TIER,
        COALESCE(EVENT_JSON:networth::FLOAT,
                 EVENT_JSON:networth_before::FLOAT)   AS NETWORTH,
        EVENT_JSON:prestige_currency_earned::INTEGER  AS PRESTIGE_EARNED
    FROM EVENTS
    WHERE EVENT_NAME IN ('research_completed', 'tier_reached', 'wall_reached', 'world_unlocked', 'prestige_completed')
      AND EVENT_DATE >= DATEADD(day, -30, CURRENT_DATE)
),
-- Players who used the dev console (presets, time skips): their timings are not real play.
dev_players AS (
    SELECT DISTINCT EVENT_JSON:player_id::STRING AS PLAYER_ID
    FROM EVENTS
    WHERE EVENT_DATE >= DATEADD(day, -30, CURRENT_DATE)
      AND (EVENT_NAME = 'dev_console_used'
           -- UGS stores Boolean params as 0/1, which won't cast to BOOLEAN; compare as text (covers true/1).
           OR (EVENT_NAME = 'player_snapshot' AND LOWER(EVENT_JSON:dev_console_used::STRING) IN ('1', 'true')))
)
SELECT p.*, IFF(d.PLAYER_ID IS NULL, FALSE, TRUE) AS DEV_CONSOLE
FROM pacing p
LEFT JOIN dev_players d ON p.PLAYER_ID = d.PLAYER_ID
ORDER BY p.PLAYER_ID, p.EVENT_TIMESTAMP;
