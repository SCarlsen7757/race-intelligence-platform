using System.Runtime.InteropServices;

namespace RaceIntelligence.Connectors.RaceRoom.Interop;

/// <summary>
/// Static identity/vehicle info for a driver (<c>r3e_driver_info</c>). RaceRoom's shared memory
/// exposes only numeric ids for car, class, livery and manufacturer here, and no names. What they are called is in
/// the list that its developer publishes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct R3EDriverInfo
{
    /// <summary>UTF-8, NUL-terminated driver name.</summary>
    public Utf8Name64 Name;

    public int CarNumber;
    public int ClassId;
    public int ModelId;
    public int TeamId;
    public int LiveryId;
    public int ManufacturerId;
    public int UserId;
    public int SlotId;
    public int ClassPerformanceIndex;

    /// <summary>0 = combustion, 1 = electric, 2 = hybrid (<c>r3e_engine_type_enum</c>).</summary>
    public int EngineType;

    public float CarWidth;
    public float CarLength;
    public float Rating;
    public float Reputation;

    public float Unused1;

    public float Unused2;
}
