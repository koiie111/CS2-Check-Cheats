using System;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Extensions;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;

namespace CheckCheatsPlugin;

internal sealed class HudSurface(string name)
{
    private CCSCustomHudLayout? _entity;

    internal bool Owns(CCSCustomHudLayout entity) => _entity is { IsValid: true } && _entity.Handle == entity.Handle;

    internal CCSCustomHudLayout? For(CCSPlayerController player, bool create = false)
    {
        if (!player.IsValid || player.IsBot) return null;
        if (_entity is not { IsValid: true } && create)
        {
            var handle = VirtualFunctions.UTIL_CreateEntityByName("custom_hud_layout", -1);
            if (handle == IntPtr.Zero) return null;
            var entity = new CCSCustomHudLayout(handle);
            using var keys = new CEntityKeyValues();
            keys.SetString("layout", $"panorama/layout/custom_game/{name}.vxml_c");
            keys.SetBool("observable", false);
            keys.SetVector("origin", 0, 0, 0);
            entity.DispatchSpawn(keys);
            _entity = entity;
        }
        return _entity is { IsValid: true } && player.Slot < _entity.PlayerLayoutStates.Count ? _entity : null;
    }

    internal void Destroy()
    {
        if (_entity is { IsValid: true }) _entity.Remove();
        _entity = null;
    }

    internal static void Text(CCSCustomHudLayout entity, CCSPlayerController player, string id, string value) =>
        entity.SetDialogVariableStringForPlayer(player, id, "text", value);

    internal static void Class(CCSCustomHudLayout entity, CCSPlayerController player, string id, string name, bool enabled) =>
        entity.SetHasClassForPlayer(player, id, name, enabled);
}
