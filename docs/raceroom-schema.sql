DO $EFHistory$
BEGIN
    IF pg_catalog.to_regclass('"__EFMigrationsHistory"') IS NULL THEN
        BEGIN
            CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);
        EXCEPTION WHEN duplicate_schema OR duplicate_table OR duplicate_object OR unique_violation THEN
            NULL;
        END;
        PERFORM 1 FROM pg_catalog.pg_class LIMIT 1;
    END IF;
END $EFHistory$;

START TRANSACTION;
CREATE TABLE car_classes (
    id uuid NOT NULL,
    name text NOT NULL,
    CONSTRAINT "PK_car_classes" PRIMARY KEY (id)
);

CREATE TABLE drivers (
    id uuid NOT NULL,
    sim_driver_id text,
    display_name text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT "PK_drivers" PRIMARY KEY (id)
);

CREATE TABLE game_versions (
    id uuid NOT NULL,
    game_version text,
    api_version_major integer NOT NULL,
    api_version_minor integer NOT NULL,
    connector_version text NOT NULL,
    first_seen_at timestamp with time zone NOT NULL,
    CONSTRAINT "PK_game_versions" PRIMARY KEY (id)
);

CREATE TABLE manufacturers (
    id uuid NOT NULL,
    name text NOT NULL,
    CONSTRAINT "PK_manufacturers" PRIMARY KEY (id)
);

CREATE TABLE tracks (
    id uuid NOT NULL,
    name text NOT NULL,
    CONSTRAINT "PK_tracks" PRIMARY KEY (id)
);

