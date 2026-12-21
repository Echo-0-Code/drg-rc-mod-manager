// Tests the app with made-up game folders, so they never change the real game.
// The first argument is the folder to create them in. The tests also save a picture of the window there.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

        static void Test(string name, Action body)
        {
            count++;
            root = Path.Combine(work, "game" + count);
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
    }
}
