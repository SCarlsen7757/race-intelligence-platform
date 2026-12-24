-- Turns a RaceRoom database that was made before 24 December 2026 into one where several drivers can record the
-- same session. The migration was edited in place, so EF does not see that anything is missing.
--
-- DISPOSABLE. A database made today is already like this. Everything stays: each session becomes one with a single
-- recording, which keeps its id, its laps and its telemetry. Make a backup first all the same.
--
--   docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres -d raceroom < tools/split-sessions.sql

BEGIN;

-- The logins that write and read only get access to what the owner of the other tables makes.
SELECT set_config('role', tableowner, true) FROM pg_tables WHERE schemaname = 'public' AND tablename = 'sessions';

DO $$
DECLARE known boolean := false;
BEGIN
    IF to_regclass('recordings') IS NOT NULL THEN
        RAISE EXCEPTION 'This database already has recordings. There is nothing to do.';
    END IF;

    -- Everybody's laps are worked out while they are recorded now, and not from this.
    IF to_regclass('timing_cars') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT FROM timing_cars)' INTO known;
    END IF;

    IF known THEN
        RAISE EXCEPTION 'This database has the timing of other cars, which can not be converted. Nothing is changed.'
            USING HINT = 'Without it the rest can be: TRUNCATE timing_cars, timing_snapshots, timing_entries; and run this again.';
    END IF;
END $$;

DROP TABLE IF EXISTS timing_cars, timing_snapshots, timing_entries;

-- What was a session is what one driver recorded of it.
ALTER TABLE sessions RENAME TO recordings;
ALTER TABLE recordings RENAME CONSTRAINT "PK_sessions" TO "PK_recordings";
ALTER TABLE recordings RENAME CONSTRAINT "FK_sessions_cars_car_id" TO "FK_recordings_cars_car_id";
ALTER TABLE recordings RENAME CONSTRAINT "FK_sessions_drivers_driver_id" TO "FK_recordings_drivers_driver_id";
ALTER TABLE recordings RENAME CONSTRAINT "FK_sessions_game_versions_game_version_id" TO "FK_recordings_game_versions_game_version_id";
ALTER INDEX "IX_sessions_car_id" RENAME TO "IX_recordings_car_id";
ALTER INDEX ix_sessions_game_version RENAME TO ix_recordings_game_version;
DROP INDEX ix_sessions_driver_wear_rates;
DROP INDEX "IX_sessions_track_layout_id";
CREATE INDEX "IX_recordings_driver_id" ON recordings (driver_id);

CREATE TABLE sessions (
    id uuid NOT NULL,
    track_layout_id uuid,
    session_type smallint NOT NULL,
    iteration integer,
    started_at timestamp with time zone NOT NULL,
    fuel_usage_rate smallint,
    tyre_wear_rate smallint,
    CONSTRAINT "PK_sessions" PRIMARY KEY (id),
    CONSTRAINT "FK_sessions_track_layouts_track_layout_id" FOREIGN KEY (track_layout_id) REFERENCES track_layouts (id) ON DELETE RESTRICT
);

CREATE TABLE session_entries (
    entry_number integer NOT NULL,
    session_id uuid NOT NULL,
    display_name text NOT NULL,
    car_number integer,
    sim_car_id text,
    sim_car_class_id text,
    sim_manufacturer_id text,
    last_seen_at_utc timestamp with time zone,
    position integer,
    position_in_class integer,
    grid_position integer,
    completed_laps integer,
    finish_status smallint NOT NULL,
    earlier_best_lap_time_ms real,
    earlier_best_sector_times_ms real[] NOT NULL,
    first_seen_at_utc timestamp with time zone,
    started_again boolean NOT NULL,
    CONSTRAINT "PK_session_entries" PRIMARY KEY (session_id, entry_number),
    CONSTRAINT "FK_session_entries_sessions_session_id" FOREIGN KEY (session_id) REFERENCES sessions (id) ON DELETE RESTRICT
);

