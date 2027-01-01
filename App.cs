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
[assembly: AssemblyVersion("0.6.1.0")]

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
        readonly Button add, create, delete, modded, vanilla, change, newVersion;
        bool filling;
        string shown;
        UpdatesWindow dialog;                       // The Updates window, while it is open.
        List<Update> waiting = new List<Update>();  // Updates that are not installed yet.
        int asking;                                 // Above 0 while mods are being added. The timer keeps running while a question is open.
        DateTime holdUntil;                         // The game takes a moment to start. Don't change files in that time.

        public Updates Updates;
        public UpdateState State = new UpdateState();
        public string News = "";                    // What the last check or update did.
        public bool Busy;

        // The tests replace these, so that no real dialog opens and the game does not start.
        public Func<string, bool> Confirm;
        public Action<string> Info;
        public Func<string> AskName;
        public Action<string> Launch;
        public Func<string> PickFolder;
        public Func<List<Offer>, List<Offer>> PickOffers;
        public Action<UpdatesWindow> ShowUpdates;
        public Func<string, string, Login> AskLogin;    // Gets the reason and the last user name.
        // Runs the first part in the background and then the second part in the window. The second part gets the error, or null.
        public Action<Action, Action<Exception>> InBackground;
        public string SettingsFile = Program.SettingsFile;

        public MainWindow(Game first)
        {
            game = first;
            Updates = new Updates(game);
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
            change = Get<Button>("ChangeFolder");
            newVersion = Get<Button>("NewVersion");

            Confirm = text => MessageBox.Show(Front, text, Window.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            Info = text => MessageBox.Show(Front, text, Window.Title);
            AskName = AskProfileName;
            Launch = Open;
            PickFolder = () => Program.PickGame(game.Root);
            PickOffers = AskWhichMods;
            AskLogin = AskNameAndPassword;
            ShowUpdates = d => { d.Window.Owner = Window; d.LoadBuilds(); d.Window.ShowDialog(); };
            InBackground = (work, done) => System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                Exception error = null;
                try { work(); } catch (Exception e) { error = e; }
                Window.Dispatcher.BeginInvoke(new Action(() => done(error)));
            });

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
            Get<Button>("Updates").Click += delegate { OpenUpdates(); };
            change.Click += delegate
            {
                string root = PickFolder();
                if (root != null) Do(() => { Game.Remember(SettingsFile, root); game = new Game(root); Updates = new Updates(game); waiting.Clear(); News = ""; });
            };
            newVersion.Click += delegate { Do(() => Launch(Updates.AppPage)); };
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
            Window.Activated += delegate { Reading(() => { if (shown != OnDisk()) Refresh(); }); };
            DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += delegate { Reading(() => { InstallWaiting(); if (shown == null) Refresh(); else ShowRunning(); }); };
            timer.Start();
            Window.Closed += delegate { timer.Stop(); };
            Refresh();
        }

        Window Front { get { return dialog != null ? dialog.Window : Window; } }

        T Get<T>(string name) { return (T)Window.FindName(name); }

        string OnDisk()
        {
            return game.Root + "\n" + game.ActiveProfile + "\n" + string.Join("\n", game.Profiles()) + "\n" + string.Join("\n", game.List().Select(m => m.Id + m.Enabled + m.Version + m.Owner));
        }

        // Another program can have a file open for a moment. The timer then tries again.
        void Reading(Action read)
        {
            string problem;
            try { read(); return; }
            catch (IOException e) { problem = e.Message; }
            catch (UnauthorizedAccessException e) { problem = e.Message; }
            shown = null;
            status.Text = "A file in the game folder can't be read. The app keeps trying.\n" + problem;
        }

        public void Refresh() { Reading(ShowAll); }

        void ShowAll()
        {
            filling = true;
            try
            {
                State = game.LoadState();
                List<string> names = game.Profiles();
                profiles.ItemsSource = names;
                profiles.SelectedItem = names.First(p => p.Equals(game.ActiveProfile, StringComparison.OrdinalIgnoreCase));
                List<Mod> all = game.List();
                list.Children.Clear();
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
            if (dialog != null) dialog.Refresh();
        }

        UIElement Row(Mod mod, List<Mod> parts)
        {
            string type = mod.BuiltIn ? "UE4SS tool" : mod.Kind == ModKind.Pak ? "Pak" : mod.Kind == ModKind.Cpp ? "C++" : "Lua";
            if (parts.Count > 0) type += " + pak";
            Bound bound = mod.BuiltIn ? null : Updates.BoundOf(State, mod);
            Update update = bound == null ? null : waiting.FirstOrDefault(u => u.Bound != null && u.Bound.Key == bound.Key && u.Bound.Has(mod));
            string version = update == null ? mod.Version : (mod.Version + " \u2192 " + update.To).Trim();
            DockPanel content = new DockPanel();
            TextBlock kind = new TextBlock {
                Text = version == "" ? type : version + "  \u00B7  " + type, Margin = new Thickness(12, 0, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xAA)) };
            DockPanel.SetDock(kind, Dock.Right);
            content.Children.Add(kind);
            content.Children.Add(new TextBlock { Text = mod.Title, TextTrimming = TextTrimming.CharacterEllipsis });
            CheckBox box = new CheckBox { Content = content, IsChecked = mod.Enabled && parts.All(p => p.Enabled), Tag = mod };
            System.Windows.Automation.AutomationProperties.SetName(box, mod.Title);
            box.Click += delegate { bool on = box.IsChecked == true; Do(() => game.SetEnabled(mod, on)); };
            if (!mod.BuiltIn)
            {
                box.ContextMenu = new ContextMenu();
                if (update != null)
                {
                    MenuItem install = new MenuItem { Header = "Update to " + update.To };
                    install.Click += delegate { InstallMods(new List<Update> { update }, false); };
                    box.ContextMenu.Items.Add(install);
                }
                if (Updates.CanGoBack(bound))
                {
                    MenuItem back = new MenuItem { Header = "Go back to " + (bound.OldVersion == "" ? "the earlier version" : bound.OldVersion) };
                    back.Click += delegate { Do(() => { UpdateState s = game.LoadState(); Updates.GoBack(Updates.BoundOf(s, mod), s); }); };
                    box.ContextMenu.Items.Add(back);
                }
                MenuItem remove = new MenuItem { Header = "Remove" };
                remove.Click += delegate
                {
                    if (Confirm("Remove " + mod.Title + "? It is taken out of the game. A copy is kept in _ModManager\\backups\\mods."))
                        Do(() =>
                        {
                            game.Remove(mod);
                            ChangeState(s => { foreach (Source x in s.Sources) x.Mods.RemoveAll(b => b.Has(mod)); s.Sources.RemoveAll(x => x.Mods.Count == 0); });
                        });
                };
                box.ContextMenu.Items.Add(remove);
                box.ToolTip = string.Join("\n", new[] { mod }.Concat(parts).Select(m => m.Name))
                    + (bound == null ? "" : "\nFrom " + State.Sources.First(s => s.Mods.Contains(bound)).Address) + "\nRight-click for more";
            }
            return box;
        }

        void ShowRunning()
        {
            bool running = game.IsRunning();
            foreach (UIElement e in new UIElement[] { profiles, list, add, create, delete, modded, vanilla }) e.IsEnabled = !running;
            change.IsEnabled = !Busy;
            int on = game.List().Count(m => m.Enabled && !m.BuiltIn && m.Owner == null);
            status.Text = running ? "Rogue Core is running. Close it to change mods."
                : !game.HasUe4ss ? "UE4SS is not installed, so Lua and C++ mods will not load. Click Updates to install it."
                : (on == 1 ? "1 mod on" : on + " mods on") + (Ue4ssBuild == "" ? "" : "  \u00B7  UE4SS " + Ue4ssBuild);
            if (News != "") status.Text += "\n" + News;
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

        // Waiting updates are not installed while this runs, because it may ask the player something first.
        void WithQuestions(Action action)
        {
            asking++;
            try { action(); } finally { asking--; }
        }

        public void AddZips(IEnumerable<string> files) { WithQuestions(() => AddEach(files)); }

        void AddEach(IEnumerable<string> files)
        {
            foreach (string file in files)
            {
                if (Directory.Exists(file)) { Info(Path.GetFileName(file) + " is a folder. Make a zip of it and add that."); continue; }
                ImportPlan plan = null;
                if (!Do(() => plan = game.Inspect(file))) continue;
                if (Ask(plan, Path.GetFileName(file), "")) Do(() => game.Import(plan));
            }
        }

        // Shows what a zip adds and replaces. True if the player wants it.
        bool Ask(ImportPlan plan, string from, string more)
        {
            foreach (ImportItem i in plan.Items.Where(x => x.Similar.Count > 0))
            {
                string others = string.Join(", ", i.Similar.Select(m => m.Name));
                if (Confirm(i.Name + " may be another version of " + others + ", which is installed.\n\nReplace " + others + "? Click No to keep both."))
                    i.Replaces.AddRange(i.Similar);
            }
            string names = string.Join("\n", plan.Items.Select(i => "  " + Describe(i)))
                + (plan.Items.Any(i => i.Exists) ? "\n\nThe replaced files are kept in _ModManager\\backups." : "");
            string text = "Add from " + from + "?\n\n" + names
                + "\n\nMods run code on your PC. Only add mods from people you trust."
                + (plan.Items.Any(i => i.Kind == ModKind.Cpp) ? "\nThis one has a DLL, which can do anything a program can." : "")
                + (plan.Skipped.Count > 0 ? "\n\nNot added: " + string.Join(", ", plan.Skipped) : "") + more;
            return Confirm(text);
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
            Do(() => { game.PrepareStart(withMods); holdUntil = DateTime.UtcNow.AddMinutes(2); Launch(Game.StartUrl); });
        }

        static void Open(string url)
        {
            // If this app runs as administrator, let Explorer open the link.
            // Otherwise Steam and the game would run as administrator too.
            if (Program.IsAdmin) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + url + "\"");
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        // Updates

        public bool HasUe4ss { get { return game.HasUe4ss; } }
        public string Ue4ssBuild { get { return game.HasUe4ss ? game.Ue4ssBuild(State) : ""; } }
        public bool CanGoBackUe4ss { get { return game.CanGoBack(State); } }

        public UpdatesWindow OpenUpdates()
        {
            Refresh();
            dialog = new UpdatesWindow(this);
            UpdatesWindow opened = dialog;
            opened.Window.Closed += delegate { dialog = null; Refresh(); };
            ShowUpdates(opened);
            return opened;
        }

        public void ChangeState(Action<UpdateState> change)
        {
            Do(() => { UpdateState s = game.LoadState(); change(s); game.SaveState(s); });
        }

        // Does slow work in the background. Then runs the second part in the window, if the work succeeded.
        // Without a text, the message in the window stays.
        // If a server wants a login, this asks for it and then does "again", if there is one.
        public void Work(string text, Action work, Action then, Action again = null)
        {
            if (Busy) return;
            Busy = true;
            if (text != "") News = text;
            Refresh();
            InBackground(work, error =>
            {
                Busy = false;
                if (text != "" || error != null) News = error == null ? "" : error is UserError ? error.Message : "That did not work: " + error.Message;
                if (error == null) then();
                Refresh();
                if (error is LoginNeeded && again != null && EnterLogin((LoginNeeded)error)) again();
            });
        }

        // Returns false if the player cancels.
        bool EnterLogin(LoginNeeded e)
        {
            Login old = Updates.Logins.Find(e.At), login = AskLogin(e.Message, old == null ? "" : old.Name);
            return login != null && Do(() => Updates.Logins.Save(e.At, login));
        }

        // Shows a button if this app has a newer version. Without internet it stays hidden.
        void CheckForNewApp()
        {
            string version = "";
            InBackground(() => version = Updates.NewerApp(Assembly.GetExecutingAssembly().GetName().Version.ToString()), error =>
            {
                if (version == "") return;
                newVersion.Content = "Version " + version + " of this app is available. Open the download page";
                newVersion.Visibility = Visibility.Visible;
            });
        }

        // Looks for new versions. Installs them if the player wants that, else shows them in the list.
        public void CheckForUpdates(bool clicked)
        {
            CheckForNewApp();
            UpdateState state = null;
            if (!Do(() => state = game.LoadState())) return;
            if (state.Channel == "" && state.Sources.Count == 0)
            {
                if (clicked) { News = "There is nothing to check. Choose a UE4SS build or add a source first."; Refresh(); }
                return;
            }
            List<Update> found = null;
            List<string> problems = new List<string>();
            List<LoginNeeded> closed = new List<LoginNeeded>();
            Work("Checking for updates...", () =>
            {
                found = Updates.Find(state, problems, closed);
                foreach (Update u in found.Where(x => x.Build != null || !state.AskFirst))
                    try { Updates.Download(u); }
                    catch (UserError e)
                    {
                        problems.Add(e.Message);
                        if (e is LoginNeeded) closed.Add((LoginNeeded)e);
                    }
                    catch (UnauthorizedAccessException e) { problems.Add("The download of " + u.Name + " failed: " + e.Message); }
            }, () =>
            {
                if (clicked && closed.Count > 0 && EnterLogin(closed[0])) { CheckForUpdates(true); return; }
                if (closed.Count > 0) problems.Add("Click Updates and then Check now to log in.");
                waiting = found;
                int more = found.Count(u => u.File == null);
                if (more > 0) problems.Insert(0, more == 1 ? "1 update found." : more + " updates found.");
                News = problems.Count > 0 ? string.Join("\n", problems) : found.Count == 0 ? "Everything is up to date." : "Updates install when the game is closed.";
                string before = News;
                InstallWaiting();
                if (News != before && problems.Count > 0) News += "\n" + before;
            });
        }

        // Installs what was downloaded, but never while the game runs or starts.
        void InstallWaiting()
        {
            List<Update> ready = waiting.Where(u => u.File != null && (u.Build != null || !State.AskFirst)).ToList();
            if (ready.Count == 0 || asking > 0 || Busy || DateTime.UtcNow < holdUntil || game.IsRunning()) return;
            InstallMods(ready, true);
        }

        // If automatic, an update that is another mod, or would replace a mod from somewhere else, waits until the player starts it.
        void InstallMods(List<Update> updates, bool automatic)
        {
            if (updates.Any(u => u.File == null))
            {
                Work("Downloading " + string.Join(", ", updates.Select(u => u.Name)) + "...", () => { foreach (Update u in updates) Updates.Download(u); }, () => InstallMods(updates, automatic));
                return;
            }
            WithQuestions(() => InstallEach(updates, automatic));
        }

        void InstallEach(List<Update> updates, bool automatic)
        {
            List<string> done = new List<string>(), problems = new List<string>();
            foreach (Update u in updates)
            {
                try
                {
                    UpdateState state = game.LoadState();
                    if (u.Build != null) Updates.InstallUe4ss(u, state);
                    else if (!Updates.IsWanted(u, state)) { waiting.Remove(u); continue; }
                    else
                    {
                        ImportPlan plan = Updates.Plan(u);
                        List<Mod> strangers = Updates.Strangers(u, plan);
                        bool other = !plan.Items.Any(i => i.Replaces.Any(u.Bound.Has));
                        if ((strangers.Count > 0 || other) && automatic)
                        {
                            u.File = null;
                            problems.Add(u.Name + " " + u.To + (strangers.Count > 0 ? " would also replace " + string.Join(", ", strangers.Select(m => m.Name)) : " has another mod in it, " + string.Join(", ", plan.Items.Select(i => i.Name)))
                                + ". Right-click " + u.Name + " to update it anyway.");
                            continue;
                        }
                        if ((strangers.Count > 0 || other) && !Ask(plan, u.Source, "")) continue;
                        Updates.Install(u, plan, state);
                    }
                    done.Add((u.Name + " " + u.To).Trim());
                }
                catch (UnauthorizedAccessException e) { if (!automatic) OfferAdmin(e); problems.Add("Windows did not allow the update of " + u.Name + ". Start the app as administrator to install it."); }
                catch (Exception e) { problems.Add(u.Name + " was not updated: " + e.Message); }
                waiting.Remove(u);
            }
            if (done.Count > 0) problems.Insert(0, "Installed " + string.Join(", ", done) + ".");
            if (problems.Count > 0) News = string.Join("\n", problems);
            Refresh();
            if (dialog != null) dialog.ShowChosen();
        }

        public void UseUe4ss(string channel, string only)
        {
            if (channel != "" && game.IsRunning()) { Info("Rogue Core is running. Close the game first."); return; }
            waiting.RemoveAll(u => u.Build != null);
            News = "";
            ChangeState(s => { s.Channel = channel; s.Only = only; });
            if (channel != "") CheckForUpdates(true);
        }

        public void GoBackUe4ss()
        {
            waiting.RemoveAll(u => u.Build != null);
            if (Do(() => { UpdateState s = game.LoadState(); game.GoBackUe4ss(s); }))
                News = "UE4SS now stays on this build. To get updates again, choose another line in the list.";
            Refresh();
            if (dialog != null) dialog.ShowChosen();
        }

        public void AddSource(string text, Action added)
        {
            string address = null;
            if (!Do(() => address = Updates.CleanAddress(text))) return;
            List<Offer> offers = null;
            Work("Looking for mods...", () => offers = Updates.Offers(address), () =>
            {
                List<Update> picked = null;
                WithQuestions(() => picked = PickOffers(offers).Select(o => new Update { Name = o.Title, To = o.Version, Source = address, Offer = o }).ToList());
                if (picked.Count == 0) return;
                Action download = null;
                download = () => Work("Downloading " + string.Join(", ", picked.Select(u => u.Name)) + "...", () => { foreach (Update u in picked) Updates.Download(u); }, () =>
                {
                    List<string> names = new List<string>();
                    WithQuestions(() =>
                    {
                        foreach (Update u in picked)
                        {
                            ImportPlan plan = null;
                            if (!Do(() => plan = Updates.Plan(u))) continue;
                            string more = State.AskFirst ? "" : "\n\nThe app then installs new versions from this source without asking:\n" + address;
                            if (Ask(plan, u.Offer.File, more) && Do(() => Updates.Install(u, plan, game.LoadState()))) names.Add(u.Name);
                        }
                    });
                    if (names.Count == 0) return;
                    News = "Added " + string.Join(", ", names) + ".";
                    added();
                }, download);
                download();
            }, () => AddSource(text, added));
        }

        public void RemoveSource(string address)
        {
            if (Confirm("Remove this source?\n" + address + "\n\nIts mods stay installed, but they get no more updates."))
                ChangeState(s =>
                {
                    s.Sources.RemoveAll(x => x.Address == address);
                    if (!Updates.IsFolder(address)) Updates.Logins.Forget(new Uri(address), s.Sources.Where(x => !Updates.IsFolder(x.Address)).Select(x => new Uri(x.Address)));
                });
        }

        // Lets the player choose which mods of a source to install. Mods that are already installed are ticked.
        List<Offer> AskWhichMods(List<Offer> offers)
        {
            if (offers.Count == 1) return offers;
            HashSet<string> have = new HashSet<string>(game.List().Select(m => new ModName(m.Name).Base));
            StackPanel boxes = new StackPanel();
            foreach (Offer o in offers)
                boxes.Children.Add(new CheckBox { Content = new TextBlock { Text = (o.Title + " " + o.Version).Trim() }, Tag = o, IsChecked = have.Contains(new ModName(o.Title).Base) });
            Button ok = new Button { Content = "Continue", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            DockPanel p = new DockPanel { Margin = new Thickness(16) };
            TextBlock text = new TextBlock { Text = "Which mods do you want from this source?", Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(text, Dock.Top);
            DockPanel.SetDock(ok, Dock.Bottom);
            p.Children.Add(text);
            p.Children.Add(ok);
            p.Children.Add(new ScrollViewer { Content = boxes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Window w = new Window { Title = "Add source", Content = p, Owner = Front, Width = 400, MaxHeight = 600, SizeToContent = SizeToContent.Height, Resources = Window.Resources,
                Background = Window.Background, Foreground = Window.Foreground, FontSize = Window.FontSize, FontFamily = Window.FontFamily, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            ok.Click += delegate { w.DialogResult = true; };
            return w.ShowDialog() == true ? boxes.Children.Cast<CheckBox>().Where(b => b.IsChecked == true).Select(b => (Offer)b.Tag).ToList() : new List<Offer>();
        }

        Login AskNameAndPassword(string reason, string name)
        {
            TextBox user = new TextBox { Text = name, Margin = new Thickness(0, 4, 0, 8), Padding = new Thickness(4) };
            PasswordBox password = new PasswordBox { Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(4) };
            Button ok = new Button { Content = "Log in", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
            StackPanel p = new StackPanel { Margin = new Thickness(16) };
            p.Children.Add(new TextBlock { Text = reason, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
            p.Children.Add(new Label { Content = "_User name (leave empty if there is only a password)", Target = user, Padding = new Thickness(0), Foreground = Window.Foreground });
            p.Children.Add(user);
            p.Children.Add(new Label { Content = "_Password", Target = password, Padding = new Thickness(0), Foreground = Window.Foreground });
            p.Children.Add(password);
            p.Children.Add(ok);
            Window w = new Window { Title = "Log in", Content = p, Owner = Front, Width = 360, SizeToContent = SizeToContent.Height, Resources = Window.Resources,
                Background = Window.Background, Foreground = Window.Foreground, FontSize = Window.FontSize, FontFamily = Window.FontFamily, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            ok.Click += delegate { w.DialogResult = true; };
            user.Focus();
            return w.ShowDialog() == true ? new Login { Name = user.Text.Trim(), Password = password.Password } : null;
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
        public static readonly string LoginsFile = Path.Combine(Path.GetDirectoryName(SettingsFile), "logins.txt");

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
            if (args.Length == 2 && args[0] == "--make-list") { Environment.ExitCode = ModList.Run(args[1]); return; }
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
                MainWindow main = new MainWindow(new Game(root));
                main.Window.Loaded += delegate { main.CheckForUpdates(false); };
                new Application().Run(main.Window);
            }
            catch (Exception e) { MessageBox.Show("The mod manager had to close:\n" + e.Message, "Rogue Core Mod Manager"); }
        }
    }
}
