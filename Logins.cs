// The user names and passwords for servers that ask for one.
// They are kept outside the game folder, and only this Windows user can read them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RogueCoreModManager
{
    public class Login
    {
        public string Name = "", Password = "";
    }

    // The server wants a login, or did not accept the one it got.
    public class LoginNeeded : UserError
    {
        public readonly Uri At;

        public LoginNeeded(Uri at, bool wrong) : base(at.Authority + Logins.Folder(at) + (wrong ? " did not accept the user name and password." : " asks for a user name and password."))
        {
            At = at;
        }
    }

    public class Logins
    {
        readonly string file;

        public Logins(string path) { file = path; }

        // A login belongs to one folder on one server, and the folders in it. A file share can have another password for each folder.
        static string Place(Uri at) { return at.GetLeftPart(UriPartial.Authority).ToLowerInvariant() + Folder(at); }

        internal static string Folder(Uri at) { return at.AbsolutePath.Substring(0, at.AbsolutePath.LastIndexOf('/') + 1); }

        // One line for each folder: its address and the encrypted login.
        Dictionary<string, string> Read()
        {
            Dictionary<string, string> all = new Dictionary<string, string>();
            if (File.Exists(file))
                foreach (string[] part in File.ReadAllLines(file).Select(l => l.Split('\t')).Where(p => p.Length == 2)) all[part[0]] = part[1];
            return all;
        }

        void Write(Dictionary<string, string> all)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Game.WriteSafely(file, string.Join("\r\n", all.Select(p => p.Key + "\t" + p.Value)));
        }

        // The saved folder that this address is in, or null. The deepest one counts.
        static string Match(Dictionary<string, string> all, Uri at)
        {
            string place = Place(at);
            return all.Keys.Where(k => place.StartsWith(k, StringComparison.Ordinal)).OrderByDescending(k => k.Length).FirstOrDefault();
        }

        // The login for this address, or null.
        public Login Find(Uri at)
        {
            Dictionary<string, string> all = Read();
            string match = Match(all, at);
            if (match == null) return null;
            string secret = all[match];
            try
            {
                string[] part = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), null, DataProtectionScope.CurrentUser)).Split(new[] { '\n' }, 2);
                return part.Length == 2 ? new Login { Name = part[0], Password = part[1] } : null;
            }
            // Another Windows user saved it, or the file is damaged. The app asks again.
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }

        public void Save(Uri at, Login login)
        {
            if (login.Name.IndexOfAny(new[] { ':', '\n', '\r' }) >= 0) throw new UserError("A user name can't have a colon in it.");
            Dictionary<string, string> all = Read();
            // Not in the folder above it, even if that has a login: this folder may have another password.
            all[Place(at)] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(login.Name + "\n" + login.Password), null, DataProtectionScope.CurrentUser));
            Write(all);
        }

        // Forgets the login of a removed source, unless one of the other addresses still uses it.
        public void Forget(Uri at, IEnumerable<Uri> others)
        {
            Dictionary<string, string> all = Read();
            string match = Match(all, at);
            if (match == null || others.Any(o => Match(all, o) == match)) return;
            all.Remove(match);
            Write(all);
        }
    }
}
