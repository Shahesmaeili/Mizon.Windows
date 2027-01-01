using System.Text.Json;
using Mizon.Windows.Mcp.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Mizon.Windows.Mcp;

internal sealed partial class MizonAuthTools(MizonAuthPipeClient bridge)
{
    private const string EmptySchema = """{"type":"object","properties":{},"additionalProperties":false}""";
    private const string DiscussionSchema = """
        {"type":"object","properties":{
          "discussionAction":{"type":"string","enum":["load","next","replies","up","focus","vote","post","play_timestamp","tag_search"],"description":"Operate only on the active track. load opens root comments. next appends one page. replies opens the selected comment's thread. up opens its parent thread or the root list. focus finds an exact comment on this track. play_timestamp seeks and starts playback."},
          "discussionCommentId":{"type":"string","format":"uuid","description":"Required for replies, focus, vote and play_timestamp. For post, the optional visible parent comment."},
          "sort":{"type":"string","enum":["newest","oldest","likes","dislikes"],"description":"Optional for load only."},
          "vote":{"type":"integer","minimum":-1,"maximum":1,"description":"vote only: -1 dislike, 0 clear, 1 like."},
          "text":{"type":"string","minLength":1,"maxLength":2000,"description":"Required for post."},
          "timestampMilliseconds":{"type":"integer","minimum":0,"maximum":86399999,"description":"Optional playback time for post. Must be within actual duration."},
          "tags":{"type":"array","maxItems":8,"description":"Optional for post. Use public IDs from tag_search.","items":{"type":"object","properties":{"type":{"type":"string","enum":["person","client","music","music-video"]},"publicId":{"type":"string","format":"uuid"}},"required":["type","publicId"],"additionalProperties":false}},
          "tagType":{"type":"string","enum":["person","client","music","music-video"],"description":"Required for tag_search."},
          "query":{"type":"string","minLength":2,"maxLength":80,"description":"Required prefix for tag_search."}
        },"required":["discussionAction"],"additionalProperties":false}
        """;

