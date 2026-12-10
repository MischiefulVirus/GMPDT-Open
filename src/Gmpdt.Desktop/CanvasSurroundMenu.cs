// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using SD = System.Drawing;

namespace PaintClone;

internal sealed class CanvasSurroundMenu
{
    private readonly CanvasSurroundPreference preference;
    private readonly Func<Color> themeColor;
    internal Color? ColorOverride { get; private set; }
    internal IBrush BrushOverride { get; private set; }
    internal ContextMenu OpenMenu { get; private set; }
    internal event Action Changed;

    internal CanvasSurroundMenu(CanvasSurroundPreference preference, Func<Color> themeColor)
    {
        this.preference = preference;
        this.themeColor = themeColor;
        ColorOverride = preference.Load();
        BrushOverride = ColorOverride is { } color ? new SolidColorBrush(color) : null;
    }

    // Restrict this to an unmodified mouse click starting and ending on surrounding
    // space. A generic ContextMenu on the control would also open on transparent image
    // pixels, from keyboard gestures, or after a tool had consumed a right-click.
    internal void Attach(Control target, Func<Point, object> hitBackdrop)
    {
        IPointer pressed = null;
        Point origin = default;
        object document = null;
        const double slop = 5;
        bool Moved(Point point) => Math.Abs(point.X - origin.X) > slop || Math.Abs(point.Y - origin.Y) > slop;

        target.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            pressed = null;
            document = null;
            var point = e.GetCurrentPoint(target);
            if (e.Pointer.Type != PointerType.Mouse || e.KeyModifiers != KeyModifiers.None ||
                point.Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed ||
                point.Properties.IsLeftButtonPressed || point.Properties.IsMiddleButtonPressed) return;
            if (hitBackdrop(point.Position) is not { } hit) return;
            pressed = e.Pointer;
            origin = point.Position;
            document = hit;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        target.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (ReferenceEquals(e.Pointer, pressed) && Moved(e.GetPosition(target)))
            {
                pressed = null;
                document = null;
            }
        }, RoutingStrategies.Tunnel);

        target.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (e.Properties.PointerUpdateKind != PointerUpdateKind.RightButtonReleased ||
                !ReferenceEquals(e.Pointer, pressed)) return;
            var original = document;
            pressed = null;
            document = null;
            var point = e.GetPosition(target);
            if (e.KeyModifiers != KeyModifiers.None || Moved(point) || !ReferenceEquals(original, hitBackdrop(point)) ||
                TopLevel.GetTopLevel(target) is not Window owner) return;
            e.Handled = true;
            Show(target, owner);
        }, RoutingStrategies.Tunnel);
    }

    private void Show(Control target, Window owner)
    {
        OpenMenu?.Close();
        var menu = new ContextMenu { Placement = PlacementMode.Pointer };
        menu.Closed += (_, _) => { if (ReferenceEquals(OpenMenu, menu)) OpenMenu = null; };

        void Add(string title, Color? choice)
        {
            var item = new MenuItem
            {
                Header = title,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = ColorOverride == choice,
            };
            item.Click += async (_, _) =>
            {
                menu.Close();
                await Set(choice, owner);
            };
            menu.Items.Add(item);
        }

        Add("Theme Default", null);
        Add("Black", Colors.Black);
        Add("Dark Gray", Color.FromRgb(48, 48, 48));
        Add("Medium Gray", Color.FromRgb(112, 112, 112));
        Add("Light Gray", Color.FromRgb(191, 191, 191));
        menu.Items.Add(new Separator());
        var custom = new MenuItem { Header = "Custom Color…" };
        custom.Click += async (_, _) =>
        {
            menu.Close();
            var current = ColorOverride ?? themeColor();
            var choice = await Dialogs.ColorPicker(owner, SD.Color.FromArgb(current.R, current.G, current.B),
                "Canvas Surround Color", allowAlpha: false);
            if (choice is { } rgb) await Set(Color.FromRgb(rgb.R, rgb.G, rgb.B), owner);
        };
        menu.Items.Add(custom);
        OpenMenu = menu;
        menu.Open(target);
    }

    private async Task Set(Color? choice, Window owner)
    {
        ColorOverride = choice;
        BrushOverride = choice is { } color ? new SolidColorBrush(color) : null;
        Changed?.Invoke();
        try { preference.Save(choice); }
        catch (Exception error) when (EditorThemePreferences.IsFileError(error))
        {
            await Dialogs.Info(owner, "Canvas Surround Color",
                "The color changed for this session but could not be saved to preferences. " + error.Message);
        }
    }
}
