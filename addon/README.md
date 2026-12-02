# CheckCheats Panorama HUD

Both language editions target .NET 10 and CounterStrikeSharp 1.0.380. Build the desired edition with `dotnet build "RU/Check Cheats.csproj" -c Release -warnaserror` or the corresponding EN project. Install one edition, including its .deps.json and the Newtonsoft.Json 13.0.3 and YamlDotNet 9.1.4 runtime DLLs if they are not already supplied. The server provides CounterStrikeSharp.API.dll.

## Build and deliver the resources

1. Create a dedicated addon in Counter-Strike 2 Workshop Tools. Copy this directory's `panorama` tree into `content/csgo_addons/<addon>/`. It can also be included in an existing server addon without renaming either layout.
2. Run `game/bin/win64/resourcecompiler.exe -i <absolute source path> -f` for `checkcheats.css`, `checkcheats_player.xml`, and `checkcheats_admin.xml`. For LAN testing put the compiled tree from `game/csgo_addons/<addon>/panorama` under a private client search path. For Workshop delivery build the addon VPK with Workshop Tools and use the server's existing Workshop/MultiAddonManager delivery route. The VPK must include both `.vxml_c` files and `panorama/styles/custom_game/checkcheats.vcss_c`.
   To package the compiled resources as a standalone VPK for staging, use VPKEdit CLI on the addon output directory. Set `<addon-output>` to a directory containing only the compiled `panorama` tree.

   ```powershell
   vpkeditcli "<addon-output>" --output "checkcheats-hud.vpk" --single-file --verify-checksums all --no-progress --file-tree
   ```

3. Check rendering and button clicks on an unmodified remote client that obtained the addon through that delivery route. Confirm in-game rendering, input capture/release and the private chat flow before enabling the HUD for regular players. A local search path verifies the assets and native code but does not exercise Workshop delivery.

Keep `EnablePanoramaHud: false` until the resources are available to the intended clients. `HudBanWarning` replaces the warning on the player's card. Use an empty string if your configuration calls for no warning. Existing custom message templates still load. The admin message supports `{PlayerName}`, `{Service}` and `{Contact}`. Legacy `{DiscordContact}` includes the service and contact, as does `{Contact}` when the template omits `{Service}`.

## Commands

- `!check` and `!uncheck` open the admin menu. `!uncheck` lists open checks, including people who already submitted a contact. Visible rows keep their players while their status updates. Change pages, go back from confirmation, or reopen the menu to refresh the list. Only the initiating admin can see the contact in the HUD. Other admins with the uncheck permission can end the check.
- `!checkservice` reopens cursor input for the player to choose another service. Clicking a service saves the choice for this check, releases the cursor, and displays the command to type into game chat. The player can also type `!contact @nickname` or `!contact Google Meet https://meet.google.com/…` directly. Contacts go to the initiating admin.
- `css_checkclose` in the console releases CheckCheats input. `css_checkchat` and `css_uncheckchat` open the chat menus if the client is missing the layout or another HUD holds the cursor.
- `css_checkreload` reloads the YAML on the server. Keep the existing deployment disabled while validating client delivery.
