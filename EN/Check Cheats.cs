using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using System.Threading.Tasks;
using System.Net.Http;
using System.Reflection;
using CSTimers = CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Utils;
using YamlDotNet.Serialization;

namespace CheckCheatsPlugin
{
    public partial class CheckCheatsPlugin : BasePlugin
    {
        public override string ModuleName => "[CheckCheats] by ABKAM";
        public override string ModuleVersion => "1.1.0";
        private sealed record CheckSession(
            CCSPlayerController Player, ulong SteamId, bool IsBot, double Deadline)
        {
            public int LastShown { get; set; }
        }

        private sealed record SuccessNotice(CCSPlayerController Player, string Message, double StartedAt, bool Panorama = false)
        {
            public double NextRefreshAt { get; set; } = StartedAt + SuccessRefreshInterval;
            public double LastRefreshAt => StartedAt + 2;
        }

        private const double SuccessRefreshInterval = 0.25;
        private const int ServerShutdownDisconnectReason = 1; // NETWORK_DISCONNECT_SHUTDOWN

        private readonly Dictionary<uint, CheckSession> _checks = new();
        private readonly Dictionary<uint, CCSPlayerController> _contactAdmins = new();
        private readonly Dictionary<uint, SuccessNotice> _successNotices = new();
        private readonly List<KeyValuePair<uint, CheckSession>> _timerBatch = new();
        private CSTimers.Timer? _checkTimer;
        private bool _processingChecks;
        private static readonly HttpClient _httpClient = new HttpClient();
        private PluginConfig _config = new();

        private void LoadConfig()
        {
            string configFilePath = Path.Combine(ModuleDirectory, "Config.yml");
            if (!File.Exists(configFilePath))
            {
                _config = new PluginConfig();
                SaveConfig(_config, configFilePath); 
            }
            else
            {
                string yamlConfig = File.ReadAllText(configFilePath);
                var deserializer = new DeserializerBuilder().Build();
                var config = deserializer.Deserialize<PluginConfig>(yamlConfig) ?? new PluginConfig();
                if (config.CheckDuration <= 0)
                    throw new InvalidDataException("CheckDuration must be greater than zero.");
                _config = config;
            }
        }
        private void SaveConfig(PluginConfig config, string filePath)
        {
            var stringBuilder = new StringBuilder();

            stringBuilder.AppendLine("# Конфигурационный файл для плагина CheckCheatsPlugin");
            
            stringBuilder.AppendLine("# Формат команды для бана игроков (mm_ban {0} время {1})");
            AppendConfigValue(stringBuilder, nameof(config.BanCommand), config.BanCommand);

            stringBuilder.AppendLine("# Причина бана игрока");
            AppendConfigValue(stringBuilder, nameof(config.BanReason), config.BanReason);

            stringBuilder.AppendLine("# Продолжительность проверки игрока в секундах");
            AppendConfigValue(stringBuilder, nameof(config.CheckDuration), config.CheckDuration);

            stringBuilder.AppendLine("# Формат сообщения обратного отсчета во время проверки игрока");
            AppendConfigValue(stringBuilder, nameof(config.CountdownMessageFormat), config.CountdownMessageFormat);

            stringBuilder.AppendLine("# Сообщение об ошибке, когда контактная информация не предоставлена корректно");
            AppendConfigValue(stringBuilder, nameof(config.ErrorMessage), config.ErrorMessage);

            stringBuilder.AppendLine("# Формат сообщения для администратора после предоставления игроком контактной информации");
            AppendConfigValue(stringBuilder, nameof(config.AdminMessageFormat), config.AdminMessageFormat);

            stringBuilder.AppendLine("# Сообщение, отображаемое игроку после успешного прохождения проверки");
            AppendConfigValue(stringBuilder, nameof(config.SuccessMessage), config.SuccessMessage);
            
            stringBuilder.AppendLine("# Включить отправку логов в Discord");
            AppendConfigValue(stringBuilder, nameof(config.EnableDiscordLogging), config.EnableDiscordLogging);
            
            stringBuilder.AppendLine("# URL Discord Webhook для отправки уведомлений");
            AppendConfigValue(stringBuilder, nameof(config.DiscordWebhookUrl), config.DiscordWebhookUrl);


            AppendConfigValue(stringBuilder, nameof(config.EnablePanoramaHud), config.EnablePanoramaHud);
            AppendConfigValue(stringBuilder, nameof(config.HudBanWarning), config.HudBanWarning);
            File.WriteAllText(filePath, stringBuilder.ToString());
        }    
        private void AppendConfigValue(StringBuilder stringBuilder, string key, object value)
        {
            var valueStr = value?.ToString() ?? string.Empty;
            stringBuilder.AppendLine($"{key}: \"{EscapeMessage(valueStr)}\"");
        }
        private static async Task SendDiscordWebhookNotification(string webhookUrl, string playerName, string adminName, string playerSteamId64, string adminSteamId64)
        {
            try
            {
                var embed = new
                {
                    title = $"Admin {adminName} summoned player {playerName} for inspection",
                    color = 16777215,
                    fields = new[]
                    {
                        new
                        {
                            name = "Player",
                            value = $"[{playerName}](https://steamcommunity.com/profiles/{playerSteamId64})",
                            inline = true
                        },
                        new
                        {
                            name = "Admin",
                            value = $"[{adminName}](https://steamcommunity.com/profiles/{adminSteamId64})",
                            inline = true
                        }
                    }
                };
                var payload = new { embeds = new[] { embed } };
                var jsonPayload = JsonConvert.SerializeObject(payload);
                using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                using var response = await _httpClient.PostAsync(webhookUrl, content).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    Console.WriteLine($"[CheckCheatsPlugin] Discord webhook returned HTTP {(int)response.StatusCode}.");
            }
            catch (Exception ex)
            {
                // Transport exceptions can include the webhook URL and its token.
                Console.WriteLine($"[CheckCheatsPlugin] Discord webhook failed ({ex.GetType().Name}).");
            }
        }

