// Everything the app does with mods, profiles and backups. UE4SS itself is in Ue4ss.cs, updates are in Updates.cs, the window is in App.cs.
// The code uses C# 5 because that is the newest version the compiler in Windows can build.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace RogueCoreModManager
{
    public class UserError : Exception { public UserError(string m) : base(m) { } }

    public enum ModKind { Lua, Cpp, Pak }

    public class Mod
    {
        public ModKind Kind;
        public string Name;     // The name in the list.
        public string Key;      // The mod's folder name. For a pak mod: its path inside the Paks folder, without ".pak".
        public bool Enabled;
        public bool BuiltIn;    // Comes with UE4SS.
        public string Version = "";
        public string Owner;    // For a pak that belongs to a mod folder: the Key of that mod. The two are switched, updated and removed together.
        public string Title { get { return new ModName(Name).Title; } }
        public string Id { get { return (Kind == ModKind.Pak ? "pak" : "mod") + "\t" + Key; } }
    }

    // Splits a mod name into its title and version, so that two versions of a mod can be recognised.
    // "MorePlayers V2.1 177 2.1 2026-12-19T05-20Z rcbZmPkwM" (a Nexus download) and "MorePlayers_v2.2_P" are both "MorePlayers".
    public class ModName
    {
        static readonly Regex Copy = new Regex(@"\s*\(\d+\)$");    // The browser adds " (1)" to a second download.
        static readonly Regex Nexus = new Regex(@"^(.+?) \d+ (\S+) \d{4}-\d\d-\d\dT\d\d-\d\dZ \S+$");
        static readonly Regex OldNexus = new Regex(@"^(.+?)-\d+-(\w+(?:-\w+)*)-\d{10}$");
        static readonly Regex Numbers = new Regex(@"^(.+?)-\d+-(\d+(?:-\d+)*)$");
        static readonly Regex PakEnd = new Regex(@"((?<!v\d+(?:[._]\d+)*)_\d+)?_P$", RegexOptions.IgnoreCase);
        static readonly Regex WithV = new Regex(@"^(.*[^\s_.-])(?:[\s_-]+[vV]\.?\s?|(?<=[a-z0-9)])V|v(?=\d+\.))(\d+(?:[._]\d+)*[a-z]?)$");
        static readonly Regex Bare = new Regex(@"^(.*[^\s_.-])[\s_-]+(\d+(?:\.\d+)+)$");

        public readonly string Title, Version = "";
        public readonly string Plain;   // The title without a number that may be a version.
        public readonly string Base;    // Two names with the same Base are the same mod.
        // False if the number may not be a version: "Damage 1.5" and "Damage 2.0" can be two different mods.
        public readonly bool Sure = true;

        public ModName(string name)
        {
            Title = Copy.Replace(name, "");
            foreach (Regex r in new[] { Nexus, OldNexus, Numbers })
            {
                Match m = r.Match(Title);
                if (!m.Success) continue;
                Title = m.Groups[1].Value;
                Version = m.Groups[2].Value.Replace('-', '.');
                break;
            }
            string plain = PakEnd.Replace(Title, "");
            Match v = WithV.Match(plain);
            if (!v.Success)
            {
                v = Bare.Match(plain);
                if (v.Success && Version == "") Sure = false;
            }
            if (v.Success)
            {
                plain = v.Groups[1].Value;
                if (Version == "") Version = v.Groups[2].Value.Replace('_', '.');
            }
            if (Sure) Title = plain;
            Plain = plain;
            Base = Regex.Replace(plain, @"[^\p{L}\p{N}]", "").ToLowerInvariant();
            if (Base == "") Base = plain.ToLowerInvariant();
        }

        // Below 0 if a is older than b, 0 if they are the same, null if they can't be compared.
        public static int? Compare(string a, string b)
        {
            if (a == "" || b == "") return null;
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return 0;
            string[] x = a.Split('.'), y = b.Split('.');
            for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
            {
                int m, n;
                if (!int.TryParse(i < x.Length ? x[i] : "0", out m) || !int.TryParse(i < y.Length ? y[i] : "0", out n)) return null;
                if (m != n) return m.CompareTo(n);
            }
            return 0;
        }
    }

    public class ImportItem
    {
        public ModKind Kind;
        public string Name;
        public string Key;
        public string Version = "";
        public List<Mod> Replaces = new List<Mod>();    // The installed versions of this mod.
        public List<Mod> Similar = new List<Mod>();     // Installed mods that may be another version of it. The player decides.
        public bool Exists { get { return Replaces.Count > 0; } }
        public string Id { get { return new Mod { Kind = Kind, Key = Key }.Id; } }
        // For each file: its path in the zip, and its path in the mod folder.
        public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public class ImportPlan
    {
        public string ZipPath;
        public List<ImportItem> Items = new List<ImportItem>();
        public Dictionary<string, string> Shared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Skipped = new List<string>();
    }

    public partial class Game
    {
        // Start the game with this Steam link, not with RogueCore.exe. The exe restarts itself through Steam
        // with an extra argument, and Steam then shows the player a warning about it.
        public const string StartUrl = "steam://rungameid/2605790";
        public const string Off = ".off";          // Added to the file name of a pak mod that is turned off.
        public const string Parked = ".vanilla";   // Added to a pak mod that is turned on, while the player plays vanilla.
        const int SaveBackupsKept = 10;
        const long MaxUnpacked = 8L * 1024 * 1024 * 1024;

        static readonly string[] PakExts = { ".pak", ".utoc", ".ucas", ".sig" };
        static readonly HashSet<string> BuiltIns = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "ActorDumperMod", "BPML_GenericFunctions", "BPModLoaderMod", "CheatManagerEnablerMod", "ConsoleCommandsMod",
            "ConsoleEnablerMod", "EventViewerMod", "Keybinds", "KismetDebuggerMod", "LineTraceMod", "SplitScreenMod", "jsbLuaProfilerMod" };
        static readonly Regex ModLine = new Regex(@"^\s*([^;:]+?)\s*:\s*([01])\s*$");
        static readonly Regex GamePak = new Regex(@"^(RogueCore-Windows(_\d+_P)?|global|pakchunk\d+(optional)?-Windows(_\d+_P)?)$", RegexOptions.IgnoreCase);

        public readonly string Root, Win64, Ue4ss, ModsDir, ModsTxt, Paks, Saves, Data, ProfileDir;
        public Func<bool> IsRunning = GameProcessRunning;

        public Game(string root)
        {
            Root = Path.GetFullPath(root);
            Win64 = Path.Combine(Root, @"RogueCore\Binaries\Win64");
            Ue4ss = Path.Combine(Win64, "ue4ss");
            ModsDir = Path.Combine(Ue4ss, "Mods");
            ModsTxt = Path.Combine(ModsDir, "mods.txt");
            Paks = Path.Combine(Root, @"RogueCore\Content\Paks");
            Saves = Path.Combine(Root, @"RogueCore\Saved\SaveGames");
            Data = Path.Combine(Root, "_ModManager");
            ProfileDir = Path.Combine(Data, "profiles");
        }

        // Finding the game

        public static bool IsGameRoot(string dir)
        {
            return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "RogueCore.exe"))
                && Directory.Exists(Path.Combine(dir, @"RogueCore\Binaries\Win64"));
        }

        public static string Find(string startDir)
        {
            for (DirectoryInfo d = new DirectoryInfo(startDir); d != null; d = d.Parent)
                if (IsGameRoot(d.FullName)) return d.FullName;

            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) return null;
            List<string> libraries = new List<string> { steam };
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            return libraries.Select(l => Path.Combine(l, @"steamapps\common\Deep Rock Galactic RogueCore")).FirstOrDefault(IsGameRoot);
        }

        // Finds the game from the folder the player picked. They may have picked a folder inside the game,
        // or the Steam library that contains it. Returns null if the game is not there.
        public static string FromPicked(string picked)
        {
            if (string.IsNullOrEmpty(picked) || !Directory.Exists(picked)) return null;
            for (DirectoryInfo d = new DirectoryInfo(picked); d != null; d = d.Parent)
                if (IsGameRoot(d.FullName)) return d.FullName;
            return new[] { "", "common", @"steamapps\common" }
                .Select(s => Path.Combine(picked, s, "Deep Rock Galactic RogueCore")).FirstOrDefault(IsGameRoot);
        }

        // Returns the folder the player chose last time, or null if the game is no longer there.
        public static string Remembered(string settingsFile)
        {
            string saved = File.Exists(settingsFile) ? File.ReadAllText(settingsFile).Trim() : "";
            return IsGameRoot(saved) ? saved : null;
        }

        public static void Remember(string settingsFile, string root)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
            WriteSafely(settingsFile, root);
        }

        static bool GameProcessRunning()
        {
            return Process.GetProcessesByName("RogueCore-Win64-Shipping").Length > 0 || Process.GetProcessesByName("RogueCore").Length > 0;
        }

        void RequireClosed()
        {
            if (IsRunning()) throw new UserError("Rogue Core is running. Close the game first.");
        }

        // Listing the mods

        string ProxyDll { get { return Path.Combine(Win64, "dwmapi.dll"); } }

        public bool HasUe4ss
        {
            get { return File.Exists(Path.Combine(Ue4ss, "UE4SS.dll")) && (File.Exists(ProxyDll) || File.Exists(ProxyDll + Off)); }
        }

        public List<Mod> List()
        {
            List<Mod> mods = new List<Mod>();
            if (Directory.Exists(ModsDir))
            {
                Dictionary<string, bool> states = ReadModsTxt();
                foreach (string dir in Directory.GetDirectories(ModsDir))
                {
                    string name = Path.GetFileName(dir);
                    bool lua = File.Exists(Path.Combine(dir, @"Scripts\main.lua"));
                    bool cpp = File.Exists(Path.Combine(dir, @"dlls\main.dll"));
                    if (!lua && !cpp) continue;
                    bool on;
                    states.TryGetValue(name, out on);
                    mods.Add(new Mod {
                        Kind = cpp ? ModKind.Cpp : ModKind.Lua, Name = name, Key = name, BuiltIn = BuiltIns.Contains(name),
                        Enabled = on || File.Exists(Path.Combine(dir, "enabled.txt")) });
                }
            }
            if (Directory.Exists(Paks))
            {
                Dictionary<string, Mod> found = new Dictionary<string, Mod>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.GetFiles(Paks, "*", SearchOption.AllDirectories))
                {
                    string suffix = file.EndsWith(Off, StringComparison.OrdinalIgnoreCase) ? Off
                        : file.EndsWith(Parked, StringComparison.OrdinalIgnoreCase) ? Parked : "";
                    string plain = file.Substring(0, file.Length - suffix.Length);
                    if (!plain.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)) continue;
                    string key = plain.Substring(Paks.Length + 1, plain.Length - Paks.Length - 5);
                    if (GamePak.IsMatch(key)) continue;
                    Mod m;
                    if (!found.TryGetValue(key, out m))
                        found[key] = m = new Mod { Kind = ModKind.Pak, Name = Path.GetFileName(key), Key = key };
                    m.Enabled |= suffix != Off;
                }
                mods.AddRange(found.Values);
            }
            AddDetails(mods);
            return mods.OrderBy(m => m.BuiltIn).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Finds the version of each mod, and the mod folder that each pak belongs to.
        void AddDetails(List<Mod> mods)
        {
            Dictionary<string, string[]> records = ReadRecords();
            List<Mod> folders = mods.Where(m => m.Kind != ModKind.Pak && !m.BuiltIn).ToList();
            Dictionary<Mod, HashSet<string>> needs = folders.ToDictionary(m => m, m => NeededPaks(m.Key));
            foreach (Mod m in mods.Where(x => !x.BuiltIn))
            {
                string[] record;
                records.TryGetValue(m.Id, out record);
                if (m.Kind != ModKind.Pak) m.Version = ReadVersion(Path.Combine(ModsDir, m.Key, "VERSION.txt"));
                if (m.Version == "" && record != null) m.Version = record[1];
                if (m.Version == "") m.Version = new ModName(m.Name).Version;
                if (m.Kind != ModKind.Pak) continue;

                Mod owner = record == null ? null : folders.FirstOrDefault(f => f.Key.Equals(record[2], StringComparison.OrdinalIgnoreCase));
                if (owner == null) owner = folders.FirstOrDefault(f => f.Key.Equals(m.Name, StringComparison.OrdinalIgnoreCase));
                List<Mod> users = folders.Where(f => needs[f].Contains(m.Name)).ToList();
                if (owner == null && users.Count == 1) owner = users[0];
                // A pak that a second mod needs too stays on its own, so that turning one mod off does not break the other.
                if (owner != null && !users.Any(u => u != owner)) m.Owner = owner.Key;
            }
        }

        // A mod says which paks it needs in a comment in main.lua: "Needs Example.pak".
        HashSet<string> NeededPaks(string key)
        {
            HashSet<string> paks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string main = Path.Combine(ModsDir, key, @"Scripts\main.lua");
            if (File.Exists(main))
                foreach (string line in File.ReadLines(main).Take(20).Where(l => l.TrimStart().StartsWith("--")))
                    foreach (Match m in Regex.Matches(line, @"\bneeds ([\w-]+)\.pak\b", RegexOptions.IgnoreCase)) paks.Add(m.Groups[1].Value);
            return paks;
        }

        static string ReadVersion(string file)
        {
            if (!File.Exists(file)) return "";
            using (StreamReader r = new StreamReader(file)) return ReadVersion(r);
        }

        internal static string ReadVersion(TextReader r)
        {
            char[] start = new char[64];
            string line = new string(start, 0, r.ReadBlock(start, 0, start.Length)).Split('\r', '\n')[0].Trim();
            Match m = Regex.Match(line, @"^[vV]?(\d[\w.+-]*)$");
            return m.Success ? m.Groups[1].Value : "";
        }

        // What the app remembers about the mods it added. One line per mod: its Id, its version, and the Key of the mod it belongs to.
        string RecordFile { get { return Path.Combine(Data, "mods.txt"); } }

        Dictionary<string, string[]> ReadRecords()
        {
            Dictionary<string, string[]> records = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(RecordFile))
                foreach (string line in File.ReadAllLines(RecordFile))
                {
                    string[] f = line.Split('\t');
                    if (f.Length == 4) records[f[0] + "\t" + f[1]] = new[] { f[0] + "\t" + f[1], f[2], f[3] };
                }
            return records;
        }

        void ChangeRecords(IEnumerable<string> remove, IEnumerable<string[]> add)
        {
            Dictionary<string, string[]> records = ReadRecords();
            int before = records.Count;
            foreach (string id in remove) records.Remove(id);
            bool changed = records.Count != before;
            foreach (string[] r in add) { records[r[0]] = r; changed = true; }
            if (!changed) return;
            Directory.CreateDirectory(Data);
            WriteSafely(RecordFile, string.Join("\r\n", records.Values.Select(r => string.Join("\t", r))));
        }

        // The mod and the paks that belong to it.
        List<Mod> WithParts(Mod mod)
        {
            List<Mod> all = new List<Mod> { mod };
            if (mod.Kind != ModKind.Pak) all.AddRange(List().Where(m => mod.Key.Equals(m.Owner, StringComparison.OrdinalIgnoreCase)));
            return all;
        }

        Dictionary<string, bool> ReadModsTxt() { return ReadModsTxt(ModsTxt); }

        static Dictionary<string, bool> ReadModsTxt(string file)
        {
            Dictionary<string, bool> states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(file))
                foreach (string line in File.ReadAllLines(file))
                {
                    Match m = ModLine.Match(line);
                    if (m.Success) states[m.Groups[1].Value] = m.Groups[2].Value == "1";
                }
            return states;
        }

        // Turning mods on and off

        public void SetEnabled(Mod mod, bool on)
        {
            RequireClosed();
            Apply(WithParts(mod).ToDictionary(m => m, m => on));
            SaveProfile(ActiveProfile);
        }

        // True after Start vanilla: UE4SS and the paks are renamed, so that the game does not load them.
        bool IsVanilla
        {
            get
            {
                return (!File.Exists(ProxyDll) && File.Exists(ProxyDll + Off))
                    || (Directory.Exists(Paks) && Directory.EnumerateFiles(Paks, "*.pak" + Parked, SearchOption.AllDirectories).Any());
            }
        }

        void Apply(Dictionary<Mod, bool> wanted) { Apply(wanted, IsVanilla); }

        void Apply(Dictionary<Mod, bool> wanted, bool vanilla)
        {
            foreach (KeyValuePair<Mod, bool> w in wanted.Where(x => x.Key.Kind == ModKind.Pak))
                SetPakSuffix(w.Key.Key, !w.Value ? Off : vanilla ? Parked : "");

            Dictionary<string, bool> folders = wanted.Where(x => x.Key.Kind != ModKind.Pak).ToDictionary(x => x.Key.Key, x => x.Value);
            if (folders.Count == 0) return;
            WriteModsTxt(folders);
            // UE4SS always loads a mod that has an enabled.txt file, even if mods.txt says it is off.
            // So rename that file when the mod is turned off.
            foreach (string name in folders.Where(x => !x.Value).Select(x => x.Key))
            {
                string marker = Path.Combine(ModsDir, name, "enabled.txt");
                if (!File.Exists(marker)) continue;
                File.Delete(marker + Off);
                File.Move(marker, marker + Off);
            }
        }

        void WriteModsTxt(Dictionary<string, bool> states)
        {
            string old = File.Exists(ModsTxt) ? File.ReadAllText(ModsTxt) : "";
            string newline = old.Contains("\r\n") || old == "" ? "\r\n" : "\n";
            List<string> lines = old.Replace("\r\n", "\n").Split('\n').ToList();
            HashSet<string> left = new HashSet<string>(states.Keys, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < lines.Count; i++)
            {
                Match m = ModLine.Match(lines[i]);
                if (!m.Success) continue;
                string key = states.Keys.FirstOrDefault(k => k.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                if (key == null) continue;
                left.Remove(key);
                string value = states[key] ? "1" : "0";
                if (m.Groups[2].Value != value) lines[i] = m.Groups[1].Value + " : " + value;
            }
            // Add new mods above Keybinds. UE4SS needs Keybinds to be the last mod in the file.
            int at = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                Match m = ModLine.Match(lines[i]);
                if (m.Success && !m.Groups[1].Value.Equals("Keybinds", StringComparison.OrdinalIgnoreCase)) at = i + 1;
            }
            foreach (string name in states.Keys.Where(left.Contains).OrderBy(x => x))
                lines.Insert(at++, name + " : " + (states[name] ? "1" : "0"));

            SaveModsTxt(old, string.Join(newline, lines));
        }

        void SaveModsTxt(string old, string text)
        {
            if (text == old) return;
            if (old != "")
            {
                string first = Path.Combine(Data, @"backups\mods-original.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(first));
                if (!File.Exists(first)) File.Copy(ModsTxt, first);
            }
            WriteSafely(ModsTxt, text);
        }

        internal static void WriteSafely(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            // Virus scanners and search tools often open a file for a moment right after it was saved.
            // Windows then refuses to replace it, so try again for about two seconds.
            for (int tries = 1; ; tries++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return;
                }
                catch (IOException) { if (tries == 40) throw; }
                Thread.Sleep(50);
            }
        }

        void SetPakSuffix(string key, string suffix)
        {
            List<string[]> done = new List<string[]>();
            try
            {
                foreach (string ext in PakExts)
                {
                    string plain = Path.Combine(Paks, key) + ext;
                    string target = plain + suffix;
                    string source = new[] { plain, plain + Parked, plain + Off }.FirstOrDefault(File.Exists);
                    if (source == null || source == target) continue;
                    if (File.Exists(target)) throw new UserError("There are two copies of " + Path.GetFileName(plain) + " in the Paks folder. Remove one of them first.");
                    Move(source, target, done);
                }
            }
            catch { Undo(done); throw; }
        }

        static void Move(string from, string to, List<string[]> log)
        {
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            log.Add(new[] { from, to });
        }

        static void Undo(List<string[]> log)
        {
            for (int i = log.Count - 1; i >= 0; i--)
            {
                Move(log[i][1], log[i][0], new List<string[]>());
                string left = Path.GetDirectoryName(log[i][1]);
                if (left.Contains(@"\_ModManager\backups\") && !Directory.EnumerateFileSystemEntries(left).Any()) Directory.Delete(left);
            }
        }

        // Removing mods

        // Moves the mod to the backups folder, so the player can put it back. Returns the path of the backup.
        public string Remove(Mod mod)
        {
            RequireClosed();
            if (mod.BuiltIn) throw new UserError(mod.Name + " is part of UE4SS, so it can't be removed here. You can turn it off.");
            List<Mod> all = WithParts(mod);
            List<string[]> moved = new List<string[]>();
            string backup = null;
            try { foreach (Mod m in all) { string b = MoveToBackup(m, moved); backup = backup ?? b; } }
            catch { Undo(moved); throw; }
            RemoveLines(all);
            ChangeRecords(all.Select(m => m.Id), new string[0][]);
            SaveProfile(ActiveProfile);
            return backup;
        }

        string MoveToBackup(Mod mod, List<string[]> moved)
        {
            string backup = BackupFolder(mod.Name);
            if (mod.Kind != ModKind.Pak) { Move(Path.Combine(ModsDir, mod.Key), backup, moved); return backup; }
            Directory.CreateDirectory(backup);
            foreach (string f in PakFiles(mod.Key)) Move(f, Path.Combine(backup, Path.GetFileName(f)), moved);
            return backup;
        }

        // Takes mods out of mods.txt.
        void RemoveLines(IEnumerable<Mod> mods)
        {
            HashSet<string> gone = new HashSet<string>(mods.Where(m => m.Kind != ModKind.Pak).Select(m => m.Key), StringComparer.OrdinalIgnoreCase);
            if (gone.Count == 0 || !File.Exists(ModsTxt)) return;
            string old = File.ReadAllText(ModsTxt);
            SaveModsTxt(old, string.Join("\n", old.Split('\n').Where(line =>
            {
                Match m = ModLine.Match(line);
                return !m.Success || !gone.Contains(m.Groups[1].Value);
            })));
        }

        // Profiles

        string ActiveFile { get { return Path.Combine(Data, "active-profile.txt"); } }
        string ProfileFile(string name) { return Path.Combine(ProfileDir, name + ".txt"); }

        public string ActiveProfile
        {
            get
            {
                string name = File.Exists(ActiveFile) ? File.ReadAllText(ActiveFile).Trim() : "";
                return name != "" && IsFileName(name) ? name : "Default";
            }
        }

        public List<string> Profiles()
        {
            List<string> names = Directory.Exists(ProfileDir)
                ? Directory.GetFiles(ProfileDir, "*.txt").Select(Path.GetFileNameWithoutExtension).ToList() : new List<string>();
            if (!names.Contains(ActiveProfile, StringComparer.OrdinalIgnoreCase)) names.Add(ActiveProfile);
            return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        void SaveProfile(string name)
        {
            Directory.CreateDirectory(ProfileDir);
            WriteSafely(ProfileFile(name), string.Join("\r\n", List().Select(m => m.Id + "\t" + (m.Enabled ? "1" : "0"))));
        }

        // After an update a mod can have a new folder or file name. Every profile then gets the new name and keeps its choice.
        void RenameInProfiles(Dictionary<string, string> newIds)
        {
            if (newIds.Count == 0 || !Directory.Exists(ProfileDir)) return;
            foreach (string file in Directory.GetFiles(ProfileDir, "*.txt"))
            {
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<string> lines = new List<string>();
                foreach (string line in File.ReadAllLines(file))
                {
                    int cut = line.LastIndexOf('\t');
                    string id = cut > 0 ? line.Substring(0, cut) : line, now;
                    if (!newIds.TryGetValue(id, out now)) now = id;
                    if (seen.Add(now)) lines.Add(now + line.Substring(id.Length));
                }
                WriteSafely(file, string.Join("\r\n", lines));
            }
        }

        public void CreateProfile(string name)
        {
            RequireClosed();
            name = (name ?? "").Trim();
            if (!IsFileName(name) || name.Length > 60) throw new UserError("That name can't be used. Use up to 60 letters, numbers, spaces or dashes.");
            if (Profiles().Contains(name, StringComparer.OrdinalIgnoreCase)) throw new UserError("There is already a profile called " + name + ".");
            SaveProfile(ActiveProfile);
            SaveProfile(name);
            WriteSafely(ActiveFile, name);
        }

        public void SwitchProfile(string name)
        {
            RequireClosed();
            if (name.Equals(ActiveProfile, StringComparison.OrdinalIgnoreCase)) return;
            SaveProfile(ActiveProfile);
            Load(name);
        }

        public void DeleteProfile(string name)
        {
            RequireClosed();
            string next = Profiles().FirstOrDefault(p => !p.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (next == null) throw new UserError("This is the only profile, so it can't be deleted.");
            if (name.Equals(ActiveProfile, StringComparison.OrdinalIgnoreCase)) Load(next);
            File.Delete(ProfileFile(name));
        }

        void Load(string name)
        {
            if (!File.Exists(ProfileFile(name))) throw new UserError("The profile " + name + " no longer exists.");
            Dictionary<string, bool> saved = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(ProfileFile(name)))
            {
                int cut = line.LastIndexOf('\t');
                if (cut > 0) saved[line.Substring(0, cut)] = line.Substring(cut + 1) == "1";
            }
            // A mod that is not in this profile yet is turned off.
            // A UE4SS tool that is not in this profile stays as it is.
            Dictionary<Mod, bool> wanted = new Dictionary<Mod, bool>();
            foreach (Mod m in List())
            {
                bool on;
                if (!saved.TryGetValue(m.Id, out on)) on = m.BuiltIn && m.Enabled;
                if (on != m.Enabled) wanted[m] = on;
            }
            BackupSaves();
            Apply(wanted);
            WriteSafely(ActiveFile, name);
        }

        // Starting the game

        public void PrepareStart(bool modded)
        {
            RequireClosed();
            BackupSaves();
            string off = ProxyDll + Off;
            if (modded)
            {
                if (File.Exists(ProxyDll)) File.Delete(off);
                else if (File.Exists(off)) File.Move(off, ProxyDll);
            }
            else if (File.Exists(ProxyDll))
            {
                File.Delete(off);
                File.Move(ProxyDll, off);
            }
            foreach (Mod m in List().Where(x => x.Kind == ModKind.Pak && x.Enabled))
                SetPakSuffix(m.Key, modded ? "" : Parked);
        }

        public string BackupSaves()
        {
            if (!Directory.Exists(Saves)) return null;
            FileInfo[] files = new DirectoryInfo(Saves).GetFiles("*.sav");
            if (files.Length == 0) return null;
            string home = Path.Combine(Data, @"backups\saves");
            Directory.CreateDirectory(home);
            Regex stamp = new Regex(@"^\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d(-\d+)?$");
            List<DirectoryInfo> old = new DirectoryInfo(home).GetDirectories().Where(d => stamp.IsMatch(d.Name))
                .OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
            Func<FileInfo, string> sign = f => f.Name + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;
            if (old.Count > 0 && new HashSet<string>(old.Last().GetFiles().Select(sign)).SetEquals(files.Select(sign))) return old.Last().FullName;

            string target = FreePath(Path.Combine(home, Stamp()));
            string partial = target + ".partial";
            Directory.CreateDirectory(partial);
            foreach (FileInfo f in files) f.CopyTo(Path.Combine(partial, f.Name), true);
            Directory.Move(partial, target);
            foreach (DirectoryInfo d in old.Take(old.Count + 1 - SaveBackupsKept)) d.Delete(true);
            return target;
        }

        static string Stamp() { return DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"); }

        static string FreePath(string path)
        {
            string p = path;
            for (int i = 2; Directory.Exists(p); i++) p = path + "-" + i;
            return p;
        }

        // Adding mods from a zip

        internal static bool IsFileName(string s)
        {
            return s.Length > 0 && s.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !s.EndsWith(".") && !s.EndsWith(" ") && !s.StartsWith(" ")
                && !Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", RegexOptions.IgnoreCase);
        }

        static void CheckZip(ZipArchive zip)
        {
            foreach (ZipArchiveEntry e in zip.Entries)
                if (!e.FullName.Replace('\\', '/').TrimEnd('/').Split('/').All(IsFileName))
                    throw new UserError("This zip has an unsafe file path in it, so it was not added:\n" + e.FullName);
            if (zip.Entries.Sum(e => e.Length) > MaxUnpacked) throw new UserError("This zip is too large to add (over 8 GB unpacked).");
        }

        public ImportPlan Inspect(string zipPath)
        {
            ImportPlan plan = new ImportPlan { ZipPath = zipPath };
            List<string> entries = new List<string>();
            Dictionary<string, string> versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (ZipArchive zip = ZipFile.OpenRead(zipPath))
                {
                    CheckZip(zip);
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        if (!n.EndsWith("/")) entries.Add(n);
                        if (Regex.IsMatch(n, @"(^|/)VERSION\.txt$", RegexOptions.IgnoreCase))
                            using (StreamReader r = new StreamReader(e.Open())) versions[n] = ReadVersion(r);
                    }
                }
            }
            catch (InvalidDataException)
            {
                throw new UserError("This file is not a zip that can be read. If it is a .rar or .7z, unpack it and zip the mod folder.");
            }

            ModName zipFile = new ModName(Path.GetFileNameWithoutExtension(zipPath));
            string zipName = zipFile.Title.Trim(' ', '.');
            List<string> roots = entries.Select(e => Regex.Match(e, @"^((?:.*/)?)(?:scripts/main\.lua|dlls/main\.dll)$", RegexOptions.IgnoreCase))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r.Length).ToList();
            List<string> taken = new List<string>();
            foreach (string root in roots)
            {
                if (taken.Any(t => root.StartsWith(t, StringComparison.OrdinalIgnoreCase))) continue;
                taken.Add(root);
                string name = root == "" ? zipName : root.TrimEnd('/').Split('/').Last();
                if (name.Equals("Mods", StringComparison.OrdinalIgnoreCase)) name = zipName;
                if (!IsFileName(name)) throw new UserError("The mod name in this zip can't be used as a folder name.");
                if (BuiltIns.Contains(name) || name.Equals("shared", StringComparison.OrdinalIgnoreCase)) { plan.Skipped.Add(name + " (part of UE4SS)"); continue; }
                if (plan.Items.Any(i => i.Key.Equals(name, StringComparison.OrdinalIgnoreCase))) { plan.Skipped.Add(root + " (second copy of " + name + ")"); continue; }
                ImportItem item = new ImportItem { Kind = ModKind.Lua, Name = name, Key = name };
                if (!versions.TryGetValue(root + "VERSION.txt", out item.Version)) item.Version = "";
                foreach (string e in entries.Where(x => x.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
                {
                    string rel = e.Substring(root.Length);
                    // Skip enabled.txt, because UE4SS would then load the mod even when it is turned off.
                    if (rel.Equals("enabled.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) item.Kind = ModKind.Cpp;
                    item.Files[e] = rel;
                }
                plan.Items.Add(item);
            }

            foreach (string e in entries.Where(x => !taken.Any(t => x.StartsWith(t, StringComparison.OrdinalIgnoreCase))))
            {
                string file = e.Split('/').Last();
                Match shared = Regex.Match(e, @"(?:^|/)Mods/shared/(.+)$", RegexOptions.IgnoreCase);
                if (shared.Success) { plan.Shared[e] = shared.Groups[1].Value; continue; }
                if (Regex.IsMatch(file, @"^(dwmapi|UE4SS)\.dll$", RegexOptions.IgnoreCase)) { plan.Skipped.Add(file + " (UE4SS itself is not changed)"); continue; }
                if (!file.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = file.Substring(0, file.Length - 4);
                if (GamePak.IsMatch(stem)) { plan.Skipped.Add(file + " (has the name of a game file)"); continue; }
                string folder = Regex.IsMatch(e, @"(^|/)LogicMods/", RegexOptions.IgnoreCase) ? "LogicMods" : "~mods";
                string key = folder + "\\" + stem;
                if (plan.Items.Any(i => i.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) { plan.Skipped.Add(e + " (second copy)"); continue; }
                ImportItem item = new ImportItem { Kind = ModKind.Pak, Name = stem, Key = key };
                string stemPath = e.Substring(0, e.Length - 4);
                foreach (string ext in PakExts)
                {
                    string part = entries.FirstOrDefault(x => x.Equals(stemPath + ext, StringComparison.OrdinalIgnoreCase));
                    if (part != null) item.Files[part] = stem + ext;
                }
                plan.Items.Add(item);
            }
            if (plan.Items.Count == 0)
                throw new UserError("No mod was found in this zip. It needs a folder with Scripts\\main.lua or dlls\\main.dll, or a .pak file."
                    + (plan.Skipped.Count > 0 ? "\n\nSkipped: " + string.Join(", ", plan.Skipped) : ""));
            foreach (ImportItem item in plan.Items.Where(i => i.Version == ""))
            {
                item.Version = new ModName(item.Name).Version;
                if (item.Version == "") item.Version = zipFile.Version;
            }
            FindInstalled(plan);
            return plan;
        }

        // Finds the installed mods that the mods in the zip are a new version of.
        void FindInstalled(ImportPlan plan)
        {
            List<Mod> installed = List().Where(m => !m.BuiltIn).ToList();
            foreach (ImportItem item in plan.Items)
            {
                bool pak = item.Kind == ModKind.Pak;
                ModName name = new ModName(item.Name);
                // If the zip has two mods with this name, they are variants. Only the exact name counts then.
                bool variants = plan.Items.Count(i => (i.Kind == ModKind.Pak) == pak && new ModName(i.Name).Base == name.Base) > 1;
                foreach (Mod m in installed.Where(x => (x.Kind == ModKind.Pak) == pak))
                {
                    ModName other = new ModName(m.Name);
                    if (m.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)) item.Replaces.Add(m);
                    else if (variants || other.Base != name.Base) continue;
                    // The same pak in another folder is a copy that was put there by hand or by another mod manager.
                    else if (m.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase) || (name.Sure && other.Sure)) item.Replaces.Add(m);
                    else item.Similar.Add(m);
                }
                if (item.Exists) item.Similar.Clear();
            }
            // A new version can bring its pak under a new name. The pak of the old version has to go then.
            Dictionary<string, string[]> records = ReadRecords();
            ImportItem firstPak = plan.Items.FirstOrDefault(i => i.Kind == ModKind.Pak);
            if (firstPak == null) return;
            HashSet<string> updated = new HashSet<string>(plan.Items.Where(i => i.Kind != ModKind.Pak).SelectMany(i => i.Replaces).Select(m => m.Key), StringComparer.OrdinalIgnoreCase);
            foreach (Mod m in installed.Where(x => x.Owner != null && updated.Contains(x.Owner) && records.ContainsKey(x.Id)))
                if (!plan.Items.Any(i => i.Replaces.Contains(m))) firstPak.Replaces.Add(m);
        }

        List<string> PakFiles(string key)
        {
            return PakExts.SelectMany(x => new[] { "", Off, Parked }.Select(s => Path.Combine(Paks, key) + x + s)).Where(File.Exists).ToList();
        }

        public void Import(ImportPlan plan)
        {
            RequireClosed();
            if (plan.Items.Any(i => i.Kind != ModKind.Pak) && !Directory.Exists(ModsDir))
                throw new UserError("This mod needs UE4SS, which is not installed in the game folder. Click Updates to install it.");
            BackupSaves();
            bool vanilla = IsVanilla;
            string staging = FreePath(Path.Combine(Data, "staging"));
            try
            {
                using (ZipArchive zip = ZipFile.OpenRead(plan.ZipPath))
                {
                    // Unpack everything to a temporary folder first. If the zip is broken, the game folder stays unchanged.
                    Dictionary<string, ZipArchiveEntry> byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    foreach (ZipArchiveEntry e in zip.Entries) byName[e.FullName.Replace('\\', '/')] = e;
                    for (int i = 0; i < plan.Items.Count; i++)
                        foreach (KeyValuePair<string, string> f in plan.Items[i].Files)
                            Unpack(byName[f.Key], Path.Combine(staging, i.ToString()), f.Value);
                    foreach (KeyValuePair<string, string> f in plan.Shared) Unpack(byName[f.Key], Path.Combine(staging, "shared"), f.Value);
                }
                Dictionary<ImportItem, bool> wanted = new Dictionary<ImportItem, bool>();
                List<ImportItem> folders = plan.Items.Where(i => i.Kind != ModKind.Pak).ToList();
                ImportItem owner = folders.Count == 1 ? folders[0] : null;
                foreach (ImportItem item in folders.Concat(plan.Items.Where(i => i.Kind == ModKind.Pak)))
                    wanted[item] = item.Exists ? item.Replaces.Any(m => m.Enabled) : owner == null || item == owner || wanted[owner];

                // Either every part is replaced or none is.
                List<string[]> moved = new List<string[]>();
                try
                {
                    foreach (ImportItem item in plan.Items)
                    {
                        string from = Path.Combine(staging, plan.Items.IndexOf(item).ToString());
                        foreach (Mod old in item.Replaces)
                        {
                            string backup = MoveToBackup(old, moved);
                            if (item.Kind != ModKind.Pak) KeepSettings(backup, from);
                        }
                        // Files that are in the way but are not a working mod, such as an empty folder.
                        Mod rest = new Mod { Kind = item.Kind, Name = item.Name, Key = item.Key };
                        if (item.Kind == ModKind.Pak ? PakFiles(item.Key).Count > 0 : Directory.Exists(Path.Combine(ModsDir, item.Key))) MoveToBackup(rest, moved);
                        if (item.Kind != ModKind.Pak) { Move(from, Path.Combine(ModsDir, item.Key), moved); continue; }
                        string folder = Path.GetDirectoryName(Path.Combine(Paks, item.Key));
                        Directory.CreateDirectory(folder);
                        foreach (string f in Directory.GetFiles(from)) Move(f, Path.Combine(folder, Path.GetFileName(f)), moved);
                    }
                }
                catch { Undo(moved); throw; }

                HashSet<string> ids = new HashSet<string>(plan.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (ImportItem item in plan.Items)
                    foreach (Mod old in item.Replaces.Where(m => !ids.Contains(m.Id))) renamed[old.Id] = item.Id;
                RemoveLines(plan.Items.SelectMany(i => i.Replaces).Where(m => renamed.ContainsKey(m.Id)));
                RenameInProfiles(renamed);
                ChangeRecords(renamed.Keys, plan.Items.Select(i => new[] { i.Id, i.Version, i.Kind == ModKind.Pak && owner != null ? owner.Key : "" }));
                string sharedFrom = Path.Combine(staging, "shared");
                if (Directory.Exists(sharedFrom))
                    foreach (string file in Directory.GetFiles(sharedFrom, "*", SearchOption.AllDirectories))
                    {
                        string target = Path.Combine(ModsDir, "shared", file.Substring(sharedFrom.Length + 1));
                        // Keep a shared file that already exists, because other mods use it.
                        if (File.Exists(target)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        File.Move(file, target);
                    }
                Apply(wanted.ToDictionary(w => new Mod { Kind = w.Key.Kind, Name = w.Key.Name, Key = w.Key.Key }, w => w.Value), vanilla);
                SaveProfile(ActiveProfile);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }

        static void Unpack(ZipArchiveEntry entry, string folder, string rel)
        {
            string home = Path.GetFullPath(folder) + "\\";
            string target = Path.GetFullPath(Path.Combine(home, rel.Replace('/', '\\')));
            if (!target.StartsWith(home, StringComparison.OrdinalIgnoreCase)) throw new UserError("This zip has an unsafe file path in it.");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            // The size was checked before, so the file has to have exactly that size.
            long left = entry.Length;
            byte[] part = new byte[81920];
            using (Stream from = entry.Open())
            using (FileStream to = File.Create(target))
                for (int n; left >= 0 && (n = from.Read(part, 0, part.Length)) > 0; left -= n) to.Write(part, 0, n);
            if (left != 0) throw new UserError("This zip is damaged, so it was not added:\n" + entry.FullName);
            File.SetLastWriteTime(target, entry.LastWriteTime.DateTime);
        }

        string BackupFolder(string name)
        {
            string p = FreePath(Path.Combine(Data, @"backups\mods", name + "_" + Stamp()));
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            return p;
        }

        // Copies the files that the new version does not have, such as settings and progress the mod saved itself.
        static void KeepSettings(string old, string fresh)
        {
            foreach (string file in Directory.GetFiles(old, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(old.Length + 1);
                if (!Regex.IsMatch(rel, @"\.(txt|json|ini|cfg|sav)$", RegexOptions.IgnoreCase)) continue;
                if (Regex.IsMatch(rel, @"^(enabled|VERSION|README)\.txt$", RegexOptions.IgnoreCase)) continue;
                string target = Path.Combine(fresh, rel);
                if (File.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }
    }
}