INSERT INTO sessions (id, track_layout_id, session_type, iteration, started_at, fuel_usage_rate, tyre_wear_rate)
SELECT id, track_layout_id, session_type, (details ->> 'sessionIteration')::integer, started_at, fuel_usage_rate, tyre_wear_rate
FROM recordings;

-- Entry 0 is the driver's own car, and nothing is known of the others. -1 is a result that nobody reported.
INSERT INTO session_entries (
    session_id, entry_number, display_name, sim_car_id, sim_car_class_id, sim_manufacturer_id, finish_status,
    earlier_best_sector_times_ms, started_again)
SELECT id, 0, coalesce(player_name, ''), sim_car_id, sim_car_class_id, sim_manufacturer_id, -1, '{}', false
FROM recordings;

ALTER TABLE recordings
    DROP COLUMN track_layout_id,
    DROP COLUMN session_type,
    DROP COLUMN fuel_usage_rate,
    DROP COLUMN tyre_wear_rate,
    ADD COLUMN session_id uuid,
    ADD COLUMN entry_number integer NOT NULL DEFAULT 0,
    ADD COLUMN clock_ahead interval NOT NULL DEFAULT '0',
    ADD COLUMN last_snapshot_number integer;
UPDATE recordings SET session_id = id, details = details - 'sessionIteration';
ALTER TABLE recordings
    ALTER COLUMN session_id SET NOT NULL,
    ALTER COLUMN entry_number DROP DEFAULT,
    ALTER COLUMN clock_ahead DROP DEFAULT,
    ADD CONSTRAINT "FK_recordings_sessions_session_id" FOREIGN KEY (session_id) REFERENCES sessions (id) ON DELETE RESTRICT,
    ADD CONSTRAINT "FK_recordings_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT;
CREATE INDEX "IX_recordings_session_id_entry_number" ON recordings (session_id, entry_number);
CREATE INDEX "IX_sessions_track_layout_id" ON sessions (track_layout_id);

-- Only the names change, so this takes no time however much telemetry there is.
ALTER TABLE telemetry_samples RENAME COLUMN session_id TO recording_id;
ALTER TABLE telemetry_samples RENAME CONSTRAINT "FK_telemetry_samples_sessions_session_id" TO "FK_telemetry_samples_recordings_recording_id";
ALTER INDEX ix_telemetry_session_lap RENAME TO ix_telemetry_recording_lap;
ALTER TABLE operating_windows RENAME COLUMN session_id TO recording_id;
ALTER TABLE operating_windows RENAME CONSTRAINT "FK_operating_windows_sessions_session_id" TO "FK_operating_windows_recordings_recording_id";
ALTER INDEX ux_operating_windows_session_corner_compound RENAME TO ux_operating_windows_recording_corner_compound;

ALTER TABLE laps
    ADD COLUMN entry_number integer NOT NULL DEFAULT 0,
    ADD COLUMN recording_id uuid,
    ADD COLUMN sector_times_ms real[] NOT NULL DEFAULT '{}',
    ADD COLUMN position integer,
    ADD COLUMN crossed_at timestamp with time zone,
    ADD COLUMN game_seconds double precision,
    ADD COLUMN timed_by uuid,
    DROP CONSTRAINT "PK_laps",
    DROP CONSTRAINT "FK_laps_sessions_session_id";
UPDATE laps SET recording_id = session_id;
ALTER TABLE laps
    ALTER COLUMN entry_number DROP DEFAULT,
    ALTER COLUMN sector_times_ms DROP DEFAULT,
    ALTER COLUMN is_valid DROP NOT NULL,
    ADD CONSTRAINT "PK_laps" PRIMARY KEY (session_id, entry_number, lap_number),
    ADD CONSTRAINT "FK_laps_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT,
    ADD CONSTRAINT "FK_laps_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT;
CREATE INDEX "IX_laps_recording_id" ON laps (recording_id);

