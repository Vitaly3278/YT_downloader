using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace YoutubeDownloader.App.Services;

/// <summary>Switches the resource dictionary with brush colours and tints the native Windows title bar.</summary>
public sealed class ThemeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaCaptionColor = 35;

    public string EffectiveTheme { get; private set; } = "Light";
    public string Setting { get; private set; } = "System";

    public event EventHandler? ThemeChanged;

    public void Apply(string setting)
    {
        Setting = setting;
        EffectiveTheme = Resolve(setting);
        var merged = Application.Current.Resources.MergedDictionaries;
        var index = merged.ToList().FindIndex(d =>
            d.Source is not null && d.Source.OriginalString.Contains("Colors.", StringComparison.OrdinalIgnoreCase));
        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"Themes/Colors.{EffectiveTheme}.xaml", UriKind.Relative),
        };
        if (index >= 0)
        {
            merged[index] = dictionary;
        }
        else
        {
            merged.Add(dictionary);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyToWindow(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var dark = EffectiveTheme == "Dark" ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));

            if (window.TryFindResource("SidebarBrush") is SolidColorBrush brush)
            {
                var colorRef = brush.Color.R | (brush.Color.G << 8) | (brush.Color.B << 16);
                _ = DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref colorRef, sizeof(int));
            }
        }
        catch
        {
            // The custom-drawn content remains correct even when DWM attributes are unsupported.
        }
    }

    private static string Resolve(string setting)
    {
        if (setting == "Dark")
        {
            return "Dark";
        }

        if (setting == "Light")
        {
            return "Light";
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0 ? "Dark" : "Light";
        }
        catch
        {
            return "Light";
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

