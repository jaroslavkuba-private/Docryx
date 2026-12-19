using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Docryx.DMS.Settings;

namespace Docryx.Desktop;

/// <summary>
/// Remembers the size and position of each window for the signed-in user: saved on close as the
/// user's setting <c>windows/&lt;window&gt;</c> (JSON: x, y, width, height, maximized) and applied when the
/// window opens. Without a signed-in user nothing is saved.
/// </summary>
public static class WindowPlacements
{
    private static readonly List<(Window Window, string Name)> open = [];
    private static SettingsService? service;
    private static SettingsView? view;

    /// <summary>Starts remembering placements for the signed-in user and applies them to the open windows.</summary>
    public static void SignedIn(SettingsService settings, SettingsView userView)
    {
        service = settings;
        view = userView;
        foreach (var (window, name) in open.ToList())
        {
            Apply(window, name);
        }
    }

    /// <summary>
    /// Applies the saved placement of <paramref name="window"/> when it opens and saves it when it closes.
    /// <paramref name="name"/> is the part of the setting path, e.g. <c>MainWindow</c>. The main window
    /// (<paramref name="waitOnClose"/>) closes only after the save, so the app does not end mid-save;
    /// dialogs close at once (their result stays) and save in the background.
    /// </summary>
    public static void Track(Window window, string name, bool waitOnClose = false)
    {
        ArgumentNullException.ThrowIfNull(window);
        var saved = false;
        window.Opened += (_, _) =>
        {
            open.Add((window, name));
            Apply(window, name);
        };
        window.Closing += async (_, e) =>
        {
            if (saved || service is null || view?.User is null)
            {
                open.RemoveAll(w => w.Window == window);
                return;
            }

            saved = true;
            open.RemoveAll(w => w.Window == window);
            var saving = SaveAsync(window, name);
            if (!waitOnClose)
            {
                _ = saving.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // best effort
                return;
            }

            e.Cancel = true;
            try
            {
                await saving.WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (Exception)
            {
                // A placement that could not be saved is not worth keeping the window open.
            }

            window.Close();
        };
    }

    /// <summary>The placement of <paramref name="window"/> as JSON.</summary>
    public static JsonObject ToJson(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var maximized = window.WindowState == WindowState.Maximized;
        return new JsonObject
        {
            ["x"] = window.Position.X,
            ["y"] = window.Position.Y,
            ["width"] = Math.Round(window.Bounds.Width),
            ["height"] = Math.Round(window.Bounds.Height),
            ["maximized"] = maximized,
        };
    }

    /// <summary>Applies a placement from JSON; a position outside every screen is ignored.</summary>
    public static void FromJson(Window window, JsonNode? json)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (json is not JsonObject o)
        {
            return;
        }

        static double? Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
        if (Number(o["width"]) is { } width and >= 200 && Number(o["height"]) is { } height and >= 150)
        {
            window.Width = width;
            window.Height = height;
        }

        if (Number(o["x"]) is { } x && Number(o["y"]) is { } y)
        {
            var point = new PixelPoint((int)x, (int)y);
            if (window.Screens.All.Count == 0 || window.Screens.All.Any(s => s.WorkingArea.Contains(point + new PixelPoint(40, 20))))
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Position = point;
            }
        }

        if (o["maximized"] is JsonValue m && m.TryGetValue<bool>(out var max) && max)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    private static void Apply(Window window, string name)
    {
        if (view?.GetJson(SettingPaths.Window(name)) is { } json)
        {
            FromJson(window, json);
        }
    }

    private static async Task SaveAsync(Window window, string name)
    {
        var json = ToJson(window);
        if (window.WindowState == WindowState.Maximized && view?.GetJson(SettingPaths.Window(name)) is JsonObject previous)
        {
            // Maximized: keep the last normal size and position, so un-maximizing restores them.
            foreach (var key in new[] { "x", "y", "width", "height" })
            {
                json[key] = previous[key]?.DeepClone();
            }
        }

        var text = json.ToJsonString();
        if (view!.GetJson(SettingPaths.Window(name))?.ToJsonString() == text)
        {
            return;
        }

        await service!.SaveAsync(view.User, SettingPaths.Window(name), SettingType.Json, text);
        view = await service.LoadAsync(view.User);
    }
}
