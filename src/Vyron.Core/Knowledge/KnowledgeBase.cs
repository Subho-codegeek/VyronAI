using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Core.Knowledge;

/// <summary>
/// Curated, deterministic knowledge about common Windows applications. Matching by file name alone is
/// never treated as verified: the Authenticode signer must also match one of the publisher hints.
/// </summary>
public sealed class KnowledgeBase : IKnowledgeBase
{
    private readonly Dictionary<string, List<KnownApplication>> _byExecutable;
    private readonly List<(string Prefix, KnownApplication App)> _byPrefix = [];
    private readonly Dictionary<string, KnownApplication> _byId;

    public KnowledgeBase() : this(DefaultApplications) { }

    public KnowledgeBase(IReadOnlyList<KnownApplication> applications)
    {
        Applications = applications;
        _byExecutable = new(StringComparer.OrdinalIgnoreCase);
        _byId = new(StringComparer.OrdinalIgnoreCase);
        foreach (var app in applications)
        {
            _byId[app.Id] = app;
            foreach (var exe in app.ExecutableNames)
            {
                // A trailing '*' marks a prefix, for executables that embed a version in their name.
                if (exe.EndsWith('*'))
                {
                    _byPrefix.Add((exe[..^1], app));
                    continue;
                }
                if (!_byExecutable.TryGetValue(exe, out var list))
                {
                    _byExecutable[exe] = list = [];
                }
                list.Add(app);
            }
        }
    }

    public IReadOnlyList<KnownApplication> Applications { get; }

    public KnownApplication? FindById(string id) => _byId.GetValueOrDefault(id);

