-- Adds the tables for every car's timing to a RaceRoom database that was made without them. The
-- migration was edited in place, so EF does not see that they are missing.
--
-- DISPOSABLE. A database made today has them. The statements are those of docs/raceroom-schema.sql.
--
--   docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres -d raceroom < tools/add-timing-tables.sql

BEGIN;

-- The logins that write and read only get access to what the owner of the other tables makes.
SELECT set_config('role', tableowner, true) FROM pg_tables WHERE schemaname = 'public' AND tablename = 'sessions';

CREATE TABLE timing_entries (
    entry_number integer NOT NULL,
    session_id uuid NOT NULL,
    is_local boolean NOT NULL,
    display_name text NOT NULL,
    car_number integer,
    sim_car_id text,
    sim_car_class_id text,
    sim_manufacturer_id text,
    CONSTRAINT "PK_timing_entries" PRIMARY KEY (session_id, entry_number),
    CONSTRAINT "FK_timing_entries_sessions_session_id" FOREIGN KEY (session_id) REFERENCES sessions (id) ON DELETE RESTRICT
);

CREATE TABLE timing_snapshots (
    snapshot_number integer NOT NULL,
    session_id uuid NOT NULL,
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
    CONSTRAINT "PK_timing_snapshots" PRIMARY KEY (session_id, snapshot_number),
    CONSTRAINT "FK_timing_snapshots_sessions_session_id" FOREIGN KEY (session_id) REFERENCES sessions (id) ON DELETE RESTRICT
);

CREATE TABLE timing_cars (
    entry_number integer NOT NULL,
    session_id uuid NOT NULL,
    snapshot_number integer NOT NULL,
    position integer,
    position_in_class integer,
    completed_laps integer,
    track_position_fraction real,
    sector integer,
    current_lap_time_ms real,
    previous_lap_time_ms real,
    best_lap_time_ms real,
    current_lap_valid boolean,
    current_sector_times_ms real[] NOT NULL,
    previous_sector_times_ms real[] NOT NULL,
    best_sector_times_ms real[] NOT NULL,
    gap_to_car_ahead_ms real,
    gap_to_car_behind_ms real,
    in_pit_lane boolean,
    pit_lane_state smallint NOT NULL,
    pit_stop_status smallint NOT NULL,
    pit_stop_count integer,
    finish_status smallint NOT NULL,
    penalty_count integer,
    CONSTRAINT "PK_timing_cars" PRIMARY KEY (session_id, snapshot_number, entry_number),
    CONSTRAINT "FK_timing_cars_timing_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES timing_entries (session_id, entry_number) ON DELETE RESTRICT,
    CONSTRAINT "FK_timing_cars_timing_snapshots_session_id_snapshot_number" FOREIGN KEY (session_id, snapshot_number) REFERENCES timing_snapshots (session_id, snapshot_number) ON DELETE RESTRICT
);

CREATE INDEX "IX_timing_cars_session_id_entry_number" ON timing_cars (session_id, entry_number);

COMMIT;
