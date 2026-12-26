-- Recent recordings, one for each driver in a session, with readable track/car/driver names and lap/sample counts.
-- Run against the raceintel database (see docs/development.md for connection info).
SELECT
    r.id                                                AS recording_id,
    r.session_id,
    r.started_at,
    r.ended_at,
    newest.name                                         AS driver,
    -- The sim's own id. This, and not a name, is what a person's sessions have in common.
    d.sim_driver_id,
    -- Session rules, as the sim's raw rate code: -1 = N/A, 0 = off, 1-4 = 1x-4x for RaceRoom.
    -- Independent of each other. Note -1 sorts below 0 — use "> 0" to mean "the rate was on".
    s.fuel_usage_rate,
    s.tyre_wear_rate,
    t.name                                               AS track,
    tl.name                                              AS layout,
    s.track_layout_id,
    s.layout_length_meters,
    -- A car that is not in RaceRoom's list yet has no name, so here are its ids too.
    c.name                                               AS car,
    e.car_id,
    cc.name                                              AS car_class,
    c.car_class_id,
    m.name                                               AS manufacturer,
    li.name                                              AS livery,
    e.livery_id,
    -- session_type is the sim's raw session-type value, untranslated (the collector performs no
    -- analysis and doesn't know the canonical mapping) — a later analysis pass, which does know
    -- the sim, is expected to rewrite it to the canonical numbering.
    s.session_type,
    lap_counts.lap_count,
    lap_counts.best_valid_lap,
    sample_counts.sample_count,
    sample_counts.latest_sample
FROM recordings r
JOIN sessions s ON s.id = r.session_id
JOIN session_entries e ON e.session_id = r.session_id AND e.entry_number = r.entry_number
JOIN drivers d ON d.id = e.driver_id
LEFT JOIN LATERAL (
    SELECT n.name FROM driver_names n WHERE n.driver_id = d.id ORDER BY n.last_seen_at DESC, n.first_seen_at DESC, n.name COLLATE "C" LIMIT 1
) newest ON true
LEFT JOIN track_layouts tl ON tl.id = s.track_layout_id
LEFT JOIN tracks t ON t.id = tl.track_id
LEFT JOIN cars c ON c.id = e.car_id
LEFT JOIN car_classes cc ON cc.id = c.car_class_id
LEFT JOIN manufacturers m ON m.id = c.manufacturer_id
LEFT JOIN liveries li ON li.id = e.livery_id
LEFT JOIN LATERAL (
    SELECT count(*) AS lap_count, min(l.lap_time) FILTER (WHERE l.is_valid) AS best_valid_lap
    FROM laps l
    WHERE l.recording_id = r.id
) lap_counts ON true
LEFT JOIN LATERAL (
    SELECT count(*) AS sample_count, max(ts.timestamp) AS latest_sample
    FROM telemetry_samples ts
    WHERE ts.recording_id = r.id
) sample_counts ON true
ORDER BY r.started_at DESC
LIMIT 25;
