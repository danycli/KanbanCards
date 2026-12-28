using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KanbanCards.Services;
using KanbanCards.ViewModels;

namespace KanbanCards.Views;

/// <summary>
/// The wobble of the edge stack. Its slots stay where they are and only show other cards, so a card that moved starts
/// from its old slot and springs into the new one, each a little softer than the one above. Works on the element inside
/// each slot; the slot itself slides in and out separately.
/// </summary>
internal sealed class StackSway(EdgeStackWindow window, EdgeStackViewModel stack)
{
    private const double Step = 50; // A card and the gap below it.
    private const double MaxOffset = 110;

    private sealed class Slot(int index)
    {
        public Spring X { get; } = new(240 - index * 8, 17);
        public Spring Y { get; } = new(250 - index * 13, 9.5 - index * 0.25);
    }

    private readonly List<Slot> _slots = new();
    private int[] _shown = Shown(stack); // The cards may have been loaded before the window was made.
    private int _offset;

    /// <summary>Call as soon as the slots show other cards, before they are drawn.</summary>
    public void OnStackChanged()
    {
        var before = _shown;
        var scrolled = stack.ScrollOffset - _offset;
        _shown = Shown(stack);
        _offset = stack.ScrollOffset;
        AddSlots();
        if (before.SequenceEqual(_shown)) return;
        if (!window.IsVisible || !Motion.IsOn) { Rest(); return; }

        var rest = _slots.Select(slot => (X: slot.X.Value, Y: slot.Y.Value)).ToArray();
        var outwards = stack.IsLeft ? -1 : 1;
        var recentred = (_shown.Length - before.Length) * Step / 2; // The stack is centred, so its length moves every slot.
        for (var i = 0; i < _shown.Length; i++)
        {
            var old = Array.IndexOf(before, _shown[i]);
            var slot = _slots[i];
            if (old >= 0)
            {
                slot.Y.Value = rest[old].Y + (old - i) * Step + recentred;
                slot.X.Value = rest[old].X + (old - i) * (stack.IsExpanded ? 16 : 4) * outwards;
            }
            else if (scrolled != 0) slot.Y.Value = Math.Sign(scrolled) * Step;
            else slot.X.Value = outwards * (stack.IsExpanded ? 200 : 48); // A new card comes in from the edge.
            slot.Y.Value = Math.Clamp(slot.Y.Value, -MaxOffset, MaxOffset);
        }
        Apply();
        FrameLoop.Run(Move);
    }

    /// <summary>Scrolling past the end pulls the whole stack and lets go of it.</summary>
    public void Bounce(int direction)
    {
        if (!Motion.IsOn) return;
        AddSlots();
        for (var i = 0; i < _shown.Length; i++)
        {
            var spring = _slots[i].Y;
            spring.Velocity = Math.Clamp(spring.Velocity - direction * (290 + i * 26), -900, 900);
        }
        FrameLoop.Run(Move);
    }

    /// <summary>The add button takes part as the last slot. No card has the number -1.</summary>
    private static int[] Shown(EdgeStackViewModel stack) => stack.VisibleNotes.Select(item => item.Note.Id).Append(-1).ToArray();

    private void AddSlots()
    {
        while (_slots.Count < _shown.Length) _slots.Add(new Slot(_slots.Count));
    }

    private bool Move(double seconds)
    {
        var goOn = false;
        foreach (var slot in _slots) goOn |= slot.X.Step(seconds) | slot.Y.Step(seconds);
        if (!window.IsVisible) { Rest(); return false; }
        Apply();
        return goOn;
    }

    private void Rest()
    {
        foreach (var slot in _slots)
        {
            slot.X.Value = slot.X.Velocity = slot.Y.Value = slot.Y.Velocity = 0;
        }
        Apply();
    }

    private void Apply()
    {
        for (var i = 0; i < _shown.Length; i++)
        {
            var element = i == _shown.Length - 1 ? window.AddButtonSway
                : window.NotesList.ItemContainerGenerator.ContainerFromIndex(i) is ContentPresenter slot && VisualTreeHelper.GetChildrenCount(slot) > 0
                    ? VisualTreeHelper.GetChild(slot, 0) as FrameworkElement : null;
            if (element == null) continue;
            if (!MotionRig.TryGet(element, out _)) element.RenderTransformOrigin = stack.RenderTransformOrigin; // Held at the edge of the screen.
            var rig = MotionRig.Of(element);
            var (x, y) = (_slots[i].X, _slots[i].Y);
            rig.Sway.X = x.Value;
            rig.Sway.Y = y.Value;
            // The faster a card moves, the more its free end lags behind.
            rig.Tilt.Angle = Math.Clamp(y.Velocity * 0.009, -4.5, 4.5) * (stack.IsLeft ? -1 : 1);
        }
    }
}