CREATE TABLE cars (
    id uuid NOT NULL,
    name text NOT NULL,
    manufacturer_id uuid,
    car_class_id uuid,
    sim_car_id text NOT NULL,
    CONSTRAINT "PK_cars" PRIMARY KEY (id),
    CONSTRAINT "FK_cars_car_classes_car_class_id" FOREIGN KEY (car_class_id) REFERENCES car_classes (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_cars_manufacturers_manufacturer_id" FOREIGN KEY (manufacturer_id) REFERENCES manufacturers (id) ON DELETE RESTRICT
);

CREATE TABLE track_layouts (
    id uuid NOT NULL,
    track_id uuid NOT NULL,
    name text NOT NULL,
    length_meters double precision NOT NULL,
    CONSTRAINT "PK_track_layouts" PRIMARY KEY (id),
    CONSTRAINT "FK_track_layouts_tracks_track_id" FOREIGN KEY (track_id) REFERENCES tracks (id) ON DELETE RESTRICT
);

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

CREATE TABLE recordings (
    id uuid NOT NULL,
    session_id uuid NOT NULL,
    entry_number integer NOT NULL,
    clock_ahead interval NOT NULL,
    last_snapshot_number integer,
    game_version_id uuid NOT NULL,
    driver_id uuid,
    player_name text,
    uploader_id uuid NOT NULL,
    driver_mismatch boolean NOT NULL,
    car_id uuid,
    sim_car_id text,
    sim_car_class_id text,
    sim_manufacturer_id text,
    capabilities bigint NOT NULL,
    schema_version integer NOT NULL,
    details jsonb,
    started_at timestamp with time zone NOT NULL,
    ended_at timestamp with time zone,
    CONSTRAINT "PK_recordings" PRIMARY KEY (id),
    CONSTRAINT "FK_recordings_cars_car_id" FOREIGN KEY (car_id) REFERENCES cars (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_recordings_drivers_driver_id" FOREIGN KEY (driver_id) REFERENCES drivers (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_recordings_game_versions_game_version_id" FOREIGN KEY (game_version_id) REFERENCES game_versions (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_recordings_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT,
    CONSTRAINT "FK_recordings_sessions_session_id" FOREIGN KEY (session_id) REFERENCES sessions (id) ON DELETE RESTRICT
);

CREATE TABLE laps (
    session_id uuid NOT NULL,
    entry_number integer NOT NULL,
    lap_number integer NOT NULL,
    recording_id uuid,
    lap_time interval,
    sector_times_ms real[] NOT NULL,
    quality_score real,
    is_valid boolean,
    position integer,
    crossed_at timestamp with time zone,
    game_seconds double precision,
    timed_by uuid,
    fuel_used real,
    CONSTRAINT "PK_laps" PRIMARY KEY (session_id, entry_number, lap_number),
    CONSTRAINT "FK_laps_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_laps_session_entries_session_id_entry_number" FOREIGN KEY (session_id, entry_number) REFERENCES session_entries (session_id, entry_number) ON DELETE RESTRICT
);

CREATE TABLE operating_windows (
    id bigint GENERATED BY DEFAULT AS IDENTITY,
    recording_id uuid NOT NULL,
    corner smallint NOT NULL,
    compound integer,
    tyre_optimal_celsius real,
    tyre_cold_celsius real,
    tyre_hot_celsius real,
    brake_optimal_celsius real,
    brake_cold_celsius real,
    brake_hot_celsius real,
    CONSTRAINT "PK_operating_windows" PRIMARY KEY (id),
    CONSTRAINT "FK_operating_windows_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT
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

CREATE TABLE telemetry_samples (
    recording_id uuid NOT NULL,
    timestamp timestamp with time zone NOT NULL,
    sequence_number bigint NOT NULL,
    simulation_time double precision NOT NULL,
    lap_number integer NOT NULL,
    sector integer NOT NULL,
    speed real NOT NULL,
    throttle real,
    brake real,
    clutch real,
    steering real NOT NULL,
    gear smallint,
    engine_rpm real NOT NULL,
    fuel_left real NOT NULL,
    position smallint,
    track_position_fraction real,
    tyre_grip_fl real,
    tyre_grip_fr real,
    tyre_grip_rl real,
    tyre_grip_rr real,
    tyre_load_newtons_fl real,
    tyre_load_newtons_fr real,
    tyre_load_newtons_rl real,
    tyre_load_newtons_rr real,
    tyre_dirt_fl real,
    tyre_dirt_fr real,
    tyre_dirt_rl real,
    tyre_dirt_rr real,
    tyre_flatspot_fl smallint,
    tyre_flatspot_fr smallint,
    tyre_flatspot_rl smallint,
    tyre_flatspot_rr smallint,
    tyre_surface_material_fl smallint,
    tyre_surface_material_fr smallint,
    tyre_surface_material_rl smallint,
    tyre_surface_material_rr smallint,
    tyre_rotation_radians_per_second_fl real,
    tyre_rotation_radians_per_second_fr real,
    tyre_rotation_radians_per_second_rl real,
    tyre_rotation_radians_per_second_rr real,
    wheel_speed_fl real,
    wheel_speed_fr real,
    wheel_speed_rl real,
    wheel_speed_rr real,
    tyre_pressure_fl real,
    tyre_pressure_fr real,
    tyre_pressure_rl real,
    tyre_pressure_rr real,
    tyre_wear_fl real,
    tyre_wear_fr real,
    tyre_wear_rl real,
    tyre_wear_rr real,
    tyre_temp_fl_inner real,
    tyre_temp_fl_middle real,
    tyre_temp_fl_outer real,
    tyre_temp_fr_inner real,
    tyre_temp_fr_middle real,
    tyre_temp_fr_outer real,
    tyre_temp_rl_inner real,
    tyre_temp_rl_middle real,
    tyre_temp_rl_outer real,
    tyre_temp_rr_inner real,
    tyre_temp_rr_middle real,
    tyre_temp_rr_outer real,
    tyre_type_front integer,
    tyre_type_rear integer,
    tyre_subtype_front integer,
    tyre_subtype_rear integer,
    brake_temp_fl real,
    brake_temp_fr real,
    brake_temp_rl real,
    brake_temp_rr real,
    brake_pressure_fl real,
    brake_pressure_fr real,
    brake_pressure_rl real,
    brake_pressure_rr real,
    brake_bias real,
    suspension_travel_fl real,
    suspension_travel_fr real,
    suspension_travel_rl real,
    suspension_travel_rr real,
    suspension_velocity_fl real,
    suspension_velocity_fr real,
    suspension_velocity_rl real,
    suspension_velocity_rr real,
    ride_height_fl real,
    ride_height_fr real,
    ride_height_rl real,
    ride_height_rr real,
    camber_fl real,
    camber_fr real,
    camber_rl real,
    camber_rr real,
    third_spring_travel_front real,
    third_spring_travel_rear real,
    third_spring_velocity_front real,
    third_spring_velocity_rear real,
    front_roll_angle real,
    rear_roll_angle real,
    front_wing_height real,
    world_position_x double precision,
    world_position_y double precision,
    world_position_z double precision,
    local_velocity_longitudinal real,
    local_velocity_lateral real,
    local_velocity_vertical real,
    acceleration_longitudinal real,
    acceleration_lateral real,
    acceleration_vertical real,
    gforce_longitudinal real,
    gforce_lateral real,
    gforce_vertical real,
    orientation_pitch real,
    orientation_yaw real,
    orientation_roll real,
    angular_acceleration_pitch real,
    angular_acceleration_yaw real,
    angular_acceleration_roll real,
    pitch_rate real,
    yaw_rate real,
    roll_rate real,
    downforce_newtons real,
    engine_torque_newton_metres real,
    steering_force real,
    steering_force_percent real,
    engine_temp_celsius real,
    engine_oil_temp_celsius real,
    engine_oil_pressure_kpa real,
    fuel_pressure_kpa real,
    turbo_pressure_bar real,
    engine_map_setting integer,
    engine_brake_setting integer,
    battery_state_of_charge_percent real,
    virtual_energy_left_mj real,
    virtual_energy_capacity_mj real,
    virtual_energy_per_lap_mj real,
    abs_setting integer,
    abs_active boolean,
    traction_control_setting integer,
    traction_control_active boolean,
    traction_control_percent real,
    control_type smallint,
    push_to_pass_available integer,
    push_to_pass_engaged integer,
    push_to_pass_amount_left integer,
    push_to_pass_engaged_time_left_seconds real,
    push_to_pass_wait_time_left_seconds real,
    drs_equipped smallint,
    drs_available smallint,
    drs_engaged smallint,
    drs_activations_left integer,
    drs_activations_unlimited boolean,
    drs_activations_total integer,
    pit_window_status smallint,
    pit_window_start integer,
    pit_window_end integer,
    pit_state smallint,
    pit_action integer,
    pit_stops_performed integer,
    pit_total_duration_seconds real,
    pit_elapsed_time_seconds real,
    flag_yellow smallint,
    flag_blue smallint,
    flag_black smallint,
    flag_green smallint,
    flag_checkered smallint,
    flag_white smallint,
    flag_black_and_white smallint,
    damage_engine real,
    damage_transmission real,
    damage_aerodynamics real,
    damage_suspension real,
    incident_points integer,
    max_incident_points integer,
    cut_track_warnings integer,
    CONSTRAINT "PK_telemetry_samples" PRIMARY KEY (recording_id, timestamp, sequence_number),
    CONSTRAINT "FK_telemetry_samples_recordings_recording_id" FOREIGN KEY (recording_id) REFERENCES recordings (id) ON DELETE RESTRICT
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

CREATE UNIQUE INDEX "IX_car_classes_name" ON car_classes (name);

CREATE INDEX "IX_cars_car_class_id" ON cars (car_class_id);

CREATE INDEX "IX_cars_manufacturer_id" ON cars (manufacturer_id);

CREATE UNIQUE INDEX "IX_cars_sim_car_id" ON cars (sim_car_id);

CREATE UNIQUE INDEX "IX_drivers_display_name" ON drivers (display_name) WHERE sim_driver_id IS NULL;

CREATE UNIQUE INDEX "IX_drivers_sim_driver_id" ON drivers (sim_driver_id);

CREATE UNIQUE INDEX "IX_game_versions_game_version_api_version_major_api_version_mi~" ON game_versions (game_version, api_version_major, api_version_minor, connector_version);

CREATE INDEX "IX_laps_recording_id" ON laps (recording_id);

CREATE UNIQUE INDEX "IX_manufacturers_name" ON manufacturers (name);

CREATE UNIQUE INDEX ux_operating_windows_recording_corner_compound ON operating_windows (recording_id, corner, compound) NULLS NOT DISTINCT;

CREATE INDEX "IX_recording_entries_session_id_entry_number" ON recording_entries (session_id, entry_number);

CREATE INDEX "IX_recordings_car_id" ON recordings (car_id);

CREATE INDEX "IX_recordings_driver_id" ON recordings (driver_id);

CREATE INDEX "IX_recordings_session_id_entry_number" ON recordings (session_id, entry_number);

CREATE INDEX ix_recordings_game_version ON recordings (game_version_id);

CREATE INDEX "IX_sessions_track_layout_id" ON sessions (track_layout_id);

CREATE INDEX ix_telemetry_recording_lap ON telemetry_samples (recording_id, lap_number);

CREATE INDEX ix_telemetry_timestamp_brin ON telemetry_samples USING brin (timestamp);

CREATE INDEX "IX_timing_cars_recording_id_recorded_number" ON timing_cars (recording_id, recorded_number);

CREATE INDEX ix_timing_snapshots_recording_captured ON timing_snapshots (recording_id, captured_at_utc);

CREATE UNIQUE INDEX "IX_track_layouts_track_id_name" ON track_layouts (track_id, name);

CREATE UNIQUE INDEX "IX_tracks_name" ON tracks (name);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20260820174838_InitialCreate', '11.0.1');

COMMIT;

START TRANSACTION;
DO $$
DECLARE writer record;
BEGIN
    IF to_regclass('recordings') IS NULL THEN
        RAISE EXCEPTION 'This database is from before 24 December 2026. Convert it with tools/split-sessions.sql first.';
    END IF;

    FOR writer IN
        SELECT grantee FROM information_schema.role_table_grants
        WHERE table_schema = current_schema() AND table_name = 'recordings' AND privilege_type = 'INSERT'
            AND grantee NOT IN (current_user, 'PUBLIC')
    LOOP
        EXECUTE format('GRANT DELETE ON sessions, session_entries, laps, pit_visits, timing_snapshots TO %I', writer.grantee);
    END LOOP;
END $$;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261224202212_AllowJoining', '11.0.1');

COMMIT;

START TRANSACTION;
CREATE TABLE driver_names (
    driver_id uuid NOT NULL,
    name text NOT NULL,
    first_seen_at timestamp with time zone NOT NULL,
    last_seen_at timestamp with time zone NOT NULL,
    CONSTRAINT "PK_driver_names" PRIMARY KEY (driver_id, name),
    CONSTRAINT "FK_driver_names_drivers_driver_id" FOREIGN KEY (driver_id) REFERENCES drivers (id) ON DELETE RESTRICT
);

ALTER TABLE session_entries ADD driver_id uuid;

-- Somebody without an id could be tied to a driver with the same name, who uploads with another key. The details
-- say what the game gave, except for simulated drivers. A mismatch is only found when it gave an id.
UPDATE session_entries entry SET driver_id = driver.id
FROM recordings recording JOIN drivers driver ON driver.id = recording.driver_id
WHERE driver.sim_driver_id IS NOT NULL
  AND (recording.driver_mismatch OR coalesce(recording.details #>> '{vehicle,userId}', driver.sim_driver_id) = driver.sim_driver_id)
  AND recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number;

-- Two recordings of one car were put together by the name, and can be of two drivers.
DO $$
DECLARE cars bigint; races bigint;
BEGIN
    SELECT count(*), count(DISTINCT entry.session_id) INTO cars, races FROM session_entries entry
    WHERE entry.driver_id IS NULL OR EXISTS (
        SELECT FROM recordings recording LEFT JOIN drivers driver ON driver.id = recording.driver_id
        WHERE recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number
          AND (driver.id IS DISTINCT FROM entry.driver_id
            OR NOT (recording.driver_mismatch OR coalesce(recording.details #>> '{vehicle,userId}', driver.sim_driver_id) = driver.sim_driver_id)));
    IF cars > 0 THEN
        RAISE EXCEPTION '% cars in % sessions were stored without one driver who has an id. Nothing was changed. Remove those cars or sessions first, or start with an empty database.', cars, races;
    END IF;
END $$;

-- As now, a clock that is ahead does not decide on the newest name.
INSERT INTO driver_names (driver_id, name, first_seen_at, last_seen_at)
SELECT entry.driver_id, btrim(seen.name), least(min(recording.started_at), now()), least(max(recording.started_at), now())
FROM recordings recording
JOIN session_entries entry ON entry.session_id = recording.session_id AND entry.entry_number = recording.entry_number
CROSS JOIN LATERAL (VALUES (recording.player_name), (entry.display_name)) seen (name)
WHERE entry.driver_id IS NOT NULL AND btrim(seen.name) <> ''
GROUP BY 1, 2;

-- It is of use to nobody there, and everybody who can open the session could read it.
UPDATE recordings SET details = details #- '{vehicle,userId}' WHERE details #> '{vehicle,userId}' IS NOT NULL;

ALTER TABLE session_entries ALTER COLUMN driver_id SET NOT NULL;

ALTER TABLE session_entries DROP COLUMN display_name;

ALTER TABLE recordings DROP CONSTRAINT "FK_recordings_drivers_driver_id";

DROP INDEX "IX_recordings_driver_id";

DROP INDEX "IX_drivers_display_name";

ALTER TABLE recordings DROP COLUMN driver_id;

ALTER TABLE recordings DROP COLUMN player_name;

ALTER TABLE drivers DROP COLUMN display_name;

DELETE FROM drivers WHERE sim_driver_id IS NULL;

ALTER TABLE drivers ALTER COLUMN sim_driver_id SET NOT NULL;

ALTER TABLE drivers ADD is_computer boolean NOT NULL DEFAULT FALSE;

CREATE INDEX "IX_session_entries_driver_id" ON session_entries (driver_id);

ALTER TABLE session_entries ADD CONSTRAINT "FK_session_entries_drivers_driver_id" FOREIGN KEY (driver_id) REFERENCES drivers (id) ON DELETE RESTRICT;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261225004749_DriverNames', '11.0.1');

COMMIT;

START TRANSACTION;
ALTER TABLE sessions ADD layout_length_meters double precision;

UPDATE sessions session SET layout_length_meters = layout.length_meters
FROM track_layouts layout
WHERE layout.id = session.track_layout_id AND layout.length_meters > 0;

ALTER TABLE track_layouts DROP COLUMN length_meters;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261225193739_SessionTrackLength', '11.0.1');

COMMIT;

