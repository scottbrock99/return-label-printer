using System.Windows;
using ReturnLabelPrinter.Core;

namespace ReturnLabelPrinter;

public partial class App : Application
{
    SingleInstance? instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        string? file = e.Args.FirstOrDefault(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
        instance = new SingleInstance();
        if (!instance.IsFirst)
        {
            // Hand the file (or just "show yourself") to the copy that's already running.
            if (SingleInstance.SendToRunning(file != null ? Path.GetFullPath(file) : ""))
            {
                Shutdown();
                return;
            }
        }
        base.OnStartup(e);

        var settings = AppSettings.Load();
        ApplyTheme(settings.Theme);
        var w = new MainWindow(settings);
        MainWindow = w;
        w.Show();
        if (instance.IsFirst)
        {
            instance.MessageReceived += msg => Dispatcher.BeginInvoke(() => w.BringToFrontAndOpen(msg));
            instance.StartListening();
        }
        if (file != null) w.OpenFromCommandLine(Path.GetFullPath(file));
    }

    static string themeSetting = "System";
    static bool watchingSystemTheme;

    /// <summary>
    /// Applies "Light", "Dark" or "System". The Fluent theme still draws menus and scroll bars, so it is
    /// switched to match; the daisyUI palette is then copied over the top as top-level resources, which
    /// take precedence over the Fluent dictionary that ThemeMode merges in.
    /// </summary>
    public static void ApplyTheme(string theme)
    {
        themeSetting = theme;
        bool dark = theme switch
        {
            "Light" => false,
            "Dark" => true,
            _ => SystemUsesDarkTheme(),
        };
        Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        // Keep the daisyUI control styles after the Fluent dictionary so their implicit styles win.
        var merged = Current.Resources.MergedDictionaries;
        var controls = merged.FirstOrDefault(d => d.Source?.OriginalString.EndsWith("Daisy.Controls.xaml", StringComparison.OrdinalIgnoreCase) == true);
        if (controls != null && merged.IndexOf(controls) != merged.Count - 1) { merged.Remove(controls); merged.Add(controls); }
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Themes/Daisy.{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute)
        };
        foreach (var key in palette.Keys) Current.Resources[key] = palette[key];
        IsDark = dark;

        if (!watchingSystemTheme)
        {
            watchingSystemTheme = true;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && themeSetting is not ("Light" or "Dark"))
                    Current.Dispatcher.BeginInvoke(() =>
                    {
                        if (SystemUsesDarkTheme() != IsDark)
                        {
                            ApplyTheme(themeSetting);
                            ThemeChanged?.Invoke();
                        }
                    });
            };
        }
    }

    public static bool IsDark { get; private set; }
    public static event Action? ThemeChanged;

    static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
