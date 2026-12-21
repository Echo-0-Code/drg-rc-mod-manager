// The app window and its buttons.
// To use a different game folder for one run, start the app with: --root "C:\path\to\game"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("Rogue Core Mod Manager")]
[assembly: AssemblyVersion("0.4.0.0")]

namespace RogueCoreModManager
{
    public class MainWindow
    {
        public readonly Window Window;
        Game game;
        readonly ComboBox profiles;
        readonly StackPanel list;
        readonly TextBlock status, folder;
        readonly CheckBox showTools;
        readonly Button add, create, delete, modded, vanilla;
        bool filling;
        string shown;

        // The tests replace these, so that no real dialog opens and the game does not start.
        public Func<string, bool> Confirm;
        public Action<string> Info;
        public Func<string> AskName;
        public Action<string> Launch;
        public Func<string> PickFolder;
        public string SettingsFile = Program.SettingsFile;

        public MainWindow(Game first)
        {
            game = first;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
                Window = (Window)XamlReader.Load(s);
            profiles = Get<ComboBox>("Profiles");
            list = Get<StackPanel>("Mods");
            status = Get<TextBlock>("Status");
            folder = Get<TextBlock>("Folder");
            showTools = Get<CheckBox>("ShowTools");
            add = Get<Button>("Add");
            create = Get<Button>("NewProfile");
            delete = Get<Button>("DeleteProfile");
            modded = Get<Button>("Modded");
            vanilla = Get<Button>("Vanilla");

            Confirm = text => MessageBox.Show(Window, text, Window.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            Info = text => MessageBox.Show(Window, text, Window.Title);
            AskName = AskProfileName;
            Launch = Open;
            PickFolder = () => Program.PickGame(game.Root);

            profiles.SelectionChanged += delegate
            {
                if (filling || profiles.SelectedItem == null) return;
                string name = (string)profiles.SelectedItem;
                Do(() => game.SwitchProfile(name));
            };
            create.Click += delegate
            {
                string name = AskName();
                if (name != null) Do(() => game.CreateProfile(name));
            };
            delete.Click += delegate
            {
                string name = game.ActiveProfile;
                if (Confirm("Delete the profile " + name + "? The mods themselves stay installed.")) Do(() => game.DeleteProfile(name));
            };
            add.Click += delegate
            {
                Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Filter = "Mod zip (*.zip)|*.zip", Multiselect = true, Title = "Add mods" };
                if (d.ShowDialog(Window) == true) AddZips(d.FileNames);
            };
            Get<Button>("ChangeFolder").Click += delegate
            {
                string root = PickFolder();
                if (root != null) Do(() => { Game.Remember(SettingsFile, root); game = new Game(root); });
            };
            modded.Click += delegate { Start(true); };
            vanilla.Click += delegate { Start(false); };
            showTools.Click += delegate { Refresh(); };
            Window.AllowDrop = true;
            Window.Drop += (o, e) =>
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) Window.Dispatcher.BeginInvoke(new Action(() => AddZips(files)));
            };
            // Redraw the list only if the files changed. Redrawing replaces every row,
            // so the click that brings the window to the front would miss its checkbox.
            Window.Activated += delegate { if (shown != OnDisk()) Refresh(); };
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += delegate { ShowRunning(); };
            timer.Start();
            Window.Closed += delegate { timer.Stop(); };
            Refresh();
        }

        T Get<T>(string name) { return (T)Window.FindName(name); }

        string OnDisk()
        {
            return game.Root + "\n" + game.ActiveProfile + "\n" + string.Join("\n", game.Profiles()) + "\n" + string.Join("\n", game.List().Select(m => m.Id + m.Enabled + m.Version + m.Owner));
        }

        public void Refresh()
        {
            filling = true;
            try
            {
                List<string> names = game.Profiles();
                profiles.ItemsSource = names;
                profiles.SelectedItem = names.First(p => p.Equals(game.ActiveProfile, StringComparison.OrdinalIgnoreCase));
                list.Children.Clear();
                List<Mod> all = game.List();
                foreach (Mod mod in all.Where(m => m.Owner == null && (!m.BuiltIn || showTools.IsChecked == true)))
                    list.Children.Add(Row(mod, all.Where(m => mod.Kind != ModKind.Pak && mod.Key.Equals(m.Owner, StringComparison.OrdinalIgnoreCase)).ToList()));
                if (list.Children.Count == 0)
                    list.Children.Add(new TextBlock { Text = "No mods yet. Use Add mod, or drop a zip here.", Margin = new Thickness(12), Foreground = Brushes.Gray });
                folder.Text = game.Root;
                folder.ToolTip = game.Root;
                shown = OnDisk();
            }
            finally { filling = false; }
            ShowRunning();
        }

        UIElement Row(Mod mod, List<Mod> parts)
        {
            string type = mod.BuiltIn ? "UE4SS tool" : mod.Kind == ModKind.Pak ? "Pak" : mod.Kind == ModKind.Cpp ? "C++" : "Lua";
            if (parts.Count > 0) type += " + pak";
            DockPanel content = new DockPanel();
            TextBlock kind = new TextBlock {
                Text = mod.Version == "" ? type : mod.Version + "  \u00B7  " + type, Margin = new Thickness(12, 0, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xAA)) };
            DockPanel.SetDock(kind, Dock.Right);
            content.Children.Add(kind);
            content.Children.Add(new TextBlock { Text = mod.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            CheckBox box = new CheckBox { Content = content, IsChecked = mod.Enabled && parts.All(p => p.Enabled), Tag = mod };
            System.Windows.Automation.AutomationProperties.SetName(box, mod.Title);
            box.Click += delegate { bool on = box.IsChecked == true; Do(() => game.SetEnabled(mod, on)); };
            if (!mod.BuiltIn)
            {
                MenuItem remove = new MenuItem { Header = "Remove" };
                remove.Click += delegate
                {
                    if (Confirm("Remove " + mod.Title + "? It is taken out of the game. A copy is kept in _ModManager\\backups\\mods."))
                        Do(() => game.Remove(mod));
                };
                box.ContextMenu = new ContextMenu();
                box.ContextMenu.Items.Add(remove);
                box.ToolTip = string.Join("\n", new[] { mod }.Concat(parts).Select(m => m.Name)) + "\nRight-click to remove";
            }
            return box;
        }

        void ShowRunning()
        {
            bool running = game.IsRunning();
            foreach (UIElement e in new UIElement[] { profiles, list, add, create, delete, modded, vanilla }) e.IsEnabled = !running;
            int on = game.List().Count(m => m.Enabled && !m.BuiltIn && m.Owner == null);
            status.Text = running ? "Rogue Core is running. Close it to change mods."
                : !game.HasUe4ss ? "UE4SS is not installed, so Lua and C++ mods will not load. The README says how to install it."
                : on == 1 ? "1 mod on" : on + " mods on";
        }

        // Makes one change, shows a message if it fails, then reads the files again and redraws the list.
        bool Do(Action change)
        {
            bool ok = false;
            try { change(); ok = true; }
            catch (UserError e) { Info(e.Message); }
            catch (UnauthorizedAccessException e) { OfferAdmin(e); }
            catch (Exception e) { Info("That did not work:\n" + e.Message); }
            Refresh();
            return ok;
        }

        void OfferAdmin(Exception e)
        {
            if (Program.IsAdmin) { Info("Windows refused the change:\n" + e.Message); return; }
            if (!Confirm("Windows did not allow a change in the game folder:\n" + e.Message + "\n\nRestart the mod manager as administrator?")) return;
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--root \"" + game.Root + "\"") { Verb = "runas", UseShellExecute = true });
                Window.Close();
            }
            catch (System.ComponentModel.Win32Exception) { } // The player clicked No when Windows asked for administrator rights.
        }

        public void AddZips(IEnumerable<string> files)
        {
            foreach (string file in files)
            {
                ImportPlan plan = null;
                if (!Do(() => plan = game.Inspect(file))) continue;
                foreach (ImportItem i in plan.Items.Where(x => x.Similar.Count > 0))
                {
                    string others = string.Join(", ", i.Similar.Select(m => m.Name));
                    if (Confirm(i.Name + " may be another version of " + others + ", which is installed.\n\nReplace " + others + "? Click No to keep both."))
                        i.Replaces.AddRange(i.Similar);
                }
                string names = string.Join("\n", plan.Items.Select(i => "  " + Describe(i)))
                    + (plan.Items.Any(i => i.Exists) ? "\n\nThe replaced files are kept in _ModManager\\backups." : "");
                string text = "Add from " + Path.GetFileName(file) + "?\n\n" + names
                    + "\n\nMods run code on your PC. Only add mods from people you trust."
                    + (plan.Items.Any(i => i.Kind == ModKind.Cpp) ? "\nThis one has a DLL, which can do anything a program can." : "")
                    + (plan.Skipped.Count > 0 ? "\n\nNot added: " + string.Join(", ", plan.Skipped) : "");
                if (Confirm(text)) Do(() => game.Import(plan));
            }
        }

        static string Describe(ImportItem item)
        {
            string text = new ModName(item.Name).Title;
            if (item.Version != "" && !text.EndsWith(item.Version)) text += " " + item.Version;
            if (!item.Exists) return text;
            // If more than one old version is installed, compare with the newest.
            Mod old = item.Replaces[0];
            foreach (Mod m in item.Replaces) if (ModName.Compare(m.Version, old.Version) > 0) old = m;
            int? order = ModName.Compare(item.Version, old.Version);
            if (order == 0) return text + " (this version is already installed, it is installed again)";
            if (order > 0) return text + " (update from " + old.Version + ")";
            if (order < 0) return text + " (older than the installed " + old.Version + ")";
            return text + " (replaces the installed " + (old.Version == "" ? "one" : old.Version) + ")";
        }

        void Start(bool withMods)
        {
            Do(() => { game.PrepareStart(withMods); Launch(Game.StartUrl); });
        }

        static void Open(string url)
        {
            // If this app runs as administrator, let Explorer open the link.
            // Otherwise Steam and the game would run as administrator too.
            if (Program.IsAdmin) Process.Start("explorer.exe", "\"" + url + "\"");
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        string AskProfileName()
        {
            TextBox box = new TextBox { Margin = new Thickness(0, 8, 0, 12), Padding = new Thickness(4), MaxLength = 60 };
            Button ok = new Button { Content = "Create", IsDefault = true, Width = 90, Height = 28, HorizontalAlignment = HorizontalAlignment.Right };
            StackPanel p = new StackPanel { Margin = new Thickness(16) };
            p.Children.Add(new TextBlock { Text = "Name of the new profile. It starts with the mods that are on now.", TextWrapping = TextWrapping.Wrap });
            p.Children.Add(box);
            p.Children.Add(ok);
            Window w = new Window { Title = "New profile", Content = p, Owner = Window, Width = 340, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            ok.Click += delegate { w.DialogResult = true; };
            box.Focus();
            return w.ShowDialog() == true ? box.Text : null;
        }
    }

    public static class Program
    {
        public static bool IsAdmin
        {
            get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        public static readonly string SettingsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"RogueCoreModManager\game-folder.txt");

        // Asks for the game folder until the player picks the right one. Returns null if they cancel.
        public static string PickGame(string start)
        {
            while (true)
            {
                System.Windows.Forms.FolderBrowserDialog d = new System.Windows.Forms.FolderBrowserDialog {
                    Description = "Pick the Rogue Core folder (the one with RogueCore.exe). In Steam: right-click the game, Manage, Browse local files.",
                    ShowNewFolderButton = false, SelectedPath = start ?? "" };
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
                string root = Game.FromPicked(d.SelectedPath);
                if (root != null) return root;
                MessageBox.Show("Rogue Core is not in that folder. Pick the folder with RogueCore.exe in it.", "Rogue Core Mod Manager");
            }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                int at = Array.IndexOf(args, "--root");
                string root = at >= 0 && at + 1 < args.Length ? args[at + 1]
                    : Game.Remembered(SettingsFile) ?? Game.Find(AppDomain.CurrentDomain.BaseDirectory);
                if (!Game.IsGameRoot(root))
                {
                    root = PickGame(null);
                    if (root == null) return;
                    Game.Remember(SettingsFile, root);
                }
                new Application().Run(new MainWindow(new Game(root)).Window);
            }
            catch (Exception e) { MessageBox.Show("The mod manager had to close:\n" + e.Message, "Rogue Core Mod Manager"); }
        }
    }
}
