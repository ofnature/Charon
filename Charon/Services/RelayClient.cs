using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Charon.Services;

/// <summary>
/// Cross-client Charon messaging via the Daedalus LAN relay
/// (<c>Daedalus.Relay.Publish</c> / <c>Daedalus.Relay.Message</c>, see
/// D:\Dev\Olympus\.cursor\rules\charon-lan-integration.md). The relay ferries opaque
/// {channel, json} frames over the CoordinationBus UDP broadcast, reaching BOTH other
/// machines and same-machine sibling game clients (loopback mirror).
///
/// Semantics to respect:
/// - The PUBLISHER never receives its own frame — no flow may rely on hearing itself.
/// - Publish is a silent no-op while Daedalus is absent or its LAN coordinator is off;
///   consumers must keep an observation-based fallback (pillion self-boarding does).
/// - Messages arrive on the framework thread.
/// </summary>
public sealed class RelayClient : IDisposable
{
    /// <summary>Owner-authoritative pillion seat assignments (PillionAssignmentMessage JSON).</summary>
    public const string PillionChannel = "charon.pillion";

    /// <summary>Fleet Follow commands (FollowMessage JSON — leader/target/act).</summary>
    public const string FollowChannel = "charon.follow";

    /// <summary>Fleet-leader designation and fleet-wide commands (FleetMessage JSON).</summary>
    public const string FleetChannel = "charon.fleet";

    /// <summary>Rally-to-flag broadcasts (roadmap #6 — not yet implemented).</summary>
    public const string RallyChannel = "charon.rally";

    /// <summary>Assemble-party triggers (roadmap #1 — not yet implemented).</summary>
    public const string AssembleChannel = "charon.assemble";

    /// <summary>Fleet-wide item search: "who has this?", answered across MACHINES.</summary>
    public const string ItemsChannel = "charon.items";

    /// <summary>Deep-dungeon trap/hoard spots: live sightings and catch-up answers (SpotMessage JSON).</summary>
    public const string SpotsChannel = "charon.spots";

    /// <summary>Variant-dungeon route records: each box's own, and asks for everyone else's (VariantMessage JSON).</summary>
    public const string VariantChannel = "charon.variant";

    /// <summary>Aetherpool arm/armor levels: each box's own while it is in a deep dungeon (AetherpoolMessage JSON).</summary>
    public const string AetherpoolChannel = "charon.aetherpool";

    /// <summary>Auto Busy: who holds Charon's Busy, and requests to lift it (see <c>BusyRelay</c>).</summary>
    public const string BusyChannel = "charon.busy";

    /// <summary>The camp: the driver's anchor and who stays at it, and each camper reporting in (see <c>CampRelay</c>).</summary>
    public const string CampChannel = "charon.camp";

    private readonly ICallGateSubscriber<string, string, object?> _publish;
    private readonly ICallGateSubscriber<string, string, object?> _message;
    private readonly IPluginLog _log;

    /// <summary>Raised on the framework thread for every relay frame from another client.</summary>
    public event Action<string, string>? OnMessage;

    public RelayClient(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        _log = log;
        _publish = pluginInterface.GetIpcSubscriber<string, string, object?>("Daedalus.Relay.Publish");
        _message = pluginInterface.GetIpcSubscriber<string, string, object?>("Daedalus.Relay.Message");
        _message.Subscribe(OnRelayMessage);
    }

    /// <summary>Broadcast to every other client on the LAN bus. Fail-open no-op when Daedalus is absent.</summary>
    public void Publish(string channel, string json)
    {
        try
        {
            _publish.InvokeAction(channel, json);
        }
        catch
        {
            // Daedalus not loaded — observation-based fallbacks carry the feature.
        }
    }

    private void OnRelayMessage(string channel, string json)
    {
        try
        {
            OnMessage?.Invoke(channel, json);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Relay message handler failed (channel '{0}')", channel);
        }
    }

    public void Dispose()
    {
        _message.Unsubscribe(OnRelayMessage);
    }
}
