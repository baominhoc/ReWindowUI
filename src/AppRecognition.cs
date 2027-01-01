using System;
using System.Collections.Generic;

namespace ReWindow
{
    internal static class AppRecognition
    {
        static readonly Dictionary<string,string> Games=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"RobloxPlayerBeta","Roblox"},{"RobloxPlayer","Roblox"},
            {"Minecraft.Windows","Minecraft"},{"Minecraft","Minecraft"},{"osu!","osu!"},{"osu","osu!"},
            {"VALORANT-Win64-Shipping","VALORANT"},{"League of Legends","League of Legends"},
            {"cs2","Counter-Strike 2"},{"csgo","CS:GO"},{"dota2","Dota 2"},{"r5apex","Apex Legends"},
            {"r5apex_dx12","Apex Legends"},{"FortniteClient-Win64-Shipping","Fortnite"},
            {"TslGame","PUBG"},{"Overwatch","Overwatch 2"},{"RocketLeague","Rocket League"},
            {"RainbowSix","Rainbow Six Siege"},{"RainbowSix_Vulkan","Rainbow Six Siege"},
            {"GenshinImpact","Genshin Impact"},{"YuanShen","Genshin Impact"},{"StarRail","Honkai: Star Rail"},
            {"ZenlessZoneZero","Zenless Zone Zero"},
            {"GTA5","GTA V"},{"GTA5_Enhanced","GTA V"},{"RDR2","Red Dead Redemption 2"},
            {"Cyberpunk2077","Cyberpunk 2077"},{"eldenring","Elden Ring"},{"ForzaHorizon5","Forza Horizon 5"},
            {"Terraria","Terraria"},{"Stardew Valley","Stardew Valley"},{"Hollow Knight","Hollow Knight"},
            {"FallGuys_client_game","Fall Guys"},{"GeometryDash","Geometry Dash"},{"RustClient","Rust"},
            {"TheForest","The Forest"},{"Among Us","Among Us"},{"Lethal Company","Lethal Company"}
        };
        static readonly string[] Libraries={@"\steamapps\common\",@"\Epic Games\",@"\XboxGames\",
            @"\GOG Games\",@"\Ubisoft Game Launcher\games\",@"\EA Games\"};
        static readonly string[] Utilities={"launcher","updater","crash","editor","helper","anti-cheat",
            "anticheat","overlay","bootstrap","setup","unins","redist","webview","wallpaper","dedicatedserver"};
        static readonly string[] NonGames={"Steamworks Shared","SteamVR","Steam Controller Configs",
            "Wallpaper Engine","Lossless Scaling","Soundpad","OBS Studio","Blender","Aseprite","ShareX",
            "RPG Maker","3DMark","Live2D","VRoid Studio","Unreal Engine","UE_","Epic Online Services"};

        static bool Has(string text,string value) {return text.IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0;}

        public static string Game(string name,string path,string title)
        {
            string label;
            if(Games.TryGetValue(name,out label)) return label;
            if(name=="javaw" || name=="java")
                return title=="Minecraft" || title.StartsWith("Minecraft ",StringComparison.OrdinalIgnoreCase) ||
                    title.StartsWith("Minecraft* ",StringComparison.OrdinalIgnoreCase)?"Minecraft":null;
            if(String.IsNullOrEmpty(path)) return null;
            if(name=="Windows10Universal" && Has(path,"Roblox")) return "Roblox";
            if(name=="Client-Win64-Shipping" && Has(path,"Wuthering")) return "Wuthering Waves";
            foreach(var utility in Utilities) if(Has(name,utility)) return null;
            if(Has(path,@"\Engine\Binaries\") || Has(path,@"\_CommonRedist\")) return null;
            foreach(string library in Libraries) {
                int index=path.IndexOf(library,StringComparison.OrdinalIgnoreCase);
                if(index<0) continue;
                int start=index+library.Length,end=path.IndexOf('\\',start);
                if(end<=start) return null;
                var folder=path.Substring(start,end-start);
                foreach(var skip in NonGames) if(folder.StartsWith(skip,StringComparison.OrdinalIgnoreCase)) return null;
                return IslandText.Clean(folder.Replace('_',' '),50);
            }
            // Unreal shipping clients outside the standard libraries.
            const string shipping="-Win64-Shipping";
            if(Has(path,@"\Binaries\Win64\") && name.EndsWith(shipping,StringComparison.OrdinalIgnoreCase) &&
               name.Length>shipping.Length) return IslandText.Clean(name.Substring(0,name.Length-shipping.Length),50);
            return null;
        }

        public static bool IsT3(string name)
        {
            return name.Equals("T3 Code",StringComparison.OrdinalIgnoreCase) ||
                name.Equals("T3 Code (Beta)",StringComparison.OrdinalIgnoreCase);
        }
        public static bool Browser(string name)
        {
            switch(name.ToLowerInvariant()) {
                case "chrome":case "msedge":case "firefox":case "brave":case "opera":case "vivaldi": return true;
                default:return false;
            }
        }

        // A focused app is not proof of a running inference. Use a neutral
        // badge and never copy an arbitrary browser title into the island.
        public static string AiApp(string name,string title)
        {
            if(IsT3(name)) return "T3 Code";
            switch(name.ToLowerInvariant()) {
                case "claude":return "Claude";
                case "chatgpt":return "ChatGPT";
                case "codex":return "Codex";
                case "cursor":return "Cursor";
                case "windsurf":return "Windsurf";
                case "antigravity":return "Antigravity";
                case "opencode":return "OpenCode";
                case "lm studio":return "LM Studio";
                case "perplexity":return "Perplexity";
                case "copilot":case "microsoft.copilot":return "Microsoft Copilot";
                case "ollama":return "Ollama";
            }
            if(!Browser(name)) return null;
            foreach(var suffix in new[]{" - Google Chrome"," - Microsoft Edge"," — Mozilla Firefox"," - Brave"," - Opera"," - Vivaldi"})
                if(title.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)) {
                    title=title.Substring(0,title.Length-suffix.Length);
                    break;
                }
            foreach(var product in new[]{"ChatGPT","Claude","Google Gemini","Gemini","Microsoft Copilot",
                                         "DeepSeek","Perplexity","Google AI Studio","Grok","Claude Code"}) {
                if(title.Equals(product,StringComparison.OrdinalIgnoreCase) ||
                   title.EndsWith(" - "+product,StringComparison.OrdinalIgnoreCase) ||
                   title.EndsWith(" | "+product,StringComparison.OrdinalIgnoreCase)) return product;
            }
            return null;
        }
    }
}
