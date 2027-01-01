// Tests the app with made-up game folders, so they never change the real game.
// The first argument is the folder to create them in. The tests also save a picture of the window there.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RogueCoreModManager
{
    static class Tests
    {
        const string M = @"RogueCore\Binaries\Win64\ue4ss\Mods\", P = @"RogueCore\Content\Paks\", W = @"RogueCore\Binaries\Win64\";
        const string StartTxt = "EventViewerMod : 1\nExampleMod : 1\nOtherMod : 1\nGone : 1\nTestMod : 0\n\n\n\n; Built-in keybinds, do not move up!\nKeybinds : 1\n";

        static string work, root;
        static Game game;
        static int failed, count;

        static void Put(string rel, string text) { string p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); }
        static bool Has(string rel) { return File.Exists(Path.Combine(root, rel)); }
        static string Read(string rel) { return File.ReadAllText(Path.Combine(root, rel)); }
        static string Txt() { return File.ReadAllText(game.ModsTxt); }
        static bool On(string name) { return game.List().Single(m => m.Name == name).Enabled; }
        static void Set(string name, bool on) { game.SetEnabled(game.List().Single(m => m.Name == name), on); }
        static void Check(bool ok, string what) { if (!ok) throw new Exception(what); }
        static void Refused(Action a) { try { a(); } catch (UserError) { return; } throw new Exception("should have been refused"); }
        static void Click(ButtonBase b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b)); }

        static string Zip(string name, params string[] entries)
        {
            string p = Path.Combine(work, name);
            File.Delete(p);
            using (ZipArchive z = ZipFile.Open(p, ZipArchiveMode.Create))
                foreach (string e in entries)
                {
                    // "path=text" sets the text of the file.
                    string[] part = e.Split('=');
                    using (StreamWriter w = new StreamWriter(z.CreateEntry(part[0]).Open())) w.Write(part.Length > 1 ? part[1] : "new " + e);
                }
            return p;
        }

        // A made-up internet: address and file.
        static Dictionary<string, byte[]> web = new Dictionary<string, byte[]>();

        static Stream FakeWeb(string url)
        {
            byte[] file;
            if (!web.TryGetValue(url, out file)) throw new UserError("Nothing was found at " + url);
            return new MemoryStream(file);
        }

        const string Api = "https://api.github.com/repos/", UeApi = Api + "UE4SS-RE/RE-UE4SS/releases/", UeFiles = "https://github.com/UE4SS-RE/RE-UE4SS/releases/download/";

        // Puts a file on the made-up internet. Returns how GitHub describes it.
        static string Asset(string url, string zip, string day)
        {
            web[url] = File.ReadAllBytes(zip);
            return "{\"name\":\"" + url.Split('/').Last() + "\",\"browser_download_url\":\"" + url + "\",\"digest\":\"sha256:" + Game.Hash(zip) + "\",\"size\":" + web[url].Length
                + ",\"created_at\":\"" + day + "T10:00:00Z\",\"updated_at\":\"" + day + "T10:00:00Z\"}";
        }

        static void Page(string url, string text) { web[url] = System.Text.Encoding.UTF8.GetBytes(text); }

        static string Release(string tag, params string[] assets) { return "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":[" + string.Join(",", assets) + "]}"; }

        static string UeZip(string build, params string[] more)
        {
            return Zip("ue-" + build + ".zip", new[] { "dwmapi.dll=proxy " + build, "ue4ss/UE4SS.dll=dll " + build, "ue4ss/UE4SS-settings.ini",
                "ue4ss/Mods/mods.txt=ExampleMod : 0\nNewTool : 1\nKeybinds : 1\n", "ue4ss/Mods/NewTool/Scripts/main.lua", "ue4ss/Mods/Keybinds/Scripts/main.lua=keys " + build,
                "ue4ss/Mods/BPModLoaderMod/load_order.txt=order " + build }.Concat(more).ToArray());
        }

        static void Test(string name, Action body)
        {
            count++;
            root = Path.Combine(work, "game" + count);
            web.Clear();
            Put("RogueCore.exe", "");
            Put(W + "dwmapi.dll", "proxy");
            Put(W + @"ue4ss\UE4SS.dll", "");
            foreach (string m in new[] { "ExampleMod", "OtherMod", "TestMod", "Keybinds" }) Put(M + m + @"\Scripts\main.lua", m);
            Put(M + @"EventViewerMod\dlls\main.dll", "");
            Put(M + @"shared\Types.lua", "old");
            Put(M + "mods.txt", StartTxt);
            Put(P + "RogueCore-Windows.pak", "base");
            foreach (string x in new[] { "pak", "utoc", "ucas" }) Put(P + @"~mods\Skins_P." + x, x);
            Put(@"RogueCore\Saved\SaveGames\1_Player.sav", "save");
            game = new Game(root) { IsRunning = () => false };
            try { body(); Console.WriteLine("ok    " + name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + ": " + e); }
        }

        static void Offscreen(Window w)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -5000; w.ShowActivated = false; w.ShowInTaskbar = false; w.Show();
        }

        static void Picture(Window w, string file)
        {
            w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ContextIdle);
            FrameworkElement c = (FrameworkElement)w.Content;
            int width = (int)(c.ActualWidth + c.Margin.Left * 2), height = (int)(c.ActualHeight + c.Margin.Top * 2);
            RenderTargetBitmap bmp = new RenderTargetBitmap(width * 2, height * 2, 192, 192, PixelFormats.Pbgra32);
            DrawingVisual back = new DrawingVisual();
            using (DrawingContext d = back.RenderOpen()) d.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
            bmp.Render(back);
            bmp.Render(c);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream f = File.Create(Path.Combine(work, file))) enc.Save(f);
        }

        [STAThread]
        static int Main(string[] args)
        {
            work = Path.GetFullPath(args[0]);

            Test("list hides game files and marks tools", () =>
            {
                Check(string.Join(",", game.List().Select(m => m.Name)) == "ExampleMod,OtherMod,Skins_P,TestMod,EventViewerMod,Keybinds", "names");
                Check(On("OtherMod") && !On("TestMod") && On("Skins_P"), "states");
            });
            Test("switching a mod changes only its line", () =>
            {
                Set("OtherMod", false);
                Check(Txt() == StartTxt.Replace("OtherMod : 1", "OtherMod : 0"), Txt());
                Set("OtherMod", true);
                Check(Txt() == StartTxt, Txt());
            });
            Test("enabled.txt does not keep a mod on", () =>
            {
                Put(M + @"TestMod\enabled.txt", "");
                Check(On("TestMod"), "on by marker");
                Set("TestMod", false);
                Check(!On("TestMod"), "still on");
            });
            Test("pak mods switch with all their files", () =>
            {
                Set("Skins_P", false);
                Check(!On("Skins_P") && Has(P + @"~mods\Skins_P.pak.off") && Has(P + @"~mods\Skins_P.ucas.off") && !Has(P + @"~mods\Skins_P.utoc"), "off");
                Set("Skins_P", true);
                Check(On("Skins_P") && Has(P + @"~mods\Skins_P.pak") && Has(P + @"~mods\Skins_P.utoc"), "on");
            });
            Test("a locked pak is rolled back", () =>
            {
                using (File.Open(Path.Combine(root, P + @"~mods\Skins_P.ucas"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool threw = false;
                    try { Set("Skins_P", false); } catch (IOException) { threw = true; }
                    Check(threw, "no error");
                }
                Check(Has(P + @"~mods\Skins_P.pak") && Has(P + @"~mods\Skins_P.utoc") && On("Skins_P"), "half switched");
            });
            Test("a file that is briefly in use is still saved", () =>
            {
                FileStream busy = File.Open(game.ModsTxt, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using (new System.Threading.Timer(x => busy.Dispose(), null, 300, System.Threading.Timeout.Infinite)) Set("OtherMod", false);
                Check(!On("OtherMod") && !File.Exists(game.ModsTxt + ".tmp"), "not saved");
            });
            Test("a file that stays in use keeps its old text", () =>
            {
                using (File.Open(game.ModsTxt, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    bool threw = false;
                    try { Set("OtherMod", false); } catch (IOException) { threw = true; }
                    Check(threw, "no error");
                }
                Check(Txt() == StartTxt, Txt());
            });
            Test("vanilla and modded starts", () =>
            {
                Set("OtherMod", false);
                string before = Txt();
                game.PrepareStart(false);
                Check(!Has(W + "dwmapi.dll") && Has(W + "dwmapi.dll.off") && !Has(P + @"~mods\Skins_P.pak") && Has(P + "RogueCore-Windows.pak"), "vanilla");
                Check(On("Skins_P") && Txt() == before, "vanilla keeps the choice");
                game.PrepareStart(false);
                game.PrepareStart(true);
                Check(Has(W + "dwmapi.dll") && !Has(W + "dwmapi.dll.off") && Has(P + @"~mods\Skins_P.pak"), "modded");
            });
            Test("profiles keep their own choices", () =>
            {
                game.CreateProfile("Light");
                Set("OtherMod", false); Set("Skins_P", false);
                game.SwitchProfile("Default");
                Check(On("OtherMod") && On("Skins_P"), "default");
                game.Import(game.Inspect(Zip("Later.zip", "Later/Scripts/main.lua")));
                game.SwitchProfile("Light");
                Check(!On("OtherMod") && !On("Skins_P") && On("ExampleMod") && !On("Later") && On("Keybinds"), "light");
                Refused(() => game.CreateProfile("light")); Refused(() => game.CreateProfile(@"..\x")); Refused(() => game.CreateProfile(""));
                game.DeleteProfile("Light");
                Check(game.ActiveProfile == "Default" && On("OtherMod") && On("Later"), "after delete");
                Refused(() => game.DeleteProfile("Default"));
            });
            Test("import lua, shared files and paks", () =>
            {
                ImportPlan plan = game.Inspect(Zip("pack.zip", "Mods/Cool/Scripts/main.lua", "Mods/Cool/enabled.txt", "Mods/Keybinds/Scripts/main.lua", "Mods/shared/Types.lua",
                    "Mods/shared/New/a.lua", "dwmapi.dll", "Paks/LogicMods/Map.pak", "Paks/LogicMods/Map.ucas", "Look_P.pak", "RogueCore-Windows.pak"));
                Check(string.Join(",", plan.Items.Select(i => i.Key)) == @"Cool,LogicMods\Map,~mods\Look_P" && plan.Skipped.Count == 3, "plan");
                game.Import(plan);
                Check(On("Cool") && On("Map") && On("Look_P") && Has(P + @"LogicMods\Map.ucas") && !Has(M + @"Cool\enabled.txt"), "placed");
                Check(Txt().IndexOf("Cool : 1") < Txt().IndexOf("; Built-in") && Txt().TrimEnd().EndsWith("Keybinds : 1"), Txt());
                Check(Read(M + @"shared\Types.lua") == "old" && Has(M + @"shared\New\a.lua"), "shared");
                Check(Read(M + @"Keybinds\Scripts\main.lua") == "Keybinds" && Read(P + "RogueCore-Windows.pak") == "base", "protected");
                Check(!Directory.Exists(Path.Combine(root, @"_ModManager\staging")), "staging left");
            });
            Test("replacing keeps the old copy and the on/off choice", () =>
            {
                Set("OtherMod", false); Set("Skins_P", false);
                ImportPlan plan = game.Inspect(Zip("OtherMod-12-1-0.zip", "Scripts/main.lua", "icons/a.png"));
                Check(plan.Items[0].Name == "OtherMod" && plan.Items[0].Exists, "name from zip");
                game.Import(plan);
                game.Import(game.Inspect(Zip("s.zip", "Skins_P.pak")));
                Check(!On("OtherMod") && !On("Skins_P") && Has(M + @"OtherMod\icons\a.png") && !Has(P + @"~mods\Skins_P.utoc.off"), "replaced");
                Check(Directory.GetFiles(Path.Combine(root, @"_ModManager\backups\mods"), "*", SearchOption.AllDirectories).Length == 4, "backup");
            });
            Test("versions in names", () =>
            {
                foreach (string line in new[] {
                    "MorePlayers V2.1 177 2.1 2026-12-19T05-20Z rcbZmPkwM|MorePlayers|2.1|moreplayers", "MOTD-60-1-2-1781904987|MOTD|1.2|motd", "MOTD-60-1-2-1781904987 (1)|MOTD|1.2|motd",
                    "OtherMod-12-1-0|OtherMod|1.0|othermod", "RemoveClassLockV3.2_P|RemoveClassLock|3.2|removeclasslock", "Remove Class Lock v4|Remove Class Lock|4|removeclasslock",
                    "Foo_v1_2_P|Foo|1.2|foo", "Foo_10_P|Foo|10?|foo", "Damage 1.5|Damage 1.5|1.5|damage", "Skins2|Skins2||skins2", "Rev2|Rev2||rev2", "More-Players|More-Players||moreplayers" })
                {
                    string[] f = line.Split('|');
                    ModName n = new ModName(f[0]);
                    if (f[2] == "10?") f[2] = "";
                    Check(n.Title == f[1] && n.Version == f[2] && n.Base == f[3], f[0] + " is " + n.Title + "|" + n.Version + "|" + n.Base);
                }
                Check(ModName.Compare("1.10", "1.9") > 0 && ModName.Compare("1.0", "1") == 0 && ModName.Compare("2.0", "2.0.1") < 0 && ModName.Compare("1b", "2") == null && ModName.Compare("", "2") == null, "order");
            });
            Test("an update with another file name replaces the old version", () =>
            {
                const string old = "MorePlayers V2.1 177 2.1 2026-12-19T05-20Z rcbZmPkwM";
                Put(M + old + @"\dlls\main.dll", "old");
                Put(M + old + @"\settings.ini", "mine");
                Put(P + "LockV3.2_P.pak", "old");
                Put(M + "mods.txt", StartTxt.Replace("TestMod : 0", old + " : 1"));
                game.CreateProfile("Off"); Set(old, false); Set("LockV3.2_P", false); game.SwitchProfile("Default");
                game.Import(game.Inspect(Zip("MorePlayers V2.2 177 2.2 2026-12-21T05-20Z aBcDeFgHi.zip", "dlls/main.dll")));
                game.Import(game.Inspect(Zip("lock.zip", "LockV3.3_P.pak")));
                Check(game.List().Count(m => m.Title == "MorePlayers") == 1 && On("MorePlayers") && game.List().Single(m => m.Name == "MorePlayers").Version == "2.2", "folder");
                Check(Read(M + @"MorePlayers\settings.ini") == "mine" && !Txt().Contains("V2.1") && Txt().Contains("MorePlayers : 1"), Txt());
                Check(On("LockV3.3_P") && !Has(P + "LockV3.2_P.pak") && game.List().Single(m => m.Title == "Lock").Version == "3.3", "pak");
                game.SwitchProfile("Off");
                Check(!On("MorePlayers") && !On("LockV3.3_P"), "other profile keeps its choice");
            });
            Test("names that only may be versions are not replaced without asking", () =>
            {
                game.Import(game.Inspect(Zip("a.zip", "Damage_1.5_P.pak")));
                ImportPlan plan = game.Inspect(Zip("b.zip", "Damage_2.0_P.pak"));
                Check(!plan.Items[0].Exists && plan.Items[0].Similar.Count == 1, "asks");
                game.Import(plan);
                Check(On("Damage_1.5_P") && On("Damage_2.0_P"), "both");
                plan = game.Inspect(Zip("c.zip", "Look_v1.pak", "Look_v2.pak"));
                game.Import(plan);
                Check(game.Inspect(Zip("d.zip", "Look_v1.pak", "Look_v2.pak")).Items.All(i => i.Replaces.Count == 1), "variants in one zip");
            });
            Test("a mod and its pak are one mod", () =>
            {
                string[] files = { "RogueCore/Binaries/Win64/ue4ss/Mods/Robot/Scripts/main.lua=-- Robot: test. Needs RobotSound.pak in LogicMods.", "RogueCore/Content/Paks/LogicMods/RobotSound.pak" };
                string v = "RogueCore/Binaries/Win64/ue4ss/Mods/Robot/VERSION.txt=";
                game.Import(game.Inspect(Zip("Robot-1.0.0.zip", files.Concat(new[] { v + "1.0.0" }).ToArray())));
                Func<string, Mod> mod = n => game.List().Single(m => m.Name == n);
                Check(mod("Robot").Version == "1.0.0" && mod("RobotSound").Owner == "Robot", "installed");
                Set("Robot", false);
                Check(!On("Robot") && !On("RobotSound"), "off together");
                ImportPlan plan = game.Inspect(Zip("Robot-1.0.1.zip", files[0], "RogueCore/Content/Paks/LogicMods/RobotVoice.pak", v + "1.0.1"));
                Check(plan.Items.All(i => i.Exists && i.Version == "1.0.1"), "plan");
                game.Import(plan);
                Check(mod("Robot").Version == "1.0.1" && mod("RobotVoice").Owner == "Robot" && !On("Robot") && !On("RobotVoice") && !game.List().Any(m => m.Name == "RobotSound"), "updated");
                game.Remove(mod("Robot"));
                Check(!game.List().Any(m => m.Name.StartsWith("Robot")), "removed together");
                // Unzipped by hand, so the app did not add it: the comment in main.lua tells which pak it needs.
                Put(M + @"Robot\Scripts\main.lua", files[0].Split('=')[1]);
                Put(P + @"LogicMods\RobotSound.pak", "x");
                Check(mod("RobotSound").Owner == "Robot", "by hand");
            });
            Test("an update that fails puts everything back", () =>
            {
                string[] files = { "Mods/Robot/Scripts/main.lua", "Paks/Robot.pak" };
                game.Import(game.Inspect(Zip("r1.zip", files)));
                string before = Txt();
                using (File.Open(Path.Combine(root, P + @"~mods\Robot.pak"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool threw = false;
                    try { game.Import(game.Inspect(Zip("r2.zip", files.Concat(new[] { "Mods/Robot/new.lua" }).ToArray()))); } catch (IOException) { threw = true; }
                    Check(threw, "no error");
                }
                Check(Has(M + @"Robot\Scripts\main.lua") && !Has(M + @"Robot\new.lua") && Has(P + @"~mods\Robot.pak") && Txt() == before, "half updated");
            });
            Test("window: version, one row for a mod with a pak, update text", () =>
            {
                game.Import(game.Inspect(Zip("Robot-1.0.0.zip", "Mods/Robot/Scripts/main.lua", "Paks/Robot.pak")));
                game.Import(game.Inspect(Zip("a.zip", "Damage_1.5_P.pak")));
                MainWindow w = new MainWindow(game);
                List<string> asked = new List<string>(); string info = null; bool answer = false;
                w.Confirm = t => { asked.Add(t); return answer; };
                w.Info = t => { info = t; };
                Offscreen(w.Window);
                StackPanel mods = (StackPanel)w.Window.FindName("Mods");
                Check(mods.Children.Cast<CheckBox>().Count(c => ((Mod)c.Tag).Name == "Robot") == 1, "one row");
                w.AddZips(new[] { Zip("Robot-1.1.0.zip", "Mods/Robot/Scripts/main.lua", "Paks/Robot.pak") });
                Check(asked.Single().Contains("Robot 1.1.0 (update from 1.0.0)"), asked[0]);
                Check(game.List().First(m => m.Name == "Robot").Version == "1.0.0", "no means no");
                w.AddZips(new[] { Zip("Robot-0.9.zip", "Mods/Robot/Scripts/main.lua", "Paks/Robot.pak") });
                Check(asked.Last().Contains("older than the installed 1.0.0"), asked.Last());
                asked.Clear(); answer = true;
                w.AddZips(new[] { Zip("b.zip", "Damage_2.0_P.pak") });
                Check(asked.Count == 2 && asked[0].Contains("keep both") && !game.List().Any(m => m.Name == "Damage_1.5_P") && On("Damage_2.0_P") && info == null, "asked first " + info);
                Picture(w.Window, "versions.png");
                w.Window.Close();
            });
            Test("removing keeps a copy and cleans mods.txt", () =>
            {
                string kept = game.Remove(game.List().Single(m => m.Name == "OtherMod"));
                Check(File.Exists(Path.Combine(kept, @"Scripts\main.lua")) && !Directory.Exists(Path.Combine(root, M + "OtherMod")), "folder");
                Check(Txt() == StartTxt.Replace("OtherMod : 1\n", ""), Txt());
                Set("Skins_P", false);
                kept = game.Remove(game.List().Single(m => m.Name == "Skins_P"));
                Check(Directory.GetFiles(kept).Length == 3 && !game.List().Any(m => m.Name == "Skins_P"), "pak");
                Refused(() => game.Remove(game.List().Single(m => m.Name == "Keybinds")));
                Check(Has(M + @"Keybinds\Scripts\main.lua"), "tool");
            });
            Test("a locked pak is not half removed", () =>
            {
                Mod skins = game.List().Single(m => m.Name == "Skins_P");
                using (File.Open(Path.Combine(root, P + @"~mods\Skins_P.ucas"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool threw = false;
                    try { game.Remove(skins); } catch (IOException) { threw = true; }
                    Check(threw, "no error");
                }
                Check(Has(P + @"~mods\Skins_P.pak") && Has(P + @"~mods\Skins_P.utoc") && On("Skins_P"), "half removed");
            });
            Test("profiles survive a removed mod", () =>
            {
                game.CreateProfile("Light");
                game.Remove(game.List().Single(m => m.Name == "OtherMod"));
                game.SwitchProfile("Default");
                Check(game.ActiveProfile == "Default" && On("ExampleMod") && !game.List().Any(m => m.Name == "OtherMod"), "switch");
            });
            Test("window: right-click, Remove", () =>
            {
                MainWindow w = new MainWindow(game);
                string asked = null, info = null; bool answer = false;
                w.Confirm = t => { asked = t; return answer; };
                w.Info = t => { info = t; };
                Offscreen(w.Window);
                Click((CheckBox)w.Window.FindName("ShowTools"));
                StackPanel mods = (StackPanel)w.Window.FindName("Mods");
                Func<string, CheckBox> row = n => mods.Children.Cast<CheckBox>().Single(c => ((Mod)c.Tag).Name == n);
                Action remove = () => { MenuItem i = (MenuItem)row("OtherMod").ContextMenu.Items[0]; i.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, i)); };
                remove();
                Check(asked.Contains("OtherMod") && On("OtherMod"), "no means no");
                answer = true;
                remove();
                Check(!game.List().Any(m => m.Name == "OtherMod") && mods.Children.Cast<CheckBox>().All(c => ((Mod)c.Tag).Name != "OtherMod") && info == null, "removed " + info);
                ((CheckBox)w.Window.FindName("ShowTools")).IsChecked = true; w.Refresh();
                Check(row("Keybinds").ContextMenu == null, "tools have no Remove");
                w.Window.Close();
            });
            Test("bad zips change nothing", () =>
            {
                Refused(() => game.Inspect(Zip("slip.zip", "A/Scripts/main.lua", "../../evil.dll")));
                Refused(() => game.Inspect(Zip("abs.zip", "A/Scripts/main.lua", "C:/evil.dll")));
                Refused(() => game.Inspect(Zip("none.zip", "readme.txt")));
                File.WriteAllText(Path.Combine(work, "fake.zip"), "Rar!");
                Refused(() => game.Inspect(Path.Combine(work, "fake.zip")));
                Check(Txt() == StartTxt && !Directory.Exists(game.Data), "changed");
            });
            Test("nothing changes while the game runs", () =>
            {
                ImportPlan plan = game.Inspect(Zip("x.zip", "X/Scripts/main.lua"));
                game.IsRunning = () => true;
                Refused(() => Set("OtherMod", false)); Refused(() => game.PrepareStart(false)); Refused(() => game.Import(plan)); Refused(() => game.CreateProfile("a")); Refused(() => game.Remove(game.List()[0]));
                Check(Txt() == StartTxt && Has(W + "dwmapi.dll") && !Directory.Exists(game.Data), "changed");
            });
            Test("save backups: copied, not repeated, ten kept", () =>
            {
                string home = Path.Combine(root, @"_ModManager\backups\saves");
                string a = game.BackupSaves();
                Check(File.ReadAllText(Path.Combine(a, "1_Player.sav")) == "save" && game.BackupSaves() == a, "copy");
                for (int i = 0; i < 12; i++) Directory.CreateDirectory(Path.Combine(home, "2020-01-01_00-00-" + i.ToString("00")));
                Put(@"RogueCore\Saved\SaveGames\1_Player.sav", "longer save");
                string b = game.BackupSaves();
                Check(b != a && Directory.GetDirectories(home).Length == 10 && Directory.Exists(a) && Directory.Exists(b), "kept " + Directory.GetDirectories(home).Length);
            });
            Test("window: tick, add, profile, start", () =>
            {
                string launched = null, asked = null, info = null;
                MainWindow w = new MainWindow(game);
                w.Info = t => { info = t; };
                w.AskName = () => "Solo";
                w.Launch = e => { launched = e; };
                w.Confirm = t => { asked = t; return true; };
                Offscreen(w.Window);
                StackPanel mods = (StackPanel)w.Window.FindName("Mods");
                Func<string, CheckBox> row = n => mods.Children.Cast<CheckBox>().Single(c => ((Mod)c.Tag).Name == n);
                Check(mods.Children.Count == 4, "tools hidden");
                Click((Button)w.Window.FindName("NewProfile"));
                row("OtherMod").IsChecked = false; Click(row("OtherMod"));
                Check(!On("OtherMod") && row("OtherMod").IsChecked == false, "tick");
                w.AddZips(new[] { Zip("dll.zip", "Fancy/dlls/main.dll") });
                Check(On("Fancy") && asked.Contains("trust") && asked.Contains("DLL"), "add");
                ComboBox box = (ComboBox)w.Window.FindName("Profiles");
                Check((string)box.SelectedItem == "Solo", "new profile");
                ((TextBlock)w.Window.FindName("Folder")).Text = @"C:\Program Files (x86)\Steam\steamapps\common\Deep Rock Galactic RogueCore";
                Picture(w.Window, "window.png");
                box.SelectedItem = "Default";
                Check(On("OtherMod") && row("OtherMod").IsChecked == true, "switch");
                Click((Button)w.Window.FindName("Vanilla"));
                Check(launched == "steam://rungameid/2605790" && !Has(W + "dwmapi.dll"), "vanilla");
                Click((Button)w.Window.FindName("Modded"));
                Check(Has(W + "dwmapi.dll") && info == null, "modded " + info);
                game.IsRunning = () => true; w.Refresh();
                Check(!((Button)w.Window.FindName("Modded")).IsEnabled, "running");
                w.Window.Close();
            });
            Test("finding, picking and remembering the game folder", () =>
            {
                string lib = Path.Combine(work, "lib"), inLib = Path.Combine(lib, @"steamapps\common\Deep Rock Galactic RogueCore");
                Directory.CreateDirectory(Path.Combine(inLib, @"RogueCore\Binaries\Win64"));
                File.WriteAllText(Path.Combine(inLib, "RogueCore.exe"), "");
                Check(Game.Find(Path.Combine(root, W)) == root, "find from inside");
                Check(Game.FromPicked(root) == root && Game.FromPicked(Path.Combine(root, M)) == root, "picked inside");
                Check(Game.FromPicked(lib) == inLib && Game.FromPicked(Path.Combine(lib, "steamapps")) == inLib, "picked library");
                Check(Game.FromPicked(work) == null && Game.FromPicked("") == null, "picked wrong");
                string file = Path.Combine(work, @"settings\game-folder.txt");
                Check(Game.Remembered(file) == null, "nothing yet");
                Game.Remember(file, inLib);
                Check(Game.Remembered(file) == inLib, "remembered");
                Game.Remember(file, Path.Combine(work, "gone"));
                Check(Game.Remembered(file) == null, "game moved away");
            });
            Test("window: change the game folder", () =>
            {
                string other = Path.Combine(work, @"lib\steamapps\common\Deep Rock Galactic RogueCore");
                MainWindow w = new MainWindow(game) { SettingsFile = Path.Combine(work, "window-folder.txt") };
                Offscreen(w.Window);
                w.PickFolder = () => null;
                Click((Button)w.Window.FindName("ChangeFolder"));
                Check(((TextBlock)w.Window.FindName("Folder")).Text == root && !File.Exists(w.SettingsFile), "cancel");
                w.PickFolder = () => other;
                Click((Button)w.Window.FindName("ChangeFolder"));
                Check(((TextBlock)w.Window.FindName("Folder")).Text == other && Game.Remembered(w.SettingsFile) == other, "changed");
                Check(((StackPanel)w.Window.FindName("Mods")).Children.OfType<CheckBox>().Count() == 0, "mods of the new folder");
                w.Window.Close();
            });
            UpdateTests();
            if (args.Contains("-Online")) Online();
            args = args.Where(a => a != "-Online").ToArray();
            if (args.Length > 1) Test("real game folder, read only", () =>
            {
                Game real = new Game(args[1]);
                foreach (Mod m in real.List()) Console.WriteLine("      " + (m.Enabled ? "on   " : "off  ") + m.Kind + "  " + m.Name + (m.BuiltIn ? "  (tool)" : ""));
                MainWindow w = new MainWindow(real);
                Offscreen(w.Window);
                Picture(w.Window, "real.png");
                w.Window.Close();
            });
            Console.WriteLine(count - failed + " of " + count + " passed");
            return failed;
        }

        static MainWindow TestWindow(List<string> asked, List<string> infos)
        {
            MainWindow w = new MainWindow(game);
            w.Confirm = t => { asked.Add(t); return true; };
            w.Info = infos.Add;
            w.Updates.Open = FakeWeb;
            w.Updates.Logins = new Logins(Path.Combine(root, "logins.txt"));
            w.AskLogin = (reason, name) => null;
            w.InBackground = (job, done) => { Exception error = null; try { job(); } catch (Exception e) { error = e; } done(error); };
            w.PickOffers = o => o;
            w.ShowUpdates = d => { Offscreen(d.Window); d.LoadBuilds(); };
            Offscreen(w.Window);
            return w;
        }

        // Gives the timer of the window the time for one round, as an open message box does.
        static void LetTimerRun()
        {
            DispatcherFrame frame = new DispatcherFrame();
            DispatcherTimer stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            stop.Tick += delegate { stop.Stop(); frame.Continue = false; };
            stop.Start();
            Dispatcher.PushFrame(frame);
        }

        // A server that stops in the middle of a file.
        class CutOff : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) { throw new IOException("cut off"); }
        }

        static HttpListener Listen(int port)
        {
            HttpListener l = new HttpListener();
            l.Prefixes.Add("http://localhost:" + port + "/");
            l.Start();
            return l;
        }

        // Answers every request until the listener is closed.
        static void Serve(HttpListener l, Action<HttpListenerContext> answer)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { while (true) { HttpListenerContext c = l.GetContext(); answer(c); c.Response.Close(); } }
                catch (HttpListenerException) { }
                catch (ObjectDisposedException) { }
            });
        }

        static void UpdateTests()
        {
            Test("UE4SS: first install", () =>
            {
                Directory.Delete(Path.Combine(root, W + "ue4ss"), true); File.Delete(Path.Combine(root, W + "dwmapi.dll"));
                UpdateState s = game.LoadState();
                game.InstallUe4ss(UeZip("v4.0.0"), "v4.0.0", s);
                Check(game.HasUe4ss && Read(W + "dwmapi.dll") == "proxy v4.0.0" && On("NewTool") && !Directory.Exists(Path.Combine(root, @"_ModManager\staging")), "files");
                s = game.LoadState();
                Check(game.Ue4ssBuild(s) == "v4.0.0" && !game.CanGoBack(s), "build");
                Refused(() => game.GoBackUe4ss(s));
            });
            Test("UE4SS: update keeps the player's files, and goes back", () =>
            {
                Put(W + @"ue4ss\UE4SS.dll", "dll old");
                Put(W + @"ue4ss\UE4SS-settings.ini", "[General]\r\nSpeed = 5\r\n[Mine]\r\nX = 1\r\n");
                Put(M + @"BPModLoaderMod\load_order.txt", "mine");
                string zip = Zip("a.zip", "dwmapi.dll=proxy A", "ue4ss/UE4SS.dll=dll A", "ue4ss/Mods/mods.txt=ExampleMod : 0\nNewTool : 0\nKeybinds : 1\n",
                    "ue4ss/Mods/Keybinds/Scripts/main.lua=keys A", "ue4ss/Mods/BPModLoaderMod/load_order.txt=new");
                game.PrepareStart(false);
                UpdateState s = game.LoadState();
                game.InstallUe4ss(zip, "vA", s);
                Check(Read(W + @"ue4ss\UE4SS.dll") == "dll A" && Read(W + "dwmapi.dll.off") == "proxy A" && !Has(W + "dwmapi.dll"), "still vanilla");
                Check(Txt() == StartTxt.Replace("TestMod : 0\n", "TestMod : 0\nNewTool : 0\n"), Txt());
                Check(Read(M + @"BPModLoaderMod\load_order.txt") == "mine" && Read(M + @"Keybinds\Scripts\main.lua") == "Keybinds" && Read(M + @"OtherMod\Scripts\main.lua") == "OtherMod", "kept");
                Check(s.PreviousBuild == "" && game.CanGoBack(s), "previous");
                game.GoBackUe4ss(s);
                Check(Read(W + @"ue4ss\UE4SS.dll") == "dll old" && Read(W + "dwmapi.dll.off") == "proxy" && s.Channel == "", "back");
                game.InstallUe4ss(UeZip("vB"), "vB", s); game.InstallUe4ss(UeZip("vC"), "vC", s);
                Check(Directory.GetDirectories(Path.Combine(root, @"_ModManager\backups\ue4ss")).Length == 2, "two backups");
                game.GoBackUe4ss(s);
                Check(game.Ue4ssBuild(s) == "vB" && s.Channel == "only" && s.Only == "vB" && s.PreviousBuild == "vC", "back to a known build");
            });
            Test("UE4SS: hotkeys are updated only if the player did not change them", () =>
            {
                UpdateState s = game.LoadState();
                File.Delete(Path.Combine(root, M + @"Keybinds\Scripts\main.lua"));
                game.InstallUe4ss(UeZip("v1"), "v1", s); game.InstallUe4ss(UeZip("v2"), "v2", s);
                Check(Read(M + @"Keybinds\Scripts\main.lua") == "keys v2", "not changed");
                Put(M + @"Keybinds\Scripts\main.lua", "my keys");
                game.InstallUe4ss(UeZip("v3"), "v3", s);
                Check(Read(M + @"Keybinds\Scripts\main.lua") == "my keys", "changed");
            });
            Test("UE4SS: settings of the player go into the new file", () =>
            {
                string merged = Game.MergeSettings("[Overrides]\n+ModsFolderPaths = C:/A\n+ModsFolderPaths = C:/B\n[General]\nA = 5\nGone = 2\n[Extra]\nE = 1", "[Overrides]\n; Path\nModsFolderPath =\n\n[General]\n; About A\nA = 0\nNew = 3\n");
                Check(merged == "[Overrides]\n; Path\nModsFolderPath =\n+ModsFolderPaths = C:/A\n+ModsFolderPaths = C:/B\n\n[General]\n; About A\nA = 5\nNew = 3\nGone = 2\n\n\n[Extra]\nE = 1", merged.Replace("\n", "|"));
                Check(Game.MergeSettings(merged, merged) == merged, "same again");
            });
            Test("UE4SS: a failed or strange update changes nothing", () =>
            {
                UpdateState s = game.LoadState();
                using (File.Open(Path.Combine(root, W + @"ue4ss\UE4SS.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    bool threw = false;
                    try { game.InstallUe4ss(UeZip("v9"), "v9", s); } catch (IOException) { threw = true; }
                    Check(threw, "no error");
                }
                Refused(() => game.InstallUe4ss(UeZip("v9", "other.dll"), "v9", s));
                Refused(() => game.InstallUe4ss(UeZip("v9", "ue4ss/../../x.dll"), "v9", s));
                Refused(() => game.InstallUe4ss(Zip("half.zip", "dwmapi.dll"), "v9", s));
                game.IsRunning = () => true;
                Refused(() => game.InstallUe4ss(UeZip("v9"), "v9", s));
                Check(Read(W + "dwmapi.dll") == "proxy" && Txt() == StartTxt && !Has(M + @"NewTool\Scripts\main.lua") && s.Build == "" && !game.CanGoBack(s), "changed");
            });
            Test("UE4SS: which build is installed", () =>
            {
                UpdateState s = game.LoadState();
                Check(game.Ue4ssBuild(s) == "", "unknown");
                Put(W + @"ue4ss\UE4SS.log", "[2026-12-20 10:00:00] Console created\n[2026-12-20 10:00:00] UE4SS - v4.0.0 Experimental - Git SHA #02d1208\n");
                File.SetLastWriteTimeUtc(Path.Combine(root, W + @"ue4ss\UE4SS.log"), DateTime.UtcNow.AddMinutes(1));
                Check(Game.SameBuild(game.Ue4ssBuild(s), "v4.0.0-35-g02d1208f"), "from the log: " + game.Ue4ssBuild(s));
                game.InstallUe4ss(UeZip("v5"), "v5", s);
                Check(game.Ue4ssBuild(s) == "v5" && s.PreviousBuild == "v4.0.0-g02d1208", "from the app");
                Put(W + @"ue4ss\UE4SS.dll", "replaced by hand");
                Check(game.Ue4ssBuild(s) != "v5", "replaced by hand");
                Check(!Game.SameBuild("v4.0.0", "v4.0.0-g02d1208") && Game.SameBuild("v4.0.0", "v4.0.0") && !Game.SameBuild("", ""), "same");
            });
            Test("UE4SS: only checked files from its own page", () =>
            {
                Updates u = new Updates(game) { Open = FakeWeb };
                UpdateState s = new UpdateState { Channel = "newest" };
                List<string> problems = new List<string>();
                string good = Asset(UeFiles + "experimental-latest/UE4SS_v4.0.0-35-g02d1208f.zip", UeZip("n"), "2026-12-08");
                Page(UeApi + "tags/experimental-latest", Release("experimental-latest", good.Replace("UE4SS_v4", "zDEV-UE4SS_v4"), good));
                Update found = u.Find(s, problems).Single();
                Check(found.To == "v4.0.0-35-g02d1208f" && found.Build.Url.Contains("/UE4SS_v4"), "normal build");
                u.Download(found);
                Check(File.Exists(found.File), "download");
                web[found.Build.Url][20] ^= 1;
                Refused(() => u.Download(found));
                web[found.Build.Url] = new byte[found.Build.Size + 1];
                Refused(() => u.Download(found));
                Check(!Directory.GetFiles(Path.GetDirectoryName(found.File), "*.part").Any(), "rest of the download");
                Put(W + @"ue4ss\UE4SS.pdb", "");
                Check(u.Find(s, problems).Single().Build.Url.Contains("/zDEV-"), "build for modders");
                File.Delete(Path.Combine(root, W + @"ue4ss\UE4SS.pdb"));
                Page(UeApi + "tags/experimental-latest", Release("experimental-latest", good.Replace("RE-UE4SS/releases", "Other/releases"), good.Replace("sha256:", "md5:")));
                Check(u.Find(s, problems).Count == 0 && problems.Count == 0, "strange files");
                web.Clear();
                Check(u.Find(s, problems).Count == 0 && problems.Count == 1, "no answer");
            });
            Test("addresses of sources", () =>
            {
                foreach (string a in new[] { "Me/Robot", "github.com/Me/Robot", "https://github.com/Me/Robot/releases/latest", "https://www.github.com/Me/Robot.git", " https://github.com/Me/Robot " })
                    Check(Updates.CleanAddress(a) == "https://github.com/Me/Robot", a);
                Check(Updates.CleanAddress("https://example.com/a/mods.json?x=1") == "https://example.com/a/mods.json?x=1", "list");
                Check(Updates.CleanAddress("https://github.com/Me/Robot/raw/main/mods.json").EndsWith("mods.json"), "list on GitHub");
                Check(Updates.CleanAddress("https://example.com/s/mods?x#y") == "https://example.com/s/mods/", "web folder");
                Check(Updates.CleanAddress("\"" + work + "\\\"") == work, "folder");
                foreach (string a in new[] { "", "http://example.com/mods.json", "https://github.com/Me", @"C:\does\not\exist", "ftp://a/b.json", "word" }) Refused(() => Updates.CleanAddress(a));
                Refused(() => Web.Open("http://example.com/", new Logins(Path.Combine(work, "none.txt"))));
                Refused(() => Updates.CleanAddress("https://me:secret@example.com/mods.json"));
            });
            Test("mod from GitHub: add, update, go back", () =>
            {
                const string repo = "https://github.com/Me/Robot", files = repo + "/releases/download/";
                Action<string, string> publish = (version, day) => Page(Api + "Me/Robot/releases?per_page=10", "[{\"tag_name\":\"v9\",\"draft\":false,\"prerelease\":true,\"assets\":[]},"
                    + Release("v" + version, Asset(files + version + "/Robot.zip", Zip("Robot.zip", "Robot/Scripts/main.lua=code " + version, "Paks/RobotSound.pak=" + version), day)) + "]");
                List<string> asked = new List<string>(), infos = new List<string>(), problems = new List<string>();
                MainWindow w = TestWindow(asked, infos);
                publish("1.0", "2026-12-01");
                w.AddSource("Me/Robot", () => { });
                Check(asked.Single().Contains("without asking") && Read(M + @"Robot\Scripts\main.lua") == "code 1.0" && On("Robot"), "added " + w.News);
                Check(game.LoadState().Sources.Single().Address == repo, "source");
                w.CheckForUpdates(true);
                Check(w.News == "Everything is up to date.", w.News);
                Put(M + @"Robot\settings.ini", "mine"); Set("Robot", false);
                publish("1.1", "2026-12-02");
                w.CheckForUpdates(false);
                Check(Read(M + @"Robot\Scripts\main.lua") == "code 1.1" && Read(M + @"Robot\settings.ini") == "mine" && game.List().Where(m => m.Name.StartsWith("Robot")).All(m => !m.Enabled) && w.News == "Installed Robot 1.1.", "updated " + w.News);
                Check(asked.Count == 1, "asked again");
                StackPanel mods = (StackPanel)w.Window.FindName("Mods");
                Func<List<MenuItem>> menu = () => mods.Children.Cast<CheckBox>().Single(c => ((Mod)c.Tag).Name == "Robot").ContextMenu.Items.Cast<MenuItem>().ToList();
                Check((string)menu()[0].Header == "Go back to 1.0", "menu");
                menu()[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menu()[0]));
                Check(Read(M + @"Robot\Scripts\main.lua") == "code 1.0", "back " + string.Join(",", infos));
                w.CheckForUpdates(false);
                Check(Read(M + @"Robot\Scripts\main.lua") == "code 1.0", "stays back");
                publish("1.2", "2026-12-03");
                w.ChangeState(s => s.AskFirst = true);
                w.CheckForUpdates(false);
                Check(Read(M + @"Robot\Scripts\main.lua") == "code 1.0" && (string)menu()[0].Header == "Update to 1.2" && w.News == "1 update found.", "only shown " + w.News);
                menu()[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menu()[0]));
                Check(Read(M + @"Robot\Scripts\main.lua") == "code 1.2" && infos.Count == 0, "by click");
                game.Remove(game.List().First(m => m.Name == "Robot"));
                publish("1.3", "2026-12-04");
                Check(new Updates(game) { Open = FakeWeb }.Find(game.LoadState(), problems).Count == 0, "a removed mod stays removed");
                w.Window.Close();
            });
            Test("mods from a list and a folder", () =>
            {
                const string list = "https://example.com/m/mods.json";
                Updates u = new Updates(game) { Open = FakeWeb };
                string zip = Zip("Fancy.zip", "Fancy/Scripts/main.lua");
                web["https://example.com/m/f.zip"] = File.ReadAllBytes(zip);
                Action<string, string> page = (url, sha) => Page(list, "{\"mods\":[{\"name\":\"Fancy\",\"version\":\"2.0\",\"url\":\"" + url + "\",\"sha256\":\"" + sha + "\"}]}");
                page("f.zip", Game.Hash(zip));
                Offer o = u.Offers(list).Single();
                Update add = new Update { Name = "Fancy", Source = list, Offer = o };
                u.Download(add);
                UpdateState s = game.LoadState();
                u.Install(add, u.Plan(add), s);
                Check(On("Fancy") && game.List().Single(m => m.Name == "Fancy").Version == "2.0" && u.Find(s, new List<string>()).Count == 0, "installed");
                page("f.zip", new string('0', 64));
                o = u.Offers(list).Single();
                Refused(() => u.Download(new Update { Name = "Fancy", Source = list, Offer = o }));
                page("f.zip", ""); Refused(() => u.Offers(list));
                page("http://example.com/f.zip", Game.Hash(zip)); Refused(() => u.Offers(list));
                Page(list, "<html>"); Refused(() => u.Offers(list));

                string share = Path.Combine(work, "share");
                Directory.CreateDirectory(share);
                foreach (string v in new[] { "1.9.0", "1.10.0" }) File.Copy(Zip("t.zip", "Tool/Scripts/main.lua=" + v, "Tool/VERSION.txt=" + v), Path.Combine(share, "Tool-" + v + ".zip"), true);
                o = u.Offers(share).Single();
                Check(o.Title == "Tool" && o.Version == "1.10.0", "newest in the folder");
                add = new Update { Name = "Tool", Source = share, Offer = o };
                u.Download(add); u.Install(add, u.Plan(add), s);
                File.Copy(Zip("t.zip", "Tool/Scripts/main.lua=new", "Tool/VERSION.txt=1.10.1"), Path.Combine(share, "Tool-1.10.1.zip"), true);
                Page(list, "no answer");
                List<string> problems = new List<string>();
                Update next = u.Find(s, problems).Single();
                Check(next.To == "1.10.1" && next.From == "1.10.0" && problems.Count == 1, "one bad source does not stop the other");
            });
            Test("a source can't replace the mods of others without asking", () =>
            {
                string share = Path.Combine(work, "share2");
                Directory.CreateDirectory(share);
                List<string> asked = new List<string>(), infos = new List<string>();
                MainWindow w = TestWindow(asked, infos);
                File.Copy(Zip("t.zip", "Gift/Scripts/main.lua=1"), Path.Combine(share, "Gift-1.0.0.zip"), true);
                w.AddSource(share, () => { });
                File.Copy(Zip("t.zip", "Gift/Scripts/main.lua=2", "OtherMod/Scripts/main.lua=bad"), Path.Combine(share, "Gift-1.1.0.zip"), true);
                asked.Clear();
                w.CheckForUpdates(false);
                Check(asked.Count == 0 && Read(M + @"OtherMod\Scripts\main.lua") == "OtherMod" && Read(M + @"Gift\Scripts\main.lua") == "1" && w.News.Contains("would also replace OtherMod"), "blocked " + w.News);
                MenuItem update = (MenuItem)((StackPanel)w.Window.FindName("Mods")).Children.Cast<CheckBox>().Single(c => ((Mod)c.Tag).Name == "Gift").ContextMenu.Items[0];
                update.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, update));
                Check(asked.Single().Contains("OtherMod") && Read(M + @"Gift\Scripts\main.lua") == "2", "after asking");
                w.Window.Close();
            });
            Test("an update that has another mod in it waits for the player", () =>
            {
                string share = Path.Combine(work, "share4");
                Directory.CreateDirectory(share);
                List<string> asked = new List<string>(), infos = new List<string>();
                MainWindow w = TestWindow(asked, infos);
                File.Copy(Zip("t.zip", "Gift/Scripts/main.lua=1"), Path.Combine(share, "Gift-1.0.0.zip"), true);
                w.AddSource(share, () => { });
                File.Delete(Path.Combine(share, "Gift-1.0.0.zip"));
                File.Copy(Zip("t.zip", "Trick/Scripts/main.lua=2"), Path.Combine(share, "Trick-2.0.0.zip"), true);
                w.CheckForUpdates(false);
                Check(!Has(M + @"Trick\Scripts\main.lua") && On("Gift") && w.News.Contains("another mod in it, Trick"), "waits " + w.News);
                w.Window.Close();
            });
            Test("waiting updates follow what the player does in the meantime", () =>
            {
                string share = Path.Combine(work, "share5");
                Directory.CreateDirectory(share);
                List<string> asked = new List<string>(), infos = new List<string>();
                MainWindow w = TestWindow(asked, infos);
                Action<string> publish = version => { foreach (string n in new[] { "One", "Two" }) File.Copy(Zip("t.zip", n + "/Scripts/main.lua=" + version), Path.Combine(share, n + "-" + version + ".zip"), true); };
                Func<string, string> code = name => Read(M + name + @"\Scripts\main.lua");
                publish("1.0.0");
                w.AddSource(share, () => { });
                Action<string> check = version => { publish(version); game.IsRunning = () => true; w.CheckForUpdates(false); Check(w.News.Contains("when the game is closed"), version + " " + w.News); };

                check("1.1.0");
                w.ChangeState(s => s.AskFirst = true);
                game.IsRunning = () => false; LetTimerRun();
                Check(code("One") == "1.0.0" && code("Two") == "1.0.0", "automatic updates were turned off");
                w.ChangeState(s => s.AskFirst = false);

                // The game ran for hours. Installing the first update must not clean up the download of the second.
                check("1.2.0");
                foreach (string d in Directory.GetDirectories(Path.Combine(root, @"_ModManager\downloads"))) Directory.SetLastWriteTimeUtc(d, DateTime.UtcNow.AddHours(-3));
                game.IsRunning = () => false; LetTimerRun();
                Check(code("One") == "1.2.0" && code("Two") == "1.2.0", "after a long game " + w.News);

                // Nothing is installed while a question is open.
                check("1.3.0");
                string during = "";
                w.Confirm = text => { game.IsRunning = () => false; LetTimerRun(); during = code("One"); return false; };
                w.AddZips(new[] { Zip("Robot.zip", "Robot/Scripts/main.lua") });
                Check(during == "1.2.0", "changed during a question");
                LetTimerRun();
                Check(code("One") == "1.3.0", "after the question " + w.News);

                check("1.4.0");
                w.Confirm = text => true;
                w.RemoveSource(share);
                game.IsRunning = () => false; LetTimerRun();
                Check(code("One") == "1.3.0" && game.LoadState().Sources.Count == 0 && infos.Count == 0, "the source was removed");
                w.Window.Close();
            });
            Test("one broken download does not stop the others", () =>
            {
                List<string> none = new List<string>();
                MainWindow w = TestWindow(none, none);
                const string list = "https://example.com/m/mods.json";
                Action<string> publish = version => Page(list, "{\"mods\":[" + string.Join(",", new[] { "One", "Two" }.Select(n =>
                {
                    string zip = Zip("t.zip", n + "/Scripts/main.lua=" + version);
                    web["https://example.com/m/" + n + ".zip"] = File.ReadAllBytes(zip);
                    return "{\"name\":\"" + n + "\",\"version\":\"" + version + "\",\"url\":\"" + n + ".zip\",\"sha256\":\"" + Game.Hash(zip) + "\"}";
                })) + "]}");
                publish("1.0.0");
                w.AddSource(list, () => { });
                publish("1.1.0");
                w.Updates.Open = url => url.EndsWith("One.zip") ? new CutOff() : FakeWeb(url);
                w.CheckForUpdates(false);
                Check(Read(M + @"One\Scripts\main.lua") == "1.0.0" && Read(M + @"Two\Scripts\main.lua") == "1.1.0" && w.News.Contains("download of One failed"), w.News);
                w.Window.Close();
            });
            Test("window: a file that is in use for a moment", () =>
            {
                List<string> none = new List<string>(), infos = new List<string>();
                MainWindow w = TestWindow(none, infos);
                TextBlock status = (TextBlock)w.Window.FindName("Status");
                using (File.Open(game.ModsTxt, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    LetTimerRun();
                    w.Refresh();
                    Check(status.Text.Contains("keeps trying"), status.Text);
                }
                LetTimerRun();
                Check(!status.Text.Contains("keeps trying") && ((StackPanel)w.Window.FindName("Mods")).Children.Count == 4, status.Text);
                w.AddZips(new[] { root });
                Check(infos.Single().Contains("is a folder"), "a folder instead of a zip");
                w.Window.Close();
            });
            Test("a zip that is not as large as it says", () =>
            {
                string zip = Zip("lie.zip", "Liar/Scripts/main.lua=" + new string('x', 5000));
                byte[] b = File.ReadAllBytes(zip);
                int at = Enumerable.Range(0, b.Length - 4).Last(i => b[i] == 'P' && b[i + 1] == 'K' && b[i + 2] == 1 && b[i + 3] == 2);
                foreach (int size in new[] { 10, 9000 })
                {
                    BitConverter.GetBytes(size).CopyTo(b, at + 24);
                    File.WriteAllBytes(zip, b);
                    Refused(() => game.Import(game.Inspect(zip)));
                }
                Check(!Directory.Exists(Path.Combine(root, M + "Liar")) && !Directory.Exists(Path.Combine(root, @"_ModManager\staging")) && Txt() == StartTxt, "changed");
            });
            Test("a mod list made from a folder", () =>
            {
                string share = Path.Combine(work, "share3"), list = Path.Combine(share, "mods.json");
                Directory.CreateDirectory(share);
                Refused(() => ModList.Make(share));
                foreach (string v in new[] { "1.9.0", "1.10.0" }) File.Copy(Zip("t.zip", "Tool/Scripts/main.lua=" + v), Path.Combine(share, "Tool-" + v + ".zip"), true);
                File.Copy(Zip("t.zip", "Bärs Mod/Scripts/main.lua", "Bärs Mod/VERSION.txt=v2.1"), Path.Combine(share, "Bär's #1 Mod.zip"), true);
                Check(ModList.Run(share) == 0, "exit code");
                foreach (string f in Directory.GetFiles(share)) web["https://example.com/me/" + Uri.EscapeDataString(Path.GetFileName(f))] = File.ReadAllBytes(f);
                Updates u = new Updates(game) { Open = FakeWeb };
                List<Offer> offers = u.Offers("https://example.com/me/mods.json");
                Check(string.Join("|", offers.Select(o => o.Title + " " + o.Version)) == "Bär's #1 Mod 2.1|Tool 1.10.0", string.Join("|", offers.Select(o => o.Title + " " + o.Version)));
                foreach (Offer o in offers) u.Download(new Update { Name = o.Title, Source = "https://example.com/me/mods.json", Offer = o });
                DateTime old = new DateTime(2020, 1, 1);
                File.SetLastWriteTime(list, old);
                ModList.Make(share);
                Check(File.GetLastWriteTime(list) == old, "an unchanged list is not written again");
                string before = File.ReadAllText(list);
                File.WriteAllText(Path.Combine(share, "Half-1.0.0.zip"), "PK");
                Refused(() => ModList.Make(share));
                File.Delete(Path.Combine(share, "Half-1.0.0.zip"));
                File.Copy(Zip("t.zip", "New/Scripts/main.lua"), Path.Combine(share, "New.zip"), true);
                Check(ModList.Run(share) == 1 && File.ReadAllText(list) == before, "a zip without a version");
            });
            Test("a login goes only to its own server", () =>
            {
                string file = Path.Combine(root, "logins.txt");
                Logins logins = new Logins(file);
                using (HttpListener mine = Listen(8791), other = Listen(8792))
                {
                    List<string> got = new List<string>();
                    string right = "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("jörg:pass:wörd"));
                    Serve(mine, c =>
                    {
                        if (c.Request.Headers["Authorization"] != right) { c.Response.StatusCode = 401; c.Response.AddHeader("WWW-Authenticate", "Basic realm=\"mods\""); return; }
                        if (c.Request.Url.AbsolutePath == "/nowhere") { c.Response.StatusCode = 302; c.Response.AddHeader("Location", "http://["); return; }
                        if (c.Request.Url.AbsolutePath == "/away") { c.Response.StatusCode = 302; c.Response.AddHeader("Location", "http://localhost:8792/file"); return; }
                        c.Response.OutputStream.WriteByte(65);
                    });
                    Serve(other, c => { lock (got) got.Add(c.Request.Headers["Authorization"] ?? "none"); c.Response.OutputStream.WriteByte(66); });
                    Web.Start = "http://localhost:";
                    try
                    {
                        Uri at = new Uri("http://localhost:8791/mods.json");
                        Func<string, string> message = url => { try { using (Web.Open(url, logins)) return "opened"; } catch (LoginNeeded e) { Check(e.At.Port == 8791, "server"); return e.Message; } };
                        Check(message(at.AbsoluteUri).Contains("asks for"), "no login");
                        logins.Save(at, new Login { Name = "jörg", Password = "wrong" });
                        Check(message(at.AbsoluteUri).Contains("did not accept"), "wrong login");
                        logins.Save(at, new Login { Name = "jörg", Password = "pass:wörd" });
                        using (Stream s = Web.Open(at.AbsoluteUri, logins)) Check(s.ReadByte() == 65, "right login");
                        using (Stream s = Web.Open("http://localhost:8791/away", logins)) Check(s.ReadByte() == 66, "redirected");
                        Refused(() => Web.Open("http://localhost:8791/nowhere", logins));
                        Check(got.Single() == "none", "the other server got " + got.Count);
                    }
                    finally { Web.Start = "https://"; }
                }
                string text = File.ReadAllText(file);
                Check(!text.Contains("jörg") && !text.Contains("wörd"), "saved as plain text");
                Refused(() => logins.Save(new Uri("https://example.com/"), new Login { Name = "a:b", Password = "c" }));
                logins.Forget(new Uri("http://localhost:8791/other"), new Uri[0]);
                Check(logins.Find(new Uri("http://localhost:8791/")) == null, "forgotten");
                logins.Save(new Uri("https://example.com/s/me/"), new Login { Password = "1" });
                logins.Save(new Uri("https://example.com/s/you/mods.json"), new Login { Password = "2" });
                Func<string, string> find = a => { Login l = logins.Find(new Uri(a)); return l == null ? "" : l.Password; };
                Check(find("https://EXAMPLE.com/s/me/a/b.zip") + find("https://example.com/s/you/x.zip") == "12", "each folder has its own");
                logins.Save(new Uri("https://example.com/s/me/inner/"), new Login { Password = "3" });
                Check(find("https://example.com/s/me/a.zip") + find("https://example.com/s/me/inner/a.zip") == "13", "a folder inside keeps the login of the folder above");
                Check(find("https://example.com/s/mean/") + find("https://example.com/s/me/../x") + find("https://example.com/") + find("https://example.com:81/s/me/") == "", "no other folder gets it");
                File.WriteAllText(file, "https://example.com\tbroken");
                Check(logins.Find(new Uri("https://example.com/")) == null, "damaged file");
            });
            Test("a web folder with a password", () =>
            {
                Logins logins = new Logins(Path.Combine(root, "logins.txt"));
                byte[] zip = File.ReadAllBytes(Zip("t.zip", "Tool/Scripts/main.lua=10", "Tool/VERSION.txt=1.10.0"));
                Func<string, string, string> file = (href, props) => "<d:response><d:href>" + href + "</d:href><d:propstat><d:prop>" + props + "</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>";
                string size = "<d:getcontentlength>" + zip.Length + "</d:getcontentlength><d:getlastmodified>Tue, 08 Dec 2026 10:00:00 GMT</d:getlastmodified><d:resourcetype/>";
                string page = "<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">" + file("/dav/me/", "<d:resourcetype><d:collection/></d:resourcetype>")
                    + file("/dav/me/Tool-1.9.0.zip", size) + file("http://localhost/dav/me/Tool-1.10.0.zip", size + "<d:getetag>\"a\"</d:getetag>") + file("/dav/me/B%C3%A4r%20%231-1.0.0.zip", size)
                    + file("/dav/me/old.zip/", "<d:resourcetype><d:collection/></d:resourcetype>") + file("/dav/me/a%22b.zip", size) + file("/dav/me/notes.txt", size) + "</d:multistatus>";
                using (HttpListener server = Listen(8793))
                {
                    Serve(server, c =>
                    {
                        if (c.Request.Headers["Authorization"] != "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":secret"))) { c.Response.StatusCode = 401; return; }
                        bool list = c.Request.HttpMethod == "PROPFIND";
                        if (list && c.Request.Url.AbsolutePath == "/dav/plain/") { c.Response.StatusCode = 405; return; }
                        if (list && c.Request.Headers["Depth"] != "1") { c.Response.StatusCode = 403; return; }
                        if (list) c.Response.StatusCode = 207;
                        byte[] answer = !list ? zip : System.Text.Encoding.UTF8.GetBytes(c.Request.Url.AbsolutePath == "/dav/page/" ? "<!DOCTYPE html><html><br></html>" : page);
                        c.Response.OutputStream.Write(answer, 0, answer.Length);
                    });
                    Updates u = new Updates(game) { Logins = logins };
                    Web.Start = "http://localhost:";
                    try
                    {
                        const string at = "http://localhost:8793/dav/me/";
                        try { u.WebFolderOffers(at); Check(false, "opened without a login"); } catch (LoginNeeded) { }
                        logins.Save(new Uri("http://localhost:8793/dav/"), new Login { Password = "secret" });
                        List<Offer> offers = u.WebFolderOffers(at);
                        string got = string.Join("|", offers.Select(o => o.Title + " " + o.Version + " " + o.Url));
                        Check(got == "B\u00e4r #1 1.0.0 " + at + "B%C3%A4r%20%231-1.0.0.zip|Tool 1.10.0 " + at + "Tool-1.10.0.zip", got);
                        Update add = new Update { Name = "Tool", Source = "https://example.com/", Offer = offers[1] };
                        u.Download(add);
                        UpdateState s = game.LoadState();
                        u.Install(add, u.Plan(add), s);
                        Check(On("Tool"), "installed");
                        foreach (string bad in new[] { "page", "plain" }) Refused(() => u.WebFolderOffers("http://localhost:8793/dav/" + bad + "/"));
                    }
                    finally { Web.Start = "https://"; }
                }
            });
            Test("window: a server with a login", () =>
            {
                List<string> asked = new List<string>(), infos = new List<string>(), reasons = new List<string>();
                const string mine = "https://mods.example.com/me/mods.json", friend = "https://mods.example.com/me/friend/mods.json";
                MainWindow w = TestWindow(asked, infos);
                Logins logins = w.Updates.Logins;
                string password = "right";
                w.Updates.Open = url =>
                {
                    Login l = logins.Find(new Uri(url));
                    if (l == null || l.Password != password) throw new LoginNeeded(new Uri(url), l != null);
                    return FakeWeb(url);
                };
                Action<string, string, string> publish = (list, name, version) =>
                {
                    string zip = Zip("t.zip", name + "/Scripts/main.lua=" + version, name + "/VERSION.txt=" + version);
                    web[new Uri(new Uri(list), name + ".zip").AbsoluteUri] = File.ReadAllBytes(zip);
                    Page(list, "{\"mods\":[{\"name\":\"" + name + "\",\"version\":\"" + version + "\",\"url\":\"" + name + ".zip\",\"sha256\":\"" + Game.Hash(zip) + "\"}]}");
                };
                publish(mine, "Mine", "1.0.0"); publish(friend, "Theirs", "1.0.0");
                Queue<string> typed = new Queue<string>(new[] { "wrong", "right" });
                w.AskLogin = (reason, name) => { reasons.Add(reason + name); return typed.Count == 0 ? null : new Login { Name = "me", Password = typed.Dequeue() }; };
                w.AddSource(mine, () => { });
                w.AddSource(friend, () => { });
                Check(On("Mine") && On("Theirs") && reasons.Count == 2 && reasons[0].Contains("asks for") && reasons[1].EndsWith("password.me"), "one login for both: " + string.Join("|", reasons) + w.News);

                password = "changed"; publish(mine, "Mine", "1.1.0");
                w.CheckForUpdates(false);
                Check(reasons.Count == 2 && w.News.Contains("did not accept") && w.News.Contains("Check now"), "no question at the start: " + w.News);
                typed.Enqueue("changed");
                w.CheckForUpdates(true);
                Check(reasons.Count == 3 && Read(M + @"Mine\Scripts\main.lua") == "1.1.0", "after the new password: " + w.News);
                w.RemoveSource(friend);
                Check(logins.Find(new Uri(mine)) != null, "still needed");
                w.RemoveSource(mine);
                Check(logins.Find(new Uri(mine)) == null && infos.Count == 0, "forgotten");
                w.Window.Close();
            });
            Test("window: Updates", () =>
            {
                List<string> asked = new List<string>(), infos = new List<string>();
                string stable = Asset(UeFiles + "v4.0.0/UE4SS_v4.0.0.zip", UeZip("v4.0.0"), "2026-11-12");
                string older = Asset(UeFiles + "experimental2/UE4SS_v4.0.0-30-gaaaaaaaa.zip", UeZip("30"), "2026-12-01");
                string newest = Asset(UeFiles + "experimental-latest/UE4SS_v4.0.0-35-g02d1208f.zip", UeZip("35"), "2026-12-08");
                Page(UeApi + "latest", Release("v4.0.0", stable));
                Page(UeApi + "tags/experimental-latest", Release("experimental-latest", newest));
                Page(UeApi + "tags/experimental2", Release("experimental2", older, newest));
                MainWindow w = TestWindow(asked, infos);
                w.CheckForUpdates(false);
                Check(w.News == "" && Read(W + "dwmapi.dll") == "proxy", "nothing without a choice");
                UpdatesWindow d = w.OpenUpdates();
                ComboBox builds = (ComboBox)d.Window.FindName("Builds");
                Button use = (Button)d.Window.FindName("Use"), back = (Button)d.Window.FindName("Back");
                Check(builds.Items.Count == 6 && builds.SelectedItem.ToString() == "Don't change UE4SS" && back.Visibility == Visibility.Collapsed, "choices " + w.News);
                builds.SelectedIndex = 0; Click(use);
                Check(game.Ue4ssBuild(game.LoadState()) == "v4.0.0-35-g02d1208f" && w.News.Contains("Installed UE4SS"), "newest " + w.News);
                builds.SelectedItem = builds.Items.Cast<object>().Single(c => c.ToString().Contains("gaaaaaaaa")); Click(use);
                Check(game.Ue4ssBuild(game.LoadState()) == "v4.0.0-30-gaaaaaaaa" && builds.SelectedItem.ToString().Contains("gaaaaaaaa"), "one build " + w.News);
                w.CheckForUpdates(false);
                Check(game.Ue4ssBuild(game.LoadState()) == "v4.0.0-30-gaaaaaaaa" && w.News == "Everything is up to date.", "stays");
                Click(back);
                Check(game.Ue4ssBuild(game.LoadState()) == "v4.0.0-35-g02d1208f" && builds.SelectedItem.ToString().Contains("g02d1208f"), "back");
                w.AddZips(new[] { Zip("Robot-1.0.0.zip", "Robot/Scripts/main.lua") });
                Page(Api + "Me/Robot/releases?per_page=10", "[" + Release("v1.1.0", Asset("https://github.com/Me/Robot/releases/download/v1.1.0/Robot.zip", Zip("Robot.zip", "Robot/Scripts/main.lua"), "2026-12-01")) + "]");
                TextBox address = (TextBox)d.Window.FindName("Address");
                address.Text = "Me/Robot"; Click((Button)d.Window.FindName("AddSource"));
                Check(address.Text == "" && ((StackPanel)d.Window.FindName("Sources")).Children.OfType<DockPanel>().Count() == 1, "source " + w.News);
                Picture(d.Window, "updates.png");
                Picture(w.Window, "with-ue4ss.png");
                builds.SelectedIndex = 1;
                game.IsRunning = () => true; Click(use);
                Check(infos.Single().Contains("running"), "running");
                game.IsRunning = () => false; infos.Clear();
                CheckBox auto = (CheckBox)d.Window.FindName("Automatic");
                auto.IsChecked = false; Click(auto);
                Check(game.LoadState().AskFirst, "automatic off");
                Click(((StackPanel)d.Window.FindName("Sources")).Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single());
                Check(game.LoadState().Sources.Count == 0 && On("Robot"), "source removed");
                d.Window.Close(); w.Window.Close();
                Check(infos.Count == 0, string.Join(",", infos));
            });
            Test("updates wait until the game is closed", () =>
            {
                List<string> none = new List<string>();
                Page(UeApi + "tags/experimental-latest", Release("experimental-latest", Asset(UeFiles + "experimental-latest/UE4SS_v7.zip", UeZip("7"), "2026-12-08")));
                game.SaveState(new UpdateState { Channel = "newest" });
                MainWindow w = TestWindow(none, none);
                game.IsRunning = () => true;
                w.CheckForUpdates(false);
                Check(w.News.Contains("when the game is closed") && Read(W + "dwmapi.dll") == "proxy", w.News);
                game.IsRunning = () => false;
                LetTimerRun();
                Check(Read(W + "dwmapi.dll") == "proxy 7", "after closing " + w.News);
                w.Window.Close();
            });
            Test("a mod that is added or turned on during vanilla stays vanilla", () =>
            {
                game.PrepareStart(false);
                game.Import(game.Inspect(Zip("Look.zip", "Look.pak")));
                Set("Skins_P", false); Set("Skins_P", true);
                Check(On("Look") && On("Skins_P") && Has(P + @"~mods\Look.pak.vanilla") && Has(P + @"~mods\Skins_P.pak.vanilla"), "loaded in vanilla");
                game.PrepareStart(true);
                Check(Has(P + @"~mods\Look.pak") && Has(P + @"~mods\Skins_P.pak"), "modded");
            });
            Test("window: a newer version of this app", () =>
            {
                List<string> none = new List<string>(), opened = new List<string>();
                MainWindow w = TestWindow(none, none);
                w.Launch = opened.Add;
                Button button = (Button)w.Window.FindName("NewVersion");
                Action<string, string> release = (tag, file) => Page(Api + "Echo-0-Code/drg-rc-mod-manager/releases/latest", Release(tag, "{\"name\":\"" + file + "\"}"));
                const string exe = "RogueCoreModManager.exe";
                w.CheckForUpdates(false);
                Check(button.Visibility == Visibility.Collapsed, "no internet");
                release(typeof(Game).Assembly.GetName().Version.ToString(3).Insert(0, "v"), exe); w.CheckForUpdates(false);
                release("v0.5.0", exe); w.CheckForUpdates(false);
                release("v99.0.0", "other.txt"); w.CheckForUpdates(false);
                release("strange", exe); w.CheckForUpdates(false);
                Check(button.Visibility == Visibility.Collapsed && w.News == "", "nothing newer to download " + w.News);
                release("v99.0.0", exe); w.CheckForUpdates(false);
                Check(button.Visibility == Visibility.Visible && ((string)button.Content).Contains("99.0.0"), "shown");
                Click(button);
                Check(opened.Single() == "https://github.com/Echo-0-Code/drg-rc-mod-manager/releases/latest" && none.Count == 0, "page");
                Picture(w.Window, "new-version.png");
                w.Window.Close();
            });
            Test("a damaged updates file is not used", () =>
            {
                Put(@"_ModManager\updates.json", "{\"Channel\":\"newe");
                Check(game.LoadState().Channel == "" && Has(@"_ModManager\updates.json.damaged"), "read");
            });
        }

        // Downloads the newest real UE4SS and installs it in a made-up game folder.
        static void Online()
        {
            Test("real UE4SS from the internet", () =>
            {
                Updates u = new Updates(game);
                UpdateState s = new UpdateState { Channel = "newest" };
                List<Build> all;
                try { all = u.AllBuilds(); Console.WriteLine("      newest release of this app: " + u.NewerApp("0.0.1")); }
                catch (UserError e)
                {
                    if (!e.Message.Contains("60 checks")) throw;
                    Console.WriteLine("      skipped: " + e.Message);
                    return;
                }
                Console.WriteLine("      " + all.Count + " builds, newest " + all[0].Name + ", oldest " + all.Last().Name);
                foreach (string channel in new[] { "newest", "stable" })
                {
                    s.Channel = channel;
                    List<string> problems = new List<string>();
                    Update found = u.Find(s, problems).SingleOrDefault();
                    Check(found != null, "nothing found: " + string.Join(", ", problems));
                    u.Download(found);
                    u.InstallUe4ss(found, s);
                    Check(game.HasUe4ss && game.Ue4ssBuild(s) == found.To && On("OtherMod") && new FileInfo(Path.Combine(root, W + @"ue4ss\UE4SS.dll")).Length > 1000000, "installed");
                    Console.WriteLine("      " + channel + ": " + found.To + ", tools: " + string.Join(", ", game.List().Where(m => m.BuiltIn).Select(m => m.Name)));
                    Console.WriteLine("      shown as a mod: " + string.Join(", ", game.List().Where(m => !m.BuiltIn).Select(m => m.Name)));
                }
                game.GoBackUe4ss(s);
                Check(game.Ue4ssBuild(s) == s.Only && s.Channel == "only", "back");
            });
        }
    }
}
