using System.IO;
using System.Windows;
using System.Windows.Controls;
using TunnelLab;

internal static partial class Checks
{
    static void UiSmoke(string temp, string? previewPath = null)
    {
        var fixture = Path.Combine(temp, "ui");
        Directory.CreateDirectory(fixture);
        var preferencesPath = Path.Combine(fixture, "preferences.json");
        var oldPreferences = Preferences.Current;
        try
        {
            Preferences.Save(preferencesPath, new Preferences("ru", false));
            Help.Reload();
            CheckPreferencesDialog(preferencesPath);
            CheckRouteSheet(fixture, previewPath);
        }
        finally
        {
            Preferences.Save(preferencesPath, oldPreferences);
            Help.Reload();
        }
    }

    static void CheckPreferencesDialog(string path)
    {
        var settings = Preferences.Dialog(null, path);
        try
        {
            var sound=FindControl<Button>(settings,"WatchSound");
            Check(sound.Content.ToString()!.Contains("выкл") && !Preferences.Current.WatchSound,"monitor sound defaults to off");
            ClickButton(settings,"WatchSound");
            Check(sound.Content.ToString()!.Contains("вкл") && !Preferences.Current.WatchSound,"sound toggle respects draft until saved");
            var auto = FindControl<Button>(settings, "AutoUpdate");
            Check(auto.Content.ToString() == "При запуске: выкл", "UI startup update check is off");
            ClickButton(settings, "AutoUpdate");
            Check(auto.Content.ToString() == "При запуске: вкл" && !Preferences.Current.CheckOnStartup,
                "UI startup update preference is a draft");
            ClickButton(settings, "En");
            Check(FindControl<Button>(settings, "CheckUpdate").Content.ToString() == "Check now",
                "UI update action is translated");
        }
        finally
        {
            settings.Close();
        }
    }

