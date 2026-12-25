using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Abstractions;

/// <summary>Consumes the local car's telemetry at the collector's full poll rate.</summary>
/// <remarks>
/// <b>This runs on the collect loop and must return immediately.</b> At 60 Hz there are roughly
/// sixteen milliseconds between frames, and the loop is what reads the simulator — time spent here
/// is time the next frame is not being read, for every other plugin as well as this one. Enqueue
/// into whatever structure the plugin owns and return; do not perform I/O, and do not block on a
/// lock another thread can hold for long.
/// </remarks>
public interface ISampleObserver<in TSample>
    where TSample : class, ITelemetrySample
{
    /// <summary>A telemetry sample has been read from the simulator.</summary>
    /// <param name="sample">The sample. The same instance is given to every observer; treat it as read-only.</param>
    void OnSample(TSample sample);
}
