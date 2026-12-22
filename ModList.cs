// Writes the mod list (mods.json) for a folder with mod zips, so that the folder can go on a website.
// Run it with: RogueCoreModManager.exe --make-list "C:\folder with zips"
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Web.Script.Serialization;

namespace RogueCoreModManager
{
    public static class ModList
    {
        public const string FileName = "mods.json";

        // Lists the newest zip of each mod. Returns the mods in the list.
        public static List<Offer> Make(string folder)
        {
            List<Offer> mods = Updates.FolderOffers(folder);
            if (mods.Count == 0) throw new UserError("There is no mod zip in " + folder + ".");
            JavaScriptSerializer json = new JavaScriptSerializer();
            List<string> lines = new List<string>();
            foreach (Offer o in mods)
            {
                string inside = VersionInside(o);
                if (o.Version == "") o.Version = inside;
                if (!Updates.IsVersion(o.Version)) throw new UserError(o.File + " has no version. Give it a name such as " + o.Title + "-1.0.0.zip.");
                o.Sha256 = Game.Hash(o.Url);
                lines.Add("  { \"name\": " + json.Serialize(o.Title) + ", \"version\": " + json.Serialize(o.Version) + ", \"url\": " + json.Serialize(Uri.EscapeDataString(o.File))
                    + ", \"size\": " + o.Size + ", \"sha256\": \"" + o.Sha256 + "\" }");
            }
            string path = Path.Combine(folder, FileName), text = "{ \"mods\": [\r\n" + string.Join(",\r\n", lines) + "\r\n] }\r\n";
            // An unchanged list keeps its date, so that sync tools don't upload it again.
            if (!File.Exists(path) || File.ReadAllText(path) != text) Game.WriteSafely(path, text);
            return mods;
        }

        // Also makes sure that the zip is complete.
        static string VersionInside(Offer o)
        {
            try
            {
                using (ZipArchive zip = ZipFile.OpenRead(o.Url))
                {
                    ZipArchiveEntry e = zip.Entries.FirstOrDefault(x => x.Name.Equals("VERSION.txt", StringComparison.OrdinalIgnoreCase));
                    if (e == null) return "";
                    using (StreamReader r = new StreamReader(e.Open())) return (r.ReadLine() ?? "").Trim();
                }
            }
            catch (InvalidDataException) { throw new UserError(o.File + " is damaged or not finished yet."); }
        }

        // For scripts: no windows, a text for each mod, and exit code 1 if it failed.
        public static int Run(string folder)
        {
            try
            {
                foreach (Offer o in Make(Path.GetFullPath(folder))) Console.WriteLine(o.Title + " " + o.Version);
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
    }
}
