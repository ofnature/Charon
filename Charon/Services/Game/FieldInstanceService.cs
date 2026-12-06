using System;
using Charon.Features.Tweaks;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Charon.Services.Game;

/// <summary>
/// The instance of a field operation this client is in (<see cref="FieldInstance"/>): the zone-init
/// packet's <c>ServerId</c>, captured by a hook on <c>UIModule.HandlePacket</c> - the same address
/// Dalamud's own ClientState hooks to raise ZoneInit, which hands on everything but this field. The
/// original always runs first and the hook only reads. Shown in the server info bar ('Instance 1234')
/// and once in chat on arrival, in Eureka, Bozja and the Occult Crescent only. Stands down while
/// XASlave's own instance display is on in this client.
/// </summary>
public sealed unsafe class FieldInstanceService : IDisposable
{
    private const string Title = "Charon Instance";

    private readonly Func<bool> _enabled;
    private readonly IClientState _clientState;
    private readonly IDataManager _dataManager;
    private readonly IChatGui _chat;
    private readonly IDtrBar _dtrBar;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly Hook<UIModule.Delegates.HandlePacket>? _hook;

    private IDtrBarEntry? _entry;
    private uint _serverId;
    private uint _territory;
    private uint _instance;
    private DateTime _seenUtc;
    private bool _announce;

    /// <summary>The id while it still applies to this territory, else null.</summary>
    public uint? ServerId => FieldInstance.Applies(_territory, _clientState.TerritoryType) ? _serverId : null;

    public string Status { get; private set; } = "off";

    public FieldInstanceService(Func<bool> enabled, IClientState clientState, IDataManager dataManager, IChatGui chat,
        IDtrBar dtrBar, IGameInteropProvider interop, XaSlaveSettings xaSlave, IPluginLog log)
    {
        _enabled = enabled;
        _clientState = clientState;
        _dataManager = dataManager;
        _chat = chat;
        _dtrBar = dtrBar;
        _xaSlave = xaSlave;
        _log = log;
        try
        {
            _hook = interop.HookFromAddress<UIModule.Delegates.HandlePacket>(
                (nint)UIModule.StaticVirtualTablePointer->HandlePacket, Detour);
            _hook.Enable();
        }
        catch (Exception ex)
        {
            _hook = null;
            _log.Warning(ex, "Field instance: could not hook the zone packet");
        }
    }

    public void Dispose()
    {
        _hook?.Dispose();
        _entry?.Remove();
    }

    private void Detour(UIModule* thisPtr, UIModulePacketType type, uint uintParam, void* packet)
    {
        _hook!.Original(thisPtr, type, uintParam, packet);
        if (type != UIModulePacketType.ZoneInit || packet == null)
            return;

        try
        {
            var zone = (ZoneInitPacket*)packet;
            _serverId = zone->ServerId;
            _territory = zone->TerritoryTypeId;
            _instance = zone->Instance;
            _seenUtc = DateTime.UtcNow;
            _announce = true;
            _log.Info($"Field instance: zone {_territory} — server id {_serverId}, public instance {_instance}");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Field instance: could not read the zone packet");
        }
    }

    public void Update()
    {
        var territory = _clientState.TerritoryType;
        var fieldOp = IsFieldOperation(territory);
        var on = _enabled() && !_xaSlave.IsOn("FieldOperationsInstanceDisplayEnabled");
        var id = ServerId;

        Status = !_enabled() ? "off"
            : !on ? "standing down — XASlave's field operations instance display is on in this client"
            : _hook == null ? "the zone packet could not be hooked (see the log)"
            : !fieldOp ? $"not in a field operation{Last()}"
            : id == null ? "in a field operation, id unknown — it arrives with the next zone change (loaded mid-zone?)"
            : $"{FieldInstance.Label(id.Value)} (captured {DateTime.UtcNow - _seenUtc:hh\\:mm\\:ss} ago)";

        var show = on && fieldOp && id != null;
        // One chat line per arrival, once the client has caught up with the packet's territory.
        if (_announce && FieldInstance.Applies(_territory, territory))
        {
            if (show)
                _chat.Print($"[Charon] {ZoneName(territory)}: {FieldInstance.Label(id!.Value)}");
            _announce = false;
        }

        try
        {
            if (show)
            {
                _entry ??= _dtrBar.Get(Title);
                _entry.Text = FieldInstance.Label(id!.Value);
                _entry.Shown = true;
            }
            else if (_entry is { Shown: true })
            {
                _entry.Shown = false;
            }
        }
        catch (Exception ex)
        {
            Status = $"server bar failed ({ex.Message})";
        }
    }

    private string Last() =>
        _territory == 0 ? string.Empty : $" (last zone {_territory}: server id {_serverId}, public instance {_instance})";

    private bool IsFieldOperation(uint territory) =>
        _dataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(territory, out var row)
        && FieldInstance.IsFieldOperation(row.TerritoryIntendedUse.RowId);

    private string ZoneName(uint territory) =>
        _dataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(territory, out var row)
            ? row.PlaceName.ValueNullable?.Name.ExtractText() ?? $"zone {territory}"
            : $"zone {territory}";
}
