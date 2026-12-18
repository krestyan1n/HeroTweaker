using System;
using System.Collections.Generic;

namespace HeroTweaker.Core.Services;

public static class CatalogIconMap
{
    private static readonly Dictionary<string, string> Icons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.Edge"] = "/app-icons/microsoft-edge.svg",
        ["Microsoft.PowerToys"] = "/app-icons/microsoft-powertoys.svg",
        ["Microsoft.VisualStudioCode"] = "/app-icons/microsoft-visualstudiocode.svg",
        ["Microsoft.WindowsTerminal"] = "/app-icons/microsoft-windowsterminal.svg",
        ["Microsoft.PowerShell"] = "/app-icons/microsoft-powershell.svg",
        ["Microsoft.Teams"] = "/app-icons/microsoft-teams.svg",
        ["Microsoft.OneDrive"] = "/app-icons/microsoft-onedrive.svg",
        ["Microsoft.AzureCLI"] = "/app-icons/microsoft-azurecli.svg",
        ["Microsoft.Sysinternals.Suite"] = "/app-icons/microsoft-sysinternals-suite.png",
        ["Google.Chrome"] = "/app-icons/google-chrome.svg",
        ["Mozilla.Firefox"] = "/app-icons/mozilla-firefox.svg",
        ["Brave.Brave"] = "/app-icons/brave-brave.png",
        ["Yandex.Browser"] = "/app-icons/yandex-browser.png",
        ["Opera.Opera"] = "/app-icons/opera-opera.svg",
        ["Vivaldi.Vivaldi"] = "/app-icons/vivaldi-vivaldi.svg",
        ["Git.Git"] = "/app-icons/git-git.svg",
        ["OpenJS.NodeJS"] = "/app-icons/openjs-nodejs.svg",
        ["Python.Python.3.12"] = "/app-icons/python-python-3-12.svg",
        ["Docker.DockerDesktop"] = "/app-icons/docker-dockerdesktop.svg",
        ["Postman.Postman"] = "/app-icons/postman-postman.svg",
        ["dbeaver.dbeaver"] = "/app-icons/dbeaver-dbeaver.svg",
        ["JetBrains.IntelliJIDEA.Community"] = "/app-icons/jetbrains-intellijidea-community.svg",
        ["JetBrains.PyCharm.Community"] = "/app-icons/jetbrains-pycharm-community.svg",
        ["GitHub.cli"] = "/app-icons/github-cli.svg",
        ["GitHub.GitHubDesktop"] = "/app-icons/github-githubdesktop.png",
        ["7zip.7zip"] = "/app-icons/7zip-7zip.svg",
        ["Rufus.Rufus"] = "/app-icons/rufus-rufus.png",
        ["Notepad++.Notepad++"] = "/app-icons/notepad-notepad.svg",
        ["voidtools.Everything"] = "/app-icons/voidtools-everything.png",
        ["CPUID.CPU-Z"] = "/app-icons/cpuid-cpu-z.jpg",
        ["TechPowerUp.GPU-Z"] = "/app-icons/techpowerup-gpu-z.jpg",
        ["WinDirStat.WinDirStat"] = "/app-icons/windirstat-windirstat.png",
        ["CrystalDewWorld.CrystalDiskInfo"] = "/app-icons/crystaldewworld-crystaldiskinfo.png",
        ["CrystalDewWorld.CrystalDiskMark"] = "/app-icons/crystaldewworld-crystaldiskmark.png",
        ["ShareX.ShareX"] = "/app-icons/sharex-sharex.svg",
        ["Balena.Etcher"] = "/app-icons/balena-etcher.png",
        ["Ventoy.Ventoy"] = "/app-icons/ventoy-ventoy.svg",
        ["Telegram.TelegramDesktop"] = "/app-icons/telegram-telegramdesktop.svg",
        ["Discord.Discord"] = "/app-icons/discord-discord.svg",
        ["SlackTechnologies.Slack"] = "/app-icons/slacktechnologies-slack.svg",
        ["Zoom.Zoom"] = "/app-icons/zoom-zoom.svg",
        ["Mozilla.Thunderbird"] = "/app-icons/mozilla-thunderbird.png",
        ["VideoLAN.VLC"] = "/app-icons/videolan-vlc.png",
        ["OBSProject.OBSStudio"] = "/app-icons/obsproject-obsstudio.png",
        ["Spotify.Spotify"] = "/app-icons/spotify-spotify.svg",
        ["Audacity.Audacity"] = "/app-icons/audacity-audacity.svg",
        ["HandBrake.HandBrake"] = "/app-icons/handbrake-handbrake.png",
        ["GIMP.GIMP"] = "/app-icons/gimp-gimp.svg",
        ["Inkscape.Inkscape"] = "/app-icons/inkscape-inkscape.svg",
        ["BlenderFoundation.Blender"] = "/app-icons/blenderfoundation-blender.svg",
        ["Bitwarden.Bitwarden"] = "/app-icons/bitwarden-bitwarden.svg",
        ["KeePassXCTeam.KeePassXC"] = "/app-icons/keepassxcteam-keepassxc.svg",
        ["Proton.ProtonVPN"] = "/app-icons/proton-protonvpn.svg",
        ["Dropbox.Dropbox"] = "/app-icons/dropbox-dropbox.svg",
        ["Nextcloud.NextcloudDesktop"] = "/app-icons/nextcloud-nextclouddesktop.svg",
        ["qBittorrent.qBittorrent"] = "/app-icons/qbittorrent-qbittorrent.jpg",
        ["Transmission.Transmission"] = "/app-icons/transmission-transmission.png",
        ["Valve.Steam"] = "/app-icons/valve-steam.png",
        ["EpicGames.EpicGamesLauncher"] = "/app-icons/epicgames-epicgameslauncher.png",
        ["GOG.Galaxy"] = "/app-icons/gog-galaxy.jpg",
        ["ElectronicArts.EADesktop"] = "/app-icons/electronicarts-eadesktop.png",
        ["Ubisoft.Connect"] = "/app-icons/ubisoft-connect.png",
        ["Playnite.Playnite"] = "/app-icons/playnite-playnite.png"
    };

    public static string Get(string wingetId) =>
        !string.IsNullOrWhiteSpace(wingetId) && Icons.TryGetValue(wingetId, out var icon) ? icon : string.Empty;
}
