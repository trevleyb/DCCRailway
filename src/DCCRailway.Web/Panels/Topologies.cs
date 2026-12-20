using System.Runtime.CompilerServices;
using DCCRailway.Service.Api;
using DCCRailway.Service.Topology;

namespace DCCRailway.Web.Panels;

/// <summary>The topology of a snapshot's panels, worked out once per config (a config change brings a new snapshot config).</summary>
public static class Topologies {
    private static readonly ConditionalWeakTable<ConfigSnapshot, TrackTopology> Cache = new();

    public static TrackTopology For(ConfigSnapshot config) => Cache.GetValue(config, c => TrackTopology.Of(c.Panels ?? []));
}
