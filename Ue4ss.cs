// Installs, updates and restores UE4SS, the mod loader that Lua and C++ mods need.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RogueCoreModManager
{
    public partial class Game
    {
        const int Ue4ssBackupsKept = 2;
        const string KeybindsFile = @"ue4ss\Mods\Keybinds\Scripts\main.lua";

        static readonly Regex LogLine = new Regex(@"UE4SS - (v\d+(?:\.\d+)*).*? - Git SHA #([0-9a-f]{7,40})");
        static readonly Regex Sha = new Regex(@"-g([0-9a-f]{7,40})$");
        static readonly Regex IniLine = new Regex(@"^\s*([^;=\[\s][^=]*?)\s*=\s*(.*?)\s*$");
        static readonly Regex IniSection = new Regex(@"^\s*\[(.+?)\]\s*$");

        // The larger build for people who make mods. It comes with a file that the normal build does not have.
        public bool Ue4ssDev { get { return File.Exists(Path.Combine(Ue4ss, "UE4SS.pdb")); } }

        // The installed build, such as "v4.0.0-35-g02d1208f". Empty if it can't be told.
        public string Ue4ssBuild(UpdateState state)
        {
            FileInfo dll = new FileInfo(Path.Combine(Ue4ss, "UE4SS.dll"));
            if (!dll.Exists) return "";
            if (state.Build != "" && state.DllStamp == DllStamp()) return state.Build;
            // The app did not install this build, so look in the log that UE4SS wrote when the game last ran.
            FileInfo log = new FileInfo(Path.Combine(Ue4ss, "UE4SS.log"));
            if (!log.Exists || log.LastWriteTimeUtc < dll.CreationTimeUtc) return "";
            try
            {
                using (StreamReader r = new StreamReader(new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    for (int i = 0; i < 100; i++)
                    {
                        string line = r.ReadLine();
                        if (line == null) break;
                        Match m = LogLine.Match(line);
                        if (m.Success) return m.Groups[1].Value + "-g" + m.Groups[2].Value;
                    }
            }
            catch (IOException) { }
            return "";
        }

        // The log only tells the version and the commit, so "v4.0.0-g02d1208" and "v4.0.0-35-g02d1208f" are the same build.
        public static bool SameBuild(string a, string b)
        {
            if (a == "" || b == "") return false;
            Match x = Sha.Match(a), y = Sha.Match(b);
            if (!x.Success || !y.Success) return a == b;
            string p = x.Groups[1].Value, q = y.Groups[1].Value;
            return p.StartsWith(q) || q.StartsWith(p);
        }

        string DllStamp()
        {
            FileInfo f = new FileInfo(Path.Combine(Ue4ss, "UE4SS.dll"));
            return f.Exists ? f.Length + "|" + f.LastWriteTimeUtc.Ticks : "";
        }

        public void InstallUe4ss(string zipPath, string build, UpdateState state)
        {
            RequireClosed();
            string staging = FreePath(Path.Combine(Data, "staging"));
            try
            {
                try
                {
                    using (ZipArchive zip = ZipFile.OpenRead(zipPath))
                    {
                        CheckZip(zip);
                        foreach (ZipArchiveEntry e in zip.Entries)
                        {
                            string n = e.FullName.Replace('\\', '/');
                            if (n.EndsWith("/")) continue;
                            if (!n.Equals("dwmapi.dll", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("ue4ss/", StringComparison.OrdinalIgnoreCase))
                                throw new UserError("This UE4SS build has a file the app does not know, so it was not installed:\n" + n);
                            Unpack(e, staging, n);
                        }
                    }
                }
                catch (InvalidDataException) { throw new UserError("The UE4SS download is broken. Try again."); }
                PlaceUe4ss(staging, build, state);
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        public bool CanGoBack(UpdateState state) { return state.PreviousFolder != "" && Directory.Exists(state.PreviousFolder); }

        // Puts the previous build back, and stays on it.
        public void GoBackUe4ss(UpdateState state)
        {
            RequireClosed();
            if (!CanGoBack(state)) throw new UserError("There is no previous UE4SS build to go back to.");
            string staging = FreePath(Path.Combine(Data, "staging")), build = state.PreviousBuild;
            try
            {
                foreach (string rel in FilesIn(state.PreviousFolder))
                {
                    string copy = Path.Combine(staging, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    File.Copy(Path.Combine(state.PreviousFolder, rel), copy);
                }
                PlaceUe4ss(staging, build, state);
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            state.Channel = build == "" ? "" : "only";
            state.Only = build;
            SaveState(state);
        }

        static List<string> FilesIn(string folder)
        {
            return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => f.Substring(folder.Length + 1)).ToList();
        }

        // Moves the files of a build into the game. The files they replace go to the backups folder.
        // Other mods, the mod list and the player's settings stay.
        void PlaceUe4ss(string from, string build, UpdateState state)
        {
            List<string> files = FilesIn(from);
            if (!files.Contains("dwmapi.dll", StringComparer.OrdinalIgnoreCase) || !files.Contains(@"ue4ss\UE4SS.dll", StringComparer.OrdinalIgnoreCase))
                throw new UserError("The files of this UE4SS build are not complete, so it was not installed.");
            BackupSaves();
            bool had = HasUe4ss;
            string oldBuild = Ue4ssBuild(state), home = Path.Combine(Data, @"backups\ue4ss");
            string backup = FreePath(Path.Combine(home, (oldBuild == "" ? "unknown" : oldBuild) + "_" + Stamp()));

            string settings = @"ue4ss\UE4SS-settings.ini", oldSettings = Path.Combine(Win64, settings), newSettings = Path.Combine(from, settings);
            if (File.Exists(oldSettings) && File.Exists(newSettings))
                File.WriteAllText(newSettings, MergeSettings(File.ReadAllText(oldSettings), File.ReadAllText(newSettings)), new UTF8Encoding(false));

            string keybinds = Path.Combine(from, KeybindsFile), keybindsHash = File.Exists(keybinds) ? Hash(keybinds) : "";
            Dictionary<string, bool> newTools = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string list = Path.Combine(from, @"ue4ss\Mods\mods.txt");
            if (File.Exists(list) && File.Exists(ModsTxt))
            {
                Dictionary<string, bool> now = ReadModsTxt();
                foreach (KeyValuePair<string, bool> tool in ReadModsTxt(list).Where(t => !now.ContainsKey(t.Key))) newTools[tool.Key] = tool.Value;
            }

            List<string[]> moved = new List<string[]>();
            try
            {
                foreach (string rel in files)
                {
                    string target = Path.Combine(Win64, rel);
                    // After Start vanilla this file has another name. Keep that name, so that the game stays vanilla.
                    if (rel.Equals("dwmapi.dll", StringComparison.OrdinalIgnoreCase) && !File.Exists(target) && File.Exists(target + Off)) target += Off;
                    if (File.Exists(target))
                    {
                        if (IsPlayersFile(rel, target, state)) continue;
                        string kept = Path.Combine(backup, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(kept));
                        Move(target, kept, moved);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    Move(Path.Combine(from, rel), target, moved);
                }
                if (newTools.Count > 0) WriteModsTxt(newTools);
            }
            catch
            {
                Undo(moved);
                if (Directory.Exists(backup) && FilesIn(backup).Count == 0) Directory.Delete(backup, true);
                throw;
            }
            state.PreviousBuild = had ? oldBuild : "";
            state.PreviousFolder = had ? backup : "";
            state.Build = build;
            state.DllStamp = DllStamp();
            if (keybindsHash != "") state.Keybinds = keybindsHash;
            SaveState(state);

            Regex stamp = new Regex(@"_(\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d(-\d+)?)$");
            if (!Directory.Exists(home)) return;
            foreach (DirectoryInfo d in new DirectoryInfo(home).GetDirectories().Where(x => stamp.IsMatch(x.Name))
                
                .Where(x => !x.FullName.Equals(state.PreviousFolder, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => stamp.Match(x.Name).Groups[1].Value, StringComparer.Ordinal).Skip(had ? Ue4ssBackupsKept - 1 : Ue4ssBackupsKept)) d.Delete(true);
        }

        // Files that an update leaves alone: the list of mods, the load order, and hotkeys if the player changed them.
        static bool IsPlayersFile(string rel, string target, UpdateState state)
        {
            if (Regex.IsMatch(rel, @"^ue4ss\\Mods\\.*\.txt$", RegexOptions.IgnoreCase)) return true;
            return rel.Equals(KeybindsFile, StringComparison.OrdinalIgnoreCase) && Hash(target) != state.Keybinds;
        }

        internal static string Hash(string file)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream f = File.OpenRead(file)) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        // Takes the settings file of the new build and puts the player's values in it.
        public static string MergeSettings(string old, string fresh)
        {
            string newline = fresh.Contains("\r\n") ? "\r\n" : "\n";
            // The settings of the player: section, name, value.
            List<string[]> left = new List<string[]>();
            string section = "";
            foreach (string line in old.Replace("\r\n", "\n").Split('\n'))
            {
                Match s = IniSection.Match(line), v = IniLine.Match(line);
                if (s.Success) section = s.Groups[1].Value;
                else if (v.Success) left.Add(new[] { section, v.Groups[1].Value, v.Groups[2].Value });
            }
            List<string> lines = new List<string>();
            section = "";
            // Adds what the player has in this section and the new file does not have, such as an extra mods folder.
            Action finish = () =>
            {
                int at = lines.Count;
                while (at > 0 && lines[at - 1].Trim() == "") at--;
                foreach (string[] x in left.Where(x => x[0].Equals(section, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    lines.Insert(at++, x[1] + " = " + x[2]);
                    left.Remove(x);
                }
            };
            foreach (string line in fresh.Replace("\r\n", "\n").Split('\n'))
            {
                Match s = IniSection.Match(line), v = IniLine.Match(line);
                if (s.Success) { finish(); section = s.Groups[1].Value; }
                List<string[]> mine = !v.Success ? new List<string[]>() : left.Where(x => x[0].Equals(section, StringComparison.OrdinalIgnoreCase)
                    && x[1].Equals(v.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).ToList();
                // A name that starts with + or - can be there more than once, so its values are added, not replaced.
                if (v.Success && "+-".Contains(v.Groups[1].Value[0]))
                {
                    left.RemoveAll(x => mine.Contains(x) && x[2] == v.Groups[2].Value);
                    mine.Clear();
                }
                if (mine.Count == 0) { lines.Add(line); continue; }
                string value = mine.Last()[2];
                lines.Add(value == v.Groups[2].Value ? line : v.Groups[1].Value + " = " + value);
                foreach (string[] x in mine) left.Remove(x);
            }
            finish();
            foreach (string name in left.Select(x => x[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                lines.Add("");
                lines.Add("[" + name + "]");
                section = name;
                finish();
            }
            return string.Join(newline, lines);
        }
    }
}
