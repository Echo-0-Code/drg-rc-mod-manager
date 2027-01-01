// Finds and downloads new versions of UE4SS and of mods.
// UE4SS always comes from its own GitHub page. Mods come from the sources that the player added.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace RogueCoreModManager
{
    // What the player chose and what the app installed. Saved in _ModManager\updates.json.
    public class UpdateState
    {
        public string Channel = "";         // Which UE4SS to use: "newest", "stable", "only" (the build in Only), or "" to leave it alone.
        public string Only = "";
        public string Build = "", DllStamp = "", Keybinds = "";    // The build the app installed, and how to see that its files changed.
        public string PreviousBuild = "", PreviousFolder = "";
        public bool AskFirst;               // Show new mod versions, but don't install them.
        public List<Source> Sources = new List<Source>();
    }

    public class Source
    {
        public string Address = "";
        public List<Bound> Mods = new List<Bound>();
    }

    // A mod that was installed from a source.
    public class Bound
    {
        public string Key = "", Title = "";    // Key finds the mod in the source again.
        public string Mark = "", Version = ""; // The file in the source, and the version the source gives it.
        public string Installed = "";          // The version in the list of mods right after it was installed.
        public string Zip = "", OldMark = "", OldVersion = "", OldZip = "";
        public string Skip = "";               // The player went back from this file, so it is not installed again.
        public List<string> Ids = new List<string>();

        public bool Has(Mod mod) { return Ids.Any(id => Same(id, mod.Id)); }

        // The folder or pak may have another version in its name now.
        static bool Same(string a, string b)
        {
            if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
            string[] x = a.Split('\t'), y = b.Split('\t');
            ModName m = new ModName(x.Last().Split('\\').Last()), n = new ModName(y.Last().Split('\\').Last());
            return x[0] == y[0] && m.Sure && n.Sure && m.Base == n.Base;
        }
    }

    // A mod that a source has.
    public class Offer
    {
        public string Key, Title, Version = "", Mark, Url, File, Sha256 = "";
        public long Size;
        public DateTime Date;
    }

    public class Build
    {
        public string Name, Url, Sha256;
        public long Size;
        public DateTime Date;
    }

    public class Update
    {
        public string Name, From = "", To = "";
        public Build Build;         // Set if this is an update of UE4SS.
        public string Source;       // Set if this is a mod.
        public Offer Offer;
        public Bound Bound;         // Null if the mod is new from this source.
        public string File;         // Set after the download.
    }

    public static class Web
    {
        internal static string Start = "https://";    // The tests change this, because their server on this PC has no certificate.

        const string Ask = "<?xml version=\"1.0\" encoding=\"utf-8\"?><propfind xmlns=\"DAV:\"><prop><resourcetype/><getcontentlength/><getlastmodified/><getetag/></prop></propfind>";

        public static Stream Open(string url, Logins logins) { return Open(url, logins, false); }

        // Asks for the files in a web folder with WebDAV, which most file servers know.
        public static Stream List(string url, Logins logins) { return Open(url, logins, true); }

        static Stream Open(string url, Logins logins, bool list)
        {
            // Without this line, .NET uses old encryption that GitHub refuses.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            for (int hop = 0; hop < 6; hop++)
            {
                if (!url.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) throw new UserError("The app only downloads from https links, so it did not open this one:\n" + url);
                Uri at = new Uri(url);
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(at);
                request.UserAgent = "RogueCoreModManager";
                request.AllowAutoRedirect = false;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 30000;
                // Looked up again after each redirect, so a login never goes to another server.
                Login login = logins.Find(at);
                if (login != null) request.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(login.Name + ":" + login.Password));
                HttpWebResponse answer;
                try
                {
                    if (list)
                    {
                        request.Method = "PROPFIND";
                        request.ContentType = "application/xml; charset=utf-8";
                        request.Headers["Depth"] = "1";
                        request.Headers["X-Requested-With"] = "XMLHttpRequest";    // Nextcloud refuses the question without it.
                        byte[] ask = Encoding.UTF8.GetBytes(Ask);
                        request.ContentLength = ask.Length;
                        using (Stream s = request.GetRequestStream()) s.Write(ask, 0, ask.Length);
                    }
                    answer = (HttpWebResponse)request.GetResponse();
                }
                catch (WebException e)
                {
                    HttpWebResponse error = e.Response as HttpWebResponse;
                    int status = error == null ? 0 : (int)error.StatusCode;
                    if (error != null) error.Close();
                    if ((status == 403 || status == 429) && at.Host == "api.github.com") throw new UserError("GitHub only answers 60 checks an hour. Try again later.");
                    if (status == 401) throw new LoginNeeded(at, login != null);
                    if (list && (status == 400 || status == 405 || status == 501)) throw new UserError(NoFolder(url));
                    if (status == 404) throw new UserError("Nothing was found at " + at.Host + at.AbsolutePath + ".");
                    throw new UserError("Could not download from " + at.Host + ": " + e.Message);
                }
                if ((int)answer.StatusCode < 300) return answer.GetResponseStream();
                string to = answer.Headers["Location"];
                answer.Close();
                if (to == null) break;
                Uri next;
                if (!Uri.TryCreate(at, to, out next)) break;
                url = next.AbsoluteUri;
            }
            throw new UserError("Could not open this link:\n" + url);
        }

        public static string NoFolder(string url)
        {
            return "The server does not show the app which files are in this folder:\n" + url + "\nIf the server has a WebDAV link for the folder, use that. A link to a mod list works too.";
        }
    }

    public partial class Game
    {
        string StateFile { get { return Path.Combine(Data, "updates.json"); } }

        public UpdateState LoadState()
        {
            if (!File.Exists(StateFile)) return new UpdateState();
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<UpdateState>(File.ReadAllText(StateFile)) ?? new UpdateState(); }
            catch (Exception e)
            {
                if (!(e is ArgumentException || e is InvalidOperationException)) throw;
                // The file is damaged. Without it the app installs no updates, which is safe.
                File.Copy(StateFile, StateFile + ".damaged", true);
                return new UpdateState();
            }
        }

        public void SaveState(UpdateState state)
        {
            Directory.CreateDirectory(Data);
            WriteSafely(StateFile, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(state));
        }
    }

    public class Updates
    {
        const string Ue4ssRepo = "UE4SS-RE/RE-UE4SS";
        const long MaxText = 32L * 1024 * 1024, MaxBuild = 300L * 1024 * 1024, MaxMod = 4L * 1024 * 1024 * 1024;

        // The tests replace this, so that they don't need the internet.
        public Func<string, Stream> Open, List;
        public Logins Logins = new Logins(Program.LoginsFile);
        readonly Game game;
        readonly HashSet<string> fresh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // Folders with downloads since the app started.

        public Updates(Game g)
        {
            game = g;
            Open = url => Web.Open(url, Logins);
            List = url => Web.List(url, Logins);
        }

        string Downloads { get { return Path.Combine(game.Data, "downloads"); } }

        // Reading answers

        string ReadText(string address)
        {
            return Encoding.UTF8.GetString(ReadAll(Open(address))).TrimStart('\uFEFF');
        }

        static byte[] ReadAll(Stream s)
        {
            using (s)
            using (MemoryStream m = new MemoryStream())
            {
                try { Copy(s, m, MaxText); }
                catch (WebException e) { throw new UserError("The connection was lost: " + e.Message); }
                catch (IOException e) { throw new UserError("The connection was lost: " + e.Message); }
                return m.ToArray();
            }
        }

        static long Copy(Stream from, Stream to, long max)
        {
            byte[] part = new byte[81920];
            long total = 0;
            for (int n; (n = from.Read(part, 0, part.Length)) > 0; )
            {
                total += n;
                if (total > max) throw new UserError("The download is larger than expected, so it was stopped.");
                to.Write(part, 0, n);
            }
            return total;
        }

        object Json(string address)
        {
            string text = ReadText(address);
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(text); }
            catch (Exception e)
            {
                if (!(e is ArgumentException || e is InvalidOperationException)) throw;
                throw new UserError("The answer from this address can't be read:\n" + address);
            }
        }

        static object Get(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        static string Text(object o, string key) { return Convert.ToString(Get(o, key), CultureInfo.InvariantCulture) ?? ""; }

        static object[] Items(object o) { return o as object[] ?? new object[0]; }

        static DateTime Date(object o, string key)
        {
            DateTime d;
            return DateTime.TryParse(Text(o, key), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) ? d : DateTime.MinValue;
        }

        static long Number(object o, string key)
        {
            long n;
            return long.TryParse(Text(o, key), out n) ? n : 0;
        }

        // GitHub gives the hash of a file as "sha256:...". Older files have none.
        static string Digest(object asset)
        {
            Match m = Regex.Match(Text(asset, "digest"), "^sha256:([0-9a-fA-F]{64})$");
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
        }

        // This app

        const string AppRepo = "Echo-0-Code/drg-rc-mod-manager", AppFile = "RogueCoreModManager.exe";
        public const string AppPage = "https://github.com/" + AppRepo + "/releases/latest";

        // The version of a newer release of this app, or "". The app only tells the player about it.
        public string NewerApp(string installed)
        {
            object release = Json("https://api.github.com/repos/" + AppRepo + "/releases/latest");
            string version = Regex.Match(Text(release, "tag_name"), @"^v(\d+(\.\d+)+)$").Groups[1].Value;
            // The file is added a few minutes after the release.
            bool ready = Items(Get(release, "assets")).Any(a => Text(a, "name") == AppFile);
            return ready && ModName.Compare(version, installed) > 0 ? version : "";
        }

        // UE4SS

        List<Build> Builds(string release)
        {
            object answer = Json("https://api.github.com/repos/" + Ue4ssRepo + "/releases/" + release);
            List<Build> builds = new List<Build>();
            foreach (object a in Items(Get(answer, "assets")))
            {
                Match m = Regex.Match(Text(a, "name"), @"^(zDEV-)?UE4SS_(v\d[\w.-]*)\.zip$");
                if (!m.Success || m.Groups[1].Success != game.Ue4ssDev) continue;
                Build b = new Build { Name = m.Groups[2].Value, Url = Text(a, "browser_download_url"), Sha256 = Digest(a), Size = Number(a, "size"), Date = Date(a, "created_at") };
                if (b.Sha256 != "" && b.Url.StartsWith("https://github.com/" + Ue4ssRepo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) builds.Add(b);
            }
            return builds.OrderByDescending(b => b.Date).ToList();
        }

        // Every build that can still be downloaded, newest first. The "experimental2" release keeps the older ones.
        public List<Build> AllBuilds()
        {
            List<Build> all = Builds("latest").Concat(Builds("tags/experimental-latest")).ToList();
            try { all.AddRange(Builds("tags/experimental2")); }
            catch (UserError) { if (all.Count == 0) throw; }
            return all.GroupBy(b => b.Name).Select(g => g.First()).OrderByDescending(b => b.Date).ToList();
        }

        // The build that the player wants and does not have yet, or null.
        Update FindUe4ss(UpdateState state)
        {
            string now = game.HasUe4ss ? game.Ue4ssBuild(state) : "";
            Build b = null;
            if (state.Channel == "newest") b = Builds("tags/experimental-latest").FirstOrDefault();
            else if (state.Channel == "stable") b = Builds("latest").FirstOrDefault();
            else if (state.Channel == "only" && !Game.SameBuild(state.Only, now))
            {
                b = AllBuilds().FirstOrDefault(x => Game.SameBuild(x.Name, state.Only));
                if (b == null) throw new UserError("UE4SS " + state.Only + " can no longer be downloaded.");
            }
            return b == null || Game.SameBuild(b.Name, now) ? null : new Update { Name = "UE4SS", From = now, To = b.Name, Build = b };
        }

        // Mod sources

        internal static bool IsFolder(string address) { return !address.StartsWith("https://", StringComparison.OrdinalIgnoreCase); }

        // Turns what the player typed into the address of a source.
        public static string CleanAddress(string text)
        {
            text = (text ?? "").Trim().Trim('"').Trim();
            if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) throw new UserError("This link is not safe, because it starts with http. Use one that starts with https.");
            Uri link;
            if (Uri.TryCreate(text, UriKind.Absolute, out link) && link.Scheme == "https" && link.UserInfo != "") throw new UserError("Leave the user name and password out of the link. The app asks for them.");
            bool list = IsList(text);
            Match m = Regex.Match(text, @"^(?:https://(?:www\.)?|(?:www\.)?)github\.com/([\w-]+)/([\w.-]+?)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(text, @"^([\w-]+)/([\w.-]+)$");
            if (m.Success && !list) return "https://github.com/" + m.Groups[1].Value + "/" + m.Groups[2].Value;
            if (list) return text;
            if (text.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Regex.IsMatch(text, @"^([a-zA-Z]:\\[^\\]|\\\\)") && Directory.Exists(text)) return Path.GetFullPath(text).TrimEnd('\\');
            if (link != null && link.Scheme == "https" && !Regex.IsMatch(link.Host, @"^(www\.)?github\.com$")) return link.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/";
            throw new UserError("This can't be used as a source. Use the link of a GitHub project, of a web folder or of a mod list that ends with .json, or a folder on this PC.");
        }

        static bool IsList(string address) { return Regex.IsMatch(address, @"^https://[^?#]+\.json([?#].*)?$", RegexOptions.IgnoreCase); }

        public List<Offer> Offers(string address)
        {
            List<Offer> offers = IsFolder(address) ? FolderOffers(address)
                : Regex.IsMatch(address, @"^https://github\.com/[\w-]+/[\w.-]+$") ? GitHubOffers(address)
                : IsList(address) ? ListOffers(address) : WebFolderOffers(address);
            if (offers.Count == 0) throw new UserError("There is no mod zip at " + address + ".");
            return offers;
        }

        static Offer FromFileName(string file)
        {
            ModName n = new ModName(Path.GetFileNameWithoutExtension(file));
            return new Offer { File = file, Key = n.Base, Title = n.Plain, Version = n.Version };
        }

        // The zips of the newest release. A pre-release only counts if the project has nothing else.
        List<Offer> GitHubOffers(string address)
        {
            object[] releases = Items(Json("https://api.github.com/repos/" + address.Substring("https://github.com/".Length) + "/releases?per_page=10"));
            Func<object, string, bool> flag = (r, key) => Get(r, key) as bool? == true;
            object release = releases.FirstOrDefault(r => !flag(r, "draft") && !flag(r, "prerelease")) ?? releases.FirstOrDefault(r => !flag(r, "draft"));
            List<Offer> offers = new List<Offer>();
            string tag = Regex.Match(Text(release, "tag_name"), @"\d+(\.\d+)*[a-z]?$").Value;
            foreach (object a in Items(Get(release, "assets")))
            {
                string file = Text(a, "name");
                if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !Game.IsFileName(file)) continue;
                Offer o = FromFileName(file);
                if (o.Version == "") o.Version = tag;
                o.Url = Text(a, "browser_download_url");
                o.Sha256 = Digest(a);
                o.Size = Number(a, "size");
                o.Date = Date(a, "updated_at");
                o.Mark = o.Sha256 != "" ? o.Sha256 : o.Url + "|" + Text(a, "updated_at");
                offers.Add(o);
            }
            // Two zips with the same mod name in one release are variants, so the full file name tells them apart.
            foreach (IGrouping<string, Offer> g in offers.GroupBy(o => o.Key).Where(g => g.Count() > 1).ToList())
                foreach (Offer o in g.ToList()) o.Key = o.Title = Path.GetFileNameWithoutExtension(o.File);
            return offers;
        }

        internal static bool IsVersion(string text) { return Regex.IsMatch(text, @"^\d[\w.+-]*$"); }

        // A file that says: { "mods": [ { "name": "Example", "version": "1.2.0", "url": "Example-1.2.0.zip", "sha256": "..." } ] }
        List<Offer> ListOffers(string address)
        {
            List<Offer> offers = new List<Offer>();
            foreach (object m in Items(Get(Json(address), "mods")))
            {
                string name = Text(m, "name").Trim(), version = Text(m, "version").Trim(), sha = Text(m, "sha256").Trim().ToLowerInvariant();
                Uri url;
                if (!IsVersion(version) || !Game.IsFileName(name) || !Uri.TryCreate(new Uri(address), Text(m, "url"), out url) || url.Scheme != "https")
                    throw new UserError("The list has a mod without a correct name, version or https link: " + name);
                if (!Regex.IsMatch(sha, "^[0-9a-f]{64}$")) throw new UserError("The list has no sha256 for " + name + ", so its download can't be checked.");
                offers.Add(new Offer { Key = name.ToLowerInvariant(), Title = name, Version = version, Url = url.AbsoluteUri, Sha256 = sha, Mark = sha, Size = Number(m, "size"), File = name + " v" + version + ".zip" });
            }
            return offers;
        }

        // The newest zip of each mod in the folder.
        internal static List<Offer> FolderOffers(string folder)
        {
            if (!Directory.Exists(folder)) throw new UserError("The folder " + folder + " can't be found.");
            List<Offer> offers = new List<Offer>();
            foreach (FileInfo f in new DirectoryInfo(folder).GetFiles("*.zip"))
            {
                Offer o = FromFileName(f.Name);
                o.Url = f.FullName;
                o.Size = f.Length;
                o.Date = f.LastWriteTimeUtc;
                o.Mark = f.Name + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;
                offers.Add(o);
            }
            return Newest(offers);
        }

        // The newest zip of each mod.
        static List<Offer> Newest(List<Offer> all)
        {
            List<Offer> offers = new List<Offer>();
            foreach (Offer o in all)
            {
                int i = offers.FindIndex(x => x.Key == o.Key);
                if (i < 0) { offers.Add(o); continue; }
                int order = ModName.Compare(o.Version, offers[i].Version) ?? 0;
                if (order > 0 || (order == 0 && o.Date > offers[i].Date)) offers[i] = o;
            }
            return offers.OrderBy(o => o.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // The newest zip of each mod in a web folder. The server answers with an XML list of the files (WebDAV, RFC 4918).
        internal List<Offer> WebFolderOffers(string address)
        {
            XDocument answer;
            try
            {
                using (MemoryStream m = new MemoryStream(ReadAll(List(address))))
                using (XmlReader r = XmlReader.Create(m, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) answer = XDocument.Load(r);
            }
            catch (XmlException) { throw new UserError(Web.NoFolder(address)); }    // A normal web page.
            XNamespace dav = "DAV:";
            if (answer.Root.Name != dav + "multistatus") throw new UserError(Web.NoFolder(address));

            List<Offer> offers = new List<Offer>();
            foreach (XElement file in answer.Root.Elements(dav + "response"))
            {
                Func<string, string> value = key => (string)file.Elements(dav + "propstat").Elements(dav + "prop").Elements(dav + key).FirstOrDefault(e => e.Value != "") ?? "";
                Uri url;
                if (file.Descendants(dav + "collection").Any() || !Uri.TryCreate(new Uri(address), ((string)file.Element(dav + "href") ?? "").Trim(), out url)) continue;
                string name = url.AbsolutePath.Split('/').Last(), zip = Uri.UnescapeDataString(name);
                if (!zip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || !Game.IsFileName(zip)) continue;
                Offer o = FromFileName(zip);
                DateTime day;
                long size;
                // Only the name counts, because some servers behind a proxy write another address in their links.
                o.Url = address + name;
                if (long.TryParse(value("getcontentlength"), out size)) o.Size = size;
                if (DateTime.TryParse(value("getlastmodified"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out day)) o.Date = day;
                o.Mark = zip + "|" + o.Size + "|" + (value("getetag") != "" ? value("getetag") : value("getlastmodified"));
                offers.Add(o);
            }
            return Newest(offers);
        }

        static bool IsNewer(Offer offer, Bound bound, Mod mod)
        {
            if (offer.Mark == bound.Mark || offer.Mark == bound.Skip) return false;
            // The number in the mod can differ from the number the source gives it, so compare like with like.
            // If the player added another version by hand, that one counts.
            string have = mod.Version == bound.Installed ? bound.Version : mod.Version;
            return (ModName.Compare(offer.Version, have) ?? 1) > 0;
        }

        // Everything that has a new version. Problems are added to the list, so that one bad source does not stop the others.
        // Servers that want a login are also added to closed.
        public List<Update> Find(UpdateState state, List<string> problems, List<LoginNeeded> closed = null)
        {
            List<Update> found = new List<Update>();
            try { Update u = FindUe4ss(state); if (u != null) found.Add(u); }
            catch (UserError e) { problems.Add("UE4SS: " + e.Message); }

            List<Mod> mods = game.List();
            foreach (Source source in state.Sources)
            {
                try
                {
                    List<Offer> offers = Offers(source.Address);
                    foreach (Bound b in source.Mods)
                    {
                        Mod mod = mods.FirstOrDefault(m => m.Owner == null && b.Has(m));
                        if (mod == null) continue;    // The player removed it.
                        Offer o = offers.FirstOrDefault(x => x.Key == b.Key);
                        // The only zip of the only mod is the same mod, even if the file has a new name.
                        if (o == null && offers.Count == 1 && source.Mods.Count == 1) o = offers[0];
                        if (o != null && IsNewer(o, b, mod)) found.Add(new Update { Name = b.Title, From = mod.Version, To = o.Version, Source = source.Address, Offer = o, Bound = b });
                    }
                }
                catch (LoginNeeded e)
                {
                    if (!problems.Contains(e.Message)) problems.Add(e.Message);
                    if (closed != null) closed.Add(e);
                }
                catch (UserError e) { problems.Add(e.Message); }
                catch (IOException e) { problems.Add(source.Address + ": " + e.Message); }
                catch (UnauthorizedAccessException e) { problems.Add(source.Address + ": " + e.Message); }
            }
            return found;
        }

        // Downloads the file and checks it. Nothing in the game changes yet.
        public void Download(Update u)
        {
            string url = u.Build != null ? u.Build.Url : u.Offer.Url, sha = u.Build != null ? u.Build.Sha256 : u.Offer.Sha256;
            string name = u.Build != null ? "UE4SS_" + u.Build.Name + ".zip" : u.Offer.File;
            long size = u.Build != null ? u.Build.Size : u.Offer.Size;
            string folder = Path.Combine(Downloads, u.Build != null ? "ue4ss" : Short(u.Source + "\n" + u.Offer.Key + "\n" + u.Offer.Mark));
            string path = Path.Combine(folder, name), part = path + ".part";
            Directory.CreateDirectory(folder);
            lock (fresh) fresh.Add(Path.GetFileName(folder));
            try
            {
                long got;
                using (Stream s = u.Build == null && IsFolder(u.Source) ? File.OpenRead(url) : Open(url))
                using (FileStream f = File.Create(part)) got = Copy(s, f, size > 0 ? size : u.Build != null ? MaxBuild : MaxMod);
                if (size > 0 && got != size) throw new UserError("The download of " + u.Name + " was cut off. Try again.");
                if (sha != "" && Game.Hash(part) != sha) throw new UserError("The download of " + u.Name + " is not the file that its source describes, so it was not used.");
                File.Delete(path);
                File.Move(part, path);
                u.File = path;
            }
            catch (WebException e) { throw new UserError("The download of " + u.Name + " was cut off: " + e.Message); }
            catch (IOException e) { throw new UserError("The download of " + u.Name + " failed: " + e.Message); }
            finally { File.Delete(part); }
        }

        static string Short(string text)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text)), 0, 8).Replace("-", "").ToLowerInvariant();
        }

        public ImportPlan Plan(Update u) { return Plan(u.File, u.Bound); }

        ImportPlan Plan(string file, Bound bound)
        {
            ImportPlan plan = game.Inspect(file);
            if (bound == null) return plan;
            foreach (ImportItem i in plan.Items)
                foreach (Mod m in i.Similar.Where(bound.Has).ToList()) { i.Replaces.Add(m); i.Similar.Remove(m); }
            return plan;
        }

        // The mods that this update would replace although they did not come from its source.
        public List<Mod> Strangers(Update u, ImportPlan plan)
        {
            return plan.Items.SelectMany(i => i.Replaces).Where(m => u.Bound == null || !(u.Bound.Has(m)
                || (m.Owner != null && u.Bound.Ids.Contains("mod\t" + m.Owner, StringComparer.OrdinalIgnoreCase)))).ToList();
        }

        // False if the player removed the mod or its source after the check.
        public bool IsWanted(Update u, UpdateState state)
        {
            Bound now = state.Sources.Where(s => s.Address.Equals(u.Source, StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Mods).FirstOrDefault(b => b.Key == u.Bound.Key);
            return now != null && game.List().Any(m => m.Owner == null && now.Has(m));
        }

        public void InstallUe4ss(Update u, UpdateState state)
        {
            game.InstallUe4ss(u.File, u.Build.Name, state);
            File.Delete(u.File);
        }

        // Installs a mod and remembers which source it came from.
        public void Install(Update u, ImportPlan plan, UpdateState state)
        {
            game.Import(plan);
            Source source = state.Sources.FirstOrDefault(s => s.Address.Equals(u.Source, StringComparison.OrdinalIgnoreCase));
            if (source == null) state.Sources.Add(source = new Source { Address = u.Source });
            Bound old = source.Mods.FirstOrDefault(b => b == u.Bound || b.Key == (u.Bound ?? new Bound { Key = u.Offer.Key }).Key);
            Bound now = new Bound { Key = u.Offer.Key, Title = u.Offer.Title, Mark = u.Offer.Mark, Version = u.Offer.Version, Zip = u.File, Ids = plan.Items.Select(i => i.Id).ToList() };
            if (old != null && old.Zip != now.Zip) { now.OldZip = old.Zip; now.OldMark = old.Mark; now.OldVersion = old.Version; }
            now.Installed = VersionOf(now);
            // A mod has one source. The last one it was installed from counts.
            foreach (Source s in state.Sources) s.Mods.RemoveAll(b => b == old || b.Ids.Intersect(now.Ids, StringComparer.OrdinalIgnoreCase).Any());
            source.Mods.Add(now);
            state.Sources.RemoveAll(s => s.Mods.Count == 0);
            game.SaveState(state);
            CleanDownloads(state);
        }

        string VersionOf(Bound b)
        {
            Mod mod = game.List().FirstOrDefault(m => m.Owner == null && b.Has(m));
            return mod == null ? "" : mod.Version;
        }

        public static Bound BoundOf(UpdateState state, Mod mod) { return state.Sources.SelectMany(s => s.Mods).FirstOrDefault(b => b.Has(mod)); }

        public static bool CanGoBack(Bound b) { return b != null && b.OldZip != "" && File.Exists(b.OldZip); }

        // Installs the version from before the last update. The version it replaces is not installed again, but a later one is.
        public void GoBack(Bound b, UpdateState state)
        {
            if (!CanGoBack(b)) throw new UserError("There is no earlier version of " + b.Title + " to go back to.");
            ImportPlan plan = Plan(b.OldZip, b);
            game.Import(plan);
            b.Skip = b.Mark;
            b.Mark = b.OldMark; b.Version = b.OldVersion; b.Zip = b.OldZip;
            b.OldMark = b.OldVersion = b.OldZip = "";
            b.Ids = plan.Items.Select(i => i.Id).ToList();
            b.Installed = VersionOf(b);
            game.SaveState(state);
            CleanDownloads(state);
        }

        // Keeps the installed version of each mod and the one before it, and new downloads that may still wait for the game to close.
        void CleanDownloads(UpdateState state)
        {
            if (!Directory.Exists(Downloads)) return;
            HashSet<string> keep = new HashSet<string>(state.Sources.SelectMany(s => s.Mods).SelectMany(b => new[] { b.Zip, b.OldZip })
                .Where(z => z != "").Select(z => Path.GetFileName(Path.GetDirectoryName(z))), StringComparer.OrdinalIgnoreCase);
            lock (fresh) keep.UnionWith(fresh);
            foreach (string dir in Directory.GetDirectories(Downloads))
                if (!keep.Contains(Path.GetFileName(dir)) && Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddHours(-1)) Directory.Delete(dir, true);
        }
    }
}