    public KnownApplication? Find(string processName, string? publisher, out bool verified)
    {
        verified = false;
        if (!_byExecutable.TryGetValue(processName, out var candidates))
        {
            candidates = _byPrefix
                .Where(p => processName.StartsWith(p.Prefix, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.App)
                .ToList();
            if (candidates.Count == 0)
            {
                return null;
            }
        }

        if (!string.IsNullOrWhiteSpace(publisher))
        {
            foreach (var app in candidates)
            {
                if (app.PublisherHints.Any(h => publisher.Contains(h, StringComparison.OrdinalIgnoreCase)))
                {
                    verified = true;
                    return app;
                }
            }
        }

        return candidates[0];
    }

    private static KnownApplication Launcher(string id, string name, string publisher, params string[] exes) => new(
        id, name, ApplicationKind.GameLauncher,
        $"{name} game launcher and store client",
        exes, [publisher],
        ProcessClassification.SafeToReview, RiskLevel.Low,
        $"{name} is running in the background with no open window. Closing it is safe when you are not playing or downloading games; it can be reopened at any time.",
        ProtectWhenActive: false, AllowAutomation: true);

    private static KnownApplication Updater(string id, string name, string publisher, params string[] exes) => new(
        id, name, ApplicationKind.Updater,
        $"Background updater for {name}",
        exes, [publisher],
        ProcessClassification.SafeToReview, RiskLevel.Low,
        "Application updaters periodically check for updates. When idle, closing it only delays the next update check.",
        ProtectWhenActive: false, AllowAutomation: true);

    private static KnownApplication Sync(string id, string name, string publisher, params string[] exes) => new(
        id, name, ApplicationKind.CloudSync,
        $"{name} file synchronization client",
        exes, [publisher],
        ProcessClassification.RequiresAttention, RiskLevel.Medium,
        $"Closing {name} pauses file synchronization until it is restarted. Keep it running if you rely on up-to-date cloud files.",
        ProtectWhenActive: true);

    private static KnownApplication Comms(string id, string name, string publisher, params string[] exes) => new(
        id, name, ApplicationKind.Communication,
        $"{name} communication client",
        exes, [publisher],
        ProcessClassification.RequiresAttention, RiskLevel.Medium,
        $"{name} runs in the background to deliver messages, calls and notifications. Closing it means you may miss them until it is reopened.");

    private static KnownApplication Hardware(string id, string name, string publisher, string purpose, params string[] exes) => new(
        id, name, ApplicationKind.HardwareUtility,
        purpose,
        exes, [publisher],
        ProcessClassification.RequiresAttention, RiskLevel.Medium,
        "Hardware utilities provide device features such as hotkeys, audio enhancements or lighting control. Closing it may disable those features until the next sign-in.");

    private static KnownApplication Background(string id, string name, string publisher, string purpose, string advice, bool automation, params string[] exes) => new(
        id, name, ApplicationKind.BackgroundApplication,
        purpose,
        exes, [publisher],
        ProcessClassification.SafeToReview, RiskLevel.Low,
        advice,
        AllowAutomation: automation);

    private static KnownApplication SecurityApp(string id, string name, string publisher, string purpose, params string[] exes) => new(
        id, name, ApplicationKind.Security,
        purpose,
        exes, [publisher],
        ProcessClassification.Protected, RiskLevel.Critical,
        "Security and network-protection software must keep running to protect this device.",
        ProtectWhenActive: true);

    private static KnownApplication DevTool(string id, string name, string publisher, params string[] exes) => new(
        id, name, ApplicationKind.DeveloperTool,
        $"{name} runtime or developer tool",
        exes, [publisher],
        ProcessClassification.RequiresAttention, RiskLevel.Medium,
        $"{name} may be running a script, build or local server that you started. Check before closing.");

    public static IReadOnlyList<KnownApplication> DefaultApplications { get; } =
    [
        // Game launchers
        Launcher("steam", "Steam", "Valve", "steam.exe", "steamwebhelper.exe"),
        Launcher("epic", "Epic Games Launcher", "Epic Games", "EpicGamesLauncher.exe", "EpicWebHelper.exe"),
        Launcher("battlenet", "Battle.net", "Blizzard", "Battle.net.exe"),
        Launcher("eaapp", "EA app", "Electronic Arts", "EADesktop.exe", "EACefSubProcess.exe"),
        Launcher("ubisoft", "Ubisoft Connect", "Ubisoft", "upc.exe", "UbisoftConnect.exe", "UplayWebCore.exe"),
        Launcher("gog", "GOG Galaxy", "GOG", "GalaxyClient.exe", "GalaxyClient Helper.exe", "GOG Galaxy Notifications Renderer.exe"),
        Launcher("riot", "Riot Client", "Riot Games", "RiotClientServices.exe", "RiotClientUx.exe", "RiotClientUxRender.exe"),

        // Updaters
        Updater("googleupdate", "Google Update", "Google", "GoogleUpdate.exe"),
        Updater("edgeupdate", "Microsoft Edge Update", "Microsoft", "MicrosoftEdgeUpdate.exe"),
        Updater("adobearm", "Adobe Acrobat Update", "Adobe", "AdobeARM.exe"),
        Updater("javaupdate", "Java Update Scheduler", "Oracle", "jusched.exe", "jucheck.exe"),
        Updater("onedriveupdater", "OneDrive Updater", "Microsoft", "OneDriveStandaloneUpdater.exe"),
        Updater("dropboxupdate", "Dropbox Update", "Dropbox", "DropboxUpdate.exe"),
        Updater("braveupdate", "Brave Update", "Brave", "BraveUpdate.exe"),

        // Cloud sync
        Sync("onedrive", "OneDrive", "Microsoft", "OneDrive.exe", "OneDrive.Sync.Service.exe", "FileCoAuth.exe"),
        Sync("dropbox", "Dropbox", "Dropbox", "Dropbox.exe"),
        Sync("googledrive", "Google Drive", "Google", "GoogleDriveFS.exe"),
        Sync("icloud", "iCloud", "Apple", "iCloudDrive.exe", "iCloudServices.exe", "iCloudPhotos.exe"),
        Sync("box", "Box Drive", "Box", "Box.exe", "BoxUI.exe"),
        Sync("megasync", "MEGA", "Mega", "MEGAsync.exe"),
        Sync("nextcloud", "Nextcloud", "Nextcloud", "nextcloud.exe"),
        Sync("adobecoresync", "Adobe Creative Cloud Sync", "Adobe", "CoreSync.exe"),

        // Communication
        Comms("teams", "Microsoft Teams", "Microsoft", "ms-teams.exe", "Teams.exe"),
        Comms("slack", "Slack", "Slack", "slack.exe"),
        Comms("discord", "Discord", "Discord", "Discord.exe"),
        Comms("zoom", "Zoom", "Zoom", "Zoom.exe"),
        Comms("skype", "Skype", "Skype", "Skype.exe"),
        Comms("telegram", "Telegram", "Telegram", "Telegram.exe"),
        Comms("whatsapp", "WhatsApp", "WhatsApp", "WhatsApp.exe", "WhatsApp.Root.exe"),
        Comms("signal", "Signal", "Signal", "Signal.exe"),
        Comms("outlook", "Microsoft Outlook", "Microsoft", "OUTLOOK.EXE", "olk.exe", "olkBg.exe"),

        // Hardware utilities
        Hardware("realtekaudio", "Realtek Audio", "Realtek", "Realtek audio driver companion service", "RtkAudUService64.exe", "RAVBg64.exe"),
        Hardware("intelgraphics", "Intel Graphics", "Intel", "Intel graphics hotkeys and display utility", "igfxEM.exe", "igfxHK.exe", "igfxTray.exe"),
        Hardware("synaptics", "Synaptics Touchpad", "Synaptics", "Synaptics touchpad gesture support", "SynTPEnh.exe"),
        Hardware("logitech", "Logitech G HUB", "Logitech", "Logitech peripheral configuration", "lghub.exe", "lghub_agent.exe", "lghub_system_tray.exe"),
        Hardware("razer", "Razer Synapse", "Razer", "Razer peripheral configuration", "RazerCentral.exe", "Razer Synapse 3.exe", "Razer Synapse Service Process.exe"),
        Hardware("corsair", "Corsair iCUE", "Corsair", "Corsair peripheral and lighting control", "iCUE.exe"),
        Hardware("nvidiaoverlay", "NVIDIA Overlay", "NVIDIA", "NVIDIA in-game overlay and capture", "NVIDIA Overlay.exe", "NVIDIA Share.exe", "NVIDIA App.exe"),
        Hardware("amdsoftware", "AMD Software", "Advanced Micro Devices", "AMD graphics software and overlay", "RadeonSoftware.exe", "AMDRSServ.exe", "AMDRSSrcExt.exe"),

        // Optional background applications
        Background("phonelink", "Phone Link", "Microsoft", "Connects your phone for notifications, messages and calls",
            "Phone Link is running in the background. Closing it stops phone notifications until it is reopened.", false,
            "PhoneExperienceHost.exe", "YourPhone.exe"),
        Background("widgets", "Windows Widgets", "Microsoft", "Windows Widgets board",
            "Widgets runs in the background to refresh the widgets board. Windows may restart it when you open Widgets.", false,
            "Widgets.exe"),
        Background("gamebar", "Xbox Game Bar", "Microsoft", "Xbox Game Bar overlay",
            "Game Bar is idle. Closing it is safe; Windows starts it again when you press Win+G.", true,
            "GameBar.exe", "GameBarFTServer.exe"),
        Background("acrotray", "Adobe Acrobat Tray", "Adobe", "Adobe Acrobat PDF creation tray helper",
            "AcroTray is an optional helper. Closing it is safe; PDF printing features return when Acrobat starts.", true,
            "AcroTray.exe"),
        Background("ituneshelper", "iTunes Helper", "Apple", "Detects connected Apple devices for iTunes",
            "iTunes Helper only launches iTunes when an Apple device connects. Closing it is safe.", true,
            "iTunesHelper.exe"),
        Background("ccxprocess", "Adobe Creative Cloud Experience", "Adobe", "Creative Cloud in-app experience helper",
            "This helper supports in-app Creative Cloud content. Closing it is low risk when Adobe apps are not open.", true,
            "CCXProcess.exe"),
        Background("edgebackground", "Microsoft Edge (background)", "Microsoft", "Microsoft Edge browser background process",
            "Edge is running without an open window (startup boost or background extensions). It will restart when you open Edge.", false,
            "msedge.exe"),
        Background("chromebackground", "Google Chrome (background)", "Google", "Google Chrome browser background process",
            "Chrome is running without an open window (background apps or extensions). It will restart when you open Chrome.", false,
            "chrome.exe"),
        Background("spotify", "Spotify", "Spotify", "Spotify music player",
            "Spotify is not playing audio and has no open window. Closing it is safe.", false,
            "Spotify.exe"),
        new KnownApplication("adobedesktopservice", "Adobe Desktop Service", ApplicationKind.BackgroundApplication,
            "Adobe Creative Cloud licensing and app management", ["Adobe Desktop Service.exe", "Creative Cloud.exe"], ["Adobe"],
            ProcessClassification.RequiresAttention, RiskLevel.Medium,
            "Adobe apps rely on this for licensing and updates. Closing it while Adobe apps are open can interrupt them."),
        new KnownApplication("webview2", "Microsoft Edge WebView2", ApplicationKind.BackgroundApplication,
            "Embedded web content runtime used by another application", ["msedgewebview2.exe"], ["Microsoft"],
            ProcessClassification.RequiresAttention, RiskLevel.Medium,
            "WebView2 renders web content for another application. Closing it breaks that application; close the host application instead."),
        Background("bravecrash", "Brave crash reporter", "Brave", "Crash reporting helper for the Brave browser",
            "Crash reporters only upload crash reports. Closing it is safe; it restarts with the browser.", true,
            "BraveCrashHandler.exe", "BraveCrashHandler64.exe"),
        Background("googlecrash", "Google crash reporter", "Google", "Crash reporting helper for Google software",
            "Crash reporters only upload crash reports. Closing it is safe; it restarts with the application.", true,
            "GoogleCrashHandler.exe", "GoogleCrashHandler64.exe"),

        // Developer tools
        DevTool("node", "Node.js", "OpenJS Foundation", "node.exe"),
        DevTool("python", "Python", "Python Software Foundation", "python.exe", "pythonw.exe"),
        DevTool("java", "Java", "Oracle", "java.exe", "javaw.exe"),
        new KnownApplication("dotnet", ".NET host and build tools", ApplicationKind.DeveloperTool, ".NET runtime host, compiler server or build node",
            ["dotnet.exe", "VBCSCompiler.exe", "MSBuild.exe"], ["Microsoft", ".NET"],
            ProcessClassification.RequiresAttention, RiskLevel.Medium,
            ".NET processes may be running an application, a build, or a compiler server that speeds up builds. Check before closing."),
        DevTool("docker", "Docker Desktop", "Docker", "Docker Desktop.exe", "com.docker.backend.exe", "com.docker.build.exe"),

        // Security, endpoint protection and secure networking (always protected)
        SecurityApp("defender", "Microsoft Defender", "Microsoft", "Microsoft Defender Antivirus and endpoint protection",
            "MsMpEng.exe", "NisSrv.exe", "MpDefenderCoreService.exe", "MsSense.exe", "SenseCncProxy.exe", "SenseIR.exe", "SenseNdr.exe", "SecurityHealthService.exe", "SecurityHealthSystray.exe", "smartscreen.exe", "MpCopyAccelerator.exe",
            "DefenderSessionHelper.exe", "DlpUserAgent.exe", "MpCmdRun.exe", "SenseTVM.exe", "SenseCE.exe", "SenseSampleUploader.exe", "MsMpEngCP.exe", "SecurityHealthHost.exe"),
        SecurityApp("kaspersky", "Kaspersky", "Kaspersky", "Kaspersky security software", "avp.exe", "avpui.exe"),
        SecurityApp("eset", "ESET", "ESET", "ESET security software", "ekrn.exe", "egui.exe"),
        SecurityApp("bitdefender", "Bitdefender", "Bitdefender", "Bitdefender security software", "bdagent.exe", "bdservicehost.exe", "vsserv.exe"),
        SecurityApp("avast", "Avast / AVG", "Avast", "Avast or AVG security software", "AvastSvc.exe", "AvastUI.exe", "AVGSvc.exe", "AVGUI.exe"),
        SecurityApp("mcafee", "McAfee", "McAfee", "McAfee security software", "mcshield.exe", "mfemms.exe", "McUICnt.exe", "mfevtps.exe"),
        SecurityApp("norton", "Norton", "Gen Digital", "Norton security software", "NortonSecurity.exe", "NortonUI.exe", "ccSvcHst.exe"),
        SecurityApp("malwarebytes", "Malwarebytes", "Malwarebytes", "Malwarebytes anti-malware", "MBAMService.exe", "mbamtray.exe", "Malwarebytes.exe"),
        SecurityApp("crowdstrike", "CrowdStrike Falcon", "CrowdStrike", "CrowdStrike Falcon endpoint protection", "CSFalconService.exe", "CSFalconContainer.exe", "CsFalconUIHost.exe", "CsSystemTray*"),
        SecurityApp("netskope", "Netskope Client", "Netskope", "Netskope secure web gateway client", "stAgentUI.exe", "stAgentSvc.exe"),
        SecurityApp("sentinelone", "SentinelOne", "Sentinel", "SentinelOne endpoint protection", "SentinelAgent.exe", "SentinelServiceHost.exe", "SentinelUI.exe"),
        SecurityApp("sophos", "Sophos", "Sophos", "Sophos endpoint protection", "SophosHealth.exe", "SophosUI.exe", "SEDService.exe"),
        SecurityApp("trendmicro", "Trend Micro", "Trend Micro", "Trend Micro security software", "PccNTMon.exe", "TmCCSF.exe", "coreServiceShell.exe"),
        SecurityApp("webroot", "Webroot", "Webroot", "Webroot security software", "WRSA.exe"),
        SecurityApp("carbonblack", "Carbon Black", "Carbon Black", "VMware Carbon Black endpoint protection", "RepMgr.exe", "cb.exe"),
        SecurityApp("cylance", "Cylance", "Cylance", "Cylance endpoint protection", "CylanceSvc.exe", "CylanceUI.exe"),
        SecurityApp("zscaler", "Zscaler", "Zscaler", "Zscaler secure network access client", "ZSATunnel.exe", "ZSATray.exe", "ZSAService.exe"),
        SecurityApp("anyconnect", "Cisco Secure Client", "Cisco", "Cisco VPN / secure network access client", "vpnagent.exe", "vpnui.exe", "csc_ui.exe"),
        SecurityApp("globalprotect", "GlobalProtect", "Palo Alto Networks", "Palo Alto GlobalProtect VPN client", "PanGPA.exe", "PanGPS.exe", "GpVpnApp.exe"),
    ];
}
