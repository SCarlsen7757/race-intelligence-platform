using System.Globalization;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>Who drives a car.</summary>
/// <param name="SimDriverId">RaceRoom's id of a player, or ours of a computer driver.</param>
/// <param name="IsComputer">Whether the game drives it.</param>
/// <param name="IsOwn">Whether it is the car of this computer's player.</param>
internal readonly record struct R3EDriverIdentity(string SimDriverId, bool IsComputer = false, bool IsOwn = false);

/// <summary>What the game said about the drivers, for the log.</summary>
internal readonly record struct R3EDriverCounts(int Cars, int Players, int Computers, int LeftOut);

/// <summary>
/// Decides who drives each car, for one session. Everything after this can count on a driver with an id.
/// </summary>
/// <remarks>
/// RaceRoom has no field that says whether a computer drives a car. What it has is <c>user_id</c>: the account of a
/// player, and -1 for anybody else. That is why an id above 0 is a player here, and a car that stays without one is a
/// computer driver.
/// </remarks>
/// <param name="ownId">The id of the player at this computer, which stays the same for the whole session.</param>
/// <param name="idWait">How long the id of a player can come after the car.</param>
internal sealed class R3EDriverRoster(string ownId, TimeSpan idWait)
{
    /// <summary>Somebody new in a slot has another name, so what was known of the slot does not count for them.</summary>
    private readonly Dictionary<(int Slot, string Name), Seat> _seats = [];

    /// <summary>Where each other player was seen last. They can have been in another slot before.</summary>
    private readonly Dictionary<string, Seat> _playerSeats = [];

    /// <summary>
    /// Where the player's own car was when the block was last about it. While they watch a computer driver, the block has the
    /// slot and the name of that one, who would be taken for them.
    /// </summary>
    private (int Slot, string Name) _own = (-1, "");

    /// <summary>Of the last field.</summary>
    public R3EDriverCounts Counts { get; private set; }

    /// <summary>How many cars of the last field are left out only because their id could still come.</summary>
    public int Waiting { get; private set; }

    /// <summary>How many cars were taken for a computer driver, until the game gave them an id.</summary>
    public int LatePlayers { get; private set; }

    /// <summary>
    /// The id of the player at this computer, or null while the game doesn't give one. Some snapshots only have it in the
    /// player block and others only on the car. The player block comes first, as the car can be one that is only watched.
    /// </summary>
    public static string? OwnIdOf(in R3ESharedRaw raw) => PlayerIdOf(raw.Player.UserId) ?? PlayerIdOf(raw.VehicleInfo.UserId);

    /// <param name="cars">All cars that the game has now.</param>
    /// <param name="raw">The block they were in.</param>
    /// <param name="isOwnCar">Whether the block is about the player's own car, and not one that they watch.</param>
    /// <param name="now">When it was read.</param>
    /// <returns>Who drives each car, in the same order. Null for a car to leave out.</returns>
    public R3EDriverIdentity?[] Decide(ReadOnlySpan<R3EDriverData> cars, in R3ESharedRaw raw, bool isOwnCar, DateTimeOffset now)
    {
        if (isOwnCar)
        {
            _own = (raw.VehicleInfo.SlotId, R3ETelemetryMapper.DecodeUtf8Name(raw.PlayerName).Trim());
        }

        var drivers = new R3EDriverIdentity?[cars.Length];
        // Nobody else can have the player's id, also when their own car is not in the field.
        HashSet<string> taken = [ownId];
        var own = OwnCarIn(cars, isOwnCar);
        if (own is { } index)
        {
            drivers[index] = new R3EDriverIdentity(ownId, IsOwn: true);
        }

        // What the game says now goes before what it said earlier.
        for (var i = 0; i < cars.Length; i++)
        {
            if (i == own || PlayerIdOf(cars[i].DriverInfo.UserId) is not { } id)
            {
                continue;
            }

            var seat = SeatOf(in cars[i], now);
            if (seat.IsComputer)
            {
                seat.IsComputer = false;
                LatePlayers++;
            }

            seat.PlayerId = id;
            if (taken.Add(id))
            {
                drivers[i] = new R3EDriverIdentity(id);
                _playerSeats[id] = seat;
            }
        }

        Waiting = 0;
        for (var i = 0; i < cars.Length; i++)
        {
            if (i == own || PlayerIdOf(cars[i].DriverInfo.UserId) is not null || NameOf(in cars[i]).Length == 0)
            {
                continue;
            }

            var seat = SeatOf(in cars[i], now);
            if (seat.PlayerId is null && now - seat.Since < idWait)
            {
                Waiting++;
                continue;
            }

            if (seat.PlayerId is { } player && _playerSeats.GetValueOrDefault(player) != seat)
            {
                continue;
            }

            seat.IsComputer = seat.PlayerId is null;
            var id = seat.PlayerId ?? RaceRoomComputerDriver.IdOf(NameOf(in cars[i]), cars[i].DriverInfo.LiveryId);
            drivers[i] = taken.Add(id) ? new R3EDriverIdentity(id, seat.IsComputer) : null;
        }

        Counts = new R3EDriverCounts(
            cars.Length,
            drivers.Count(driver => driver is { IsComputer: false }),
            drivers.Count(driver => driver is { IsComputer: true }),
            drivers.Count(driver => driver is null));
        return drivers;
    }

    /// <summary>
    /// Where the player's own car is: in their slot, with their id or else with their name. Only when it is not there it is
    /// another one with their id, as the game can still have that on a car that was theirs. While they watch another car, their id
    /// goes before their name: the slot can be that of the other, from a block that was read as they went there.
    /// </summary>
    private int? OwnCarIn(ReadOnlySpan<R3EDriverData> cars, bool isOwnCar)
    {
        int? byName = null;
        int? elsewhere = null;
        for (var i = 0; i < cars.Length; i++)
        {
            var id = PlayerIdOf(cars[i].DriverInfo.UserId);
            var inOwnSlot = _own.Slot >= 0 && cars[i].DriverInfo.SlotId == _own.Slot;
            if (inOwnSlot && id == ownId)
            {
                return i;
            }

            if (inOwnSlot && id is null && NameOf(in cars[i]) == _own.Name)
            {
                byName ??= i;
            }

            if (id == ownId)
            {
                elsewhere ??= i;
            }
        }

        return isOwnCar ? byName ?? elsewhere : elsewhere ?? byName;
    }

    private Seat SeatOf(in R3EDriverData car, DateTimeOffset now)
    {
        var key = (car.DriverInfo.SlotId, NameOf(in car));
        return _seats.TryGetValue(key, out var seat) ? seat : _seats[key] = new Seat(now);
    }

    private static string NameOf(in R3EDriverData car) => R3ETelemetryMapper.DecodeUtf8Name(car.DriverInfo.Name).Trim();

    /// <summary>Above 0, and not 0 as well: that is what the game says of somebody who is not signed in.</summary>
    public static string? PlayerIdOf(int userId) => userId > 0 ? userId.ToString(CultureInfo.InvariantCulture) : null;

    private sealed class Seat(DateTimeOffset since)
    {
        public DateTimeOffset Since { get; } = since;
        public string? PlayerId { get; set; }
        public bool IsComputer { get; set; }
    }
}
