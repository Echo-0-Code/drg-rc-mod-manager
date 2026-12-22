// The window that opens with the Updates button: the UE4SS build, and the sources of mods.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace RogueCoreModManager
{
    public class UpdatesWindow
    {
        // One line in the list of builds.
        class Choice
        {
            public string Text, Channel, Only = "";
            public override string ToString() { return Text; }
        }

        public readonly Window Window;
        readonly MainWindow main;
        readonly ComboBox builds;
        readonly Button use, back, add, check;
        readonly CheckBox automatic;
        readonly StackPanel sources;
        readonly TextBlock installed, note;
        readonly TextBox address;
        List<Build> all = new List<Build>();
        bool wanted;    // The list of builds still has to be loaded.

        public UpdatesWindow(MainWindow owner)
        {
            main = owner;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("UpdatesWindow.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Resources = main.Window.Resources;
            builds = Get<ComboBox>("Builds");
            use = Get<Button>("Use");
            back = Get<Button>("Back");
            add = Get<Button>("AddSource");
            check = Get<Button>("Check");
            automatic = Get<CheckBox>("Automatic");
            sources = Get<StackPanel>("Sources");
            installed = Get<TextBlock>("Installed");
            note = Get<TextBlock>("Note");
            address = Get<TextBox>("Address");

            use.Click += delegate
            {
                Choice c = (Choice)builds.SelectedItem;
                if (c != null) main.UseUe4ss(c.Channel, c.Only);
            };
            back.Click += delegate { main.GoBackUe4ss(); };
            add.Click += delegate { main.AddSource(address.Text, () => address.Clear()); };
            check.Click += delegate { main.CheckForUpdates(true); };
            automatic.Click += delegate { bool on = automatic.IsChecked == true; main.ChangeState(s => s.AskFirst = !on); };
            ShowChoices();
            Refresh();
        }

        T Get<T>(string name) { return (T)Window.FindName(name); }

        // Gets the list of older builds. Until it is there, the player can only choose the other lines.
        // If the app is busy, this waits until Refresh is called at the end of that work.
        public void LoadBuilds()
        {
            wanted = main.Busy;
            if (wanted) return;
            List<Build> got = null;
            main.Work("", () => got = main.Updates.AllBuilds(), () => { all = got; ShowChoices(); });
        }

        void ShowChoices()
        {
            UpdateState state = main.State;
            string now = main.Ue4ssBuild;
            List<Choice> choices = new List<Choice> {
                new Choice { Channel = "newest", Text = "Always the newest build" },
                new Choice { Channel = "stable", Text = "Always the newest stable version" },
                new Choice { Channel = "", Text = "Don't change UE4SS" } };
            foreach (Build b in all) choices.Add(new Choice { Channel = "only", Only = b.Name, Text = "Only " + b.Name + "  (" + b.Date.ToLocalTime().ToString("d MMM yyyy") + ")" });
            foreach (string name in new[] { now, state.Channel == "only" ? state.Only : "" })
                if (name != "" && !choices.Any(c => Game.SameBuild(c.Only, name))) choices.Insert(3, new Choice { Channel = "only", Only = name, Text = "Only " + name });
            builds.ItemsSource = choices;
            builds.SelectedItem = state.Channel == "" && !main.HasUe4ss ? choices[0]
                : choices.First(c => c.Channel == state.Channel && (c.Channel != "only" || Game.SameBuild(c.Only, state.Only) || c.Only == state.Only));
        }

        public void Refresh()
        {
            UpdateState state = main.State;
            string now = main.Ue4ssBuild;
            installed.Text = !main.HasUe4ss ? "Not installed. Most mods need it." : now == "" ? "Installed, but the app can't tell which build it is." : "Installed: " + now;
            back.Visibility = main.CanGoBackUe4ss ? Visibility.Visible : Visibility.Collapsed;
            back.Content = "Go back to " + (state.PreviousBuild == "" ? "the build from before" : state.PreviousBuild);
            automatic.IsChecked = !state.AskFirst;
            note.Text = main.News;
            note.Visibility = main.News == "" ? Visibility.Collapsed : Visibility.Visible;
            foreach (UIElement e in new UIElement[] { use, back, add, check, sources, builds, automatic }) e.IsEnabled = !main.Busy;

            sources.Children.Clear();
            foreach (Source source in state.Sources)
            {
                string at = source.Address;
                Button remove = new Button { Content = "Remove", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(remove, "Remove " + at);
                remove.Click += delegate { main.RemoveSource(at); };
                StackPanel text = new StackPanel();
                text.Children.Add(new TextBlock { Text = at, ToolTip = at, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = string.Join(", ", source.Mods.Select(m => m.Title)), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xAA)) });
                DockPanel row = new DockPanel { Margin = new Thickness(8, 6, 6, 6), Tag = source };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(text);
                sources.Children.Add(row);
            }
            if (sources.Children.Count == 0) sources.Children.Add(new TextBlock { Text = "No sources yet.", Margin = new Thickness(12), Foreground = Brushes.Gray });
            if (wanted && !main.Busy) LoadBuilds();
        }

        public void ShowChosen() { ShowChoices(); Refresh(); }
    }
}