    static void CheckRouteSheet(string fixture, string? previewPath)
    {
        string GameFolder(string platform)
        {
            var path = Path.Combine(fixture, platform);
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path, LauncherPaths.TargetExe), []);
            return path;
        }

        var savedAt = new DateTimeOffset(2026, 12, 19, 16, 20, 0, TimeSpan.Zero);
        var testedAt = savedAt.AddHours(1);
        var saved = new[]
        {
            new RouteCandidate("MSK1", "MSK1-Saved", "192.0.2.1:29450"),
            new RouteCandidate("MSK2", "MSK2-Saved", "192.0.2.2:29450"),
            new RouteCandidate("MSK2X", "MSK2X-Saved", "192.0.2.3:29450")
        };
        var fresh = new[]
        {
            new Node("MSK1", "MSK1-Fresh", "192.0.2.11:29450"),
            new Node("MSK2", "MSK2-Fresh", "192.0.2.12:29450"),
            new Node("MSK2X", "MSK2X-Fresh", "192.0.2.13:29450")
        };
        var configPath = Path.Combine(fixture, "route.json");
        LauncherConfigCodec.Save(configPath, new LauncherConfig
        {
            Steam = new LauncherProfile { Game = GameFolder("steam"), Mode = "auto" },
            Exbo = new LauncherProfile { Game = GameFolder("exbo"), Mode = "auto" },
            MeasuredAt = savedAt,
            RunLabel = "Saved series",
            Measured = [..saved]
        });

        var history = Path.Combine(fixture, "history");
        var series = Directory.CreateDirectory(Path.Combine(history, "2026-12-19_17-20"));
        var routes = fresh.Select((node, index) => new Route(node, Enumerable.Range(0, 60)
            .Select(i => new Sample(testedAt.AddSeconds(i), 13 + index, 5, false, ""))
            .ToList())).ToArray();
        new Run(testedAt, "fixture", 60, "Fresh series", routes).Save(Path.Combine(series.FullName, "run.json"));

        var actions = new List<string>();
        bool installed = false;
        Task<(int Code, string Output)> FakeAdmin(string action)
        {
            actions.Add(action);
            if (action != "install")
                throw new InvalidOperationException("Unexpected smoke-test component action: " + action);
            installed = true;
            return Task.FromResult((0, ""));
        }
        RouteComponentState FakeState() => new(
            new IfeoInfo(installed ? IfeoState.Ours : IfeoState.NotInstalled, null, null, false),
            new ComponentStatus(installed, installed, installed ? "Fixture installed" : "Fixture absent"),
            0);

        var dashboard = new Dashboard(history, configPath, LauncherConfigCodec.Load, FakeAdmin, FakeState);
        var window = dashboard.Win;
        try
        {
            string Text(string name) => FindControl<TextBlock>(window, name).Text;
            bool Shows(string name) => Text("AutoCandidates").Contains(name, StringComparison.Ordinal);
            void Click(string name) => ClickButton(window, name);

            var table = FindControl<ListBox>(window, "Table");
            Check(table.Items.OfType<Entry>().Select(e => e.Value.Name).SequenceEqual(["MSK1-Fresh"]),
                "UI history loads with the independent table filter");
            var sheet = FindControl<Grid>(window, "Sheet");
            Click("RouteButton");
            Check(sheet.Visibility == Visibility.Visible, "UI route sheet opens");
            Check(Text("ComponentStatus") == "Fixture absent", "UI uses the synthetic component status");
            Check(FindControl<FrameworkElement>(window, "AutoPreview").Visibility == Visibility.Visible,
                "UI shows candidates for Auto");
            Check(saved.All(node => Shows(node.Name)) && !Shows("MSK1-Fresh"),
                "UI Auto initially shows the saved measurement separately from the table");
            string savedSource = Text("AutoSource");
            Check(savedSource.Contains(savedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), StringComparison.Ordinal) &&
                savedSource.Contains("Saved series", StringComparison.Ordinal),
                "UI Auto identifies the date and label of the saved measurement");

            Click("ExcludeSecond");
            Check(Shows("MSK1-Saved") && !Shows("MSK2-Saved") && !Shows("MSK2X-Saved") &&
                Text("AutoExcluded").Contains("MSK2", StringComparison.Ordinal) &&
                Text("AutoExcluded").Contains("MSK2X", StringComparison.Ordinal),
                "UI Steam Auto filter removes both excluded groups");
            Click("ExcludeSecond");
            Check(saved.All(node => Shows(node.Name)), "UI lets Steam allow both groups again");
            Click("ExcludeSecond");
            Click("Exbo");
            Check(saved.All(node => Shows(node.Name)), "UI EXBO Auto still allows both groups");
            Click("Steam");
            Check(!Shows("MSK2-Saved") && !Shows("MSK2X-Saved"), "UI preserves the Steam filter draft");

            Click("UseMeasurement");
            Check(Shows("MSK1-Fresh") && !Shows("MSK2-Fresh") && !Shows("MSK2X-Fresh") &&
                Text("AutoSource") != savedSource, "UI Auto previews the new draft measurement with profile exclusions");
            Check(LauncherConfigCodec.Load(configPath).MeasuredAt == savedAt, "UI preview keeps the measurement in the draft");

            Click("ApplyRoute");
            var config = LauncherConfigCodec.Load(configPath);
            Check(config.MeasuredAt == testedAt && config.Measured.Select(n => n.Name).SequenceEqual(fresh.Select(n => n.Name)),
                "UI apply saves the full selected measurement");
            Check(config.Steam.ExcludedGroups.ToHashSet().SetEquals(["MSK2", "MSK2X"]) && config.Exbo.ExcludedGroups.Count == 0,
                "UI apply stores group exclusions separately per profile");
            Check(actions.SequenceEqual(["install"]) && Text("ComponentStatus") == "Fixture installed",
                "UI apply uses the synthetic admin action");

            Click("Exbo");
            Check(fresh.All(node => Shows(node.Name)), "UI EXBO preview includes MSK2 and MSK2X from the new measurement");
            Click("ModeManual");
            Check(FindControl<FrameworkElement>(window, "AutoPreview").Visibility == Visibility.Collapsed,
                "UI hides the Auto preview in manual mode");
            Click("SheetClose");
            Check(sheet.Visibility == Visibility.Collapsed && FindControl<Grid>(window, "MainGrid").IsEnabled,
                "UI restores dashboard controls after closing the route sheet");

            config.Exbo.Pool = [RouteCandidate.From(fresh[2])!];
            LauncherConfigCodec.Save(configPath, config);
            Click("RouteButton");
            Check(Shows("MSK2X-Fresh") && !Shows("MSK1-Fresh") && !Shows("MSK2-Fresh"),
                "UI Auto preview uses a custom list in place of measured candidates");
            if (previewPath != null)
                dashboard.Preview(previewPath, 1240, 800);
            Click("ApplyRoute");
            Check(actions.SequenceEqual(["install"]), "UI applying an installed component avoids a second install");
            Click("ExcludeSecond");
            Check(!Shows("MSK2X-Fresh") && Text("AutoCandidates").Contains("Маршрут выберет игра", StringComparison.Ordinal),
                "UI explains what happens when exclusions remove the entire custom list");
        }
        finally
        {
            window.Close();
        }
    }

    static T FindControl<T>(Window window, string name) where T : FrameworkElement
        => window.FindName(name) as T ?? throw new InvalidOperationException("Missing smoke-test control: " + name);

    static void ClickButton(Window window, string name)
    {
        var button = FindControl<Button>(window, name);
        if (!button.IsEnabled)
            throw new InvalidOperationException("Smoke-test control is disabled: " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