    private static readonly Tool[] Catalog =
    [
        Define("mizon_get_music_discussion", "Track discussion state", "Read at most 25 loaded comments, their public links, vote counts, tags, reply counts and optional playback positions on the active track. Requires separate discussion read consent.", EmptySchema, readOnly: true),
        Define("mizon_manage_music_discussion", "Operate track discussion", "Load, sort or page through comments, open a thread or exact comment, look up tags, play from a comment, or apply an explicit vote or post. Publishing and voting require the user's request. Requires separate discussion control consent. Data is returned only with discussion read consent. Never repeat an interrupted post automatically.", DiscussionSchema, idempotent: false, openWorld: true),
        Define("mizon_get_music_details", "Track details state", "Read active-track metadata, whole-second duration, lyric line count and active line order, app language, playback, selected playback-device volume and mute, optional battery percentages (device, left and right) and Bluetooth signal in dBm when observed, cover, contributor and waveform comment counts, up to 64 loaded contributors with their roles, the current playhead in milliseconds and whether it can be moved, supported and last confirmed listening modes, up to 64 loaded waveform comment IDs, the open waveform comment ID, loaded waveform section start/end times, the track story list and viewer state, related tracks and selection, download status, and mixer state. Mixer balance ranges from -100 (accompaniment only) to 100 (vocals only). Requires independent Track details read consent.", EmptySchema, readOnly: true),
        Define("mizon_set_music_details", "Set track details state", "Set repeat, cover or comment previews, and audience panels, open a loaded contributor profile, download or reveal the active track, operate its story rail and related sections, or play from a loaded waveform section. Supply exactly one setting or action. Requires Track details control. State readback requires Track details read consent.",
            """{"type":"object","properties":{"albumAction":{"description":"Move pages, retry, or open a media ID from the active album page.","oneOf":[{"enum":["next","previous","retry"]},{"type":"string","format":"uuid"}]},"repeatMode":{"type":"string","enum":["off","one","all"],"description":"Set track or playlist repetition."},"queueStep":{"type":"string","enum":["previous","next"],"description":"Play the adjacent track in the active playlist."},"repeatEnabled":{"type":"boolean","description":"Desired repeat-one state."},"coverOpen":{"type":"boolean","description":"Whether the cover preview should be open."},"audience":{"type":"string","enum":["live","views","closed"],"description":"Desired state of the audience panel."},"selectLyricTranslation":{"type":"object","description":"Choose a loaded translation or restore the original lyrics alone.","properties":{"musicPublicId":{"type":"string","format":"uuid"},"lyricPublicId":{"type":["string","null"],"format":"uuid"}},"required":["musicPublicId","lyricPublicId"],"additionalProperties":false},"selectVoiceVariant":{"type":"object","description":"Choose a loaded voice rendition on the named active track. A null variant restores the original voice.","properties":{"musicPublicId":{"type":"string","format":"uuid"},"variantPublicId":{"type":["string","null"],"format":"uuid"}},"required":["musicPublicId","variantPublicId"],"additionalProperties":false},"seekPlaybackPosition":{"type":"object","description":"Move to this position while keeping the current play or pause state. If playback has not started, select the position for the next Play action.","properties":{"musicPublicId":{"type":"string","format":"uuid"},"positionInMilliseconds":{"type":"integer","minimum":0,"maximum":2147483647}},"required":["musicPublicId","positionInMilliseconds"],"additionalProperties":false},"playLyricLine":{"type":"object","description":"Play from a timed row of the active track.","properties":{"musicPublicId":{"type":"string","format":"uuid"},"lineOrder":{"type":"integer","minimum":0}},"required":["musicPublicId","lineOrder"],"additionalProperties":false},"playLyricWord":{"type":"object","properties":{"musicPublicId":{"type":"string","format":"uuid"},"lineOrder":{"type":"integer","minimum":0},"wordIndex":{"type":"integer","minimum":0,"description":"Timed word index from the current lyric header."}},"required":["musicPublicId","lineOrder","wordIndex"],"additionalProperties":false},"playLyricLetter":{"type":"object","properties":{"musicPublicId":{"type":"string","format":"uuid"},"lineOrder":{"type":"integer","minimum":0},"letterIndex":{"type":"integer","minimum":0}},"required":["musicPublicId","lineOrder","letterIndex"],"additionalProperties":false},"playWaveformStructure":{"type":"object","properties":{"musicPublicId":{"type":"string","format":"uuid"},"startTimeInMilliseconds":{"type":"integer","minimum":0,"description":"Exact section start from the active track waveformStructures list."}},"required":["musicPublicId","startTimeInMilliseconds"],"additionalProperties":false},"waveformComment":{"description":"Public ID from the current track's waveformCommentPublicIds, or closed.","oneOf":[{"type":"string","format":"uuid"},{"const":"closed"}]},"contributorPublicId":{"type":"string","format":"uuid","description":"A loaded contributor ID from track details."},"insightPanel":{"type":"string","enum":["pulse","comments","views","playlists","open_latest_playlist","open_music_video","open_album","listening","closed"]},"insightPeriod":{"type":"string","enum":["daily","monthly","yearly"]},"trackRelated":{"description":"Select a details tab, retry its failed load, or open a track ID from the selected rail.","oneOf":[{"type":"string","format":"uuid"},{"enum":["album","artists","comments","retry"]}]},"trackStory":{"description":"A loaded story public ID, closed, retry, or add (preview).","oneOf":[{"type":"string","format":"uuid"},{"enum":["closed","retry","add"]}]},"openPlaylistPublicId":{"type":"string","format":"uuid","description":"Open a playlist from the active track recentPlaylists list."},"reactionTypePublicId":{"type":"string","format":"uuid","description":"Toggle a reaction type from the active track state."},"shareAction":{"type":"string","enum":["copy_link","open_windows_share"],"description":"Copy the active track link or open Windows Share for the user."},"downloadAction":{"type":"string","enum":["download","show_in_folder"],"description":"Download the active track or reveal its completed file in File Explorer."}},"oneOf":[{"required":["albumAction"]},{"required":["repeatMode"]},{"required":["queueStep"]},{"required":["repeatEnabled"]},{"required":["coverOpen"]},{"required":["audience"]},{"required":["waveformComment"]},{"required":["playWaveformStructure"]},{"required":["playLyricLetter"]},{"required":["playLyricLine"]},{"required":["playLyricWord"]},{"required":["selectLyricTranslation"]},{"required":["selectVoiceVariant"]},{"required":["seekPlaybackPosition"]},{"required":["openPlaylistPublicId"]},{"required":["reactionTypePublicId"]},{"required":["shareAction"]},{"required":["downloadAction"]},{"required":["contributorPublicId"]},{"required":["insightPanel"]},{"required":["insightPeriod"]},{"required":["trackStory"]},{"required":["trackRelated"]}],"additionalProperties":false}"""),
        Define("mizon_set_headset_noise_cancellation", "Set headset noise cancellation",
            "Set ANC or select a supported listening mode on the headset selected in the open playback device picker. Requires separate Headset control consent and returns success only after device confirmation.",
            """{"type":"object","properties":{"enabled":{"type":"boolean","description":"Desired active noise cancellation state."},"mode":{"type":"string","enum":["off","noise_cancellation","transparency","adaptive"]}},"oneOf":[{"required":["enabled"]},{"required":["mode"]}],"additionalProperties":false}""",
            openWorld: true),
        Define("mizon_set_headset_spatial_audio", "Set 360 Audio with head tracking",
            "Change head-tracked playback for the supported headset selected in the open playback device picker. Tracking starts from the wearer's current direction. Holding a direction for over seven seconds gradually centers the sound there. Requires separate Spatial audio control consent. State readback requires Track details read consent. Motion samples stay on the device.",
            """{"type":"object","properties":{"enabled":{"type":"boolean","description":"Desired head-tracked playback state."}},"required":["enabled"],"additionalProperties":false}""",
            openWorld: true),
        Define("mizon_get_person_profile", "Artist profile state", "Read the active artist profile, counts and up to the most recently displayed 48 tracks. Requires Artist profile read consent.", EmptySchema, readOnly: true),
        Define("mizon_set_person_following", "Follow or unfollow an artist", "Set the desired follow state on the active artist profile for the signed-in account. Requires Artist profile control consent.",
            """{"type":"object","properties":{"following":{"type":"boolean"}},"required":["following"],"additionalProperties":false}""", openWorld: true),
        Define("mizon_load_person_tracks", "Load more artist tracks", "Load the next track page or retry a failed load on the active artist profile. Requires Artist profile control consent.", EmptySchema, idempotent: false),
        Define("mizon_open_person_track", "Open an artist track", "Open details for a track already loaded on the active artist profile. Requires Artist profile control consent.",
            """{"type":"object","properties":{"musicPublicId":{"type":"string","format":"uuid"}},"required":["musicPublicId"],"additionalProperties":false}""", openWorld: true),
        Define("mizon_get_messenger_state", "Chat and call status", "Read up to 100 peer IDs, online and pinned status, unread counts, the current chat selection, typing and call status. Requires Messenger read access. Excludes names, message content, call IDs and media.", EmptySchema, readOnly: true),
        Define("mizon_set_messenger_chat", "Open or close a chat", "Open a listed chat or close that exact chat if selected. Opening a conversation may mark messages as read. Requires Messenger control. Only Messenger read allows status readback. Cannot send messages or operate calls.",
            """{"type":"object","properties":{"peerId":{"type":"string","format":"uuid","description":"Public peer ID listed by mizon_get_messenger_state."},"open":{"type":"boolean","description":"True to open the listed conversation. False to close that same conversation."}},"required":["peerId","open"],"additionalProperties":false}""", idempotent: false, openWorld: true),
        Define("mizon_get_vpn_state", "VPN page status", "Read the active signed-in VPN page: configuration, connection status, network availability, busy state, globe animation preference and selected country code. Requires independent VPN read consent. Does not navigate, start a tunnel, expose IP addresses or credentials, or query other applications. This implementation has no configured tunnel.", EmptySchema, readOnly: true),
        Define("mizon_set_vpn_particles", "Set VPN page animation", "Set Earth globe animation on the active VPN page. The map stays visible. Requires independent VPN control consent. Windows reduced-motion preference still applies. Does not change network or VPN settings. Success with code=applied_not_saved means the live preference changed but persistence failed; do not claim it will survive restart. Readback requires VPN read consent.",
            """{"type":"object","properties":{"enabled":{"type":"boolean","description":"Desired Earth globe animation preference on the active VPN page. Explicit true or false, not a toggle."}},"required":["enabled"],"additionalProperties":false}"""),
        Define("mizon_open_vpn_settings", "Open Windows VPN settings", "Open only the system Windows VPN settings page through the active signed-in Mizon VPN page. Requires independent VPN control consent. Does not connect, disconnect, edit configuration or accept an arbitrary URI. Never automatically retry an interrupted launch. Readback requires VPN read consent.", EmptySchema, idempotent: false, openWorld: true),
        Define("mizon_get_nearby_devices", "Nearby device discovery", "Read whether local Mizon device discovery is off, starting, searching or unavailable, plus total and per-platform counts and aggregate LAN media transfer totals. Requires separate Nearby devices read consent. Reading never starts discovery and returns no device names, account names, IP addresses or device identifiers.", EmptySchema, readOnly: true),
        Define("mizon_get_presence_state", "Online presence state", "Read the shared header and taskbar indicator for your signed-in Mizon account, including activity on your other connected devices. Returns local window activity, session, SignalR connectivity, online status and server confirmation. Requires separate presence read consent. Reading leaves the connection, published presence and window focus untouched. Only the signed-in account is represented.", EmptySchema, readOnly: true),
        Define("mizon_get_explorer_menu", "Mizon Explorer menu", "Read the current account's cached Explorer submenu, including the key, display title, in-app route and logo identifier. Requires independent Explorer menu consent.", EmptySchema, readOnly: true),
        Define("mizon_get_music_recognition", "Current song recognition", "Read the local song recognition session status and ranked public track IDs. Requires song recognition consent.", EmptySchema, readOnly: true),
        Define("mizon_cancel_music_recognition", "Stop song recognition", "Stop the current local microphone search. Requires song recognition consent. Only the user can start microphone capture.", EmptySchema, idempotent: true),
        Define("mizon_open_explorer_menu_item", "Open Explorer menu item", "Open one currently listed item by key through Mizon's declared navigation. Requires independent Explorer menu consent.",
            """{"type":"object","properties":{"itemKey":{"type":"string","minLength":1,"maxLength":32,"pattern":"^[a-z0-9-]+$"}},"required":["itemKey"],"additionalProperties":false}"""),
        Define("mizon_get_device_sessions", "Signed-in devices", "Read active and online signed-in device counts and the inactivity setting. Requires separate signed-in device read consent. This tool cannot reveal IP addresses, device identities or terminate a session.", EmptySchema, readOnly: true),
        Define("mizon_get_window_state", "Main-window presentation", "Read whether the Mizon main window is available, fullscreen, and currently showing its fullscreen controls. Requires separate window read consent. Does not reveal window coordinates/handles, other windows or page contents, and does not activate the window.", EmptySchema, readOnly: true),
        Define("mizon_set_fullscreen", "Set main-window fullscreen", "Enter or leave fullscreen for the existing Mizon main window through the same operation as its own controls. fullScreen is an explicit desired state, not a toggle. Requires separate window control consent; readback requires window read consent. Does not minimize, close, focus, resize or reposition other windows, and does not change video-only fullscreen or saved theme preferences.",
            """{"type":"object","properties":{"fullScreen":{"type":"boolean"}},"required":["fullScreen"],"additionalProperties":false}"""),
        Define("mizon_get_music_home", "Music home state", "Read the active music home page: bounded cards in each section, source (API or demo), loading/errors, story and featured-player state. Requires independent music home read permission. Does not navigate, fetch extra pages, expose media file paths, or reveal other pages' business data.", EmptySchema, readOnly: true),
        Define("mizon_refresh_music_home", "Refresh music home", "Refresh one declared music home section or all sections using the same loaders as the live page. Requires music home control. Demo sections remain explicitly marked as demo. Only the active signed-in page is available; no automatic navigation. State is returned only with music home read permission.", MusicHomeRefreshSchema, idempotent: false, openWorld: true),
        Define("mizon_music_home_action", "Operate music home", "Perform one allowlisted action on the active music home page and its visible items. Requires music home control; like and follow additionally require music home submit permission. Normal playback may record activity; opening a story automatically records its view through the same UI flow. Like/follow require enabled=true/false (never a toggle); do not retry after interruption. Following a featured artist persists the change on the server. In spotlight, pass a listed track ID to open or play that track. request_download waits for the app's native file picker and requires user interaction; it cannot select a path. Read current state/actions first; unavailable/demo actions may report unavailable. This does not control arbitrary tracks, other pages or backend operations. State is returned only with music home read permission.", MusicHomeActionSchema, idempotent: false, openWorld: true),
        Define("mizon_get_taskbar_pin_state", "Taskbar pin state", "Refresh whether Mizon is pinned to Windows taskbar, support, policy, busy and request availability. Requires separate taskbar read permission. Does not reveal other pinned apps or change pinning.", EmptySchema, readOnly: true),
        Define("mizon_request_taskbar_pin", "Request pin to taskbar", "Request the native Windows confirmation to pin Mizon to the taskbar, only at the user's request with Mizon in the foreground. Requires separate taskbar control permission. The user must confirm Windows' dialog; this tool cannot approve it, unpin apps or bypass Windows policy. Never automatically retry a cancelled/interrupted request. State is returned only with taskbar read permission.", EmptySchema, idempotent: false, openWorld: true),
        Define("mizon_get_connection", "Connection permission", "Read only this MCP connection's approval status and granted permissions. Available before approval. It cannot approve a connection.", EmptySchema, readOnly: true),
        Define("mizon_get_auth_state", "Authentication page state", "Read the current Mizon authentication page, busy/validation state, non-secret fields and page-local controller navigation, focus, keyboard, help and optional feedback state. Passwords and session tokens are never returned. Requires authentication read permission in Mizon.", EmptySchema, readOnly: true),
        Define("mizon_auth_gamepad_action", "Navigate authentication controls", "Move focus, open/close controller keyboard and help, or explicitly enable/disable optional controller feedback on the active Welcome, Login or Registration page using its controller navigation flow. Requires authentication control permission; state readback requires authentication read. Feedback changes only this page session's opt-in setting; it does not start vibration or accept raw motor values. Actions never activate buttons, enter text, submit a form, retry Welcome, inject OS input or control another page. Use mizon_submit_auth_form with separate submit permission for authentication. Focus movement is relative: never automatically retry an interrupted action.",
            """{"type":"object","properties":{"action":{"type":"string","enum":["next","previous","up","down","left","right","openKeyboard","closeKeyboard","showHelp","hideHelp","enableFeedback","disableFeedback"],"description":"One bounded action on the currently active authentication page. Directions move focus within this page or its on-screen keyboard. Feedback actions set an explicit preference, never toggle or start vibration. No accept, menu, submit or arbitrary key action is supported."}},"required":["action"],"additionalProperties":false}""", idempotent: false),
        Define("mizon_open_auth_page", "Open authentication page", "Open the login, registration or welcome page. This may launch Mizon when it is closed; the user must still approve this connection in the app. Requires control permission.",
            """{"type":"object","properties":{"page":{"type":"string","enum":["login","register","welcome"]}},"required":["page"],"additionalProperties":false}"""),
        Define("mizon_set_auth_form", "Fill authentication form", "Set supplied fields on the visible login or registration form. Unspecified fields remain unchanged; an empty string clears a field. Credentials are write-only. This does not submit the form. Requires control permission.",
            """{"type":"object","properties":{"page":{"type":"string","enum":["login","register"]},"form":{"type":"object","properties":{"identifier":{"type":"string","maxLength":128},"password":{"type":"string","maxLength":128},"firstName":{"type":"string","maxLength":60},"lastName":{"type":"string","maxLength":60},"username":{"type":"string","maxLength":32},"email":{"type":"string","maxLength":128},"confirmPassword":{"type":"string","maxLength":128}},"minProperties":1,"additionalProperties":false}},"required":["page","form"],"additionalProperties":false}""", destructive: true),
        Define("mizon_submit_auth_form", "Submit authentication form", "Submit the current login or registration form through Mizon's existing validation and API logic. Registration creates an account. Requires submit permission and the user's request; never automatically retry an interrupted submission.",
            """{"type":"object","properties":{"page":{"type":"string","enum":["login","register"]}},"required":["page"],"additionalProperties":false}""", idempotent: false, openWorld: true),
        Define("mizon_clear_auth_form", "Clear authentication form", "Clear the login or registration form, including passwords. Requires control permission.",
            """{"type":"object","properties":{"page":{"type":"string","enum":["login","register"]}},"required":["page"],"additionalProperties":false}""", destructive: true),
        Define("mizon_retry_welcome", "Retry welcome initialization", "Retry the welcome page's existing initialization after a failure. The application may navigate onward when ready. Requires control permission.", EmptySchema, idempotent: false, openWorld: true),
        Define("mizon_set_app_language", "Change Mizon language", "Select Persian or English for the live application. Uses the same preference as Mizon's language picker. Requires control permission.",
            """{"type":"object","properties":{"language":{"type":"string","enum":["fa-IR","en-US"]}},"required":["language"],"additionalProperties":false}"""),
        Define("mizon_get_appearance", "Appearance state", "Read chosen and effective theme, window material, support, persistence and fallback status. Requires the separate appearance read permission; authentication permission does not authorize this tool.", EmptySchema, readOnly: true),
        Define("mizon_set_appearance", "Change appearance", "Apply and save the chosen theme and/or main-window material through Mizon Settings. Omitted preferences stay unchanged. Requires separate appearance control permission; state is returned only with appearance read permission. System accessibility and material support may require a solid fallback. Does not navigate or change other settings.",
            """{"type":"object","properties":{"theme":{"type":"string","enum":["system","light","dark"]},"backdrop":{"type":"string","enum":["acrylic","acrylicBase","acrylicThin","mica","micaAlt"]}},"minProperties":1,"additionalProperties":false}"""),
        Define("mizon_get_navigation", "Current destination", "Read the current canonical destination, pending deep link and back-navigation availability. Requires separate navigation read permission; authentication and appearance grants do not authorize this tool. Does not read page contents.", EmptySchema, readOnly: true),
        Define("mizon_open_destination", "Open Mizon destination", "Open one declared app destination through the same route handler as deep links. Requires navigation control permission. A signed-out content request returns requires_sign_in and is never queued for a later login. music-details, music-video, playlist, client, person and story require publicId; music-comment requires publicId (music) and commentPublicId; search requires searchQuery; settings optionally accepts settingsSection. This tool does not submit forms, start playback/downloads or edit settings. Navigation state and the typed invocation receipt (including opened/completed stage) are returned only with navigation read permission.",
            """{"type":"object","properties":{"destination":{"type":"string","enum":["login","register","home","music","movies","chat","vpn","playlists","playlist","music-details","music-video","music-comment","client","person","story","activities","settings","search"]},"publicId":{"type":"string","format":"uuid"},"commentPublicId":{"type":"string","format":"uuid"},"searchQuery":{"type":"string","minLength":1,"maxLength":120},"settingsSection":{"type":"string","enum":["account","security","language","appearance","notifications","storage","updates","platforms","ai-connections"]}},"required":["destination"],"additionalProperties":false}""", openWorld: true)
    ];

