using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom;

/// <summary>RaceRoom's telemetry store.</summary>
/// <remarks>
/// <para>
/// There is one database per simulator (ADR 0001), and no storage code is shared between them (ADR 0008). A table is
/// shaped by what RaceRoom reports. The rest of the platform reaches it through the interfaces in <c>Core.Storage</c>.
/// </para>
/// <para>
/// All table and column naming is explicit snake_case, configured per entity in <c>Configurations/*.cs</c> rather than
/// through a naming-convention package.
/// </para>
/// </remarks>
/// <param name="options">The configured options, typically built via <c>UseNpgsql</c>.</param>
public sealed class RaceRoomDbContext(DbContextOptions<RaceRoomDbContext> options) : DbContext(options)
{
    public DbSet<GameVersion> GameVersions => Set<GameVersion>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<DriverName> DriverNames => Set<DriverName>();

    public DbSet<Track> Tracks => Set<Track>();

    public DbSet<TrackLayout> TrackLayouts => Set<TrackLayout>();

    public DbSet<Manufacturer> Manufacturers => Set<Manufacturer>();

    public DbSet<CarClass> CarClasses => Set<CarClass>();

    public DbSet<Car> Cars => Set<Car>();

    public DbSet<Livery> Liveries => Set<Livery>();

    public DbSet<LiveryDriver> LiveryDrivers => Set<LiveryDriver>();

    public DbSet<ListedDriver> ListedDrivers => Set<ListedDriver>();

    public DbSet<Team> Teams => Set<Team>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<Recording> Recordings => Set<Recording>();

    public DbSet<Lap> Laps => Set<Lap>();

    public DbSet<RecordingEntry> RecordingEntries => Set<RecordingEntry>();

    // The timing of every car is stored in the shape it is uploaded in. Its session or recording is a shadow
    // property, because a batch names that once.
    public DbSet<SessionEntry> SessionEntries => Set<SessionEntry>();

    public DbSet<PitVisit> PitVisits => Set<PitVisit>();

    public DbSet<TimingSnapshot> TimingSnapshots => Set<TimingSnapshot>();

    public DbSet<TimingCar> TimingCars => Set<TimingCar>();

    /// <summary>Raw, immutable telemetry samples. Insert-only; see the remarks on the entity.</summary>
    public DbSet<TelemetrySample> TelemetrySamples => Set<TelemetrySample>();

    /// <summary>The tyre and brake temperature bands each corner ran in, per compound.</summary>
    public DbSet<OperatingWindowRow> OperatingWindows => Set<OperatingWindowRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RaceRoomDbContext).Assembly);
    }
}
