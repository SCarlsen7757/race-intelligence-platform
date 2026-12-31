namespace RaceIntelligence.Web.Shared.Transport;

/// <summary>Compression of the live sockets, for a peer that offers it. Every browser does.</summary>
/// <remarks>
/// <para>
/// The hub often runs at somebody's home, and the timing is sent whole ten times a second. Nearly all
/// of it is the same as the time before, so it shrinks to less than a tenth. That only works while the time before
/// is less than 32 KB back, with everything that was sent in between.
/// </para>
/// <para>
/// It is called dangerous because the size of a compressed message tells something about what is in it.
/// That matters where a secret is sent beside text that somebody else chose. Nothing on these sockets is
/// secret: the key of a collector is a header of the request that opens one.
/// </para>
/// </remarks>
internal static class LiveCompression
{
    internal static WebSocketAcceptContext Accept => new() { DangerousEnableCompression = true };

    /// <summary>
    /// For a collector, which must also answer pings. A computer that lost its power or its network says no goodbye,
    /// and its driver would stay in the room until TCP gives up, which can take many minutes.
    /// </summary>
    internal static WebSocketAcceptContext AcceptCollector => new()
    {
        DangerousEnableCompression = true,
        KeepAliveInterval = TimeSpan.FromSeconds(15),
        KeepAliveTimeout = TimeSpan.FromSeconds(20),
    };
}
