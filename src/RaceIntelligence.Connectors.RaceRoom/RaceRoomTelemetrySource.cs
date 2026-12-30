using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Core.Games;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>
/// <see cref="ITelemetrySource{TSample}"/> implementation for RaceRoom Racing Experience, reading its
/// <c>"$R3E"</c> named shared memory block.
/// </summary>
/// <remarks>
/// <para>
/// All fallible I/O (opening the shared memory block, reading a snapshot) is centralized in the
/// synchronous <see cref="ProcessTick"/> method and its helpers, which never throw — every known
/// failure mode is converted into a <see cref="ConnectionStateChanged"/> transition instead. This
/// keeps <see cref="ReadAllAsync"/> itself free of any <c>try</c>/<c>catch</c> around
/// <see langword="yield return"/>, which C# disallows (a <c>try</c> block containing a
/// <c>yield return</c> may have a <c>finally</c>, but never a <c>catch</c>).
/// </para>
/// <para>
/// See the state machine documented on <see cref="ProcessTick"/>'s helpers: opening the shared
/// memory and validating its version takes a connection from Disconnected/WaitingForSimulator to
/// Connected; a recognized session type, held steady for
/// <see cref="RaceRoomConnectorOptions.SessionStartDebounce"/>, takes it from Connected to
/// InSession; and a genuine session boundary — the session type becoming unavailable, the (track, layout, session type, session iteration) tuple changing, or
/// the simulation tick counter regressing (an in-game session restart, which otherwise looks
/// identical) — ends the current session.
/// </para>
/// <para>
/// <b>An in-session menu suspends the session; it does not end it.</b> RaceRoom sets
/// <c>game_in_menus</c> for its in-session (ESC) menu, not only for the main menu, so treating it
/// as a session boundary ended and restarted the session every time the driver paused — one
/// qualifying session became six database rows, and any lap completed while the menu was open was
/// dropped, because the restart re-based the lap counter. Menus and <c>game_paused</c> therefore
/// move the source to SessionSuspended, which keeps the session id, sequence numbering and lap
/// count intact and publishes no samples until the driver returns. Laps completed during the
/// suspension are emitted on resume by the same catch-up path that covers a skipped poll.
/// </para>
/// <para>
/// <b>Only the player's own driving is collected.</b> A replay, and another car that is watched from the
/// race monitor, suspend the session in the same way. Then the block has the laps and the inputs of
/// somebody else, and no session starts from it either, as it would be stored as theirs. See
/// <see cref="R3ESharedRaw.Player"/> for how such a frame is told apart.
/// </para>
/// <para>
/// <b>The timing of the field goes on while suspended</b>, unless the game is paused or shows a
/// replay, and only when something in it has moved. When the session is restarted meanwhile it stops, as
/// what comes then belongs to another recording. See <see cref="R3ESessionProgress"/>.
/// </para>
/// <para>
/// While suspended, nothing else in the frame ends the session: a menu frame's session type and phase
/// can describe the menu rather than the session behind it, so end conditions are re-evaluated only
/// once the driver is back on track. The only rules that apply while suspended are another session's name and
/// <see cref="RaceRoomConnectorOptions.MaxSuspendDuration"/>.
/// </para>
/// <para>
/// <b>Game exit is detected by a frozen tick counter, not by the mapping disappearing.</b> The
/// <c>$R3E</c> section stays mapped and readable for as long as this process holds a handle to it,
/// so a RaceRoom that has exited (or crashed, or hung) is indistinguishable from one that simply
/// stopped writing: every poll keeps returning the last frame it wrote, forever. While in a
/// session, this source therefore treats <c>game_simulation_ticks</c> not advancing for
/// <see cref="RaceRoomConnectorOptions.StaleFrameTimeout"/> as the game being gone — it ends the
/// session and drops back to Disconnected so the reconnect loop can pick the game back up when it
/// returns. A session also starts only from a frame that has moved, as the last one is still there.
/// Note that a *frozen* counter cannot be caught by the tick-regression check, which only fires on a
/// counter that moves backwards.
/// </para>
/// </remarks>
public sealed class RaceRoomTelemetrySource : ITelemetrySource<RaceRoomReading>
{
    private static readonly string[] GameProcessNames = ["RRRE64", "RRRE"];

    private readonly RaceRoomConnectorOptions _options;
    private readonly Func<ISharedMemoryView> _viewFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;
    private readonly RunState _run = new();
    private ConnectionState _state = ConnectionState.Disconnected;
    private string? _reason;
    private GameVersionIdentity? _version;
    private bool _disposed;

    /// <summary>Creates a source that reads the real RaceRoom shared memory block.</summary>
    /// <param name="options">Polling/reconnect tuning.</param>
    /// <param name="logger">Gets what the game says about who is in the session.</param>
    public RaceRoomTelemetrySource(RaceRoomConnectorOptions options, ILogger<RaceRoomTelemetrySource> logger)
        : this(options, MappedFileSharedMemoryView.Open, logger)
    {
    }

