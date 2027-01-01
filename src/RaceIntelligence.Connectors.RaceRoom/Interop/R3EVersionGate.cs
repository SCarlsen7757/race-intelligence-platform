using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RaceIntelligence.Connectors.RaceRoom.Interop;

/// <summary>
/// Refuses a shared-memory block that reports another layout than our structs. See
/// <c>docs/raceroom.md#which-versions-are-accepted</c>.
/// </summary>
internal static class R3EVersionGate
{
    /// <summary><c>R3E_VERSION_MAJOR</c>.</summary>
    internal const int RequiredMajor = 3;

    /// <summary><c>R3E_VERSION_MINOR</c> of our structs. Only used for a block that doesn't describe its own layout.</summary>
    internal const int MinimumMinor = 5;

    // Byte offsets in the header.
    private const int VersionMajorOffset = 0;
    private const int VersionMinorOffset = 4;
    private const int AllDriversOffsetOffset = 8;
    private const int DriverDataSizeOffset = 12;

    private const int VersionHeaderSize = sizeof(int) * 2;

    /// <summary><see cref="R3ESharedRaw.NumCars"/> is the last field before the list of drivers, which the struct leaves out.</summary>
    internal static int ExpectedAllDriversOffset => Marshal.OffsetOf<R3ESharedRaw>(nameof(R3ESharedRaw.NumCars)).ToInt32();

    internal static int ExpectedDriverDataSize => Unsafe.SizeOf<R3EDriverData>();

    /// <summary>Whether <paramref name="view"/> is safe to read as <see cref="R3ESharedRaw"/>.</summary>
    /// <param name="view">The shared-memory view to check.</param>
    /// <param name="layout">
    /// The header that was checked. The game can write another one at any moment, so later frames are compared with this. What was
    /// not read is 0.
    /// </param>
    /// <param name="failureReason">Why not, or <see langword="null"/>.</param>
    public static bool TryValidate(ISharedMemoryView view, out R3ELayout layout, out string? failureReason)
    {
        ArgumentNullException.ThrowIfNull(view);

        if (view.Length < VersionHeaderSize)
        {
            layout = default;
            failureReason = $"shared memory view is only {view.Length} byte(s), too small to contain a version header ({VersionHeaderSize} bytes).";
            return false;
        }

        layout = new R3ELayout(view.Read<int>(VersionMajorOffset), view.Read<int>(VersionMinorOffset), 0, 0);

        if (layout.Major != RequiredMajor)
        {
            failureReason = $"unsupported RaceRoom shared-memory major version {layout.Major} (this connector's struct layout matches major {RequiredMajor} only).";
            return false;
        }

        int requiredSize = Unsafe.SizeOf<R3ESharedRaw>();
        if (view.Length < requiredSize)
        {
            failureReason = $"shared memory view is {view.Length} byte(s), smaller than the expected struct size ({requiredSize} bytes).";
            return false;
        }

        layout = layout with
        {
            DriversOffset = view.Read<int>(AllDriversOffsetOffset),
            DriverSize = view.Read<int>(DriverDataSizeOffset),
        };
        return TryValidateLayout(layout, out failureReason);
    }

    private static bool TryValidateLayout(R3ELayout layout, out string? failureReason)
    {
        var (_, minor, reportedAllDriversOffset, reportedDriverDataSize) = layout;

        if (reportedAllDriversOffset <= 0 || reportedDriverDataSize <= 0)
        {
            // The block doesn't describe its own layout.
            if (minor < MinimumMinor)
            {
                failureReason =
                    $"RaceRoom shared-memory minor version {minor} is older than the minimum this connector supports " +
                    $"({MinimumMinor}), and the block does not report its own layout " +
                    $"(all_drivers_offset={reportedAllDriversOffset}, driver_data_size={reportedDriverDataSize}) for a structural check instead.";
                return false;
            }

            failureReason = null;
            return true;
        }

        if (reportedAllDriversOffset != ExpectedAllDriversOffset)
        {
            failureReason =
                $"RaceRoom {RequiredMajor}.{minor} reports its driver data at byte offset {reportedAllDriversOffset}, but this " +
                $"connector's transcription puts it at {ExpectedAllDriversOffset} — the shared-memory layout has changed ahead of " +
                "that offset, so every field this connector reads would be misinterpreted. The Interop structs need re-syncing " +
                "against r3e-api's sample-csharp/src/R3E.cs.";
            return false;
        }

        if (reportedDriverDataSize != ExpectedDriverDataSize)
        {
            failureReason =
                $"RaceRoom {RequiredMajor}.{minor} reports a driver-data struct of {reportedDriverDataSize} bytes, but this " +
                $"connector's transcription is {ExpectedDriverDataSize} bytes — the shared-memory layout has changed. The Interop " +
                "structs need re-syncing against r3e-api's sample-csharp/src/R3E.cs.";
            return false;
        }

        failureReason = null;
        return true;
    }
}

/// <summary>What a block says about its own layout.</summary>
internal readonly record struct R3ELayout(int Major, int Minor, int DriversOffset, int DriverSize)
{
    public static R3ELayout Of(in R3ESharedRaw raw) =>
        new(raw.VersionMajor, raw.VersionMinor, raw.AllDriversOffset, raw.DriverDataSize);
}