        private string EscapeMessage(string message)
        {
            return message.Replace("\"", "\\\"");
        }           
        public override void Load(bool hotReload)
        {
            LoadConfig();
            AddCommand("css_check", "Check a player for cheats", AdminCheckCommand);
            AddCommand("css_contact", "Send contact information", PlayerContactCommand);
            AddCommand("css_uncheck", "Stop checking a player", AdminUncheckCommand);
			AddCommand("css_checkreload", "Reload config config.yml", ReloadConfigCommand);
            RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
            RegisterListener<Listeners.OnMapEnd>(OnMapEnd);
            RegisterHud();
        }

        public override void Unload(bool hotReload)
        {
            ResetHud();
            _checks.Clear();
            _contactAdmins.Clear();
            _reviewPlayers.Clear();
            _contacts.Clear();
            _services.Clear();
            _successNotices.Clear();
            StopCheckTimer();
        }

        [RequiresPermissions("@admin/uncheck")]        
        private void AdminUncheckCommand(CCSPlayerController? caller, CommandInfo info)
        {
            if (caller is not null) OpenAdmin(caller, true);
        }
        private void UncheckPlayer(CCSPlayerController player)
        {
            if (!player.IsValid) return;

            uint handle = player.EntityHandle.Raw;
            _checks.Remove(handle);
            ForgetReview(handle);
            if (DrawNotice(player, CompletedNotice))
            {
                _successNotices[handle] = new SuccessNotice(player, CompletedNotice, Server.TickedTime, Panorama: true);
                EnsureCheckTimer();
                return;
            }
            string message = _config.SuccessMessage;

            // CS2 can replace a one-shot notice with its own HUD. Refresh during the first two
            // seconds and let the last one-second event expire naturally.
            _successNotices[handle] = new SuccessNotice(player, message, Server.TickedTime);
            EnsureCheckTimer();
            player.PrintToCenterHtml(message, 1);
        }

        [RequiresPermissions("@admin/check")]
        private void AdminCheckCommand(CCSPlayerController? caller, CommandInfo info)
        {
            if (caller is not null) OpenAdmin(caller, false);
        }
        private HookResult OnPlayerDisconnect(EventPlayerDisconnect disconnectEvent, GameEventInfo info)
        {
            var player = disconnectEvent.Userid;
            if (player is null) return HookResult.Continue;

            uint handle = player.EntityHandle.Raw;
            _checks.Remove(handle, out var check);
            ForgetReview(handle);
            ClearPlayerHud(player);
            CloseAdmin(handle);
            _successNotices.Remove(handle);
            foreach (var entry in _contactAdmins)
            {
                if (entry.Value.EntityHandle.Raw != handle) continue;

                // Nobody can receive this player's contact once the initiating admin leaves.
                _checks.Remove(entry.Key);
                ForgetReview(entry.Key);
            }

            StopTimerIfIdle();
            // A map transition can fire player_disconnect before OnMapEnd.
            if (check != null && disconnectEvent.Reason != ServerShutdownDisconnectReason)
                BanPlayer(check);
            return HookResult.Continue;
        }

