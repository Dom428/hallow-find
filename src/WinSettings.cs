// Hallow Find - Windows settings pages: friendly names for ms-settings: links (opened with Windows' own Settings app, read only
// here - Hallow Find never changes a setting itself). Each has extra words it's found by ("wifi" finds Network & internet).
using System;
using System.Collections.Generic;
using System.Linq;

namespace HallowFind
{
    public class WinSetting
    {
        public string Name, Uri, Words, Icon;
        public WinSetting(string name, string uri, string icon, string words) { Name = name; Uri = uri; Icon = icon; Words = words ?? ""; }
    }

    public static class WinSettings
    {
        public static readonly List<WinSetting> All = new List<WinSetting> {
            new WinSetting("Bluetooth & devices", "ms-settings:bluetooth", "bluetooth-b", "bluetooth pair headphones speaker controller devices"),
            new WinSetting("Printers & scanners", "ms-settings:printers", "print", "printer scanner print"),
            new WinSetting("Mouse", "ms-settings:mousetouchpad", "computer-mouse", "mouse pointer scroll buttons"),
            new WinSetting("Touchpad", "ms-settings:devices-touchpad", "hand-pointer", "touchpad trackpad gestures"),
            new WinSetting("Typing", "ms-settings:typing", "keyboard", "typing autocorrect suggestions keyboard"),
            new WinSetting("Pen & Windows Ink", "ms-settings:pen", "hand-pointer", "pen stylus ink"),
            new WinSetting("AutoPlay", "ms-settings:autoplay", "play", "autoplay usb removable"),
            new WinSetting("Display", "ms-settings:display", "display", "display screen resolution scale brightness monitor hdr refresh night light"),
            new WinSetting("Night light", "ms-settings:nightlight", "moon", "night light blue warm"),
            new WinSetting("Graphics", "ms-settings:display-advancedgraphics", "display", "graphics gpu performance preference"),
            new WinSetting("Sound", "ms-settings:sound", "volume-high", "sound audio speakers output input volume microphone"),
            new WinSetting("Volume mixer", "ms-settings:apps-volume", "volume-high", "volume mixer app audio"),
            new WinSetting("Notifications", "ms-settings:notifications", "bell", "notifications alerts banners do not disturb focus"),
            new WinSetting("Focus", "ms-settings:focus", "clock", "focus assist do not disturb"),
            new WinSetting("Power & battery", "ms-settings:powersleep", "battery-half", "power battery sleep energy saver screen timeout"),
            new WinSetting("Storage", "ms-settings:storagesense", "hard-drive", "storage disk space sense cleanup drives"),
            new WinSetting("Multitasking", "ms-settings:multitasking", "window-maximize", "multitasking snap windows alt tab desktops"),
            new WinSetting("Clipboard", "ms-settings:clipboard", "clipboard", "clipboard history copy paste"),
            new WinSetting("Remote Desktop", "ms-settings:remotedesktop", "desktop", "remote desktop rdp"),
            new WinSetting("About this PC", "ms-settings:about", "circle-info", "about pc name specs processor ram windows version rename"),
            new WinSetting("Network & internet", "ms-settings:network", "wifi", "network internet ethernet connection"),
            new WinSetting("Wi-Fi", "ms-settings:network-wifi", "wifi", "wifi wi-fi wireless hotspot networks"),
            new WinSetting("Ethernet", "ms-settings:network-ethernet", "network-wired", "ethernet cable lan"),
            new WinSetting("VPN", "ms-settings:network-vpn", "shield-halved", "vpn"),
            new WinSetting("Proxy", "ms-settings:network-proxy", "network-wired", "proxy"),
            new WinSetting("Airplane mode", "ms-settings:network-airplanemode", "wifi", "airplane flight mode"),
            new WinSetting("Mobile hotspot", "ms-settings:network-mobilehotspot", "wifi", "hotspot tethering share internet"),
            new WinSetting("Personalization", "ms-settings:personalization", "circle-half-stroke", "personalization theme"),
            new WinSetting("Background", "ms-settings:personalization-background", "image", "background wallpaper desktop picture"),
            new WinSetting("Colors", "ms-settings:colors", "circle-half-stroke", "colors dark mode light mode accent transparency"),
            new WinSetting("Themes", "ms-settings:themes", "circle-half-stroke", "themes cursor icons desktop icons"),
            new WinSetting("Lock screen", "ms-settings:lockscreen", "lock", "lock screen spotlight"),
            new WinSetting("Start", "ms-settings:personalization-start", "windows", "start menu pins recommended"),
            new WinSetting("Taskbar", "ms-settings:taskbar", "window-maximize", "taskbar tray icons alignment widgets"),
            new WinSetting("Fonts", "ms-settings:fonts", "language", "fonts typeface"),
            new WinSetting("Installed apps", "ms-settings:appsfeatures", "list", "apps uninstall installed programs remove features"),
            new WinSetting("Default apps", "ms-settings:defaultapps", "star", "default apps browser mail pdf player file types associations"),
            new WinSetting("Startup apps", "ms-settings:startupapps", "rocket", "startup apps boot login autostart"),
            new WinSetting("Optional features", "ms-settings:optionalfeatures", "puzzle-piece", "optional features add"),
            new WinSetting("Apps for websites", "ms-settings:appsforwebsites", "globe", "apps websites links"),
            new WinSetting("Video playback", "ms-settings:videoplayback", "film", "video playback hdr streaming"),
            new WinSetting("Your info", "ms-settings:yourinfo", "user", "account your info microsoft account picture"),
            new WinSetting("Sign-in options", "ms-settings:signinoptions", "lock", "sign in password pin windows hello face fingerprint"),
            new WinSetting("Email & accounts", "ms-settings:emailandaccounts", "envelope", "email accounts mail calendar"),
            new WinSetting("Family & other users", "ms-settings:otherusers", "user", "family other users add user accounts"),
            new WinSetting("Windows backup", "ms-settings:backup", "box-archive", "backup onedrive sync"),
            new WinSetting("Date & time", "ms-settings:dateandtime", "calendar-days", "date time clock time zone sync"),
            new WinSetting("Language & region", "ms-settings:regionlanguage", "language", "language region country format keyboard layout"),
            new WinSetting("Speech", "ms-settings:speech", "microphone", "speech voice recognition"),
            new WinSetting("Gaming", "ms-settings:gaming-gamebar", "gamepad", "gaming game bar xbox"),
            new WinSetting("Captures", "ms-settings:gaming-gamedvr", "camera", "captures recording game clips screenshots"),
            new WinSetting("Game Mode", "ms-settings:gaming-gamemode", "gamepad", "game mode gaming performance"),
            new WinSetting("Accessibility", "ms-settings:easeofaccess", "user-shield", "accessibility ease of access"),
            new WinSetting("Text size", "ms-settings:easeofaccess-display", "language", "text size bigger larger font scaling"),
            new WinSetting("Mouse pointer and touch", "ms-settings:easeofaccess-mousepointer", "computer-mouse", "mouse pointer cursor size color"),
            new WinSetting("Magnifier", "ms-settings:easeofaccess-magnifier", "magnifying-glass", "magnifier zoom"),
            new WinSetting("Narrator", "ms-settings:easeofaccess-narrator", "volume-high", "narrator screen reader"),
            new WinSetting("Keyboard (accessibility)", "ms-settings:easeofaccess-keyboard", "keyboard", "sticky keys filter keys on-screen keyboard"),
            new WinSetting("Privacy & security", "ms-settings:privacy", "shield-halved", "privacy security permissions"),
            new WinSetting("Windows Security", "ms-settings:windowsdefender", "shield-halved", "security defender antivirus virus firewall"),
            new WinSetting("Find my device", "ms-settings:findmydevice", "magnifying-glass", "find my device lost"),
            new WinSetting("Location", "ms-settings:privacy-location", "house", "location gps privacy"),
            new WinSetting("Camera permissions", "ms-settings:privacy-webcam", "camera", "camera webcam privacy permissions"),
            new WinSetting("Microphone permissions", "ms-settings:privacy-microphone", "microphone", "microphone mic privacy permissions"),
            new WinSetting("For developers", "ms-settings:developers", "code", "developer mode sudo terminal"),
            new WinSetting("Windows Update", "ms-settings:windowsupdate", "arrows-rotate", "windows update updates patch upgrade check for updates"),
            new WinSetting("Update history", "ms-settings:windowsupdate-history", "clock-rotate-left", "update history installed updates"),
            new WinSetting("Advanced update options", "ms-settings:windowsupdate-options", "arrows-rotate", "update options active hours restart"),
            new WinSetting("Recovery", "ms-settings:recovery", "rotate-left", "recovery reset this pc advanced startup"),
            new WinSetting("Activation", "ms-settings:activation", "check", "activation product key license"),
            new WinSetting("Troubleshoot", "ms-settings:troubleshoot", "triangle-exclamation", "troubleshoot fix problems"),
        };

        // all words must be in the name or its extra words; name hits rank higher, name-start hits higher still
        public static List<KeyValuePair<WinSetting, int>> Search(IList<string> terms, int max)
        {
            var list = new List<KeyValuePair<WinSetting, int>>();
            if (terms == null || terms.Count == 0) return list;
            foreach (var s in All)
            {
                var name = s.Name.ToLowerInvariant(); var hay = name + " " + s.Words.ToLowerInvariant(); int score = 0; bool ok = true;
                foreach (var t in terms)
                {
                    int p = hay.IndexOf(t, StringComparison.Ordinal);
                    if (p < 0) { ok = false; break; }
                    if (name.StartsWith(t)) score += 300;
                    else if (name.IndexOf(t, StringComparison.Ordinal) >= 0) score += 200;
                    else if (p == 0 || hay[p - 1] == ' ') score += 100;
                    else score += 30;
                }
                if (!ok) continue;
                if (terms.Count == 1 && name == terms[0]) score += 500;
                list.Add(new KeyValuePair<WinSetting, int>(s, score - name.Length / 4));
            }
            return list.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Name, StringComparer.OrdinalIgnoreCase).Take(max).ToList();
        }
    }
}
