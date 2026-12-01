using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Extensions;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Utils;
using static CheckCheatsPlugin.HudSurface;

namespace CheckCheatsPlugin;

public partial class CheckCheatsPlugin
{
#if CHECKCHEATS_RU
    private const bool Russian = true;
#else
    private const bool Russian = false;
#endif

    private const int PageSize = 6;
    private static readonly string[] Services = ["Telegram", "Discord", "Google Meet", "Яндекс Телемост", "Other"];
    private static readonly Regex ContactCommand = new(@"^[/!]contact(?:\s+(.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ContactFields = new(@"\{(?:PlayerName|Contact|DiscordContact|Service)\}", RegexOptions.CultureInvariant);
    private static string L(string ru, string en) => Russian ? ru : en;
    private static uint Identity(CCSPlayerController player) => player.EntityHandle.Raw;
    private static string SentNotice => L("Контакт отправлен, ожидайте вызова в указанном сервисе", "Contact sent. Wait for a call on the service you chose.");
    private static string MissingContact => L("После !contact укажите ник или ссылку.", "Add a username or meeting link after !contact.");
    private static string CompletedNotice => L("Проверка завершена", "Check complete");
    private static string ServiceName(string? service) => service switch
    {
        null or "Other" => L("Другой сервис", "Other service"),
        "Яндекс Телемост" => L("Яндекс Телемост", "Yandex Telemost"),
        _ => service
    };

    private sealed record Contact(string? Service, string Value);
    private sealed record AdminView(CCSPlayerController Player, bool Finishing)
    {
        internal CCSPlayerController[] Rows = [];
        internal int Page;
        internal CCSPlayerController? Target;
    }

    private readonly HudSurface _playerHud = new("checkcheats_player");
    private readonly HudSurface _adminHud = new("checkcheats_admin");
    private readonly Dictionary<uint, CCSPlayerController> _reviewPlayers = new();
    private readonly Dictionary<uint, Contact> _contacts = new();
    private readonly Dictionary<uint, string> _services = new();
    private readonly Dictionary<uint, AdminView> _adminViews = new();
    private int _hudGeneration;

    private void RegisterHud()
    {
        RegisterListener<Listeners.OnCustomHudClicked>(OnHudClick);
        RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            if (_config.EnablePanoramaHud && (_reviewPlayers.Count != 0 || _successNotices.Count != 0 || _adminViews.Count != 0))
            {
                int generation = _hudGeneration;
                Server.NextFrame(() =>
                {
                    if (generation == _hudGeneration && _config.EnablePanoramaHud) RestorePlayerHud();
                });
            }
            return HookResult.Continue;
        });
        AddCommandListener("say", OnContactChat, HookMode.Pre);
        AddCommandListener("say_team", OnContactChat, HookMode.Pre);
        AddCommand("css_checkservice", "Choose a contact service", (player, _) =>
        {
            if (player is { IsValid: true } && _config.EnablePanoramaHud &&
                _checks.TryGetValue(Identity(player), out var check))
                DrawWaiting(check, check.LastShown, true);
        });
        AddCommand("css_checkchat", "Open the chat check menu", (player, _) =>
        {
            if (player is not null) OpenAdmin(player, false, false);
        });
        AddCommand("css_uncheckchat", "Open the chat uncheck menu", (player, _) =>
        {
            if (player is not null) OpenAdmin(player, true, false);
        });
        AddCommand("css_checkclose", "Release CheckCheats HUD input", (player, _) =>
        {
            if (player is not { IsValid: true }) return;
            CloseAdmin(Identity(player));
            ReleasePlayerInput(player);
        });
    }

    private HookResult OnContactChat(CCSPlayerController? player, CommandInfo info)
    {
        if (player is not { IsValid: true } || info.ArgCount < 2) return HookResult.Continue;
        var match = ContactCommand.Match(info.GetArg(1).Trim());
        if (!match.Success) return HookResult.Continue;
        SubmitContact(player, match.Groups[1].Value);
        return HookResult.Handled;
    }

    private static string Clean(string value, int maximum)
    {
        var result = new StringBuilder(Math.Min(value.Length, maximum));
        int bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsControl(rune)) continue;
            bytes += rune.Utf8SequenceLength;
            if (bytes > maximum) break;
            result.Append(rune);
        }
        return result.ToString().Trim();
    }

    private void SubmitContact(CCSPlayerController player, string input)
    {
        uint handle = Identity(player);
        if (!_contactAdmins.TryGetValue(handle, out var admin) || !admin.IsValid)
        {
            player.PrintToChat(L("У вас нет открытой проверки.", "You have no open check."));
            return;
        }
        _checks.TryGetValue(handle, out var check);
        if (check is not null && Server.TickedTime >= check.Deadline) return;
        string value = Clean(input, 220);
        _services.TryGetValue(handle, out var service);
        foreach (var name in Services.Append("Yandex Telemost"))
        {
            if (!value.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                !value.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)) continue;
            service = name == "Yandex Telemost" ? Services[3] : name;
            value = value[name.Length..].Trim();
            break;
        }
        if (value.Length == 0)
        {
            player.PrintToChat(ReplaceColorPlaceholders(_config.ErrorMessage));
            if (check is not null)
            {
                check.ContactMissing = true;
                if (_playerHud.For(player) is { } hud && ReferenceEquals(check.Hud, hud))
                {
                    Text(hud, player, "instruction", MissingContact);
                    Class(hud, player, "instruction", "Invalid", true);
                }
            }
            return;
        }

        string serviceLabel = ServiceName(service);
        string combined = serviceLabel + " · " + value;
        string template = ReplaceColorPlaceholders(_config.AdminMessageFormat);
        string message = ContactFields.Replace(template, match => match.Value switch
        {
            "{PlayerName}" => Clean(player.PlayerName, 100),
            "{Service}" => serviceLabel,
            "{Contact}" when template.Contains("{Service}", StringComparison.Ordinal) => value,
            _ => combined
        });
        admin.PrintToChat(message);
        _contacts[handle] = new Contact(service, value);
        _checks.Remove(handle);
        ReleasePlayerInput(player);
        if (!DrawNotice(player, SentNotice)) player.PrintToChat(SentNotice);
        RefreshAdminMenus();
        StopTimerIfIdle();
    }

    private bool DrawWaiting(CheckSession check, int remaining, bool offerCursor = false)
    {
        var player = check.Player;
        if (!_config.EnablePanoramaHud || _playerHud.For(player, true) is not { } hud) return false;
        Text(hud, player, "player_title", L("Вас вызвали на проверку", "You’ve been called for a check"));
        uint handle = Identity(player);
        _services.TryGetValue(handle, out var service);
        check.Hud = hud;
        Text(hud, player, "instruction", check.ContactMissing ? MissingContact : service is null
            ? L("Выберите сервис и отправьте ник или ссылку в чат.", "Choose a service and send your username or link in chat.")
            : ServiceInstruction(service));
        Class(hud, player, "instruction", "Invalid", check.ContactMissing);
        Text(hud, player, "command", service is null ? L("!contact @ваш_ник", "!contact @your_name") : ContactExample(service));
        Text(hud, player, "warning", _config.HudBanWarning);
        Class(hud, player, "warning", "Hidden", string.IsNullOrWhiteSpace(_config.HudBanWarning));
        Text(hud, player, "service_3_label", ServiceName(Services[3]));
        Text(hud, player, "service_4_label", ServiceName(Services[4]));
        Text(hud, player, "release_label", L("Ввести в чат", "Use chat"));
        Text(hud, player, "chat_hint", L("Откройте игровой чат · Сменить сервис: !checkservice",
            "Open game chat · Change service: !checkservice"));
        Class(hud, player, "player_card", "Notice", false);
        Class(hud, player, "player_card", "Show", true);
        for (int i = 0; i < Services.Length; i++)
            Class(hud, player, "service_" + i, "Selected", Services[i] == service);
        UpdateClock(hud, player, remaining);
        Class(hud, player, "clock", "Urgent", remaining <= 15);
        if (offerCursor && CanCapture(hud, player))
            hud.SetInputCaptureEnabled(player, true);
        bool capturing = hud.IsInputCaptureEnabled(player);
        Class(hud, player, "release", "Hidden", !capturing);
        Class(hud, player, "chat_hint", "Hidden", capturing);
        return true;
    }

    private static void UpdateClock(CCSCustomHudLayout hud, CCSPlayerController player, int remaining) =>
        Text(hud, player, "clock", string.Create(CultureInfo.InvariantCulture, $"{remaining / 60:00}:{remaining % 60:00}"));

    private bool DrawNotice(CCSPlayerController player, string text)
    {
        if (!_config.EnablePanoramaHud || _playerHud.For(player, true) is not { } hud) return false;
        Text(hud, player, "player_title", text);
        Class(hud, player, "player_card", "Notice", true);
        Class(hud, player, "player_card", "Show", true);
        return true;
    }

    private static bool CanCapture(CCSCustomHudLayout surface, CCSPlayerController player) =>
        surface.IsInputCaptureEnabled(player) ||
        !Utilities.FindAllEntitiesByDesignerName<CCSCustomHudLayout>("custom_hud_layout")
            .Any(entity => entity.IsValid && entity.Handle != surface.Handle &&
                player.Slot < entity.PlayerLayoutStates.Count && entity.IsInputCaptureEnabled(player));

    private void ReleasePlayerInput(CCSPlayerController player)
    {
        if (_playerHud.For(player) is not { } hud || !hud.IsInputCaptureEnabled(player)) return;
        hud.SetInputCaptureEnabled(player, false);
        Class(hud, player, "release", "Hidden", true);
        Class(hud, player, "chat_hint", "Hidden", false);
    }

    private void ClearPlayerHud(CCSPlayerController player)
    {
        ReleasePlayerInput(player);
        if (_playerHud.For(player) is { } hud) Class(hud, player, "player_card", "Show", false);
    }

    private void ForgetReview(uint handle)
    {
        _contactAdmins.Remove(handle);
        _contacts.Remove(handle);
        _services.Remove(handle);
        if (_reviewPlayers.Remove(handle, out var player))
        {
            ClearPlayerHud(player);
            RefreshAdminMenus();
        }
    }

    private static string ContactExample(string service) =>
        service == "Other" ? L("!contact ник или ссылка", "!contact username or link")
        : "!contact " + ServiceName(service) + (service is "Google Meet" or "Яндекс Телемост"
            ? L(" ссылка", " meeting_link") : L(" @ваш_ник", " @your_name"));

    private static string ServiceInstruction(string service) => service is "Google Meet" or "Яндекс Телемост"
        ? L("Подставьте ссылку на встречу и отправьте команду в чат.", "Add your meeting link and send the command in chat.")
        : L("Подставьте свой контакт и отправьте команду в чат.", "Add your contact and send the command in chat.");

    private void RestorePlayerHud()
    {
        foreach (var (handle, player) in _reviewPlayers)
        {
            if (_checks.TryGetValue(handle, out var check))
            {
                int remaining = (int)Math.Ceiling(check.Deadline - Server.TickedTime);
                if (remaining > 0) DrawWaiting(check, remaining);
            }
            else if (_contacts.ContainsKey(handle)) DrawNotice(player, SentNotice);
        }
        foreach (var notice in _successNotices.Values)
            if (notice.Panorama && notice.StartedAt + 3 > Server.TickedTime) DrawNotice(notice.Player, CompletedNotice);

        foreach (var view in _adminViews.Values.ToArray())
            if (_adminHud.For(view.Player) is not { } hud || !hud.IsInputCaptureEnabled(view.Player))
                CloseAdmin(Identity(view.Player));
    }

    private bool CanAct(CCSPlayerController player, bool finishing) =>
        player.IsValid && AdminManager.PlayerHasPermissions(player, finishing ? "@admin/uncheck" : "@admin/check");

    private bool CanTarget(CCSPlayerController player, bool finishing) =>
        player.IsValid && _reviewPlayers.ContainsKey(Identity(player)) == finishing;

    private IEnumerable<CCSPlayerController> Candidates(bool finishing) =>
        finishing ? _reviewPlayers.Values.Where(player => player.IsValid) : Utilities.GetPlayers();

    private static HashSet<string> DuplicateNames(CCSPlayerController[] players) =>
        players.GroupBy(player => player.PlayerName, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);

    private static string TargetName(CCSPlayerController player, bool includeSlot) =>
        Clean(player.PlayerName, 110) + (includeSlot ? $" [#{player.Slot + 1}]" : "");

    private void OpenAdmin(CCSPlayerController player, bool finishing, bool allowPanorama = true)
    {
        if (!CanAct(player, finishing)) return;
        uint handle = Identity(player);
        if (!allowPanorama) CloseAdmin(handle);
        if (allowPanorama && _config.EnablePanoramaHud && _adminHud.For(player, true) is { } hud && CanCapture(hud, player))
        {
            hud.SetInputCaptureEnabled(player, true);
            if (hud.IsInputCaptureEnabled(player))
            {
                var view = new AdminView(player, finishing);
                _adminViews[handle] = view;
                DrawAdmin(view);
                return;
            }
        }

        var menu = new ChatMenu(finishing ? L("Чью проверку завершить?", "Whose check should end?")
            : L("Кого вызвать на проверку?", "Who should be checked?"));
        var candidates = Candidates(finishing).ToArray();
        var duplicates = DuplicateNames(candidates);
        foreach (var target in candidates.Where(target => CanTarget(target, finishing)))
        {
            menu.AddMenuOption(TargetName(target, duplicates.Contains(target.PlayerName)), (admin, _) =>
            {
                if (CanAct(admin, finishing) && CanTarget(target, finishing)) ApplyAdminAction(admin, target, finishing);
            });
        }
        if (menu.MenuOptions.Count == 0)
            player.PrintToChat(finishing ? L("Нет игроков на проверке.", "No players are being checked.")
                : L("Нет игроков, которых можно вызвать.", "No players are available to check."));
        else MenuManager.OpenChatMenu(player, menu);
    }

    private void RefreshAdminMenus()
    {
        foreach (var view in _adminViews.Values) DrawAdmin(view);
    }

    private void DrawAdmin(AdminView view)
    {
        var player = view.Player;
        if (_adminHud.For(player) is not { } hud || !CanAct(player, view.Finishing))
        {
            CloseAdmin(Identity(player));
            return;
        }

        var target = view.Target;
        if (target is not null && !CanTarget(target, view.Finishing)) target = view.Target = null;
        Class(hud, player, "admin_overlay", "Show", true);
        Class(hud, player, "admin_list", "Hidden", target is not null);
        Class(hud, player, "admin_confirm", "Hidden", target is null);
        if (target is not null)
        {
            Text(hud, player, "admin_title", view.Finishing ? L("Завершить проверку?", "End this player’s check?")
                : L("Вызвать на проверку?", "Call this player for a check?"));
            Text(hud, player, "target", TargetName(target, true));
            Text(hud, player, "back_label", L("К списку", "Back to list"));
            Text(hud, player, "confirm_label", view.Finishing ? L("Завершить", "End check") : L("Вызвать", "Start check"));
            uint targetId = Identity(target);
            bool details = view.Finishing && _contactAdmins.TryGetValue(targetId, out var owner)
                && Identity(owner) == Identity(player) && _contacts.TryGetValue(targetId, out _);
            Class(hud, player, "contact_details", "Hidden", !details);
            Text(hud, player, "service_label", L("Сервис", "Service"));
            Text(hud, player, "contact_label", L("Контакт", "Contact"));
            Text(hud, player, "target_service", details ? ServiceName(_contacts[targetId].Service) : "");
            Text(hud, player, "target_contact", details ? _contacts[targetId].Value : "");
            return;
        }

        Text(hud, player, "target_service", "");
        Text(hud, player, "target_contact", "");
        Text(hud, player, "admin_title", view.Finishing ? L("Чью проверку завершить?", "Whose check should end?")
            : L("Кого вызвать на проверку?", "Who should be checked?"));
        var candidates = Candidates(view.Finishing).ToArray();
        var duplicates = DuplicateNames(candidates);
        int lastPage = Math.Max(0, (candidates.Length - 1) / PageSize);
        view.Page = Math.Min(view.Page, lastPage);
        view.Rows = candidates.Skip(view.Page * PageSize).Take(PageSize).ToArray();
        for (int i = 0; i < PageSize; i++)
        {
            string row = "row_" + i;
            Class(hud, player, row, "Hidden", i >= view.Rows.Length);
            if (i >= view.Rows.Length) continue;
            var candidate = view.Rows[i];
            uint id = Identity(candidate);
            Text(hud, player, row + "_name", TargetName(candidate, duplicates.Contains(candidate.PlayerName)));
            bool sent = _contacts.ContainsKey(id);
            bool waiting = _checks.ContainsKey(id);
            Text(hud, player, row + "_status", sent ? L("Контакт получен", "Contact received")
                : waiting ? L("Ждём контакт", "Waiting for contact") : "");
            Class(hud, player, row + "_status", "Sent", sent);
            Class(hud, player, row + "_status", "Waiting", waiting);
            Class(hud, player, row, "Unavailable", !view.Finishing && (sent || waiting));
        }
        Text(hud, player, "empty_label", view.Finishing ? L("Нет игроков на проверке.", "No players are being checked.")
            : L("Нет игроков, которых можно вызвать.", "No players are available to check."));
        Class(hud, player, "empty_label", "Hidden", view.Rows.Length != 0);
        Class(hud, player, "pagination", "Hidden", lastPage == 0);
        Class(hud, player, "previous", "Unavailable", view.Page == 0);
        Class(hud, player, "next", "Unavailable", view.Page == lastPage);
        Text(hud, player, "previous_label", L("Назад", "Previous"));
        Text(hud, player, "next_label", L("Дальше", "Next"));
        Text(hud, player, "page_info", $"{L("Страница", "Page")} {view.Page + 1} / {lastPage + 1}");
    }

    private void ApplyAdminAction(CCSPlayerController admin, CCSPlayerController target, bool finishing)
    {
        if (finishing) UncheckPlayer(target);
        else CheckPlayer(target, admin);
        admin.PrintToChat((finishing ? L("Проверка завершена для игрока ", "Check completed for ")
            : L("Вызов отправлен игроку ", "Check requested for ")) + Clean(target.PlayerName, 120));
    }

    private void CloseAdmin(uint handle)
    {
        if (!_adminViews.Remove(handle, out var view) || _adminHud.For(view.Player) is not { } hud) return;
        if (hud.IsInputCaptureEnabled(view.Player)) hud.SetInputCaptureEnabled(view.Player, false);
        Class(hud, view.Player, "admin_overlay", "Show", false);
        Text(hud, view.Player, "target_service", "");
        Text(hud, view.Player, "target_contact", "");
    }

    private void OnHudClick(CCSPlayerController player, CCSCustomHudLayout hud, string buttonId)
    {
        if (!_config.EnablePanoramaHud || !player.IsValid || !hud.IsValid || !hud.IsInputCaptureEnabled(player)) return;
        uint handle = Identity(player);
        if (_playerHud.Owns(hud))
        {
            if (!_checks.TryGetValue(handle, out var check)) return;
            if (buttonId == "release")
            {
                ReleasePlayerInput(player);
                return;
            }
            if (buttonId.Length != 9 || !buttonId.StartsWith("service_", StringComparison.Ordinal)
                || buttonId[8] is < '0' or > '4') return;
            string service = Services[buttonId[8] - '0'];
            _services[handle] = service;
            check.ContactMissing = false;
            ReleasePlayerInput(player);
            Text(hud, player, "instruction", ServiceInstruction(service));
            Class(hud, player, "instruction", "Invalid", false);
            Text(hud, player, "command", ContactExample(service));
            for (int i = 0; i < Services.Length; i++)
                Class(hud, player, "service_" + i, "Selected", Services[i] == service);
            player.PrintToChat(ContactExample(service) + " · " + L("Повторный выбор: !checkservice", "Change service: !checkservice"));
            return;
        }

        if (!_adminHud.Owns(hud) || !_adminViews.TryGetValue(handle, out var view)) return;
        if (buttonId == "close" || !CanAct(player, view.Finishing))
        {
            CloseAdmin(handle);
            return;
        }
        if (view.Target is { } target)
        {
            if (buttonId == "back") view.Target = null;
            else if (buttonId == "confirm" && CanTarget(target, view.Finishing))
            {
                CloseAdmin(handle);
                ApplyAdminAction(player, target, view.Finishing);
                return;
            }
        }
        else if (buttonId == "previous") view.Page = Math.Max(0, view.Page - 1);
        else if (buttonId == "next") view.Page++;
        else if (buttonId.Length == 5 && buttonId.StartsWith("row_", StringComparison.Ordinal)
                 && buttonId[4] is >= '0' and <= '5')
        {
            int index = buttonId[4] - '0';
            if (index < view.Rows.Length && CanTarget(view.Rows[index], view.Finishing))
                view.Target = view.Rows[index];
        }
        DrawAdmin(view);
    }

    private void ResetHud()
    {
        _hudGeneration++;
        foreach (uint handle in _adminViews.Keys.ToArray()) CloseAdmin(handle);
        foreach (var player in _reviewPlayers.Values) ReleasePlayerInput(player);
        _playerHud.Destroy();
        _adminHud.Destroy();
    }
}