        private void CheckPlayer(CCSPlayerController player, CCSPlayerController admin)
        {
            if (!player.IsValid || !admin.IsValid) return;

            player.ChangeTeam(CsTeam.Spectator);
            uint handle = player.EntityHandle.Raw;
            int duration = _config.CheckDuration;
            _successNotices.Remove(handle);
            var check = new CheckSession(player, player.SteamID, player.IsBot, Server.TickedTime + duration);
            _checks[handle] = check;
            _contactAdmins[handle] = admin;
            _reviewPlayers[handle] = player;
            _contacts.Remove(handle);
            _services.Remove(handle);
            RefreshUncheckMenus();
            EnsureCheckTimer();
            if (DrawWaiting(check, duration, true))
            {
                check.LastShown = duration;
                player.PrintToChat(L($"Проверка · {duration} с. Укажите ник или ссылку через !contact. Кнопки: !checkservice.",
                    $"Check · {duration}s. Send a username or link with !contact. Service buttons: !checkservice."));
            }
            else ShowCountdown(check, duration);

            string webhookUrl = _config.DiscordWebhookUrl;
            if (!_config.EnableDiscordLogging || string.IsNullOrEmpty(webhookUrl)) return;

            string? playerSteamId = player.AuthorizedSteamID?.SteamId64.ToString();
            string? adminSteamId = admin.AuthorizedSteamID?.SteamId64.ToString();
            if (string.IsNullOrEmpty(playerSteamId) || string.IsNullOrEmpty(adminSteamId)) return;

            string playerName = player.PlayerName;
            string adminName = admin.PlayerName;
            _ = Task.Run(() => SendDiscordWebhookNotification(webhookUrl, playerName, adminName, playerSteamId, adminSteamId));
        }

        private void PlayerContactCommand(CCSPlayerController? player, CommandInfo info)
        {
            if (player is { IsValid: true })
                SubmitContact(player, string.Join(" ", Enumerable.Range(1, Math.Max(0, info.ArgCount - 1)).Select(info.GetArg)));
        }

        private void BanPlayer(CheckSession check)
        {
            if (check.IsBot || check.SteamId == 0) return;
            string banCommand = string.Format(_config.BanCommand, check.SteamId, _config.BanReason);
            Server.ExecuteCommand(banCommand);
        }

        private void ShowCountdown(CheckSession check, int remaining)
        {
            int previous = check.LastShown;
            check.LastShown = remaining;
            if (_config.EnablePanoramaHud && !check.IsBot)
            {
                if (_playerHud.For(check.Player) is { } hud)
                {
                    UpdateClock(hud, check.Player, remaining);
                    if (previous > 15 && remaining <= 15) HudSurface.Class(hud, check.Player, "clock", "Urgent", true);
                    return;
                }
                if (DrawWaiting(check, remaining)) return;
            }
            string message = _config.CountdownMessageFormat.Replace("{remainingTime}", remaining.ToString());
            // Overlap consecutive updates to cover game-frame and network jitter.
            check.Player.PrintToCenterHtml(message, 2);
        }

        private void ProcessChecks()
        {
            double now = Server.TickedTime;
            _processingChecks = true;
            try
            {
                // Engine calls can cause a disconnect while this callback is still on the stack.
                _timerBatch.AddRange(_checks);
                foreach (var (handle, check) in _timerBatch)
                {
                    if (!_checks.TryGetValue(handle, out var current) || !ReferenceEquals(current, check)) continue;

                    if (now >= check.Deadline)
                    {
                        _checks.Remove(handle);
                        ForgetReview(handle);
                        if (check.Player.IsValid) BanPlayer(check);
                        continue;
                    }

                    int remaining = (int)Math.Ceiling(check.Deadline - now);
                    if (remaining == check.LastShown) continue;

                    if (!check.Player.IsValid)
                    {
                        _checks.Remove(handle);
                        ForgetReview(handle);
                        continue;
                    }

                    ShowCountdown(check, remaining);
                }

                // Dictionary.Remove preserves its enumerator on the plugin's .NET runtime.
                foreach (var (handle, notice) in _successNotices)
                {
                    if (notice.Panorama)
                    {
                        if (notice.Player.IsValid && now < notice.StartedAt + 3) continue;
                        ClearPlayerHud(notice.Player);
                        _successNotices.Remove(handle);
                        continue;
                    }
                    if (now < notice.NextRefreshAt) continue;

                    if (!notice.Player.IsValid || now >= notice.LastRefreshAt + 1)
                    {
                        _successNotices.Remove(handle);
                        continue;
                    }

                    if (now >= notice.LastRefreshAt)
                        _successNotices.Remove(handle);
                    else
                        notice.NextRefreshAt = Math.Min(now + SuccessRefreshInterval, notice.LastRefreshAt);

                    notice.Player.PrintToCenterHtml(notice.Message, 1);
                }
            }
            finally
            {
                _timerBatch.Clear();
                _processingChecks = false;
                StopTimerIfIdle();
            }
        }

