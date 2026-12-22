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

        public LoginNeeded(Uri at, bool wrong) : base(at.Authority + (wrong ? " did not accept the user name and password." : " asks for a user name and password."))
        {
            At = at;
        }
    }

    public class Logins
    {
        readonly string file;

        public Logins(string path) { file = path; }

        // A login belongs to one server, with its port. No other server gets it.
        static string Server(Uri at) { return at.GetLeftPart(UriPartial.Authority).ToLowerInvariant(); }

        // One line for each server: the server and the encrypted login.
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

        // The login for the server of this address, or null.
        public Login Find(Uri at)
        {
            string secret;
            if (!Read().TryGetValue(Server(at), out secret)) return null;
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
            if (login.Name == "" || login.Name.IndexOfAny(new[] { ':', '\n', '\r' }) >= 0) throw new UserError("Type the user name without a colon.");
            Dictionary<string, string> all = Read();
            all[Server(at)] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(login.Name + "\n" + login.Password), null, DataProtectionScope.CurrentUser));
            Write(all);
        }

        public void Forget(Uri at)
        {
            Dictionary<string, string> all = Read();
            if (all.Remove(Server(at))) Write(all);
        }

        public static bool SameServer(Uri a, Uri b) { return Server(a) == Server(b); }
    }
}