    /// <summary>Test seam: supply a fake shared-memory source instead of opening the real one.</summary>
    internal RaceRoomTelemetrySource(RaceRoomConnectorOptions options, Func<ISharedMemoryView> viewFactory, ILogger? logger = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(viewFactory);

        _options = options;
        _viewFactory = viewFactory;
        _logger = logger ?? NullLogger.Instance;
        _clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var timer = new PeriodicTimer(_options.PollInterval, _clock);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                foreach (var telemetryEvent in ProcessTick())
                {
                    yield return telemetryEvent;
                }

                bool waitingToConnect = _state is ConnectionState.Disconnected
                    or ConnectionState.WaitingForSimulator
                    or ConnectionState.Faulted;
                if (waitingToConnect)
                {
                    try
                    {
                        await Task.Delay(_options.ReconnectDelay, _clock, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        yield break;
                    }
                }
                else if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield break;
                }
            }
        }
        finally
        {
            _run.View?.Dispose();
            _run.View = null;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return ValueTask.CompletedTask;
        }

        _disposed = true;
        _run.View?.Dispose();
        _run.View = null;
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Runs exactly one poll tick's worth of the state machine and returns every event it
    /// produced, in order. Never throws — every fallible operation inside is caught and converted
    /// into a state transition.
    /// </summary>
    private List<TelemetryEvent<RaceRoomReading>> ProcessTick()
    {
        var events = new List<TelemetryEvent<RaceRoomReading>>(4);
        var now = _clock.GetUtcNow();

        switch (_state)
        {
            case ConnectionState.Disconnected:
            case ConnectionState.WaitingForSimulator:
            // Faulted retries too. It is reached only from the catch-all in TryConnect, which means
            // "something we did not anticipate", not "something that cannot get better" — and the
            // things that land there in practice (a transient permissions or mapping error while
            // the game is starting) clear on their own. Leaving it terminal cost a whole race for a
            // fault that a two-second retry would have cleared, and left the loop spinning at the
            // full poll rate producing nothing. A fault that persists is
            // reported once, because SetState leaves out what it has said already.
            case ConnectionState.Faulted:
                TryConnect(events, now);
                break;

            case ConnectionState.Connected:
            case ConnectionState.InSession:
            case ConnectionState.SessionSuspended:
                ProcessConnectedTick(events, now);
                break;

            default:
                break;
        }

        return events;
    }

    /// <summary>Disconnected/WaitingForSimulator: attempt to open and version-check the shared memory block.</summary>
    private void TryConnect(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now)
    {
        ISharedMemoryView? view = null;
        try
        {
            view = _viewFactory();

            if (!R3EVersionGate.TryValidate(view, out var layout, out string? failureReason))
            {
                SetState(ConnectionState.WaitingForSimulator, events, now, failureReason);
                view.Dispose();
                return;
            }

            _run.View = view;
            _run.Layout = layout;
            SetState(ConnectionState.Connected, events, now, reason: null);
        }
        catch (FileNotFoundException)
        {
            // The documented, expected way OpenExisting reports "RaceRoom is not running yet".
            view?.Dispose();
            SetState(ConnectionState.WaitingForSimulator, events, now, "RaceRoom is not currently running (shared memory \"$R3E\" was not found).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            view?.Dispose();
            SetState(ConnectionState.WaitingForSimulator, events, now, $"failed to open the RaceRoom shared memory block: {ex.Message}");
        }
        catch (Exception ex)
        {
            // Something genuinely unexpected — do not let it escape ProcessTick/ReadAllAsync.
            view?.Dispose();
            SetState(ConnectionState.Faulted, events, now, $"unexpected error connecting to RaceRoom: {ex.Message}");
        }
    }

    /// <summary>Connected, InSession or SessionSuspended: read one snapshot and advance the state machine from it.</summary>
    private void ProcessConnectedTick(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now)
    {
        var view = _run.View;
        R3ESharedRaw raw = default;
        var outcome = view is null || !view.IsValid
            ? ReadOutcome.Failed
            : TryReadRaw(view, out raw);

        if (outcome == ReadOutcome.Torn)
        {
            // The game rewrote the block underneath us; this snapshot mixes two frames and must not
            // be published. Skipping the tick is free — the next poll is 1/60th of a second away —
            // whereas a torn frame would be stored permanently.
            return;
        }

        if (outcome == ReadOutcome.Failed)
        {
            Disconnect(events, now, "lost connection to the RaceRoom shared memory block.");
            return;
        }

        // The block stays open when somebody quits the game, so the next one to write it can be another version.
        // Then nothing else in it can be trusted before its layout is checked again.
        if (R3ELayout.Of(in raw) != _run.Layout)
        {
            Disconnect(events, now, "RaceRoom's shared memory block is from another version than before.");
            return;
        }

        _run.HasMoved = raw.Player.GameSimulationTicks != _run.SeenTicks;
        _run.SeenTicks = raw.Player.GameSimulationTicks;

        var frame = FrameStatus.Of(in raw);
        _run.Clock.MoveTo(in raw, frame.IsGoingOn, now);
        if (_state == ConnectionState.Connected)
        {
            ProcessFrameWithoutSession(events, now, in raw, frame);
        }
        else
        {
            var mayBeHalf = MayBeHalfSomebodyElses(in raw, frame);
            if (mayBeHalf && !frame.IsSuspended)
            {
                // When it is suspended already, what the log said last still holds.
                frame = frame with { SuspendedBecause = _reason ?? FrameStatus.AnotherCar };
            }

            if (frame.IsSuspended)
            {
                ProcessSuspendedFrame(events, now, in raw, frame, mayBeHalf);
            }
            else
            {
                ProcessSessionFrame(events, now, in raw, frame);
            }
        }
    }

    /// <summary>
    /// Whether the frame can be half of a car that was watched until now, or that is watched from now on: the player's id and
    /// clock, with the slot, the laps and the speed of the other. The clock that is read again can't show that, as it was
    /// written already. It is over when the clock has moved, as the game then has written a frame to the end. While the player's
    /// clock is 0 nothing is whole: it is the first to go when they watch another car.
    /// </summary>
    private bool MayBeHalfSomebodyElses(in R3ESharedRaw raw, FrameStatus frame)
    {
        if (frame.IsSomebodyElses)
        {
            _run.ShowedSomebodyElse = true;
            _run.AfterSomebodyElse = null;
            return false;
        }

        if (!frame.HasSession)
        {
            return false;
        }

        var ticks = raw.Player.GameSimulationTicks;
        if (ticks <= 0)
        {
            _run.AfterSomebodyElse = null;
            return true;
        }

        var slot = raw.VehicleInfo.SlotId;
        if (!_run.ShowedSomebodyElse && slot == _run.OwnSlot)
        {
            _run.AfterSomebodyElse = null;
            return false;
        }

        if (_run.AfterSomebodyElse is { } first && first.Ticks != ticks && (slot == _run.OwnSlot || slot == first.Slot))
        {
            _run.ShowedSomebodyElse = false;
            _run.OwnSlot = slot;
            return false;
        }

        if (_run.AfterSomebodyElse?.Slot != slot)
        {
            _run.AfterSomebodyElse = (ticks, slot);
        }

        return true;
    }

    /// <summary>Ends any session and lets go of the shared memory block, so that the next tick reconnects.</summary>
    private void Disconnect(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, string reason)
    {
        EndCurrentSessionIfAny(events, now);
        _run.ClearPendingStart();
        _run.View?.Dispose();
        _run.View = null;
        SetState(ConnectionState.Disconnected, events, now, reason);
    }

    /// <summary>
    /// Connected: no session yet. Waiting for the key to settle discards the sub-second flicker the
    /// game publishes while loading the next session.
    /// </summary>
    private void ProcessFrameWithoutSession(
        List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, FrameStatus frame)
    {
        if (frame.IsOnTrack)
        {
            StartSessionOnceKeyIsStable(events, now, in raw, frame.Key);
        }
        else
        {
            _run.ClearPendingStart();
        }
    }

    /// <summary>
    /// InSession or SessionSuspended, on a frame where the driver is not driving. The session
    /// survives unless the frame names another one, or this has gone on for too long.
    /// </summary>
    /// <remarks>
    /// Deliberately no other checks. A menu frame reports the menu's session type and phase, not the
    /// suspended session's, so evaluating the other boundaries against it would end the session on
    /// every menu visit.
    /// </remarks>
    private void ProcessSuspendedFrame(
        List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, FrameStatus frame, bool mayBeHalf)
    {
        // The one boundary worth trusting from a menu frame: it names a different session that
        // is unambiguously real. That is the game loading the next session while the loading
        // screen still counts as "in menus", and it ends the previous session promptly instead
        // of leaving it open until the suspend timeout.
        //
        // A session type of "unavailable" is deliberately NOT treated the same way. It is what
        // the main menu reports, but it cannot be distinguished from a mid-session menu that
        // simply stops publishing a session type. Waiting costs a late ended_at on a session the
        // driver abandoned; guessing wrong would end every paused session.
        bool movedToAnotherSession = frame.HasSession && _run.CurrentKey is { } suspendedKey && suspendedKey != frame.Key;

        if (movedToAnotherSession)
        {
            EndCurrentSessionIfAny(events, now);
            SetState(ConnectionState.Connected, events, now, reason: null);
            return;
        }

        if (_state == ConnectionState.InSession)
        {
            _run.StoodStillSinceUtc = now;
            SetState(ConnectionState.SessionSuspended, events, now, frame.SuspendedBecause);
        }
        else if (now - _run.StoodStillSinceUtc >= _options.MaxSuspendDuration)
        {
            EndCurrentSessionIfAny(events, now);
            SetState(ConnectionState.Connected, events, now, $"the session stayed suspended for longer than {_options.MaxSuspendDuration}; presuming it was abandoned.");
            return;
        }
        else
        {
            // Somebody is in the garage menu before they watch another car. The log says so, and the time goes on.
            SetState(ConnectionState.SessionSuspended, events, now, frame.SuspendedBecause);
        }

        // Nothing of a frame that may be half of another car: it could name the wrong one as the player's, or be the first
        // of another race.
        var isOwnCar = !frame.IsSomebodyElses;
        if (frame.IsGoingOn && !mayBeHalf && FollowFieldIfDue(now, in raw, isOwnCar, isDriving: false, out var cars))
        {
            // How long a session may wait only counts while the game stands still.
            _run.StoodStillSinceUtc = now;
            EmitStandings(events, now, in raw, cars, isOwnCar);
        }
    }

    /// <summary>
    /// InSession or SessionSuspended, on a frame that can be trusted: end the session at a real
    /// boundary, otherwise resume it if it was suspended and publish the frame.
    /// </summary>
    private void ProcessSessionFrame(
        List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, FrameStatus frame)
    {
        if (_state == ConnectionState.SessionSuspended)
        {
            LookForRestart(now, in raw);
        }

        if (IsSessionOver(in raw, frame))
        {
            EndCurrentSessionIfAny(events, now);
            SetState(ConnectionState.Connected, events, now, reason: null);

            // The same frame may already describe the next session. Starting it here rather than on
            // a later tick is what makes a restart read as SessionEnded immediately followed by
            // SessionStarted, once the key has settled.
            if (frame.IsOnTrack)
            {
                StartSessionOnceKeyIsStable(events, now, in raw, frame.Key);
            }

            return;
        }

        if (_state == ConnectionState.SessionSuspended)
        {
            // Resume the same session. The tick clock restarts from here: the frozen span while
            // suspended is not evidence that the game has stopped writing.
            _run.LastTicks = raw.Player.GameSimulationTicks;
            _run.LastTicksChangedAtUtc = now;
            _run.StoodStillSinceUtc = default;
            SetState(ConnectionState.InSession, events, now, reason: null);
        }

        // Checked before publishing a sample because a dead game keeps serving the same frame
        // indefinitely, and that frame is (by definition) still on-track, still the same session
        // key, and has ticks that are equal rather than lower — so nothing else here would ever fire.
        if (HasGameStoppedWriting(in raw, now))
        {
            Disconnect(events, now, $"RaceRoom's simulation tick counter has not advanced for {_options.StaleFrameTimeout}; presuming the game exited.");
            return;
        }

        // Also emits a LapCompleted per lap finished since the last published sample — which, after
        // a suspension, is every lap the driver completed before opening the menu on the out-lap as
        // well as any the game credited while it was open.
        EmitSample(events, now, in raw);
    }

    /// <summary>
    /// Before the session goes on: it can have been restarted since the last look, such as in a pause. When the cars can't be
    /// read as a whole they are looked at a moment later. Waiting for them could lose a lap that only this frame shows.
    /// </summary>
    private void LookForRestart(DateTimeOffset now, in R3ESharedRaw raw)
    {
        _run.Progress!.Return(in raw);
        if (R3EDriverDataReader.TryRead(_run.View!, in raw, out var cars) == DriverArrayReadOutcome.Ok)
        {
            Follow(now, in raw, cars, isOwnCar: true, isDriving: true);
        }
    }

    /// <summary>Whether a trustworthy frame shows that the current session has ended.</summary>
    private bool IsSessionOver(in R3ESharedRaw raw, FrameStatus frame)
    {
        bool keyChanged = _run.CurrentKey is { } currentKey && currentKey != frame.Key;

        // A restart from the in-session menu resumes with the tick counter re-based, which is the
        // only thing distinguishing it from an ordinary resume. Checked on the resuming frame too,
        // for exactly that reason.
        bool ticksRegressed = !keyChanged && raw.Player.GameSimulationTicks < _run.LastTicks;

        // The new clock can have passed the old one while the driver was away. Then the laps show it, or what was seen
        // meanwhile.
        bool beganAgain = _run.Progress!.HasBegunAgain
            || (_state == ConnectionState.SessionSuspended && raw.CompletedLaps >= 0 && raw.CompletedLaps < _run.LastCompletedLaps);

        return !frame.HasSession || keyChanged || ticksRegressed || beganAgain;
    }

    /// <summary>
    /// Whether the tick counter has stood still for <see cref="RaceRoomConnectorOptions.StaleFrameTimeout"/>,
    /// noting the time whenever it has moved.
    /// </summary>
    private bool HasGameStoppedWriting(in R3ESharedRaw raw, DateTimeOffset now)
    {
        if (raw.Player.GameSimulationTicks != _run.LastTicks)
        {
            _run.LastTicksChangedAtUtc = now;
            return false;
        }

        return now - _run.LastTicksChangedAtUtc >= _options.StaleFrameTimeout;
    }

    /// <summary>
    /// Connected -&gt; InSession, once <paramref name="key"/> has been reported unchanged for
    /// <see cref="RaceRoomConnectorOptions.SessionStartDebounce"/>.
    /// </summary>
    private void StartSessionOnceKeyIsStable(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, SessionKey key)
    {
        if (_run.PendingKey is not { } pending || pending != key)
        {
            _run.PendingKey = key;
            _run.PendingKeySinceUtc = now;
            _run.ToldThatIdIsMissing = false;
        }

        // A game that has exited leaves its last frame behind, which looks like a session that is going on.
        if (now - _run.PendingKeySinceUtc < _options.SessionStartDebounce || !_run.HasMoved)
        {
            return;
        }

        // A session of nobody is of no use. The id can come a moment later than the session.
        if (R3EDriverRoster.OwnIdOf(in raw) is not { } ownId)
        {
            if (!_run.ToldThatIdIsMissing && now - _run.PendingKeySinceUtc >= _options.SessionStartDebounce + _options.DriverIdWait)
            {
                _run.ToldThatIdIsMissing = true;
                _logger.LogWarning("Nothing is recorded or shown live, because the game gives no id for you. It starts when the game does.");
            }

            return;
        }

        _run.ClearPendingStart();
        StartSession(events, now, in raw, ownId);
    }

    /// <summary>Connected -&gt; InSession: begin tracking a new session and emit its first sample.</summary>
    private void StartSession(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, string ownId)
    {
        // Begins with the time, so the recording with the lowest id is the first of a session.
        _run.RecordingId = Guid.CreateVersion7(now);
        _run.CurrentKey = SessionKey.Of(in raw);
        _run.Roster = new R3EDriverRoster(ownId, _options.DriverIdWait);
        _run.Progress = new R3ESessionProgress();
        _run.OwnSlot = raw.VehicleInfo.SlotId;
        _run.LastCompletedLaps = raw.CompletedLaps;
        _run.LastTicks = raw.Player.GameSimulationTicks;
        _run.LastTicksChangedAtUtc = now;
        _run.SequenceNumber = 0;

        SetState(ConnectionState.InSession, events, now, reason: null);

        // Looked up again for each session, as the game may have been updated since the last one.
        var gameVersion = BuildVersionIdentity(raw.VersionMajor, raw.VersionMinor);
        if (gameVersion != _version)
        {
            _version = gameVersion;
            _run.SectorTimeConvention = R3ESectorTimeConvention.Cumulative;
        }

        var sessionInfo = R3ETelemetryMapper.ToSessionInfo(in raw, _run.RecordingId, ownId, gameVersion, now);
        events.Add(new SessionStarted { OccurredAtUtc = now, Session = sessionInfo });

        EmitSample(events, now, in raw);
    }

    /// <summary>Maps and emits one telemetry sample, plus a LapCompleted if completed_laps advanced.</summary>
    private void EmitSample(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw)
    {
        var sample = R3ETelemetryMapper.ToSample(in raw, _run.RecordingId, _run.SequenceNumber++, now);
        events.Add(new TelemetrySampleReceived<RaceRoomReading>
        {
            OccurredAtUtc = now,
            Sample = new RaceRoomReading(sample, OperatingWindowsIfDue(now, in raw))
            {
                Clock = R3ETelemetryMapper.ToSessionClock(in raw),
            },
        });

        if (_run.LastCompletedLaps < 0)
        {
            // The count was not there yet when the session began, so the first one is no lap that was driven here.
            _run.LastCompletedLaps = raw.CompletedLaps;
        }
        else if (raw.CompletedLaps > _run.LastCompletedLaps)
        {
            // One LapCompleted per lap actually completed, not one per observation. A skipped poll
            // (GC pause, a stalled frame, the process descheduled) can advance completed_laps by
            // more than one, and emitting a single event would silently delete the laps in between.
            // Only the newest of them is described by this snapshot's lap-scoped fields — the rest
            // are reported with their timings unknown rather than with the newest lap's numbers.
            int firstNewLap = _run.LastCompletedLaps + 1;
            int newestLap = raw.CompletedLaps;
            _run.LastCompletedLaps = newestLap;

            for (int lapNumber = firstNewLap; lapNumber <= newestLap; lapNumber++)
            {
                var lap = R3ETelemetryMapper.ToLapInfo(in raw, _run.RecordingId, lapNumber, snapshotDescribesThisLap: lapNumber == newestLap);
                events.Add(new LapCompleted { OccurredAtUtc = now, Lap = lap });
            }
        }

        _run.LastTicks = raw.Player.GameSimulationTicks;

        if (FollowFieldIfDue(now, in raw, isOwnCar: true, isDriving: true, out var cars))
        {
            EmitStandings(events, now, in raw, cars, isOwnCar: true);
        }
    }

    /// <summary>
    /// The operating windows, no more often than <see cref="RaceRoomConnectorOptions.OperatingWindowInterval"/>.
    /// They only change with the tyre compound, so most readings go without.
    /// </summary>
    private IReadOnlyList<OperatingWindow>? OperatingWindowsIfDue(DateTimeOffset now, in R3ESharedRaw raw)
    {
        if (now - _run.LastOperatingWindowsAtUtc < _options.OperatingWindowInterval)
        {
            return null;
        }

        _run.LastOperatingWindowsAtUtc = now;
        return R3ETelemetryMapper.ToOperatingWindows(in raw);
    }

    /// <summary>
    /// Reads the driver array, no more often than <see cref="RaceRoomConnectorOptions.StandingsInterval"/>.
    /// </summary>
    /// <returns>
    /// Whether there is something to publish: while driving always, unless it may be of another race, and otherwise only when
    /// something moved.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Standings go on while the driver sits in the garage or watches another car, as the race does. A
    /// race that is finished and then watched would otherwise keep the result from the moment the
    /// driver left the track. A game that stands still, or has quit, republishes its last field, so
    /// then something has to have moved.
    /// </para>
    /// <para>
    /// A torn or failed array read is not a connection failure: the player snapshot it accompanies
    /// was read cleanly and has already been published. The tick is skipped and the due-time is
    /// left untouched, so the next poll retries immediately rather than waiting out another
    /// interval.
    /// </para>
    /// </remarks>
    private bool FollowFieldIfDue(DateTimeOffset now, in R3ESharedRaw raw, bool isOwnCar, bool isDriving, out R3EDriverData[] cars)
    {
        cars = [];

        // Any negative interval disables standings, not only Timeout.InfiniteTimeSpan (-1 tick).
        // Testing for that exact value would let TimeSpan.FromSeconds(-1) fall through to the
        // comparison below, where "elapsed < a negative" is never true — silently turning an
        // obvious attempt to switch the feature off into reading the field on every single poll.
        if (_options.StandingsInterval < TimeSpan.Zero)
        {
            return false;
        }

        // No "never read yet" special case: LastStandingsAtUtc defaults to year 1, so the elapsed
        // span is ~739,000 days and the first tick of a session is always due.
        if (now - _run.LastStandingsAtUtc < _options.StandingsInterval)
        {
            return false;
        }

        var view = _run.View;
        if (view is null || !view.IsValid || _run.Progress is null)
        {
            return false;
        }

        if (R3EDriverDataReader.TryRead(view, in raw, out cars) != DriverArrayReadOutcome.Ok)
        {
            return false;
        }

        _run.LastStandingsAtUtc = now;
        return Follow(now, in raw, cars, isOwnCar, isDriving);
    }

    private bool Follow(DateTimeOffset now, in R3ESharedRaw raw, R3EDriverData[] cars, bool isOwnCar, bool isDriving)
    {
        var roster = _run.Roster!;
        // Who somebody is can become known by the time alone, also when nothing moves any more.
        var hasNews = _run.Progress!.Follow(
            in raw, cars, isOwnCar, roster.OwnCarIn(cars, in raw, isOwnCar), isDriving, isAwaited: roster.Waiting > 0, now);
        _run.Clock.Look(_run.Progress.HasMoved);
        return hasNews;
    }

    /// <param name="events">Where it goes.</param>
    /// <param name="now">When the block was read.</param>
    /// <param name="raw">The block.</param>
    /// <param name="cars">All cars in it.</param>
    /// <param name="isOwnCar">Whether the rest of the block is about the player's own car, and not one that they watch.</param>
    private void EmitStandings(
        List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, in R3ESharedRaw raw, R3EDriverData[] cars, bool isOwnCar)
    {
        var roster = _run.Roster!;
        if (isOwnCar)
        {
            // Settled from the local car, whose root block carries both a lap time and that lap's
            // splits, then applied to every car in the field. Checked on each snapshot rather than once
            // because the first frames of a session cannot answer it — nobody has completed a lap yet.
            _run.SectorTimeConvention = R3ESectorTimeConventionDetector.Detect(in raw, _run.SectorTimeConvention);
        }

        var standings = R3ETelemetryMapper.ToSessionStandings(
            cars, in raw, _run.RecordingId, now, _run.SectorTimeConvention, roster, _run.PitLane, isOwnCar, _run.Clock.Seconds);
        LogDrivers(roster);
        if (standings.Drivers.Count == 0)
        {
            // Nobody is known yet — nothing to say, and an empty tower would read as "everyone retired".
            return;
        }

        events.Add(new StandingsUpdated { OccurredAtUtc = now, Standings = standings });
    }

    /// <summary>Says who the game has in the session, once and again when that changes. It never names anybody.</summary>
    private void LogDrivers(R3EDriverRoster roster)
    {
        if (roster.LatePlayers > _run.LoggedLatePlayers)
        {
            _run.LoggedLatePlayers = roster.LatePlayers;
            _logger.LogWarning(
                "{LatePlayers} of the computer drivers turned out to be players, whose id came later than {Wait}.",
                roster.LatePlayers, _options.DriverIdWait);
        }

        var counts = roster.Counts;
        if (roster.Waiting > 0 || counts.Cars == 0 || counts == _run.LoggedDrivers)
        {
            return;
        }

        _run.LoggedDrivers = counts;
        _logger.LogInformation(
            "The game gives {Cars} cars: {Players} players, {Computers} computer drivers, {LeftOut} left out.",
            counts.Cars, counts.Players, counts.Computers, counts.LeftOut);
    }

    /// <summary>
    /// InSession or SessionSuspended, if either -&gt; emits SessionEnded and clears session state.
    /// </summary>
    /// <remarks>
    /// A suspended session is still a live session that has to be closed: the game exiting, or the
    /// suspension outstaying <see cref="RaceRoomConnectorOptions.MaxSuspendDuration"/>, must not
    /// leave it dangling with no <see cref="SessionEnded"/> ever emitted.
    /// </remarks>
    private void EndCurrentSessionIfAny(List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now)
    {
        if (_state is ConnectionState.InSession or ConnectionState.SessionSuspended)
        {
            events.Add(new SessionEnded { OccurredAtUtc = now, RecordingId = _run.RecordingId });
            _run.ClearSession();
        }
    }

    /// <summary>Records a state transition and emits <see cref="ConnectionStateChanged"/>, unless neither the state nor the reason is new.</summary>
    private void SetState(ConnectionState newState, List<TelemetryEvent<RaceRoomReading>> events, DateTimeOffset now, string? reason)
    {
        if (_state == newState && _reason == reason)
        {
            return;
        }

        _state = newState;
        _reason = reason;
        events.Add(new ConnectionStateChanged { OccurredAtUtc = now, State = newState, Reason = reason });
    }

    /// <summary>What one attempt to read a snapshot produced.</summary>
    private enum ReadOutcome
    {
        /// <summary>A whole, self-consistent frame.</summary>
        Ok,

        /// <summary>The game wrote to the block while we were reading it; the snapshot mixes two frames.</summary>
        Torn,

        /// <summary>The view could not be read at all.</summary>
        Failed,
    }

    /// <summary>
    /// Byte offset of <c>player.game_simulation_ticks</c> within the block — the field re-read to
    /// detect a torn frame.
    /// </summary>
    /// <remarks>
    /// Internal rather than private because <see cref="R3EDriverDataReader"/> makes the same
    /// torn-frame check against the same field, and the two must never drift apart.
    /// </remarks>
    internal static readonly long SimulationTicksOffset =
        Marshal.OffsetOf<R3ESharedRaw>(nameof(R3ESharedRaw.Player)).ToInt64()
        + Marshal.OffsetOf<R3EPlayerData>(nameof(R3EPlayerData.GameSimulationTicks)).ToInt64();

    /// <summary>
    /// Reads one raw snapshot. Never throws — every failure is reported as a
    /// <see cref="ReadOutcome"/> instead.
    /// </summary>
    /// <remarks>
    /// RaceRoom publishes the block with no sequence lock, version counter, or any other
    /// synchronization: it simply overwrites the memory in place while we read it, so a ~2 KB read
    /// can straddle two frames and produce a snapshot that never existed (e.g. this frame's speed
    /// beside last frame's gear). Re-reading <c>game_simulation_ticks</c> after the copy and
    /// comparing it against the copy's own value catches exactly that — the counter advances every
    /// physics tick, so a write that landed during our read almost always moved it.
    /// </remarks>
    private static ReadOutcome TryReadRaw(ISharedMemoryView view, out R3ESharedRaw raw)
    {
        try
        {
            if (view.Length < Unsafe.SizeOf<R3ESharedRaw>())
            {
                raw = default;
                return ReadOutcome.Failed;
            }

            raw = view.Read<R3ESharedRaw>();
            int ticksAfterRead = view.Read<int>(SimulationTicksOffset);
            return ticksAfterRead == raw.Player.GameSimulationTicks ? ReadOutcome.Ok : ReadOutcome.Torn;
        }
        catch (ObjectDisposedException)
        {
            raw = default;
            return ReadOutcome.Failed;
        }
    }

    private GameVersionIdentity BuildVersionIdentity(int apiMajor, int apiMinor) => new()
    {
        Game = RaceRoomGame.Identity,
        GameVersion = TryGetInstalledGameVersion(),
        ApiVersionMajor = apiMajor,
        ApiVersionMinor = apiMinor,
        ConnectorVersion = ConnectorVersion,
    };

    private static readonly string ConnectorVersion = ResolveConnectorVersion();

    private static string ResolveConnectorVersion()
    {
        var assembly = typeof(RaceRoomTelemetrySource).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }

    /// <summary>
    /// Best-effort lookup of the running game's own file version via the RRRE.exe/RRRE64.exe
    /// process. Must never be fatal to establishing a connection — any failure here (game not
    /// found, access denied, ...) simply yields <see langword="null"/>.
    /// </summary>
    private static string? TryGetInstalledGameVersion()
    {
        try
        {
            foreach (var processName in GameProcessNames)
            {
                Process[] processes = Process.GetProcessesByName(processName);
                try
                {
                    if (processes.Length == 0)
                    {
                        continue;
                    }

                    return processes[0].MainModule?.FileVersionInfo.FileVersion;
                }
                finally
                {
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private sealed class RunState
    {
        public ISharedMemoryView? View;
        public Guid RecordingId;
        public SessionKey? CurrentKey;
        public int LastCompletedLaps;
        public int LastTicks;

        /// <summary>When <see cref="LastTicks"/> last changed — the clock behind the stale-frame (game exited) check.</summary>
        public DateTimeOffset LastTicksChangedAtUtc;

        /// <summary>What the block said about itself when it was opened.</summary>
        public R3ELayout Layout;

        /// <summary>The tick counter of the last frame, also without a session, and whether that was another one than before.</summary>
        public int? SeenTicks;
        public bool HasMoved;

        public long SequenceNumber;

        /// <summary>
        /// Since when nothing has moved in a suspended session, or since when it is suspended — the clock behind the
        /// max-suspend check.
        /// </summary>
        public DateTimeOffset StoodStillSinceUtc;

        /// <summary>
        /// Whether somebody else's car was the last that was shown for certain, and the first frame after it, or the first
        /// one with another slot.
        /// </summary>
        public bool ShowedSomebodyElse;

        /// <summary>The slot of the player's car, once a whole frame has said so.</summary>
        public int OwnSlot;
        public (int Ticks, int Slot)? AfterSomebodyElse;

        /// <summary>
        /// The key of a session that has been observed but not yet started, and when it was first
        /// seen — the debounce that keeps a half-loaded session out of the database.
        /// </summary>
        public SessionKey? PendingKey;

        public DateTimeOffset PendingKeySinceUtc;

        /// <summary>Whether the log says that the session does not start for want of the player's id.</summary>
        public bool ToldThatIdIsMissing;

        /// <summary>Who is in the session. Null without one.</summary>
        public R3EDriverRoster? Roster;

        /// <summary>Whether the session goes on while the player doesn't drive. Null without one.</summary>
        public R3ESessionProgress? Progress;
        public R3EDriverCounts LoggedDrivers;
        public int LoggedLatePlayers;

        /// <summary>
        /// When the driver array was last read — the clock behind
        /// <see cref="RaceRoomConnectorOptions.StandingsInterval"/>. Never set means "not yet this
        /// session", which reads as due.
        /// </summary>
        public DateTimeOffset LastStandingsAtUtc;

        /// <summary>
        /// When a reading last carried the operating windows — the clock behind
        /// <see cref="RaceRoomConnectorOptions.OperatingWindowInterval"/>. Never set reads as due, so
        /// the first reading of a session always carries them.
        /// </summary>
        public DateTimeOffset LastOperatingWindowsAtUtc;

        /// <summary>
        /// How this game fills its sector triples. Kept from session to session, because only another
        /// version of the game could do it differently.
        /// </summary>
        public R3ESectorTimeConvention SectorTimeConvention;

        /// <summary>
        /// What earlier frames showed about each car's pit lane visit. Held for the run rather than
        /// rebuilt per snapshot — its entire value is that it remembers, and cleared at a session
        /// boundary because slot numbers are reused across sessions.
        /// </summary>
        public readonly R3EPitLaneTracker PitLane = new();

        /// <summary>Kept from session to session, as the game's own time replaces it.</summary>
        public readonly R3EGameClock Clock = new();

        public void ClearSession()
        {
            PitLane.Clear();
            Roster = null;
            Progress = null;
            LoggedDrivers = default;
            LoggedLatePlayers = 0;
            RecordingId = default;
            CurrentKey = null;
            ShowedSomebodyElse = false;
            AfterSomebodyElse = null;
            LastCompletedLaps = 0;
            LastTicks = 0;
            LastTicksChangedAtUtc = default;
            SequenceNumber = 0;
            StoodStillSinceUtc = default;
            LastStandingsAtUtc = default;
            LastOperatingWindowsAtUtc = default;
        }

        public void ClearPendingStart()
        {
            PendingKey = null;
            PendingKeySinceUtc = default;
            ToldThatIdIsMissing = false;
        }
    }

    /// <summary>What one snapshot says about the session, apart from its telemetry.</summary>
    /// <param name="SuspendedBecause">
    /// Why the driver is not driving, for the log, or null when they are: an in-session (ESC) menu, an
    /// outright pause, a replay, or another car that is watched. Pauses freeze the published frame. A
    /// replay and a watched car publish somebody's inputs and lap times as if they were the driver's,
    /// so collecting them would archive those laps as real ones.
    /// </param>
    /// <param name="HasSession">The game reports a session type.</param>
    /// <param name="Key">Which session the frame names.</param>
    /// <param name="IsGoingOn">The race goes on, also when the driver isn't in it: no pause, and no replay.</param>
    private readonly record struct FrameStatus(string? SuspendedBecause, bool HasSession, SessionKey Key, bool IsGoingOn)
    {
        public const string AnotherCar = "another car is being watched; the session is suspended, not ended.";
        private const string Replay = "a replay is being watched; the session is suspended, not ended.";

        public bool IsSuspended => SuspendedBecause is not null;

        /// <summary>The frame is about a car that the player doesn't drive now.</summary>
        public bool IsSomebodyElses => SuspendedBecause is AnotherCar or Replay;

        /// <summary>The frame describes somebody driving in a session.</summary>
        public bool IsOnTrack => !IsSuspended && HasSession;

        public static FrameStatus Of(in R3ESharedRaw raw) => new(
            WhySuspended(in raw),
            HasSession: raw.SessionType != (int)R3ESessionType.Unavailable,
            SessionKey.Of(in raw),
            IsGoingOn: raw.SessionType != (int)R3ESessionType.Unavailable
                && raw.GamePaused == 0 && raw.GameInReplay == 0 && raw.ControlType != (int)R3EControlType.Replay);

        private static string? WhySuspended(in R3ESharedRaw raw)
        {
            // The main menu has no session and says -1 to everything, also to whether there is a replay.
            if (raw.SessionType != (int)R3ESessionType.Unavailable)
            {
                if (raw.GameInReplay != 0 || raw.ControlType == (int)R3EControlType.Replay)
                {
                    return Replay;
                }

                if (ShowsAnotherCar(in raw))
                {
                    return AnotherCar;
                }
            }

            return raw.GameInMenus != 0 || raw.GamePaused != 0 || raw.GameInReplay != 0
                ? "the driver is in a menu or the game is paused; the session is suspended, not ended."
                : null;
        }

        /// <summary>
        /// Whether the block is about a car that is not the player's. A computer driver as such is no sign, as the last lap
        /// would be lost if the game took over the player's own car at the flag.
        /// </summary>
        private static bool ShowsAnotherCar(in R3ESharedRaw raw)
        {
            var hasPlayer = raw.Player.UserId > 0 || raw.Player.GameSimulationTicks != 0;
            var isSomebodyElses = raw.Player.UserId > 0 && raw.VehicleInfo.UserId > 0 && raw.Player.UserId != raw.VehicleInfo.UserId;
            return !hasPlayer || isSomebodyElses || raw.ControlType == (int)R3EControlType.Remote;
        }
    }

    /// <summary>
    /// The tuple that identifies one of the simulator's sessions. Deliberately does not include
    /// <see cref="RunState.LastTicks"/> — tick regression is checked separately so that an in-game
    /// "restart session" (identical tuple, ticks reset) is still detected.
    /// </summary>
    /// <remarks>
    /// <paramref name="RawSessionIteration"/> is what makes the tuple sufficient on its own. Two
    /// qualifying sessions at the same track differ in nothing else, so without it the connector
    /// could only tell them apart by watching for a trip through the menus — which is precisely the
    /// coupling that made an ordinary pause look like a new session.
    /// </remarks>
    private readonly record struct SessionKey(string TrackName, string LayoutName, int RawSessionType, int RawSessionIteration)
    {
        public static SessionKey Of(in R3ESharedRaw raw) => new(
            R3ETelemetryMapper.DecodeUtf8Name(raw.TrackName),
            R3ETelemetryMapper.DecodeUtf8Name(raw.LayoutName),
            raw.SessionType,
            raw.SessionIteration);
    }
}