        private void OnMapEnd()
        {
            ResetHud();
            _checks.Clear();
            _contactAdmins.Clear();
            _reviewPlayers.Clear();
            _contacts.Clear();
            _services.Clear();
            _successNotices.Clear();

            // STOP_ON_MAPCHANGE delegates native removal to CounterStrikeSharp.
            if (_checkTimer is { } timer)
            {
                _checkTimer = null;
                Timers.Remove(timer);
            }
        }

        private void EnsureCheckTimer()
        {
            _checkTimer ??= AddTimer(0.1f, ProcessChecks, CSTimers.TimerFlags.REPEAT | CSTimers.TimerFlags.STOP_ON_MAPCHANGE);
        }

        private void StopTimerIfIdle()
        {
            if (!_processingChecks && _checks.Count == 0 && _successNotices.Count == 0)
                StopCheckTimer();
        }

        private void StopCheckTimer()
        {
            var timer = _checkTimer;
            if (timer is null) return;

            _checkTimer = null;
            Timers.Remove(timer);
            timer.Kill();
        }

        [CommandHelper(minArgs: 0, usage: "Reloads the configuration file Config.yml", whoCanExecute: CommandUsage.SERVER_ONLY)]
        public void ReloadConfigCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player == null)
            {
                try
                {
                    bool wasEnabled = _config.EnablePanoramaHud;
                    LoadConfig();
                    if (!_config.EnablePanoramaHud && wasEnabled) ResetHud();
                    else if (_config.EnablePanoramaHud) RestorePlayerHud();
                    Console.WriteLine("[CheckCheatsPlugin] Configuration successfully reloaded.");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[CheckCheatsPlugin] Error reloading the configuration: {ex.Message}");
                }
            }
            else
            {
                player.PrintToChat("This command is only available from the server console.");
            }
        }
        private string ReplaceColorPlaceholders(string message)
        {
            if (message.Contains('{'))
            {
                string modifiedValue = message;
                foreach (FieldInfo field in typeof(ChatColors).GetFields())
                {
                    string pattern = $"{{{field.Name}}}";
                    if (message.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    {
                        modifiedValue = modifiedValue.Replace(pattern, field.GetValue(null)?.ToString(), StringComparison.OrdinalIgnoreCase);
                    }
                }
                return modifiedValue;
            }

            return message;
        }          
        public class PluginConfig
        {
            public string BanCommand { get; set; } = "mm_ban {0} 0 {1}";  
            public string BanReason { get; set; } = "Cheating"; 
            public int CheckDuration { get; set; } = 120; 
            public string CountdownMessageFormat { get; set; } = "<font color='red' class='fontSize-l'>You’ve been called for a check. Send a username or link with !contact. Time left: {remainingTime}s.</font>";
            public string ErrorMessage { get; set; } = "[{Red}ADMIN{White}] Add your username or meeting link after !contact.";
            public string AdminMessageFormat { get; set; } = "[{Red}ADMIN{White}] Contact from {Yellow}{PlayerName}{White} · {Service} · {Green}{Contact}";
            public string SuccessMessage { get; set; } = "<font color='green' class='fontSize-l'>Check complete.</font>";
            public bool EnablePanoramaHud { get; set; }
            public string HudBanWarning { get; set; } = "Leaving or missing the deadline results in a ban";
            public bool EnableDiscordLogging { get; set; } = true;
            public string DiscordWebhookUrl { get; set; } = "";
        }
    }
}
