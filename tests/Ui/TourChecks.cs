using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomRedux;

/// <summary>The tour: every step by the buttons and the keys, with its card inside the window and beside the part it is about.</summary>
static class TourChecks
{
    internal static void Run(MainWindow window, string language)
    {
        T Of<T>(object from, string name) => (T)from.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(from)!;
        void Settle() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
        void Require(bool good, string what) { if (!good) throw new InvalidOperationException($"{language}: tour, {what}"); }
        void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle(); }
        var tabs = Of<TabControl>(window, "tabs");
        Tour.Step[] steps = Tour.Steps();
        tabs.SelectedIndex = 4;
        Settle();
        Button start = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Tour.Start));
        Require(start.IsEffectivelyVisible, "no button");
        Click(start);
        var view = Of<TourView>(window, "tour");
        void Press(Key key) { view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }); Settle(); }
        void Check(int i)
        {
            Require(Of<int>(view, "step") == i && tabs.SelectedIndex == steps[i].Tab, $"step {i + 1} is not open");
            Require(Of<SelectableTextBlock>(view, "title").Text == steps[i].Title && Of<SelectableTextBlock>(view, "text").Text == steps[i].Text, $"text of step {i + 1}");
            Require(Of<Button>(view, "back").IsVisible == i > 0 && Of<Button>(view, "skip").IsVisible == i < steps.Length - 1, $"buttons of step {i + 1}");
            var card = Of<Border>(view, "card");
            var place = new Rect(card.TranslatePoint(default, view)!.Value, card.Bounds.Size);
            Require(card.Bounds.Width > 0 && new Rect(view.Bounds.Size).Contains(place), $"card of step {i + 1} at {place} in {view.Bounds.Size}");
            Rect part = Of<Rect>(view, "to");
            Require(i == 0 == part.Width <= 0, $"nothing shown at step {i + 1}: {part}");
            Require(part.Height > view.Bounds.Height / 3 || !part.Intersects(place), $"the card covers step {i + 1}: {part}, {place}");
        }
        Check(0);
        for (int i = 1; i < steps.Length; i++) { Click(Of<Button>(view, "next")); Check(i); }
        Press(Key.Right); Check(steps.Length - 1);
        Click(Of<Button>(view, "back")); Check(steps.Length - 2);
        Press(Key.Left); Check(steps.Length - 3);
        Press(Key.Right); Click(Of<Button>(view, "next")); Click(Of<Button>(view, "next"));
        Require(Of<TourView?>(window, "tour") == null && tabs.SelectedIndex == 4 && !window.GetVisualDescendants().OfType<TourView>().Any(), "it did not end where it began");
        Click(start);
        view = Of<TourView>(window, "tour");
        Click(Of<Button>(view, "skip"));
        Require(Of<TourView?>(window, "tour") == null, "skip did not close it");
        Click(start);
        view = Of<TourView>(window, "tour");
        Press(Key.Escape);
        Require(Of<TourView?>(window, "tour") == null, "Esc did not close it");
        // The first screen offers the same steps and is there again afterwards.
        tabs.SelectedIndex = 0;
        Settle();
        Button first = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Tour.Name));
        Require(first.IsEffectivelyVisible && first.IsEnabled, "no button on the first screen");
        var welcome = Of<Control>(window, "welcome");
        Require(!welcome.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, L.T("Klasör ekle")) || Equals(b.Content, L.T("Dosya ekle"))), "add buttons in the first screen");
        Click(first);
        view = Of<TourView>(window, "tour");
        Check(0);
        Click(Of<Button>(view, "next")); Check(1);
        Click(Of<Button>(view, "skip"));
        Require(Of<TourView?>(window, "tour") == null && tabs.SelectedIndex == 0 && welcome.IsEffectivelyVisible, "the first screen did not return");
    }
}