CREATE TABLE pit_visits (
    entry_number integer NOT NULL,
    entered_at_utc timestamp with time zone NOT NULL,
    session_id uuid NOT NULL,
    in_lap integer NOT NULL,
    out_lap integer NOT NULL,
    seconds double precision NOT NULL,
    stopped boolean NOT NULL,
    CONSTRAINT "PK_pit_visits" PRIMARY KEY (session_id, entry_number, entered_at_utc),
    CONSTRAINT "FK_pit_visits_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT
);

CREATE TABLE recording_entries (
    recording_id uuid NOT NULL,
    recorded_number integer NOT NULL,
    session_id uuid NOT NULL,
    entry_number integer NOT NULL,
    CONSTRAINT "PK_recording_entries" PRIMARY KEY (recording_id, recorded_number),
    CONSTRAINT "FK_recording_entries_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_recording_entries_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT
);

CREATE TABLE timing_snapshots (
    snapshot_number integer NOT NULL,
    recording_id uuid NOT NULL,
    captured_at_utc timestamp with time zone NOT NULL,
    simulation_time double precision,
    seconds_remaining double precision,
    race_length_laps integer,
    race_length_seconds double precision,
    race_length_unit smallint NOT NULL,
    pit_window_status smallint NOT NULL,
    pit_window_start integer,
    pit_window_end integer,
    pit_window_unit smallint NOT NULL,
    sector_starts real[] NOT NULL,
    sector_yellows boolean[] NOT NULL,
    CONSTRAINT "PK_timing_snapshots" PRIMARY KEY (recording_id, snapshot_number),
    CONSTRAINT "FK_timing_snapshots_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT
);

CREATE TABLE timing_cars (
    recorded_number integer NOT NULL,
    recording_id uuid NOT NULL,
    snapshot_number integer NOT NULL,
    position integer,
    position_in_class integer,
    completed_laps integer,
    track_position_fraction real,
    sector integer,
    current_lap_time_ms real,
    current_lap_valid boolean,
    current_sector_times_ms real[] NOT NULL,
    gap_to_car_ahead_ms real,
    gap_to_car_behind_ms real,
    in_pit_lane boolean,
    pit_lane_state smallint NOT NULL,
    pit_stop_status smallint NOT NULL,
    pit_stop_count integer,
    finish_status smallint NOT NULL,
    penalty_count integer,
    CONSTRAINT "PK_timing_cars" PRIMARY KEY (recording_id, snapshot_number, recorded_number),
    CONSTRAINT "FK_timing_cars_recording_entries_recording_id_recorded_number" FOREIGN KEY (recording_id, recorded_number) REFERENCES recording_entries (recording_id, recorded_number) ON DELETE RESTRICT,
    CONSTRAINT "FK_timing_cars_timing_snapshots_recording_id_snapshot_number" FOREIGN KEY (recording_id, snapshot_number) REFERENCES timing_snapshots (recording_id, snapshot_number) ON DELETE CASCADE
);

CREATE INDEX "IX_recording_entries_session_id_entry_number" ON recording_entries (session_id, entry_number);
CREATE INDEX "IX_timing_cars_recording_id_recorded_number" ON timing_cars (recording_id, recorded_number);
CREATE INDEX ix_timing_snapshots_recording_captured ON timing_snapshots (recording_id, captured_at_utc);

INSERT INTO recording_entries (recording_id, recorded_number, session_id, entry_number)
SELECT id, 0, session_id, entry_number FROM recordings;

-- As the migration with this name does: what is left over when two sessions become one can be deleted.
DO $$
DECLARE writer record;
BEGIN
    FOR writer IN
        SELECT grantee FROM information_schema.role_table_grants
        WHERE table_schema = current_schema() AND table_name = 'recordings' AND privilege_type = 'INSERT'
            AND grantee NOT IN (current_user, 'PUBLIC')
    LOOP
        EXECUTE format('GRANT DELETE ON sessions, session_entries, laps, pit_visits, timing_snapshots TO %I', writer.grantee);
    END LOOP;
END $$;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
SELECT '20261224202212_AllowJoining', "ProductVersion" FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820174838_InitialCreate';

COMMIT;