    public ValueTask<ListToolsResult> ListAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
    {
        // MCP clients can discover tools without using them, including discovery
        // in short-lived workers. This must not create an app consent session.
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new ListToolsResult { Tools = Catalog });
    }

    public async ValueTask<CallToolResult> CallAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
    {
        try
        {
            var request = ParseRequest(context.Params);
            var response = await bridge.SendAsync(request, context.Server.ClientInfo,
                context.Params.Name == "mizon_open_auth_page", cancellationToken);
            return Result(response);
        }
        catch (ArgumentException)
        {
            // Do not echo invalid argument values: they may contain credentials.
            return Result(new McpResponse
            {
                Success = false,
                Code = "invalid_arguments",
                Message = "Arguments do not match this tool's schema. Use only the listed fields and values."
            });
        }
    }

    private static McpRequest ParseRequest(CallToolRequestParams call)
    {
        var args = call.Arguments;
        switch (call.Name)
        {
            case "mizon_get_music_discussion":
                CheckKeys(args);
                return new() { Operation = "get_music_discussion" };
            case "mizon_manage_music_discussion":
                return ParseDiscussion(args);
            case "mizon_get_music_details":
                CheckKeys(args);
                return new() { Operation = "get_music_details" };
            case "mizon_set_music_details":
                CheckKeys(args, "albumAction", "repeatMode", "queueStep", "repeatEnabled", "coverOpen", "audience", "waveformComment", "playWaveformStructure", "playLyricLine", "playLyricLetter", "playLyricWord", "seekPlaybackPosition", "selectVoiceVariant", "openPlaylistPublicId", "reactionTypePublicId", "shareAction", "downloadAction", "contributorPublicId", "insightPanel", "insightPeriod", "trackStory", "trackRelated");
                if (args is null || args.Count != 1) throw new ArgumentException();
                if (args.TryGetValue("playLyricLine", out var lyricRow))
                {
                    if (lyricRow.ValueKind != JsonValueKind.Object || lyricRow.EnumerateObject().Count() != 2 ||
                        !lyricRow.TryGetProperty("musicPublicId", out var music) || music.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(music.GetString(), "D", out var track) || track == Guid.Empty ||
                        !lyricRow.TryGetProperty("lineOrder", out var order) || order.ValueKind != JsonValueKind.Number ||
                        !order.TryGetInt32(out var index) || index < 0)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { PlayLyricLine = new(track, index) } };
                }
                if (args.TryGetValue("albumAction", out var albumAction))
                {
                    if (albumAction.ValueKind != JsonValueKind.String || albumAction.GetString() is not { } selection ||
                        (selection is not ("next" or "previous" or "retry") && !Guid.TryParseExact(selection, "D", out _)))
                        throw new ArgumentException("Specify a page action or media ID from the active album.");
                    return new() { Operation = "set_music_details", MusicDetails = new() { AlbumAction = selection } };
                }
                if (args.TryGetValue("repeatMode", out var repeatMode))
                {
                    if (repeatMode.ValueKind != JsonValueKind.String || repeatMode.GetString() is not ("off" or "one" or "all"))
                        throw new ArgumentException("Specify off, one or all for repeat mode.");
                    return new() { Operation = "set_music_details", MusicDetails = new() { RepeatMode = repeatMode.GetString() } };
                }
                if (args.TryGetValue("queueStep", out var step))
                {
                    if (args.Count != 1 || step.ValueKind != JsonValueKind.String ||
                        step.GetString() is not ("previous" or "next"))
                        throw new ArgumentException("Specify one playlist direction.");
                    return new() { Operation = "set_music_details", MusicDetails = new() { QueueStep = step.GetString() } };
                }
                if (args.TryGetValue("selectLyricTranslation", out var translation))
                {
                    if (translation.ValueKind != JsonValueKind.Object || translation.EnumerateObject().Count() != 2 ||
                        !translation.TryGetProperty("musicPublicId", out var trackId) || trackId.ValueKind != JsonValueKind.String ||
                        !trackId.TryGetGuid(out var track) || track == Guid.Empty ||
                        !translation.TryGetProperty("lyricPublicId", out var variantId))
                        throw new ArgumentException("Specify the active track and its lyric translation.");
                    Guid? variant = null;
                    if (variantId.ValueKind != JsonValueKind.Null)
                    {
                        if (variantId.ValueKind != JsonValueKind.String || !variantId.TryGetGuid(out var parsed) || parsed == Guid.Empty)
                            throw new ArgumentException("Specify a loaded lyric translation or null.");
                        variant = parsed;
                    }
                    return new() { Operation = "set_music_details", MusicDetails = new() { SelectLyricTranslation = new(track, variant) } };
                }
                if (args.TryGetValue("selectVoiceVariant", out var voice))
                {
                    if (voice.ValueKind != JsonValueKind.Object || voice.EnumerateObject().Count() != 2 ||
                        !voice.TryGetProperty("musicPublicId", out var trackId) || trackId.ValueKind != JsonValueKind.String ||
                        !trackId.TryGetGuid(out var track) || track == Guid.Empty ||
                        !voice.TryGetProperty("variantPublicId", out var variantId))
                        throw new ArgumentException("Specify the active track and its voice variant.");
                    Guid? variant = null;
                    if (variantId.ValueKind != JsonValueKind.Null)
                    {
                        if (variantId.ValueKind != JsonValueKind.String || !variantId.TryGetGuid(out var parsed) || parsed == Guid.Empty)
                            throw new ArgumentException("Specify a loaded voice variant or null.");
                        variant = parsed;
                    }
                    return new() { Operation = "set_music_details", MusicDetails = new() { SelectVoiceVariant = new(track, variant) } };
                }
                if (args.TryGetValue("seekPlaybackPosition", out var seek))
                {
                    if (seek.ValueKind != JsonValueKind.Object || seek.EnumerateObject().Count() != 2 ||
                        !seek.TryGetProperty("musicPublicId", out var music) || music.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(music.GetString(), "D", out var track) || track == Guid.Empty ||
                        !seek.TryGetProperty("positionInMilliseconds", out var position) || position.ValueKind != JsonValueKind.Number ||
                        !position.TryGetInt32(out var milliseconds) || milliseconds < 0)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { SeekPlaybackPosition = new(track, milliseconds) } };
                }
                var seekWord = args.TryGetValue("playLyricWord", out var lyric);
                if (seekWord || args.TryGetValue("playLyricLetter", out lyric))
                {
                    if (lyric.ValueKind != JsonValueKind.Object || lyric.EnumerateObject().Count() != 3 ||
                        !lyric.TryGetProperty("musicPublicId", out var music) || music.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(music.GetString(), "D", out var track) || track == Guid.Empty ||
                        !lyric.TryGetProperty("lineOrder", out var order) || order.ValueKind != JsonValueKind.Number ||
                        !order.TryGetInt32(out var line) || line < 0 ||
                        !lyric.TryGetProperty(seekWord ? "wordIndex" : "letterIndex", out var index) || index.ValueKind != JsonValueKind.Number ||
                        !index.TryGetInt32(out var selectedIndex) || selectedIndex < 0)
                        throw new ArgumentException();
                    return new()
                    {
                        Operation = "set_music_details",
                        MusicDetails = seekWord ? new() { PlayLyricWord = new(track, line, selectedIndex) }
                            : new() { PlayLyricLetter = new(track, line, selectedIndex) }
                    };
                }
                if (args.TryGetValue("playWaveformStructure", out var segment))
                {
                    if (segment.ValueKind != JsonValueKind.Object || segment.EnumerateObject().Count() != 2 ||
                        !segment.TryGetProperty("musicPublicId", out var music) || music.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(music.GetString(), "D", out var track) || track == Guid.Empty ||
                        !segment.TryGetProperty("startTimeInMilliseconds", out var offset) || offset.ValueKind != JsonValueKind.Number ||
                        !offset.TryGetInt32(out var start) || start < 0)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { PlayWaveformStructure = new(track, start) } };
                }
                if (args.TryGetValue("trackRelated", out var related))
                {
                    if (related.ValueKind != JsonValueKind.String || !McpMusicDetailsRequest.IsTrackRelatedAction(related.GetString()))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { TrackRelated = related.GetString() } };
                }
                if (args.TryGetValue("trackStory", out var story))
                {
                    if (story.ValueKind != JsonValueKind.String || !McpMusicDetailsRequest.IsTrackStoryAction(story.GetString()))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { TrackStory = story.GetString() } };
                }
                if (args.TryGetValue("insightPanel", out var panel))
                {
                    if (panel.ValueKind != JsonValueKind.String || panel.GetString() is not ("pulse" or "comments" or "views" or "playlists" or "open_latest_playlist" or "open_music_video" or "open_album" or "listening" or "closed"))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { InsightPanel = panel.GetString() } };
                }
                if (args.TryGetValue("insightPeriod", out var period))
                {
                    if (period.ValueKind != JsonValueKind.String || period.GetString() is not ("daily" or "monthly" or "yearly"))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { InsightPeriod = period.GetString() } };
                }
                if (args.TryGetValue("contributorPublicId", out var contributor))
                {
                    if (contributor.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(contributor.GetString(), "D", out var id) || id == Guid.Empty)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { ContributorPublicId = id } };
                }
                if (args.TryGetValue("openPlaylistPublicId", out var playlist))
                {
                    if (playlist.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(playlist.GetString(), "D", out var id) || id == Guid.Empty)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { OpenPlaylistPublicId = id } };
                }
                if (args.TryGetValue("reactionTypePublicId", out var reaction))
                {
                    if (reaction.ValueKind != JsonValueKind.String ||
                        !Guid.TryParseExact(reaction.GetString(), "D", out var id) || id == Guid.Empty)
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { ReactionTypePublicId = id } };
                }
                if (args.TryGetValue("shareAction", out var share))
                {
                    if (share.ValueKind != JsonValueKind.String || share.GetString() is not ("copy_link" or "open_windows_share"))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { ShareAction = share.GetString() } };
                }
                if (args.TryGetValue("downloadAction", out var download))
                {
                    if (download.ValueKind != JsonValueKind.String || download.GetString() is not ("download" or "show_in_folder"))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { DownloadAction = download.GetString() } };
                }
                if (args.TryGetValue("audience", out var audience))
                {
                    if (audience.ValueKind != JsonValueKind.String || audience.GetString() is not ("live" or "views" or "closed"))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { Audience = audience.GetString() } };
                }
                if (args.TryGetValue("waveformComment", out var waveformComment))
                {
                    if (waveformComment.ValueKind != JsonValueKind.String) throw new ArgumentException();
                    var marker = waveformComment.GetString();
                    if (marker != "closed" && (!Guid.TryParseExact(marker, "D", out var id) || id == Guid.Empty))
                        throw new ArgumentException();
                    return new() { Operation = "set_music_details", MusicDetails = new() { WaveformComment = marker } };
                }
                var setRepeat = args.TryGetValue("repeatEnabled", out var detailValue);
                if (!setRepeat && !args.TryGetValue("coverOpen", out detailValue)) throw new ArgumentException();
                if (detailValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException();
                return new()
                {
                    Operation = "set_music_details", MusicDetails = setRepeat
                        ? new() { RepeatEnabled = detailValue.GetBoolean() }
                        : new() { CoverOpen = detailValue.GetBoolean() }
                };
            case "mizon_set_headset_noise_cancellation":
                CheckKeys(args, "enabled", "mode");
                if (args is null || args.Count != 1) throw new ArgumentException();
                if (args.TryGetValue("mode", out var mode))
                {
                    if (mode.ValueKind != JsonValueKind.String || mode.GetString() is not ("off" or "noise_cancellation" or "transparency" or "adaptive"))
                        throw new ArgumentException();
                    return new() { Operation = "set_headset_noise_cancellation", MusicDetails = new() { ListeningMode = mode.GetString() } };
                }
                if (!args.TryGetValue("enabled", out var ancEnabled)
                    || ancEnabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException();
                return new() { Operation = "set_headset_noise_cancellation", MusicDetails = new() { NoiseCancellation = ancEnabled.GetBoolean() } };
            case "mizon_set_headset_spatial_audio":
                CheckKeys(args, "enabled");
                if (args is null || !args.TryGetValue("enabled", out var spatialEnabled)
                    || spatialEnabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException();
                return new() { Operation = "set_headset_spatial_audio", MusicDetails = new() { SpatialAudio = spatialEnabled.GetBoolean() } };
            case "mizon_get_person_profile":
                CheckKeys(args);
                return new() { Operation = "get_person_profile" };
            case "mizon_set_person_following":
                CheckKeys(args, "following");
                if (args is null || !args.TryGetValue("following", out var following)
                    || following.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException();
                return new() { Operation = "set_person_following", PersonProfile = new() { Following = following.GetBoolean() } };
            case "mizon_load_person_tracks":
                CheckKeys(args);
                return new() { Operation = "load_person_tracks" };
            case "mizon_open_person_track":
                CheckKeys(args, "musicPublicId");
                if (args is null) throw new ArgumentException();
                return new() { Operation = "open_person_track", PersonProfile = new() { MusicPublicId = Identifier(args, "musicPublicId") } };
            case "mizon_get_messenger_state":
                CheckKeys(args);
                return new() { Operation = "get_messenger_state" };
            case "mizon_set_messenger_chat":
                CheckKeys(args, "peerId", "open");
                if (args is null || !args.TryGetValue("open", out var chatOpen) ||
                    chatOpen.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException();
                return new() { Operation = "set_messenger_chat", Messenger = new(Identifier(args, "peerId"), chatOpen.GetBoolean()) };
            case "mizon_get_vpn_state":
                CheckKeys(args);
                return new() { Operation = "get_vpn_state" };
            case "mizon_open_vpn_settings":
                CheckKeys(args);
                return new() { Operation = "open_vpn_settings" };
            case "mizon_set_vpn_particles":
                CheckKeys(args, "enabled");
                if (args is null || !args.TryGetValue("enabled", out var particlesEnabled)
                    || particlesEnabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException();
                return new() { Operation = "set_vpn_particles", Vpn = new() { Enabled = particlesEnabled.GetBoolean() } };
            case "mizon_get_window_state":
                CheckKeys(args);
                return new() { Operation = "get_window_state" };
            case "mizon_set_fullscreen":
                CheckKeys(args, "fullScreen");
                if (args is null || !args.TryGetValue("fullScreen", out var fullScreen)
                    || fullScreen.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException();
                return new() { Operation = "set_fullscreen", FullScreen = fullScreen.GetBoolean() };
            case "mizon_get_nearby_devices":
                CheckKeys(args);
                return new() { Operation = "get_nearby_devices" };
            case "mizon_get_explorer_menu":
                CheckKeys(args);
                return new() { Operation = "get_explorer_menu" };
            case "mizon_get_music_recognition":
            case "mizon_cancel_music_recognition":
                CheckKeys(args);
                return new() { Operation = call.Name == "mizon_get_music_recognition" ? "get_music_recognition" : "cancel_music_recognition" };
            case "mizon_open_explorer_menu_item":
                CheckKeys(args, "itemKey");
                if (args is null || !args.TryGetValue("itemKey", out var itemKey)
                    || itemKey.ValueKind != JsonValueKind.String
                    || itemKey.GetString() is not { Length: > 0 and <= 32 } key
                    || !key.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) throw new ArgumentException();
                return new() { Operation = "open_explorer_menu_item", ExplorerMenuItemKey = key };
            case "mizon_get_device_sessions":
                CheckKeys(args);
                return new() { Operation = "get_device_sessions" };
            case "mizon_get_presence_state":
                CheckKeys(args);
                return new() { Operation = "get_presence_state" };
            case "mizon_get_music_home":
                CheckKeys(args);
                return new() { Operation = "get_music_home" };
            case "mizon_refresh_music_home":
            case "mizon_music_home_action":
                return ParseMusicHome(call.Name, args);
            case "mizon_get_taskbar_pin_state":
                CheckKeys(args);
                return new() { Operation = "get_taskbar_pin_state" };
            case "mizon_request_taskbar_pin":
                CheckKeys(args);
                return new() { Operation = "request_taskbar_pin" };
            case "mizon_get_connection":
                CheckKeys(args);
                return new() { Operation = "connection_status" };
            case "mizon_get_auth_state":
                CheckKeys(args);
                return new() { Operation = "get_state" };
            case "mizon_auth_gamepad_action":
                CheckKeys(args, "action");
                var gamepadAction = RequiredString(args, "action", 15) switch
                {
                    "next" => McpAuthGamepadAction.Next,
                    "previous" => McpAuthGamepadAction.Previous,
                    "up" => McpAuthGamepadAction.Up,
                    "down" => McpAuthGamepadAction.Down,
                    "left" => McpAuthGamepadAction.Left,
                    "right" => McpAuthGamepadAction.Right,
                    "openKeyboard" => McpAuthGamepadAction.OpenKeyboard,
                    "closeKeyboard" => McpAuthGamepadAction.CloseKeyboard,
                    "showHelp" => McpAuthGamepadAction.ShowHelp,
                    "hideHelp" => McpAuthGamepadAction.HideHelp,
                    "enableFeedback" => McpAuthGamepadAction.EnableFeedback,
                    "disableFeedback" => McpAuthGamepadAction.DisableFeedback,
                    _ => throw new ArgumentException()
                };
                return new() { Operation = "auth_gamepad_action", GamepadAction = gamepadAction };
            case "mizon_get_appearance":
                CheckKeys(args);
                return new() { Operation = "get_appearance" };
            case "mizon_get_navigation":
                CheckKeys(args);
                return new() { Operation = "get_navigation" };
            case "mizon_open_destination":
                return ParseNavigation(args);
            case "mizon_set_appearance":
                CheckKeys(args, "theme", "backdrop");
                if (args is null || args.Count == 0) throw new ArgumentException();
                McpAppearanceTheme? theme = args.ContainsKey("theme") ? RequiredString(args, "theme", 6) switch
                {
                    "system" => McpAppearanceTheme.System, "light" => McpAppearanceTheme.Light,
                    "dark" => McpAppearanceTheme.Dark, _ => throw new ArgumentException()
                } : null;
                McpAppearanceBackdrop? backdrop = args.ContainsKey("backdrop") ? RequiredString(args, "backdrop", 11) switch
                {
                    "acrylic" => McpAppearanceBackdrop.Acrylic, "acrylicBase" => McpAppearanceBackdrop.AcrylicBase,
                    "acrylicThin" => McpAppearanceBackdrop.AcrylicThin, "mica" => McpAppearanceBackdrop.Mica,
                    "micaAlt" => McpAppearanceBackdrop.MicaAlt, _ => throw new ArgumentException()
                } : null;
                return new() { Operation = "set_appearance", Appearance = new() { Theme = theme, Backdrop = backdrop } };
            case "mizon_retry_welcome":
                CheckKeys(args);
                return new() { Operation = "retry_welcome" };
            case "mizon_open_auth_page":
                CheckKeys(args, "page");
                return new() { Operation = "open_page", Page = Page(args, allowWelcome: true) };
            case "mizon_submit_auth_form":
                CheckKeys(args, "page");
                return new() { Operation = "submit", Page = Page(args) };
            case "mizon_clear_auth_form":
                CheckKeys(args, "page");
                return new() { Operation = "clear_form", Page = Page(args) };
            case "mizon_set_app_language":
                CheckKeys(args, "language");
                var language = RequiredString(args, "language", 5);
                if (language is not ("fa-IR" or "en-US")) throw new ArgumentException();
                return new() { Operation = "set_language", Language = language };
            case "mizon_set_auth_form":
                CheckKeys(args, "page", "form");
                var page = Page(args);
                if (args is null || !args.TryGetValue("form", out var form) || form.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException();
                var count = 0;
                foreach (var property in form.EnumerateObject())
                {
                    count++;
                    if (property.Name is not ("identifier" or "password" or "firstName" or "lastName" or "username" or "email" or "confirmPassword"))
                        throw new ArgumentException();
                    if (property.Value.ValueKind != JsonValueKind.String) throw new ArgumentException();
                }
                if (count == 0) throw new ArgumentException();
                return new()
                {
                    Operation = "set_form", Page = page,
                    Form = new()
                    {
                        Identifier = OptionalString(form, "identifier", 128),
                        Password = OptionalString(form, "password", 128),
                        FirstName = OptionalString(form, "firstName", 60),
                        LastName = OptionalString(form, "lastName", 60),
                        Username = OptionalString(form, "username", 32),
                        Email = OptionalString(form, "email", 128),
                        ConfirmPassword = OptionalString(form, "confirmPassword", 128)
                    }
                };
            default:
                throw new ArgumentException();
        }
    }

    private static McpRequest ParseNavigation(IDictionary<string, JsonElement>? args)
    {
        CheckKeys(args, "destination", "publicId", "commentPublicId", "searchQuery", "settingsSection");
        var destination = RequiredString(args, "destination", 20);
        if (destination is not ("login" or "register" or "home" or "music" or "movies" or "chat" or "vpn"
            or "playlists" or "playlist" or "music-details" or "music-video" or "music-comment" or "client" or "person" or "story" or "activities" or "settings" or "search"))
            throw new ArgumentException();
        var needsId = destination is "playlist" or "music-details" or "music-video" or "music-comment" or "client" or "person" or "story";
        if (args!.ContainsKey("publicId") != needsId || args.ContainsKey("commentPublicId") != (destination == "music-comment")
            || args.ContainsKey("searchQuery") != (destination == "search")
            || args.ContainsKey("settingsSection") && destination != "settings") throw new ArgumentException();
        Guid? publicId = needsId ? Identifier(args, "publicId") : null;
        Guid? comment = destination == "music-comment" ? Identifier(args, "commentPublicId") : null;
        var query = destination == "search" ? RequiredString(args, "searchQuery", 120).Trim() : null;
        if (query is not null && (query.Length == 0 || query.Any(char.IsControl))) throw new ArgumentException();
        var section = args.ContainsKey("settingsSection") ? RequiredString(args, "settingsSection", 20) : null;
        if (section is not null and not ("account" or "security" or "language" or "appearance" or "notifications"
            or "storage" or "updates" or "platforms" or "ai-connections")) throw new ArgumentException();
        return new() { Operation = "open_destination", Navigation = new()
        {
            Destination = destination, PublicId = publicId, CommentPublicId = comment,
            SearchQuery = query, SettingsSection = section
        } };
    }

    private static McpRequest ParseDiscussion(IDictionary<string, JsonElement>? args)
    {
        CheckKeys(args, "discussionAction", "discussionCommentId", "sort", "vote", "text", "timestampMilliseconds", "tags", "tagType", "query");
        if (args is null) throw new ArgumentException();
        McpDiscussionTag[]? tags = null;
        if (args.TryGetValue("tags", out var entries))
        {
            if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() > 8) throw new ArgumentException();
            tags = entries.EnumerateArray().Select(entry =>
            {
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 2 ||
                    OptionalString(entry, "type", 16) is not { } type ||
                    OptionalString(entry, "publicId", 36) is not { } id ||
                    !Guid.TryParseExact(id, "D", out var tagId) || tagId == Guid.Empty)
                    throw new ArgumentException();
                return new McpDiscussionTag(type, tagId);
            }).ToArray();
        }
        var input = new McpMusicDiscussionRequest
        {
            Action = RequiredString(args, "discussionAction", 20),
            CommentPublicId = args.ContainsKey("discussionCommentId") ? Identifier(args, "discussionCommentId") : null,
            Sort = Optional("sort", 10), Text = Optional("text", 2000), Tags = tags,
            Vote = Number("vote"), TimestampMilliseconds = Number("timestampMilliseconds"),
            TagType = Optional("tagType", 16), Query = Optional("query", 80)
        };
        if (!input.IsValid()) throw new ArgumentException();
        return new() { Operation = "manage_music_discussion", MusicDiscussion = input };

        string? Optional(string key, int length) => args.ContainsKey(key) ? RequiredString(args, key, length) : null;
        int? Number(string key) => !args.TryGetValue(key, out var value) ? null :
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : throw new ArgumentException();
    }

    private static Guid Identifier(IDictionary<string, JsonElement> args, string key) =>
        Guid.TryParseExact(RequiredString(args, key, 36), "D", out var value) && value != Guid.Empty
            ? value : throw new ArgumentException();

    private static string Page(IDictionary<string, JsonElement>? args, bool allowWelcome = false)
    {
        var page = RequiredString(args, "page", 8);
        if (page is "login" or "register" || allowWelcome && page == "welcome") return page;
        throw new ArgumentException();
    }

    private static string RequiredString(IDictionary<string, JsonElement>? args, string key, int maxLength)
    {
        if (args is null || !args.TryGetValue(key, out var value) || value.ValueKind != JsonValueKind.String)
            throw new ArgumentException();
        var text = value.GetString();
        if (string.IsNullOrEmpty(text) || text.Length > maxLength) throw new ArgumentException();
        return text;
    }

    private static string? OptionalString(JsonElement form, string key, int maxLength)
    {
        if (!form.TryGetProperty(key, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ArgumentException();
        var text = value.GetString();
        if (text is null || text.Length > maxLength) throw new ArgumentException();
        return text;
    }

    private static void CheckKeys(IDictionary<string, JsonElement>? args, params string[] allowed)
    {
        if (args is null) return;
        foreach (var key in args.Keys)
            if (!allowed.Contains(key, StringComparer.Ordinal)) throw new ArgumentException();
    }

    private static Tool Define(string name, string title, string description, string schema,
        bool readOnly = false, bool idempotent = true, bool openWorld = false, bool destructive = false)
    {
        return new Tool
        {
            Name = name, Title = title, Description = description,
            InputSchema = MizonAuthSchemas.Input(schema),
            OutputSchema = MizonAuthSchemas.Output,
            Annotations = new()
            {
                ReadOnlyHint = readOnly, DestructiveHint = destructive,
                IdempotentHint = idempotent, OpenWorldHint = openWorld
            }
        };
    }

    private static CallToolResult Result(McpResponse response)
    {
        var json = JsonSerializer.SerializeToElement(response, McpJsonContext.Default.McpResponse);
        return new CallToolResult
        {
            IsError = !response.Success,
            StructuredContent = json,
            Content = [new TextContentBlock { Text = json.GetRawText() }]
        };
    }
}
